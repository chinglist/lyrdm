using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Renci.SshNet;

namespace LyRDM.Wpf
{
    public class SftpTransferTask : INotifyPropertyChanged
    {
        private double _percent;
        private string _statusText;
        private Brush _accentBrush;
        private bool _canCancel = true;
        private readonly CancellationTokenSource _cts = new CancellationTokenSource();

        public string Title { get; set; }
        public string PathText { get; set; }
        public bool IsUpload { get; set; }
        public string LocalPath { get; set; }
        public string RemotePath { get; set; }
        public string RemoteDir { get; set; }
        public ConfigModel.Items OwnerItem { get; set; }
        public CancellationToken Token => _cts.Token;

        public double Percent
        {
            get => _percent;
            set { if (Math.Abs(_percent - value) > 0.001) { _percent = value; Raise(nameof(Percent)); } }
        }
        public string StatusText
        {
            get => _statusText;
            set { if (_statusText != value) { _statusText = value; Raise(nameof(StatusText)); } }
        }
        public Brush AccentBrush
        {
            get => _accentBrush;
            set { if (!ReferenceEquals(_accentBrush, value)) { _accentBrush = value; Raise(nameof(AccentBrush)); } }
        }
        public bool CanCancel
        {
            get => _canCancel;
            set { if (_canCancel != value) { _canCancel = value; Raise(nameof(CanCancel)); } }
        }

        public void Cancel()
        {
            if (!CanCancel) return;
            CanCancel = false;
            try { _cts.Cancel(); } catch { }
        }

        public void DisposeCts()
        {
            try { _cts.Dispose(); } catch { }
        }

        public event PropertyChangedEventHandler PropertyChanged;
        private void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
    public class SftpFileEntry
    {
        public string Name { get; set; }
        public bool IsDirectory { get; set; }
        public bool IsParent { get; set; }
        public string Title { get; set; }
        public string SizeText { get; set; }
        public string ModifiedText { get; set; }
        public long Length { get; set; }
    }

    /// <summary>
    /// 右侧文件传输抽屉：远程目录浏览已接入真实 SFTP（独立 SftpClient，按标签记忆浏览目录）；
    /// 上传/下载走独立 SftpClient 分块流实时传输并刷新进度。
    /// </summary>
    public partial class SftpPanel : UserControl
    {
        public event EventHandler CloseRequested;

        private static readonly Brush MutedBrush = new SolidColorBrush(Color.FromRgb(0x64, 0x74, 0x8B));
        private static readonly Brush ErrorBrush = new SolidColorBrush(Color.FromRgb(0xDC, 0x26, 0x26));

        // SemaphoreSlim 串行化所有 SftpClient 调用（SftpClient 非线程安全）；
        // _sftp / _loginHomeDir / _sftpOwnerId 仅在 _gate 内部（后台线程）读写。
        private readonly SemaphoreSlim _gate = new SemaphoreSlim(1, 1);
        private SftpClient _sftp;
        private Guid _sftpOwnerId;
        private string _loginHomeDir = "/";

        // 以下字段仅在 UI 线程读写
        private ConfigModel.Items _targetItem;
        private string _currentPath;
        private readonly Dictionary<Guid, string> _lastPaths = new Dictionary<Guid, string>();
        private int _loadVersion;
        private bool _isClosing;

        // 传输队列（任务各自独立 SftpClient，互不阻塞目录浏览）
        private readonly ObservableCollection<SftpTransferTask> _transferTasks = new ObservableCollection<SftpTransferTask>();
        private static readonly Brush ActiveBrush = new SolidColorBrush(Color.FromRgb(0x2F, 0x6B, 0xFF));
        private static readonly Brush DoneBrush = new SolidColorBrush(Color.FromRgb(0x10, 0xB9, 0x81));

        // ---- 拖拽下载（从列表往资源管理器拖出）状态字段 ----
        private Point _dragStartPoint;                  // 左键按下时的坐标，用来判断移动距离是否超过系统拖拽阈值
        private SftpFileEntry _dragEntry;               // 左键当前按住的那一行数据（未拖出前有效，松手后清空）
        private bool _preserveSelectionOnMouseUp;       // 已多选时按住其中一项拖动：按下阶段暂不塌缩选择集，若只点击未拖走则在松手时恢复单选
        private DragOutSession _activeDragOut;          // 当前唯一的预下载会话（仅 <=50MB 文件按下即启动；为 null 时列表可发起新预下载）
        private bool _probeDragRunning;                 // 是否正在进行“>50MB 大文件 1KB 探针拖拽”防重入标记（同一时刻只允许一次）

        // 大文件阈值：严格大于 50MB（50×1024×1024 字节）时不做缓存预下载，改用 1KB 嗅探文件定位落点后直接下到目标目录
        private const long ProbeThresholdBytes = 50L * 1024 * 1024;

        [StructLayout(LayoutKind.Sequential)]
        private struct WinPoint { public int X; public int Y; }
        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(out WinPoint lpPoint);

        /// <summary>
        /// 一次“预下载到本地缓存”的会话状态（同时最多只有 1 个）：
        /// 按下左键即启动（方案A），松手分两种情况——普通单击直接取消清缓存；拖过阈值后松手则转后台继续下载（方案B），
        /// 下完后若仍按住左键直接 DoDragDrop，否则在悬浮卡片上等用户从“拖拽把手”再次发起（本地缓存，秒开拖拽）。
        /// </summary>
        private sealed class DragOutSession
        {
            public ConfigModel.Items Target;
            public string RemoteDir;
            public List<SftpFileEntry> Files;
            public string TempDir;
            public CancellationTokenSource Cts = new CancellationTokenSource();
            public bool GestureActive;                  // 当前是否处于“左键按住”的手势中（松手即置 false）
            public bool DragInitiated;                  // 是否已移动超过系统拖拽阈值（区分“普通单击”与“真想拖走”）
            public bool Completed;                      // 全部文件已完整写入本地缓存
            public List<string> LocalPaths = new List<string>(); // 缓存文件本地绝对路径列表
            public long TotalBytes;                     // 本批文件总字节数（用于计算整体百分比）
            public int LastPercent;                     // 最近一次已汇报的进度百分比（0~99，完成时 100）
        }

        public SftpPanel()
        {
            InitializeComponent();
            QueueList.ItemsSource = _transferTasks;
            SetTargetName(null);
        }

        public void SetTargetName(string sessionName)
        {
            if (TargetText == null) return;
            TargetText.Text = string.Format(Strings.SshCurrentTargetFormat,
                string.IsNullOrWhiteSpace(sessionName) ? "-" : sessionName);
        }

        public void SetTargetSession(string sessionName, ConfigModel.Items item)
        {
            SetTargetName(sessionName);
            if (_isClosing) return;

            bool sameId = (item == null && _targetItem == null) ||
                          (item != null && _targetItem != null && item.id == _targetItem.id);
            if (!sameId)
            {
                _loadVersion++; // 作废尚未完成的旧目标加载结果
                CancelActiveDragOut(); // 切换远端会话时取消旧会话的缓存预下载，防止串服务器拖出
                _targetItem = item;
                _currentPath = null;
                PathBox.Text = "";
                FileListBox.ItemsSource = null;
                DirStatusText.Visibility = Visibility.Collapsed;
            }
            else
            {
                _targetItem = item;
            }

            if (IsVisible && _targetItem != null && _currentPath == null)
                EnsureTargetLoad();
            else if (IsVisible && _targetItem == null)
            {
                _loadVersion++;
                FileListBox.ItemsSource = null;
                SetStatus(Strings.SshDirNoTarget, false);
            }
        }

        public void ReleaseSession(Guid itemId)
        {
            _lastPaths.Remove(itemId);
            _ = Task.Run(async () =>
            {
                await _gate.WaitAsync().ConfigureAwait(false);
                try
                {
                    if (_sftp != null && _sftpOwnerId == itemId)
                        SafeDisposeSftpCore();
                }
                catch { }
                finally { _gate.Release(); }
            });
        }

        public void DisposePanel()
        {
            if (_isClosing) return;
            _isClosing = true;
            _loadVersion++;
            CancelActiveDragOut();
            foreach (var t in _transferTasks.ToList()) t.Cancel();

            _ = Task.Run(async () =>
            {
                try
                {
                    await _gate.WaitAsync().ConfigureAwait(false);
                    try { SafeDisposeSftpCore(); }
                    finally { _gate.Release(); }
                }
                catch { }
            });
        }

        private void CloseBtn_Click(object sender, RoutedEventArgs e)
        {
            CloseRequested?.Invoke(this, EventArgs.Empty);
        }

        private void View_Checked(object sender, RoutedEventArgs e)
        {
            if (FilesView == null || QueueView == null) return;
            var showFiles = FilesRadio.IsChecked == true;
            FilesView.Visibility = showFiles ? Visibility.Visible : Visibility.Collapsed;
            QueueView.Visibility = showFiles ? Visibility.Collapsed : Visibility.Visible;
            if (!showFiles) HideUploadHint();
        }
        private void UploadBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_targetItem == null || string.IsNullOrWhiteSpace(_currentPath))
            {
                FilesRadio.IsChecked = true;
                SetStatus(Strings.SshUploadTargetNotReady, false);
                EnsureTargetLoad();
                return;
            }

            var dlg = new Microsoft.Win32.OpenFileDialog { Multiselect = true };
            if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;

            var started = StartUploadTasks(dlg.FileNames, _currentPath, _targetItem);
            if (started.Count > 0) QueueRadio.IsChecked = true;
        }

        private void DownloadBtn_Click(object sender, RoutedEventArgs e)
        {
            FilesRadio.IsChecked = true;
            if (!(FileListBox.SelectedItem is SftpFileEntry entry) || entry.IsDirectory || entry.IsParent)
            {
                SetStatus(Strings.SshSelectFileFirst, true);
                return;
            }
            if (_targetItem == null || string.IsNullOrWhiteSpace(_currentPath)) return;

            var dlg = new Microsoft.Win32.SaveFileDialog { FileName = entry.Name };
            if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;

            var task = StartDownloadTask(entry.Name, CombinePath(_currentPath, entry.Name), dlg.FileName, _targetItem);
            if (task != null) QueueRadio.IsChecked = true;
        }

        private void CancelTaskBtn_Click(object sender, RoutedEventArgs e)
        {
            if (((FrameworkElement)sender).DataContext is SftpTransferTask task)
                task.Cancel();
        }

        public List<SftpTransferTask> StartUploadTasks(IEnumerable<string> localFiles, string remoteDir, ConfigModel.Items item)
        {
            var pairs = new List<KeyValuePair<string, string>>();
            if (localFiles != null)
                foreach (var local in localFiles)
                    if (!string.IsNullOrWhiteSpace(local)) pairs.Add(new KeyValuePair<string, string>(local, remoteDir));
            return StartUploadPairs(pairs, item);
        }

        public List<SftpTransferTask> StartUploadPairs(IEnumerable<KeyValuePair<string, string>> localRemotePairs, ConfigModel.Items item)
        {
            var result = new List<SftpTransferTask>();
            if (item == null || localRemotePairs == null) return result;

            foreach (var pair in localRemotePairs)
            {
                string local = pair.Key;
                string remoteDir = pair.Value;
                if (string.IsNullOrWhiteSpace(local) || string.IsNullOrWhiteSpace(remoteDir) || !File.Exists(local)) continue;
                string fileName = Path.GetFileName(local);
                string remotePath = CombinePath(remoteDir, fileName);
                var task = new SftpTransferTask
                {
                    Title = "↑  " + fileName,
                    PathText = remotePath,
                    IsUpload = true,
                    LocalPath = local,
                    RemotePath = remotePath,
                    RemoteDir = remoteDir,
                    OwnerItem = item,
                    AccentBrush = ActiveBrush,
                    StatusText = "0%"
                };
                AddTaskToQueue(task);
                result.Add(task);
                var captured = task;
                _ = Task.Run(() => RunTransferTaskGuarded(captured)); // 后台并发执行单个任务（内部自建独立 SftpClient，失败/取消不互相影响）
            }
            return result;
        }

        public SftpTransferTask StartDownloadTask(string remoteName, string remotePath, string localSavePath, ConfigModel.Items item)
        {
            return EnqueueDownloadTask(remoteName, remotePath, localSavePath, item);
        }

        private SftpTransferTask EnqueueDownloadTask(string remoteName, string remotePath, string localSavePath, ConfigModel.Items item)
        {
            if (item == null || string.IsNullOrWhiteSpace(remotePath) || string.IsNullOrWhiteSpace(localSavePath)) return null;

            var task = new SftpTransferTask
            {
                Title = "↓  " + remoteName,
                PathText = localSavePath,
                IsUpload = false,
                LocalPath = localSavePath,
                RemotePath = remotePath,
                OwnerItem = item,
                AccentBrush = ActiveBrush,
                StatusText = "0%"
            };
            AddTaskToQueue(task);
            _ = Task.Run(() => RunTransferTaskGuarded(task));
            return task;
        }

        private void AddTaskToQueue(SftpTransferTask task)
        {
            _transferTasks.Insert(0, task);
            QueueEmptyText.Visibility = Visibility.Collapsed;
        }

        private sealed class TransferProgressState
        {
            public DateTime LastTime = DateTime.Now;
            public long LastBytes;
            public DateTime LastUi = DateTime.MinValue;
        }

        private void RunTransferTask(SftpTransferTask task)
        {
            SftpClient sftp = null;
            var token = task.Token;
            bool isCanceled = false;
            string errorMsg = null;

            try
            {
                sftp = CreateStandaloneSftpClient(task.OwnerItem);
                sftp.Connect();
                RunStreamTransfer(task, sftp, token);
            }
            catch (Exception ex)
            {
                if (token.IsCancellationRequested || ex is OperationCanceledException) isCanceled = true;
                else errorMsg = ex.Message;
            }
            finally
            {
                SafeCloseStandaloneClient(sftp);
            }

            ApplyTransferResultOnUi(task, isCanceled, errorMsg, true);
        }

        private void RunStreamTransfer(SftpTransferTask task, SftpClient sftp, CancellationToken token)
        {
            if (task.IsUpload)
            {
                EnsureRemoteDirCore(sftp, task.RemoteDir); // 上传整个文件夹时，远端子目录可能还不存在，先按层级逐级建出来
                long total = new FileInfo(task.LocalPath).Length;
                using (var src = File.OpenRead(task.LocalPath))
                using (var dst = sftp.Open(task.RemotePath, FileMode.Create, FileAccess.Write)) // FileMode.Create：远端同名直接覆盖
                    CopyStreamWithProgress(src, dst, total, task, token);
            }
            else
            {
                string parentDir = Path.GetDirectoryName(task.LocalPath);
                if (!string.IsNullOrWhiteSpace(parentDir)) Directory.CreateDirectory(parentDir);
                long total = sftp.Get(task.RemotePath).Length;
                using (var src = sftp.OpenRead(task.RemotePath))
                using (var dst = File.Create(task.LocalPath))
                    CopyStreamWithProgress(src, dst, total, task, token);
            }
        }

        // 上传文件夹时远端子目录可能尚未创建：逐级补齐，并发创建撞车时复查已是目录即算成功
        private static void EnsureRemoteDirCore(SftpClient sftp, string remoteDir)
        {
            if (string.IsNullOrWhiteSpace(remoteDir)) return;
            string normalized = remoteDir.Replace('\\', '/');
            bool absolute = normalized.StartsWith("/");
            string current = absolute ? "/" : "";
            foreach (var seg in normalized.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries))
            {
                current = (current == "/" ? "/" : current + "/") + seg;
                if (current == "/" || current == ".") continue;
                if (sftp.Exists(current)) continue;
                try { sftp.CreateDirectory(current); }
                catch
                {
                    if (!sftp.Exists(current)) throw;
                }
            }
        }

        // 上传下载共用的 64KB 分块流拷贝循环：不用 UploadFile/DownloadFile 回调抛异常，避免后台 APM 线程未处理异常
        private void CopyStreamWithProgress(Stream src, Stream dst, long total, SftpTransferTask task, CancellationToken token)
        {
            const int chunkSize = 64 * 1024;
            byte[] buffer = new byte[chunkSize];
            long done = 0;
            var state = new TransferProgressState();
            int read;
            while ((read = src.Read(buffer, 0, chunkSize)) > 0)
            {
                token.ThrowIfCancellationRequested(); // 在自有循环里判断取消（不在 SftpClient 上传回调里抛异常，避免后台 APM 线程崩溃）
                dst.Write(buffer, 0, read);
                done += read;
                ReportProgress(task, state, done, total); // 内部做 200ms 节流与百分比/速度计算，避免刷爆 UI
            }
        }

        // 传输收尾与外层兜底共用的状态更新逻辑
        private void ApplyTransferResultOnUi(SftpTransferTask task, bool isCanceled, string errorMsg, bool refreshAfterUpload)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (isCanceled)
                {
                    task.AccentBrush = MutedBrush;
                    task.StatusText = Strings.SshTransferStateCanceled;
                }
                else if (errorMsg != null)
                {
                    task.AccentBrush = ErrorBrush;
                    task.StatusText = string.Format(Strings.SshTransferStateFailedFormat, errorMsg);
                }
                else
                {
                    task.Percent = 100;
                    task.AccentBrush = DoneBrush;
                    task.StatusText = "100%";
                }
                task.CanCancel = false;

                // 上传成功后若仍停留在原目标目录，自动刷新文件列表
                if (refreshAfterUpload && !isCanceled && errorMsg == null && task.IsUpload && !_isClosing &&
                    _targetItem != null && _targetItem.id == task.OwnerItem.id &&
                    string.Equals(_currentPath, task.RemoteDir, StringComparison.Ordinal))
                {
                    NavigateToAsync(_currentPath);
                }
            }));
        }

        private void RunTransferTaskGuarded(SftpTransferTask task)
        {
            try
            {
                RunTransferTask(task);
            }
            catch (Exception ex)
            {
                // 最外层兜底：绝不允许任何异常逃逸到 Task
                try
                {
                    bool canceled = task.Token.IsCancellationRequested;
                    ApplyTransferResultOnUi(task, canceled, canceled ? null : ex.Message, false);
                }
                catch { }
            }
        }

        private void ReportProgress(SftpTransferTask task, TransferProgressState state, long done, long total)
        {
            DateTime now = DateTime.Now;
            if ((now - state.LastUi).TotalMilliseconds < 200 && done < total) return;

            double seconds = Math.Max(0.001, (now - state.LastTime).TotalSeconds);
            double speedBytesPerSec = Math.Max(0, done - state.LastBytes) / seconds;
            state.LastTime = now;
            state.LastBytes = done;
            state.LastUi = now;

            double pct = total <= 0 ? 100.0 : Math.Min(100.0, (double)done / total * 100.0);
            string line = FormatProgressLine(pct, speedBytesPerSec);
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (task.CanCancel)
                {
                    task.Percent = pct;
                    task.StatusText = line;
                }
            }));
        }
        private static string FormatProgressLine(double percent, double bytesPerSec)
        {
            string speed = bytesPerSec >= 1048576.0
                ? (bytesPerSec / 1048576.0).ToString("F1") + " MB/s"
                : (bytesPerSec / 1024.0).ToString("F0") + " KB/s";
            return percent.ToString("F0") + "%  ·  " + speed;
        }

        private static SftpClient CreateStandaloneSftpClient(ConfigModel.Items item)
        {
            return SshClientFactory.CreateSftpClient(item);
        }

        private static void SafeCloseStandaloneClient(SftpClient client)
        {
            if (client == null) return;
            try { if (client.IsConnected) client.Disconnect(); } catch { }
            try { client.Dispose(); } catch { }
        }

        private void EnsureTargetLoad()
        {
            if (_targetItem == null || _isClosing) return;
            string remembered;
            string preferred = _lastPaths.TryGetValue(_targetItem.id, out remembered) ? remembered : null;
            _ = RunLoadAsync(_targetItem, preferred, true, true);
        }

        private void NavigateToAsync(string path)
        {
            if (_targetItem == null || string.IsNullOrWhiteSpace(path) || _isClosing) return;
            _ = RunLoadAsync(_targetItem, path.Trim(), false, false);
        }

        private async Task RunLoadAsync(ConfigModel.Items item, string requestedPath, bool fallbackToHome, bool clearListOnStart)
        {
            int version = ++_loadVersion;
            SetStatus(clearListOnStart ? Strings.SshDirConnecting : Strings.SshDirLoading, false);
            if (clearListOnStart)
            {
                FileListBox.ItemsSource = null;
                PathBox.Text = requestedPath ?? "";
            }

            DirLoadOutcome outcome = await Task.Run(async () =>
            {
                await _gate.WaitAsync().ConfigureAwait(false);
                try
                {
                    return FetchCore(item, requestedPath, fallbackToHome);
                }
                catch (Exception ex)
                {
                    return DirLoadOutcome.Fail(ex.Message);
                }
                finally
                {
                    _gate.Release();
                }
            });

            if (_isClosing || version != _loadVersion) return;

            if (outcome.Success)
            {
                _currentPath = outcome.CurrentPath;
                _lastPaths[item.id] = outcome.CurrentPath;
                PathBox.Text = outcome.CurrentPath;
                FileListBox.ItemsSource = outcome.Items;
                if (outcome.Items.Count == 0)
                    SetStatus(Strings.SshDirEmpty, false);
                else
                    DirStatusText.Visibility = Visibility.Collapsed;
            }
            else
            {
                PathBox.Text = _currentPath ?? "";
                SetStatus(string.Format(Strings.SshDirLoadFailedFormat, outcome.ErrorMessage), true);
            }
        }

        // 仅在后台线程 _gate 内执行
        private DirLoadOutcome FetchCore(ConfigModel.Items item, string requestedPath, bool fallbackToHome)
        {
            try
            {
                EnsureSftpConnectedCore(item);
                string start = string.IsNullOrWhiteSpace(requestedPath) ? _loginHomeDir : requestedPath;
                try
                {
                    return FetchDirListCore(_sftp, start);
                }
                catch
                {
                    // 记忆的目录被删除或无权限时回退到家目录
                    if (fallbackToHome && !string.Equals(start, _loginHomeDir, StringComparison.Ordinal))
                        return FetchDirListCore(_sftp, _loginHomeDir);
                    throw;
                }
            }
            catch (Exception ex)
            {
                return DirLoadOutcome.Fail(ex.Message);
            }
        }

        private void EnsureSftpConnectedCore(ConfigModel.Items item)
        {
            if (_sftp != null && _sftpOwnerId == item.id && _sftp.IsConnected) return;

            SafeDisposeSftpCore();
            var client = CreateStandaloneSftpClient(item);
            try
            {
                client.Connect();
            }
            catch
            {
                SafeCloseStandaloneClient(client);   // 连接失败释放未连上的客户端，避免底层连接泄漏
                throw;
            }
            _sftp = client;
            _sftpOwnerId = item.id;
            _loginHomeDir = string.IsNullOrEmpty(client.WorkingDirectory) ? "/" : client.WorkingDirectory;
        }
        private static DirLoadOutcome FetchDirListCore(SftpClient sftp, string path)
        {
            sftp.ChangeDirectory(path);
            string full = sftp.WorkingDirectory;
            if (string.IsNullOrEmpty(full)) full = path;

            var raw = sftp.ListDirectory(full, null).ToList();
            var list = new List<SftpFileEntry>();

            bool isRoot = full == "/" || string.IsNullOrEmpty(full.TrimEnd('/'));
            if (!isRoot)
            {
                list.Add(new SftpFileEntry
                {
                    Name = "..", IsParent = true, IsDirectory = true,
                    Title = "📁  ..", SizeText = "--", ModifiedText = "--", Length = -1
                });
            }

            // 文件夹在前、文件在后，各自按名称排序（与原两段循环结果完全一致）
            var ordered = raw
                .Where(f => f.Name != "." && f.Name != "..")
                .OrderByDescending(f => f.IsDirectory)
                .ThenBy(f => f.Name, StringComparer.OrdinalIgnoreCase);
            foreach (var f in ordered)
            {
                list.Add(new SftpFileEntry
                {
                    Name = f.Name,
                    IsDirectory = f.IsDirectory,
                    IsParent = false,
                    Title = (f.IsDirectory ? "📁  " : "📄  ") + f.Name,
                    SizeText = f.IsDirectory ? "--" : FormatSize(f.Length),
                    ModifiedText = f.LastWriteTime.ToString("MM-dd HH:mm"),
                    Length = f.Length
                });
            }

            return DirLoadOutcome.Ok(full, list);
        }

        private void SafeDisposeSftpCore()
        {
            var client = _sftp;
            _sftp = null;
            if (client == null) return;
            try { if (client.IsConnected) client.Disconnect(); } catch { }
            try { client.Dispose(); } catch { }
        }

        private static string FormatSize(long bytes)
        {
            if (bytes < 0) return "--";
            if (bytes < 1024L) return bytes + " B";
            double kb = bytes / 1024.0;
            if (kb < 1024.0) return kb.ToString("F1") + " KB";
            double mb = kb / 1024.0;
            if (mb < 1024.0) return mb.ToString("F1") + " MB";
            return (mb / 1024.0).ToString("F1") + " GB";
        }

        private static string GetParentPath(string path)
        {
            if (string.IsNullOrEmpty(path) || path == "/") return "/";
            string p = path.TrimEnd('/');
            if (p.Length == 0) return "/";
            int idx = p.LastIndexOf('/');
            return idx <= 0 ? "/" : p.Substring(0, idx);
        }

        private static string CombinePath(string baseDir, string name)
        {
            if (string.IsNullOrEmpty(baseDir) || baseDir == "/") return "/" + name;
            return baseDir.TrimEnd('/') + "/" + name;
        }

        private void SetStatus(string text, bool isError)
        {
            DirStatusText.Text = text;
            DirStatusText.Foreground = isError ? ErrorBrush : MutedBrush;
            DirStatusText.Visibility = Visibility.Visible;
        }

        private void UpBtn_Click(object sender, RoutedEventArgs e)
        {
            NavigateToAsync(GetParentPath(_currentPath));
        }

        private void RefreshBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_currentPath != null) NavigateToAsync(_currentPath);
            else EnsureTargetLoad();
        }

        private void PathBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Return || e.Key == Key.Enter)
            {
                e.Handled = true;
                NavigateToAsync(PathBox.Text);
            }
        }

        private void FileListBox_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (!(FileListBox.SelectedItem is SftpFileEntry entry)) return;
            if (entry.IsParent)
                NavigateToAsync(GetParentPath(_currentPath));
            else if (entry.IsDirectory)
                NavigateToAsync(CombinePath(_currentPath, entry.Name));
        }

        // 纯逻辑：把拖入的本地文件/文件夹展开为 (本地文件路径, 目标远程目录) 对，保留文件夹内部相对目录结构
        public static List<KeyValuePair<string, string>> BuildUploadPairs(IEnumerable<string> droppedPaths, string baseRemoteDir)
        {
            var pairs = new List<KeyValuePair<string, string>>();
            if (droppedPaths == null || string.IsNullOrWhiteSpace(baseRemoteDir)) return pairs;

            foreach (var raw in droppedPaths)
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                string path = raw.Trim();
                if (File.Exists(path))
                {
                    pairs.Add(new KeyValuePair<string, string>(path, baseRemoteDir));
                }
                else if (Directory.Exists(path))
                {
                    // 拖入的是文件夹：先确定远端根目录（baseRemoteDir/被拖文件夹名），再递归收集里面所有文件
                    string rootFull = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    string folderName = new DirectoryInfo(rootFull).Name;
                    if (string.IsNullOrWhiteSpace(folderName)) folderName = "folder";
                    string remoteRoot = CombinePath(baseRemoteDir, folderName);
                    var files = new List<string>();
                    CollectLocalFiles(rootFull, files);
                    foreach (var f in files)
                    {
                        // 计算每个文件相对被拖文件夹的相对子路径（统一转成正斜杠 /），拼出它在远端的归属目录，保持目录树原样
                        string parent = Path.GetDirectoryName(f) ?? rootFull;
                        string rel = parent.Length >= rootFull.Length
                            ? parent.Substring(rootFull.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Replace('\\', '/')
                            : "";
                        string remoteDirForFile = string.IsNullOrEmpty(rel) ? remoteRoot : CombinePath(remoteRoot, rel);
                        pairs.Add(new KeyValuePair<string, string>(f, remoteDirForFile));
                    }
                }
            }
            return pairs;
        }

        private static void CollectLocalFiles(string dir, List<string> result)
        {
            try
            {
                foreach (var f in Directory.EnumerateFiles(dir)) result.Add(f);
            }
            catch { }
            try
            {
                foreach (var sub in Directory.EnumerateDirectories(dir)) CollectLocalFiles(sub, result);
            }
            catch { }
        }

        /// <summary>
        /// 拖拽上传与拖拽下载总览（两条链路完全独立，别混淆）：
        ///
        /// 【一、拖拽上传：外部本地文件/文件夹 -> 远程服务器】
        ///   1. 入口在 SftpPanel.xaml 的 FilesView 容器：AllowDrop=True，绑了 DragOver / DragLeave / Drop。
        ///   2. 鼠标拖进来悬停 -> FilesView_DragOver：
        ///      校验 DataFormats.FileDrop（即外部文件路径）-> GetEntryAtPoint 找鼠标下的行 -> ResolveDropUploadDir 定目标远端目录
        ///      （指着子文件夹行就传进该子文件夹，否则传进当前目录 _currentPath），并显示 UploadDropHint 蓝框提示落点。
        ///   3. 松手 -> FilesView_Drop：取出 string[] 本地路径数组，交给 UploadDroppedPaths。
        ///   4. BuildUploadPairs：把文件/文件夹递归展开成 (本地文件, 远端目标目录) 对，保留文件夹内部相对层级。
        ///   5. StartUploadPairs：每个文件生成一个 SftpTransferTask 进队列并自动切到“传输队列”页，后台 RunStreamTransfer
        ///      先 EnsureRemoteDirCore 补齐远端目录，再 64KB 分块流写入（可取消、200ms 节流刷新进度），传完刷新目录。
        ///
        /// 【二、拖拽下载：远程文件 -> 桌面/任意资源管理器文件夹】
        ///   为什么先下缓存：WPF 无法直接把“远端文件”变成资源管理器认识的本地文件。我们先把选中文件下载到
        ///   %Temp%\LyRDM_DragCache\<guid>\ 下，再把这批本地路径以 DataFormats.FileDrop 交给系统 DragDrop.DoDragDrop。
        ///   资源管理器收到后，就按“复制本地文件”处理：它自己知道落点文件夹路径，负责复制过去（原生支持覆盖确认、多选）。
        ///   链路（方案A按下即预下载 + 方案B松手后台续下再拖）：
        ///   1. PreviewMouseLeftButtonDown：记录起点、保多选，并按在普通文件上时立即启动 DragOutSession 后台预下载到缓存（方案A）。
        ///   2. PreviewMouseMove：位移超过系统拖拽阈值才置 DragInitiated=true 并亮出右下角进度卡片（纯单击/按住未动前静默预下载不弹卡片）。
        ///   3. PreviewMouseLeftButtonUp：
        ///      - 若未跨过拖拽阈值（只是单击选中）→ 取消会话并删除半成品缓存，绝不白下大文件；
        ///      - 若已拖过阈值但缓存未下完 → 方案B：不调用 DoDragDrop，继续在后台下载并在卡片上显示百分比与取消按钮。
        ///   4. 缓存下完后：若左键仍按着且处于拖拽手势中 → 直接 DragDrop.DoDragDrop；若已松手 → 卡片切到“已就绪”，
        ///      用户按住卡片上的拖拽把手即可再次发起本地 FileDrop 拖拽（零网络等待），也可点“打开缓存目录”在资源管理器里手动拖。
        ///      注意：缓存不立刻删，由 CleanupOldDragCacheDirs 在下一次拖出时清理 30 分钟前的旧缓存；取消/失败/关闭面板会自动清半成品。
        /// </summary>
        public List<SftpTransferTask> UploadDroppedPaths(IEnumerable<string> droppedPaths, string remoteDir, ConfigModel.Items item)
        {
            var result = new List<SftpTransferTask>();
            if (_isClosing || item == null || string.IsNullOrWhiteSpace(remoteDir)) return result;

            var pairs = BuildUploadPairs(droppedPaths, remoteDir);
            if (pairs.Count == 0)
            {
                SetStatus(Strings.SshDropNoFiles, true);
                return result;
            }

            result = StartUploadPairs(pairs, item);
            if (result.Count > 0) QueueRadio.IsChecked = true; // 有任务真正入队才自动切到“传输队列”页，让用户直接看到进度
            return result;
        }

        // ---- 拖拽交互事件（UI 线程） ----

        // 命中测试：鼠标坐标下可能点到文字 TextBlock 或 Grid，沿视觉树往上找最近的 ListBoxItem，返回该行绑定的文件数据
        private SftpFileEntry GetEntryAtPoint(Point posInList)
        {
            DependencyObject current = FileListBox.InputHitTest(posInList) as DependencyObject;
            while (current != null)
            {
                if (current is ListBoxItem lbi) return lbi.DataContext as SftpFileEntry;
                current = VisualTreeHelper.GetParent(current);
            }
            return null; // 点在列表空白区域，没有对应行
        }

        // 计算拖拽上传的目标远端目录：只有“指在普通文件夹行（非 .. 上级）”才传进子文件夹，其余一律传当前目录
        private string ResolveDropUploadDir(SftpFileEntry hovered)
        {
            if (hovered != null && hovered.IsDirectory && !hovered.IsParent && _currentPath != null)
                return CombinePath(_currentPath, hovered.Name);
            return _currentPath;
        }

        // 收集本次要操作的普通文件：若按住的项已在多选集合里则整组带走；否则只针对按住的这一项
        private static List<SftpFileEntry> CollectChosenFiles(SftpFileEntry entry, System.Collections.IList selectedItems)
        {
            var chosen = new List<SftpFileEntry>();
            if (selectedItems != null)
                foreach (SftpFileEntry sel in selectedItems)
                    if (sel != null && !sel.IsParent && !sel.IsDirectory) chosen.Add(sel);
            if (entry != null && (chosen.Count == 0 || !chosen.Contains(entry))) chosen = new List<SftpFileEntry> { entry };
            return chosen;
        }

        // 左键按下：1) 记录起点、保住多选；2) 方案A——按在普通文件上且当前没有其他预下载会话时，立刻后台预下载到缓存。
        private void FileListBox_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            _dragStartPoint = e.GetPosition(this);
            _dragEntry = GetEntryAtPoint(e.GetPosition(FileListBox));
            _preserveSelectionOnMouseUp = false;
            // 多选保护：默认 ListBox 按在已选中项上会立刻塌缩成单选。这里先 e.Handled=true 拦住默认行为，保住整组选中项以便拖出。
            if (_dragEntry != null && !_dragEntry.IsParent && !_dragEntry.IsDirectory &&
                FileListBox.SelectedItems.Count > 1 && FileListBox.SelectedItems.Contains(_dragEntry))
            {
                _preserveSelectionOnMouseUp = true;
                e.Handled = true;
            }

            // 方案A：<=50MB 中小文件按下即预下载到缓存；>50MB 大文件此处不下载，等移动超阈值后走 1KB 探针法
            if (_activeDragOut == null && _dragEntry != null && !_dragEntry.IsDirectory && !_dragEntry.IsParent &&
                _targetItem != null && !string.IsNullOrWhiteSpace(_currentPath))
            {
                var chosenOnPress = CollectChosenFiles(_dragEntry, FileListBox.SelectedItems);
                if (chosenOnPress.Sum(f => Math.Max(0L, f.Length)) <= ProbeThresholdBytes)
                    StartDragOutSession(_targetItem, _currentPath, chosenOnPress);
            }
        }

        // 左键抬起（同时挂在整个 SftpPanel 根控件上：鼠标拖到路径栏/标题栏等列表外区域松手也能收到；本方法幂等，冒泡触发两次无副作用）：
        // 恢复单击单选；对预下载会话收尾——纯单击直接取消、拖起后提前松手转后台续下（方案B）、已完成则忽略
        private void FileListBox_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (_preserveSelectionOnMouseUp && _dragEntry != null)
            {
                FileListBox.SelectedItems.Clear();
                FileListBox.SelectedItems.Add(_dragEntry);
            }
            _preserveSelectionOnMouseUp = false;
            _dragEntry = null;

            var s = _activeDragOut;
            if (s == null || !s.GestureActive || s.Completed) return;
            s.GestureActive = false;
            if (!s.DragInitiated)
            {
                CancelDragOutSession(s); // 只是点一下选中，没打算拖：取消后台读取，半成品缓存由 RunDragOutDownloadAsync 收尾删除
                return;
            }
            // 方案B：用户已经往外拖了但大文件还没下完就松了手——不再盲目调 DoDragDrop，转为后台继续下载并显示悬浮卡片进度
            UpdateDragOutCardUi(s);
        }

        // 按住移动：超过系统拖拽阈值才把会话标记为“用户真想拖出（DragInitiated=true）”，并亮出进度卡片
        private void FileListBox_PreviewMouseMove(object sender, MouseEventArgs e)
        {
            if (e.LeftButton != MouseButtonState.Pressed) return;

            if (_activeDragOut != null)
            {
                var s = _activeDragOut;
                if (!s.GestureActive || s.DragInitiated || s.Completed) return; // 已标记拖拽或不在本次按住手势内，不重复处理
                Point nowS = e.GetPosition(this);
                Vector diffS = Point.Subtract(nowS, _dragStartPoint);
                if (Math.Abs(diffS.X) < SystemParameters.MinimumHorizontalDragDistance &&
                    Math.Abs(diffS.Y) < SystemParameters.MinimumVerticalDragDistance) return;

                s.DragInitiated = true;
                _dragEntry = null;
                _preserveSelectionOnMouseUp = false;
                Mouse.Capture(null); // 释放列表鼠标捕获，稍后进入系统级 DoDragDrop 才能正常收到鼠标消息
                UpdateDragOutCardUi(s);
                return;
            }

            // 没有预下载会话（按的是大文件或文件夹行）：超过系统拖拽阈值后按文件大小分流
            if (_dragEntry == null) return;
            Point now = e.GetPosition(this);
            Vector diff = Point.Subtract(now, _dragStartPoint);
            if (Math.Abs(diff.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(diff.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            var entry = _dragEntry;
            _dragEntry = null;
            _preserveSelectionOnMouseUp = false;
            if (_targetItem == null || string.IsNullOrWhiteSpace(_currentPath)) return;
            if (entry.IsDirectory)
            {
                SetStatus(Strings.SshDragOutDirTip, false); // 暂不支持把整个远程文件夹直接拖出到本地目录
                return;
            }

            var chosen = CollectChosenFiles(entry, FileListBox.SelectedItems);
            if (chosen.Sum(f => Math.Max(0L, f.Length)) > ProbeThresholdBytes)
            {
                // >50MB：完全不在本地预下载，创建 1KB 探针文件走原生 DoDragDrop 定位目标文件夹
                Mouse.Capture(null);
                _ = RunProbeDragOutAsync(_targetItem, _currentPath, chosen);
            }
        }

        // ==================== >50MB 大文件：1KB 探针定位落点 + 直接落盘下载 ====================

        /// <summary>
        /// 大文件拖拽（不预下载）：
        /// 1) 造一个 1KB（文件名带唯一 GUID、内容带固定暗号）的探针文件，用原生 FileDrop + DoDragDrop 发起系统拖拽；
        /// 2) 用户拖到桌面/文件夹松手时资源管理器把 1KB 探针复制过去；若返回非 Copy（取消/无效落点）则直接清理结束；
        /// 3) 后台在所有打开的资源管理器窗口目录 + 桌面（含一级子目录）里按 GUID 文件名 + 暗号找探针落点（最多轮询 5 秒）；
        /// 4) 找到后【立刻核对暗号删除探针】，拿到目标文件夹路径，直接把大文件下载到该目录（先写 .lyrdm_part，下完改名）。
        /// </summary>
        private async Task RunProbeDragOutAsync(ConfigModel.Items target, string remoteDir, List<SftpFileEntry> chosen)
        {
            if (_probeDragRunning || target == null || chosen == null || chosen.Count == 0) return;
            _probeDragRunning = true;
            string probeDir = Path.Combine(Path.GetTempPath(), "LyRDM_DragProbe", Guid.NewGuid().ToString("N"));
            string probeName = "lyrdm_probe_" + Guid.NewGuid().ToString("N") + ".tmp";
            string probePath = Path.Combine(probeDir, probeName);
            byte[] probeBytes = new byte[1024]; // 精确 1KB：头部为唯一暗号，其余补 0
            byte[] marker = Encoding.ASCII.GetBytes("LYRDM_PROBE_V1:" + Guid.NewGuid().ToString("N"));
            Array.Copy(marker, 0, probeBytes, 0, Math.Min(marker.Length, probeBytes.Length));

            string foundProbe = null; // 资源管理器落点里的那份探针完整路径（拿到后立刻删，后续收尾还会复查删）
            try
            {
                try
                {
                    Directory.CreateDirectory(probeDir);
                    File.WriteAllBytes(probePath, probeBytes);
                    SetStatus(Strings.SshDragProbeTip, false);
                    Mouse.Capture(null);

                    var dataObj = new DataObject();
                    dataObj.SetData(DataFormats.FileDrop, new string[] { probePath }); // 交给资源管理器的只有这 1KB 文件
                    DragDropEffects effect = DragDrop.DoDragDrop(FileListBox, dataObj, DragDropEffects.Copy);
                    if (effect != DragDropEffects.Copy) return; // 拖到无效处或按 Esc：不定位也不下载

                    foundProbe = await Task.Run(() => LocateProbeFile(probeName, probeBytes, TimeSpan.FromSeconds(5)));
                }
                catch (Exception ex)
                {
                    SetStatus(ex.Message, true);
                    return;
                }
                finally
                {
                    // 本地源探针用完即删（与资源管理器复制出去的那份互不影响）
                    try { if (Directory.Exists(probeDir)) Directory.Delete(probeDir, true); } catch { }
                }

                if (!string.IsNullOrEmpty(foundProbe))
                {
                    string targetDir = Path.GetDirectoryName(foundProbe);
                    // 第一时间立刻删除探针：三重时机保障的第 1 处（第 2 处在本方法 finally，第 3 处在下载任务收尾）
                    DeleteProbeFileVerified(foundProbe, probeName, probeBytes);
                    if (!string.IsNullOrEmpty(targetDir) && Directory.Exists(targetDir))
                    {
                        StartProbeDirectDownloads(target, remoteDir, chosen, targetDir, foundProbe, probeName, probeBytes);
                        return;
                    }
                }

                // 兜底：超过 5 秒仍未定位到探针（例如落点是非普通文件系统的特殊虚拟位置），让用户用保存框指定落点
                bool anyFallback = false;
                foreach (var f in chosen)
                {
                    if (_isClosing) break;
                    var dlg = new Microsoft.Win32.SaveFileDialog { FileName = f.Name };
                    if (dlg.ShowDialog(Window.GetWindow(this)) == true && !string.IsNullOrWhiteSpace(dlg.FileName))
                    {
                        _ = RunProbeDownloadTaskAsync(target, remoteDir, f.Name, dlg.FileName); // SaveFileDialog 已自带覆盖确认
                        anyFallback = true;
                    }
                }
                if (anyFallback) QueueRadio.IsChecked = true;
            }
            finally
            {
                // 兜底第 2 重：无论中途 return、用户把覆盖确认框全点“取消”、或窗口关闭，都再确保删一次已定位到的探针
                if (!string.IsNullOrEmpty(foundProbe))
                    DeleteProbeFileVerified(foundProbe, probeName, probeBytes);
                _probeDragRunning = false;
            }
        }

        // 后台定位：每轮先查候选目录根，再查候选目录的一级子目录（覆盖“拖到窗口里某个子文件夹图标上松手”的情况）
        private static string LocateProbeFile(string probeName, byte[] probeBytes, TimeSpan timeout)
        {
            var candidates = CollectCandidateFolders();
            DateTime deadline = DateTime.UtcNow.Add(timeout);
            int round = 0;
            while (DateTime.UtcNow < deadline)
            {
                if (round++ % 10 == 0 && round > 1) candidates = CollectCandidateFolders(); // 每秒刷新一次窗口目录，兼容搜索途中新开的资源管理器
                foreach (var dir in candidates)
                {
                    string hit = CheckDirForProbe(dir, probeName, probeBytes);
                    if (hit != null) return hit;
                }
                foreach (var dir in candidates)
                {
                    string[] subs = null;
                    try { subs = Directory.GetDirectories(dir); } catch { }
                    if (subs == null) continue;
                    foreach (var sub in subs)
                    {
                        string hit = CheckDirForProbe(sub, probeName, probeBytes);
                        if (hit != null) return hit;
                    }
                }
                Thread.Sleep(100);
            }
            return null;
        }

        private static string CheckDirForProbe(string dir, string probeName, byte[] probeBytes)
        {
            try
            {
                string p = Path.Combine(dir, probeName);
                if (!File.Exists(p)) return null;
                return CheckProbeState(p, probeName, probeBytes) == ProbeCheckState.VerifiedOurs ? p : null;
            }
            catch { return null; }
        }

        // 候选目录 = 用户桌面 + 公共桌面 + 所有打开的资源管理器窗口的本地路径（通过 Shell.Application 的 LocationURL 转换）
        private static List<string> CollectCandidateFolders()
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            void AddDir(string p)
            {
                try { if (!string.IsNullOrWhiteSpace(p) && Directory.Exists(p)) set.Add(p.TrimEnd('\\')); } catch { }
            }
            AddDir(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
            AddDir(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory));

            try
            {
                Type shellType = Type.GetTypeFromProgID("Shell.Application");
                if (shellType != null)
                {
                    object shellObj = Activator.CreateInstance(shellType);
                    object winsObj = shellType.InvokeMember("Windows", BindingFlags.InvokeMethod, null, shellObj, null);
                    if (winsObj is System.Collections.IEnumerable items)
                    {
                        foreach (object w in items)
                        {
                            if (w == null) continue;
                            try
                            {
                                string url = w.GetType().InvokeMember("LocationURL", BindingFlags.GetProperty, null, w, null) as string;
                                if (!string.IsNullOrWhiteSpace(url) && url.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
                                    AddDir(new Uri(url).LocalPath);
                            }
                            catch { } // “此电脑/快速访问”等虚拟位置 LocationURL 非 file:// 或无本地路径，自动跳过
                        }
                    }
                }
            }
            catch { }
            return set.ToList();
        }

        // 探针文件状态：区分“确实不是我们的文件（NotOurs）”与“暂时被资源管理器/杀软锁着读不出来（Unknown）”，
        // 避免旧实现把占用异常误判成 false 后直接 return，导致探针永久残留在用户目录里。
        private enum ProbeCheckState { Missing, VerifiedOurs, NotOurs, Unknown }

        private static ProbeCheckState CheckProbeState(string path, string probeName, byte[] expectedBytes)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || string.IsNullOrEmpty(probeName) || expectedBytes == null || expectedBytes.Length == 0)
                    return ProbeCheckState.NotOurs;
                if (!string.Equals(Path.GetFileName(path), probeName, StringComparison.OrdinalIgnoreCase)) return ProbeCheckState.NotOurs;
                if (!File.Exists(path)) return ProbeCheckState.Missing;

                // 允许共享读写打开：别的进程持有普通句柄时依然能读出 1024 字节校验暗号
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    byte[] buf = new byte[expectedBytes.Length];
                    int read = 0;
                    while (read < buf.Length)
                    {
                        int n = fs.Read(buf, read, buf.Length - read);
                        if (n <= 0) break;
                        read += n;
                    }
                    if (read != expectedBytes.Length) return ProbeCheckState.Unknown; // 尚未写完/句柄未释放，下一轮重试，绝不误判成别人的文件
                    for (int i = 0; i < buf.Length; i++) if (buf[i] != expectedBytes[i]) return ProbeCheckState.NotOurs;
                    return ProbeCheckState.VerifiedOurs;
                }
            }
            catch { return ProbeCheckState.Unknown; } // 独占锁/权限暂时不足：交给重试机制处理
        }

        private static readonly object _probeCleanupGate = new object();
        private static readonly HashSet<string> _probeCleanupWatching = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // 删除探针（幂等，可反复调用）：先快速同步尝试（最多约 0.6 秒），仍被占用则挂一个后台守望任务持续重试最长 5 分钟。
        // 每次尝试删除前都重新核对文件名与 1024 字节暗号；只有明确判定 NotOurs 才放弃，被锁时绝不放弃。
        private static void DeleteProbeFileVerified(string path, string probeName, byte[] probeBytes)
        {
            if (string.IsNullOrEmpty(path) || string.IsNullOrEmpty(probeName) || probeBytes == null) return;
            for (int i = 0; i < 8; i++)
            {
                ProbeCheckState st = CheckProbeState(path, probeName, probeBytes);
                if (st == ProbeCheckState.Missing || st == ProbeCheckState.NotOurs) return;
                try { File.Delete(path); } catch { } // 被占用删失败时往下重试
                if (!File.Exists(path)) return;
                Thread.Sleep(75);
            }

            // 快速重试仍被锁：安排唯一后台守望任务（同一路径不重复挂），每 1 秒核验暗号并尝试删除，最长 5 分钟
            lock (_probeCleanupGate)
            {
                if (_probeCleanupWatching.Contains(path)) return;
                _probeCleanupWatching.Add(path);
            }
            _ = Task.Run(() =>
            {
                try
                {
                    DateTime deadline = DateTime.UtcNow.AddMinutes(5);
                    while (DateTime.UtcNow < deadline)
                    {
                        Thread.Sleep(1000);
                        ProbeCheckState st = CheckProbeState(path, probeName, probeBytes);
                        if (st == ProbeCheckState.Missing || st == ProbeCheckState.NotOurs) return;
                        try { File.Delete(path); } catch { }
                        if (!File.Exists(path)) return;
                    }
                }
                catch { }
                finally { lock (_probeCleanupGate) _probeCleanupWatching.Remove(path); }
            });
        }

        private void StartProbeDirectDownloads(ConfigModel.Items target, string remoteDir, List<SftpFileEntry> chosen, string targetDir,
            string foundProbe, string probeName, byte[] probeBytes)
        {
            int started = 0;
            foreach (var f in chosen)
            {
                string finalPath = ResolveTargetWithOverwriteAsk(targetDir, f.Name);
                if (string.IsNullOrWhiteSpace(finalPath)) continue; // 用户点“取消”跳过该文件
                _ = RunProbeDownloadTaskAsync(target, remoteDir, f.Name, finalPath, foundProbe, probeName, probeBytes);
                started++;
            }
            if (started > 0) QueueRadio.IsChecked = true; // 自动切到“传输队列”页看大文件下载进度/速度/取消
        }

        // 同名冲突处理：Yes=下完再替换（中途取消旧文件完好），No=自动加序号保留两份，Cancel=跳过该文件
        private string ResolveTargetWithOverwriteAsk(string targetDir, string fileName)
        {
            string safeName = SanitizeLocalFileName(fileName);
            string full = Path.Combine(targetDir, safeName);
            if (!File.Exists(full)) return full;

            var r = MessageBox.Show(Window.GetWindow(this),
                string.Format(Strings.SshOverwriteAskFormat, fileName),
                Strings.SshOverwriteTitle,
                MessageBoxButton.YesNoCancel,
                MessageBoxImage.Warning);
            if (r == MessageBoxResult.Yes) return full;
            if (r == MessageBoxResult.No) return GetNonConflictingPath(targetDir, safeName);
            return null;
        }

        private static string GetNonConflictingPath(string dir, string safeFileName)
        {
            string full = Path.Combine(dir, safeFileName);
            if (!File.Exists(full)) return full;
            string baseName = Path.GetFileNameWithoutExtension(safeFileName);
            string ext = Path.GetExtension(safeFileName);
            for (int i = 1; i < 10000; i++)
            {
                string candidate = Path.Combine(dir, baseName + " (" + i + ")" + ext);
                if (!File.Exists(candidate)) return candidate;
            }
            return full;
        }

        /// <summary>
        /// 大文件直写目标目录：进现有传输队列（复用任务取消、进度百分比与速度显示），流先写 finalPath + .lyrdm_part，
        /// 完整下完再改名替换（File.Replace 优先，不支持则删旧移新）；取消/异常立刻删除 .part 残留。
        /// </summary>
        private async Task RunProbeDownloadTaskAsync(ConfigModel.Items target, string remoteDir, string fileName, string finalPath,
            string probeFilePath = null, string probeName = null, byte[] probeBytes = null)
        {
            string partPath = finalPath + ".lyrdm_part";
            var task = new SftpTransferTask
            {
                Title = "↓  " + fileName,
                PathText = finalPath, // 队列路径列直接显示最终落盘位置，而不是 .part 临时名
                IsUpload = false,
                LocalPath = partPath,
                RemotePath = CombinePath(remoteDir, fileName), // 远端路径用原始文件名，本地文件名做了非法字符清洗
                OwnerItem = target,
                AccentBrush = ActiveBrush,
                StatusText = "0%"
            };
            AddTaskToQueue(task);

            bool isCanceled = false;
            string errorMsg = null;
            bool completed = false;
            await Task.Run(() =>
            {
                SftpClient sftp = null;
                try
                {
                    string parentDir = Path.GetDirectoryName(finalPath);
                    if (!string.IsNullOrWhiteSpace(parentDir)) Directory.CreateDirectory(parentDir);

                    sftp = CreateStandaloneSftpClient(target);
                    sftp.Connect();
                    long total = sftp.Get(task.RemotePath).Length;
                    using (var src = sftp.OpenRead(task.RemotePath))
                    using (var dst = File.Create(partPath))
                        CopyStreamWithProgress(src, dst, total, task, task.Token); // 64KB 分块 + 每块查 token 取消 + 200ms 节流进度

                    task.Token.ThrowIfCancellationRequested(); // 最后落盘改名前再确认一次未取消
                    if (File.Exists(finalPath))
                    {
                        bool replaced = false;
                        try { File.Replace(partPath, finalPath, null); replaced = true; } catch { }
                        if (!replaced) { File.Delete(finalPath); File.Move(partPath, finalPath); }
                    }
                    else
                    {
                        File.Move(partPath, finalPath);
                    }
                    task.LocalPath = finalPath;
                    completed = true;
                }
                catch (Exception ex)
                {
                    if (task.Token.IsCancellationRequested || ex is OperationCanceledException) isCanceled = true;
                    else errorMsg = ex.Message;
                }
                finally
                {
                    SafeCloseStandaloneClient(sftp); // 先关 SFTP 与底层流，再删 .part 防文件占用
                    if (!completed)
                    {
                        try { if (File.Exists(partPath)) File.Delete(partPath); } catch { }
                    }
                }
            });

            try
            {
                ApplyTransferResultOnUi(task, isCanceled, completed ? null : errorMsg, false);
            }
            finally
            {
                // 兜底第 3 重：无论大文件下载完成、被用户取消还是中途报错，任务收尾时都再检查删除一次探针（早已删掉则瞬间返回）
                if (!string.IsNullOrEmpty(probeFilePath))
                    DeleteProbeFileVerified(probeFilePath, probeName, probeBytes);
            }
        }

        // 清洗远端文件名：替换 Windows 本地文件名非法字符（如 * ? / 等），并截断超长文件名，防止在缓存目录建文件失败
        private static string SanitizeLocalFileName(string name)
        {
            string n = name ?? "file";
            foreach (char c in Path.GetInvalidFileNameChars()) n = n.Replace(c, '_');
            return n.Length > 200 ? n.Substring(0, 200) : n;
        }

        private void StartDragOutSession(ConfigModel.Items target, string remoteDir, List<SftpFileEntry> chosen)
        {
            if (chosen == null || chosen.Count == 0) return;
            var s = new DragOutSession
            {
                Target = target,
                RemoteDir = remoteDir,
                Files = chosen,
                TempDir = Path.Combine(Path.GetTempPath(), "LyRDM_DragCache", Guid.NewGuid().ToString("N")),
                GestureActive = true,   // 刚按下左键，手势活跃中
                DragInitiated = false,
                TotalBytes = chosen.Sum(f => Math.Max(0L, f.Length))
            };
            _activeDragOut = s;
            _ = RunDragOutDownloadAsync(s); // 在 UI 线程调用，await 结束后自动回到 UI 线程更新卡片/进入系统拖拽
        }

        /// <summary>
        /// 后台分块下载到本地缓存（带取消令牌与 200ms 节流的整体百分比汇报），完成后决定走哪条路：
        ///  - 若用户仍按住左键且已拖过阈值 → 直接进入 DoDragDrop（小/中文件无感快路径）；
        ///  - 若用户已提前松手（方案B）→ 卡片切到“已就绪”，由用户按住卡片把手再发起本地拖拽（秒开，无需再按网络下载等待）。
        /// 若中途取消或出错：先等后台流关闭，再异步删除半成品临时目录。
        /// </summary>
        private async Task RunDragOutDownloadAsync(DragOutSession s)
        {
            var token = s.Cts.Token;
            bool canceled = false;
            string errorMsg = null;
            List<string> paths = new List<string>();
            try
            {
                CleanupOldDragCacheDirs(Path.Combine(Path.GetTempPath(), "LyRDM_DragCache"));
                paths = await Task.Run(() =>
                {
                    var result = new List<string>();
                    Directory.CreateDirectory(s.TempDir);
                    // 独立 SftpClient：自带密钥/密码认证与 HostKey 指纹校验，与目录浏览连接互不抢占
                    SftpClient sftp = SshClientFactory.CreateSftpClient(s.Target);
                    long doneBytes = 0;
                    long lastReportTicks = 0;
                    try
                    {
                        sftp.Connect();
                        token.ThrowIfCancellationRequested();
                        foreach (var f in s.Files)
                        {
                            string lp = Path.Combine(s.TempDir, SanitizeLocalFileName(f.Name));
                            using (var src = sftp.OpenRead(CombinePath(s.RemoteDir, f.Name)))
                            using (var dst = File.Create(lp))
                            {
                                byte[] buf = new byte[64 * 1024];
                                int r;
                                while ((r = src.Read(buf, 0, buf.Length)) > 0)
                                {
                                    token.ThrowIfCancellationRequested(); // 每块检查取消，取消后立即停止读远端流
                                    dst.Write(buf, 0, r);
                                    doneBytes += r;
                                    long nowTicks = DateTime.UtcNow.Ticks;
                                    if (nowTicks - lastReportTicks >= TimeSpan.TicksPerMillisecond * 200)
                                    {
                                        lastReportTicks = nowTicks;
                                        int pct = s.TotalBytes > 0 ? (int)Math.Min(99, doneBytes * 100 / s.TotalBytes) : 0;
                                        Dispatcher.BeginInvoke(new Action(() => ReportDragOutProgress(s, pct)));
                                    }
                                }
                            }
                            result.Add(lp);
                        }
                    }
                    finally
                    {
                        // 无论正常/取消/异常都先断开并释放 SFTP 连接与文件流，确保回到 UI 线程删半成品目录时文件不再被占用
                        try { if (sftp.IsConnected) sftp.Disconnect(); } catch { }
                        try { sftp.Dispose(); } catch { }
                    }
                    return result;
                });
            }
            catch (OperationCanceledException) { canceled = true; }
            catch (Exception ex)
            {
                if (token.IsCancellationRequested) canceled = true; else errorMsg = ex.Message;
            }

            // 回到 UI 线程（sftp 流已释放）
            if (canceled || errorMsg != null || _isClosing || !ReferenceEquals(_activeDragOut, s))
            {
                _ = Task.Run(() => TryDeleteDir(s.TempDir)); // 清理半成品文件，释放 C 盘空间
                if (ReferenceEquals(_activeDragOut, s))
                {
                    _activeDragOut = null;
                    DragOutCard.Visibility = Visibility.Collapsed;
                    if (!canceled && !string.IsNullOrEmpty(errorMsg) && !_isClosing) SetStatus(errorMsg, true);
                }
                return;
            }

            s.LocalPaths = paths;
            s.Completed = true;
            s.LastPercent = 100;
            DirStatusText.Visibility = Visibility.Collapsed;

            if (s.GestureActive && s.DragInitiated && Mouse.LeftButton == MouseButtonState.Pressed)
            {
                // 下载快、用户还按着左键且已经拖起来了：直接发起系统拖拽（无感快路径）
                BeginSystemDragOut(s, FileListBox);
            }
            else
            {
                // 用户已松手（或按住未动）：在悬浮卡片上展示“按住拖到桌面/文件夹”把手与打开缓存目录入口
                s.GestureActive = false;
                UpdateDragOutCardUi(s);
            }
        }

        // 在 UI 线程刷新预下载卡片：进度百分比、取消按钮、就绪后的拖拽把手；未跨过拖拽阈值的静默预下载不弹卡片
        private void UpdateDragOutCardUi(DragOutSession s)
        {
            if (!ReferenceEquals(_activeDragOut, s) || _isClosing) return;

            if (s.Completed)
            {
                DragOutCardTitle.Text = Strings.SshDragReadyTitle;
                DragOutProgressBar.Value = 100;
                DragOutStatusText.Text = s.Files.Count == 1
                    ? s.Files[0].Name
                    : s.Files[0].Name + " 等 " + s.Files.Count + " 个文件";
                DragOutCancelBtn.Visibility = Visibility.Collapsed;
                DragOutReadyBtn.Visibility = Visibility.Visible;
                DragOutOpenFolderBtn.Visibility = Visibility.Visible;
                DragOutCard.Visibility = Visibility.Visible;
                return;
            }

            DragOutCardTitle.Text = string.Format(Strings.SshDragPreparingTitleFormat, s.Files.Count);
            DragOutProgressBar.Value = s.LastPercent;
            // 拖起后提前松手（GestureActive=false 且 DragInitiated=true）显示“已松开鼠标，后台继续准备”
            bool releasedMidway = s.DragInitiated && !s.GestureActive;
            DragOutStatusText.Text = string.Format(
                releasedMidway ? Strings.SshDragReleasedContinueFormat : Strings.SshDragPreparingPctFormat, s.LastPercent);
            DragOutCancelBtn.Visibility = Visibility.Visible;
            DragOutReadyBtn.Visibility = Visibility.Collapsed;
            DragOutOpenFolderBtn.Visibility = Visibility.Collapsed;
            if (s.DragInitiated) DragOutCard.Visibility = Visibility.Visible; // 纯按住未移动前保持静默预下载，不闪卡片
        }

        private void ReportDragOutProgress(DragOutSession s, int pct)
        {
            if (!ReferenceEquals(_activeDragOut, s) || s.Completed) return;
            s.LastPercent = pct;
            UpdateDragOutCardUi(s);
        }

        // 真正发起 Windows 系统拖拽（FileDrop 里放本地缓存路径）。返回 Copy 表示资源管理器已接手复制；返回 None 则恢复就绪卡片供重试
        private void BeginSystemDragOut(DragOutSession s, DependencyObject source)
        {
            if (s == null || s.LocalPaths.Count == 0) return;
            if (Mouse.LeftButton != MouseButtonState.Pressed) return; // 左键未按住时绝不调用 DoDragDrop，避免秒退/卡态
            if (s.LocalPaths.Any(p => !File.Exists(p))) { SetStatus(Strings.SshDropNoFiles, true); return; }

            s.GestureActive = false;
            DragOutCard.Visibility = Visibility.Collapsed;
            DragDropEffects effect;
            try
            {
                var dataObj = new DataObject();
                dataObj.SetData(DataFormats.FileDrop, s.LocalPaths.ToArray());
                // 同步模态调用：期间由 Windows/资源管理器接管鼠标与落点复制，返回前源缓存不能删
                effect = DragDrop.DoDragDrop(source, dataObj, DragDropEffects.Copy);
            }
            catch (Exception ex)
            {
                SetStatus(ex.Message, true);
                effect = DragDropEffects.None;
            }

            if (!ReferenceEquals(_activeDragOut, s) || _isClosing) return;
            if (effect == DragDropEffects.None)
            {
                UpdateDragOutCardUi(s); // 用户拖到无效位置或按 Esc 取消：缓存还在，恢复“已就绪”卡片允许再拖
            }
            else
            {
                // 资源管理器已认领复制：缓存留给下次拖出时的 30 分钟超期清理，防复制未完成被删源文件
                _activeDragOut = null;
            }
        }

        // 取消指定会话：立即释放 _activeDragOut 占用并隐藏卡片，半成品目录由 RunDragOutDownloadAsync 在流关闭后清理
        private void CancelDragOutSession(DragOutSession s)
        {
            if (s == null) return;
            try { s.Cts.Cancel(); } catch { }
            s.GestureActive = false;
            if (ReferenceEquals(_activeDragOut, s))
            {
                _activeDragOut = null;
                if (DragOutCard != null) DragOutCard.Visibility = Visibility.Collapsed;
            }
        }

        private void CancelActiveDragOut()
        {
            if (_activeDragOut != null) CancelDragOutSession(_activeDragOut);
        }

        private static void TryDeleteDir(string dir)
        {
            try
            {
                Thread.Sleep(200); // 给流释放/句柄关闭留一点余量
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
            catch { }
        }

        private void DragOutCancelBtn_Click(object sender, RoutedEventArgs e)
        {
            CancelActiveDragOut();
        }

        // 右上角 ×：下载中点 × 等同于取消并删半成品；已就绪点 × 仅关闭卡片并顺手清掉这批本地缓存
        private void DragOutCloseBtn_Click(object sender, RoutedEventArgs e)
        {
            var s = _activeDragOut;
            if (s == null) { DragOutCard.Visibility = Visibility.Collapsed; return; }
            if (!s.Completed) { CancelDragOutSession(s); return; }
            _activeDragOut = null;
            DragOutCard.Visibility = Visibility.Collapsed;
            string dir = s.TempDir;
            _ = Task.Run(() => TryDeleteDir(dir));
        }

        // 打开缓存目录并选中第一个文件，用户也可以直接在原生资源管理器里 Ctrl+A 全选拖走
        private void DragOutOpenFolderBtn_Click(object sender, RoutedEventArgs e)
        {
            var s = _activeDragOut;
            if (s == null || s.LocalPaths.Count == 0) return;
            string first = s.LocalPaths[0];
            if (File.Exists(first))
                System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + first + "\"");
        }

        // 就绪卡片的“拖拽把手”：按下它的左键瞬间文件早已在本地缓存，直接 DoDragDrop 零等待拖出
        private void DragOutReadyBtn_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
            var s = _activeDragOut;
            if (s != null && s.Completed) BeginSystemDragOut(s, DragOutReadyBtn);
        }

        // 清理缓存根目录下最后修改时间早于 30 分钟的子目录；被占用或删除失败的目录直接跳过，不影响本次拖拽
        private static void CleanupOldDragCacheDirs(string cacheRoot)
        {
            try
            {
                if (!Directory.Exists(cacheRoot)) return;
                DateTime cutoff = DateTime.Now.AddMinutes(-30);
                foreach (var dir in Directory.GetDirectories(cacheRoot))
                {
                    try { if (Directory.GetLastWriteTime(dir) < cutoff) Directory.Delete(dir, true); } catch { }
                }
            }
            catch { }
        }
        // 上传悬停（DragEnter 和 DragOver 共用）：持续告诉系统“能不能放、放哪”，并实时刷新蓝色提示层上的目标目录文字
        private void FilesView_DragOver(object sender, DragEventArgs e)
        {
            e.Handled = true;
            // 只接受 Windows 外部文件拖拽（FileDrop）；拖的是文本/内部元素，或未连上目标目录时，禁止放置并藏蓝框
            if (!e.Data.GetDataPresent(DataFormats.FileDrop) || _targetItem == null || string.IsNullOrWhiteSpace(_currentPath))
            {
                e.Effects = DragDropEffects.None;
                HideUploadHint();
                return;
            }

            var hovered = GetEntryAtPoint(e.GetPosition(FileListBox));
            string targetDir = ResolveDropUploadDir(hovered);
            UploadDropHintText.Text = string.Format(Strings.SshDropUploadHintFormat, targetDir);
            UploadDropHint.Visibility = Visibility.Visible;
            e.Effects = DragDropEffects.Copy; // 光标显示“+复制”样式，允许松手
        }

        // 鼠标拖出面板范围：藏掉蓝框，避免残留
        private void FilesView_DragLeave(object sender, DragEventArgs e)
        {
            HideUploadHint();
        }

        // 上传松手：重新按松手点算一次目标目录（不能直接用最后一次 DragOver 的值，防止边界移动偏差），取出路径数组发起上传
        private void FilesView_Drop(object sender, DragEventArgs e)
        {
            e.Handled = true;
            var hovered = GetEntryAtPoint(e.GetPosition(FileListBox));
            string targetDir = ResolveDropUploadDir(hovered);
            HideUploadHint();
            var paths = e.Data.GetData(DataFormats.FileDrop) as string[]; // 外部拖进来的本地文件/文件夹绝对路径列表
            if (paths != null && paths.Length > 0)
                UploadDroppedPaths(paths, targetDir, _targetItem);
        }

        private void HideUploadHint()
        {
            if (UploadDropHint != null) UploadDropHint.Visibility = Visibility.Collapsed;
        }

        private class DirLoadOutcome
        {
            public bool Success { get; set; }
            public string CurrentPath { get; set; }
            public List<SftpFileEntry> Items { get; set; }
            public string ErrorMessage { get; set; }

            public static DirLoadOutcome Ok(string path, List<SftpFileEntry> items)
                => new DirLoadOutcome { Success = true, CurrentPath = path, Items = items };
            public static DirLoadOutcome Fail(string err)
                => new DirLoadOutcome { Success = false, ErrorMessage = err };
        }
    }
}