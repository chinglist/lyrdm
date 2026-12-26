using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Security.Cryptography;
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
        private bool _probeDragRunning;                 // 是否正在进行“1KB 探针拖拽”防重入标记（所有大小文件统一走探针拖拽，同一时刻只允许一次）

        [StructLayout(LayoutKind.Sequential)]
        private struct WinPoint { public int X; public int Y; }
        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(out WinPoint lpPoint);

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

        public bool DisposePanel()
        {
            if (_isClosing) return true;

            // 关闭前先处理“本地已改但未回传”的编辑会话：用户点取消则返回 false，由调用方取消窗口关闭
            if (!FlushAndCleanupRemoteEditsBeforeClose()) return false;

            _isClosing = true;
            _loadVersion++;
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
            return true;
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


        // 右键先选中鼠标下方的行（若该行已在多选内则保留原多选集合，方便按多选批量复制/剪切/下载/删除）；
        // 点在空白处则取消选中：此时复制/剪切/重命名/下载/删除点击后给提示，而“粘贴/刷新”作用于当前目录。
        private void FileListBox_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
        {
            var entry = GetEntryAtPoint(e.GetPosition(FileListBox));
            if (entry == null)
            {
                FileListBox.UnselectAll();
            }
            else if (!FileListBox.SelectedItems.Contains(entry))
            {
                FileListBox.SelectedItem = entry;
            }
        }

        // ==================== 右键菜单：复制 / 剪切 / 粘贴 / 重命名 / 下载 / 刷新 / 删除 ====================
        // 剪贴板约定：
        //  1) 剪贴板是面板内的“内存剪贴板”（不污染 Windows 系统剪贴板），每项记录远端完整路径与是否目录，并记下源服务器配置。
        //     【仅限同一台服务器内复制粘贴】：若切到别的服务器点粘贴，直接提示并保留剪贴板内容，不做跨服务器搬运。
        //  2) 粘贴目标为当前面板正在浏览的目录 _currentPath，全程文件内容不经过本机网络下载/上传：
        //     - 剪切：SFTP RenameFile 服务器端纯元数据改名/移动（0 文件数据传输）；同名冲突记失败并保留剪贴板，来源=目标目录则跳过；
        //     - 复制：通过 SSH 连接在服务器本机执行 cp -a（归档复制：递归子目录 + 保留权限/属主/时间戳），同名在 shell 内自动加“ (1)”避让；
        //       复制后剪贴板保留可反复粘贴。剪切只把移动成功的项从剪贴板移除。
        //  3) 后台任务都在 Task.Run 同步执行、使用独立连接（不与目录浏览共享连接），不抛 OperationCanceledException；结束统一刷新目录。

        private sealed class RemoteClipboardItem
        {
            public string FullPath;
            public string Name;
            public bool IsDirectory;
        }

        private sealed class ContextOpResult
        {
            public int Ok;
            public int Fail;
            public int Skipped;
            public string LastError;
            public readonly List<RemoteClipboardItem> RemainingCut = new List<RemoteClipboardItem>();
        }

        private readonly List<RemoteClipboardItem> _remoteClipboard = new List<RemoteClipboardItem>();
        private bool _remoteClipboardIsCut;
        private ConfigModel.Items _remoteClipboardOwner;
        private int _remoteClipboardVersion; // 粘贴后台执行期间用户又复制/剪切了新内容时，回来不乱清用户的新剪贴板

        private void ContextMenu_Opened(object sender, RoutedEventArgs e)
        {
            // 剪贴板为空时把“粘贴”置灰（不依赖 ContextMenu 名称作用域里的 x:Name，用 Tag 稳定查找）
            var cm = sender as ContextMenu;
            if (cm == null) return;
            foreach (var mi in cm.Items.OfType<MenuItem>())
            {
                if (Equals(mi.Tag, "Paste")) mi.IsEnabled = _remoteClipboard.Count > 0;
            }
        }

        // 收集本次右键针对的有效项：排除“..”上级项；复制/剪切/重命名/删除传 includeDirs=true，下载传 false 只拿普通文件
        private List<SftpFileEntry> GetSelectedContextEntries(bool includeDirs)
        {
            var list = new List<SftpFileEntry>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var obj in FileListBox.SelectedItems)
            {
                var e = obj as SftpFileEntry;
                if (e == null || e.IsParent || (!includeDirs && e.IsDirectory)) continue;
                if (seen.Add(e.Name)) list.Add(e);
            }
            if (list.Count == 0 && FileListBox.SelectedItem is SftpFileEntry single && !single.IsParent && (includeDirs || !single.IsDirectory))
                list.Add(single);
            return list;
        }

        private void CopyRemoteMenuItem_Click(object sender, RoutedEventArgs e) { SetRemoteClipboard(false); }
        private void CutRemoteMenuItem_Click(object sender, RoutedEventArgs e) { SetRemoteClipboard(true); }

        private void SetRemoteClipboard(bool isCut)
        {
            if (_targetItem == null || string.IsNullOrWhiteSpace(_currentPath))
            {
                SetStatus(Strings.SshUploadTargetNotReady, true);
                return;
            }
            var entries = GetSelectedContextEntries(true);
            if (entries.Count == 0)
            {
                SetStatus(Strings.SshSelectFileFirst, true);
                return;
            }

            _remoteClipboard.Clear();
            foreach (var entry in entries)
            {
                _remoteClipboard.Add(new RemoteClipboardItem
                {
                    Name = entry.Name,
                    FullPath = CombinePath(_currentPath, entry.Name),
                    IsDirectory = entry.IsDirectory
                });
            }
            _remoteClipboardIsCut = isCut;
            _remoteClipboardOwner = _targetItem;
            _remoteClipboardVersion++;
            SetStatus(string.Format(isCut ? Strings.SshCtxCutFormat : Strings.SshCtxCopiedFormat, _remoteClipboard.Count), false);
        }

        private async void PasteRemoteMenuItem_Click(object sender, RoutedEventArgs e)
        {
            if (_targetItem == null || string.IsNullOrWhiteSpace(_currentPath))
            {
                SetStatus(Strings.SshUploadTargetNotReady, true);
                return;
            }
            if (_remoteClipboard.Count == 0) return;

            // 严格限定同一台服务器内复制粘贴：切到别的服务器时不执行、不清剪贴板
            if (_remoteClipboardOwner == null || _remoteClipboardOwner.id != _targetItem.id)
            {
                SetStatus(Strings.SshCtxPasteSameServerOnly, true);
                return;
            }

            // UI 线程先拍快照：后台执行时用户可以继续浏览或复制别的东西
            var items = new List<RemoteClipboardItem>(_remoteClipboard);
            bool isCut = _remoteClipboardIsCut;
            var owner = _remoteClipboardOwner;
            int clipboardVersion = _remoteClipboardVersion;
            string targetDir = _currentPath;
            var targetItem = _targetItem;

            SetStatus(string.Format(Strings.SshCtxPasteProgressFormat, 0, items.Count, ""), false);
            ContextOpResult res = await Task.Run(() => PasteRemoteCore(items, isCut, owner, targetDir, targetItem));

            // 剪切只有在本批结束后且用户中途没有放入新内容时，才把“移动成功的项”从剪贴板移除
            if (isCut && _remoteClipboardVersion == clipboardVersion)
            {
                _remoteClipboard.Clear();
                _remoteClipboard.AddRange(res.RemainingCut);
                _remoteClipboardVersion++;
            }

            await RefreshAfterContextOpAsync(targetItem);
            if (_isClosing) return;
            string msg = string.Format(Strings.SshCtxPasteDoneFormat, res.Ok, res.Fail);
            if (res.Skipped > 0) msg += string.Format(Strings.SshCtxPasteSkippedSuffix, res.Skipped);
            if (res.Fail > 0 && !string.IsNullOrWhiteSpace(res.LastError)) msg += "  ·  " + res.LastError;
            SetStatus(msg, res.Fail > 0);
        }

        // 后台同步执行粘贴（只在 Task.Run 中调用，内部不抛取消异常；仅限同服务器，文件内容不过网络）
        private ContextOpResult PasteRemoteCore(List<RemoteClipboardItem> items, bool isCut, ConfigModel.Items owner,
                                                string targetDir, ConfigModel.Items targetItem)
        {
            var res = new ContextOpResult();
            bool sameServer = owner != null && targetItem != null && owner.id == targetItem.id;
            if (!sameServer)
            {
                res.Fail = items.Count;
                res.LastError = Strings.SshCtxPasteSameServerOnly;
                if (isCut) res.RemainingCut.AddRange(items);
                return res;
            }

            SftpClient sftp = null;
            SshClient ssh = null;
            try
            {
                if (isCut)
                {
                    // 剪切只需要 SFTP 元数据操作 RenameFile（不传输文件内容）
                    sftp = CreateStandaloneSftpClient(owner);
                    sftp.Connect();
                }
                else
                {
                    // 复制走 SSH 执行通道在服务器本机跑 cp -a，不开 SFTP 文件流，文件数据完全不经过网络
                    ssh = SshClientFactory.CreateSshClient(owner);
                    ssh.Connect();
                }

                for (int i = 0; i < items.Count; i++)
                {
                    var item = items[i];
                    string capturedName = item.Name;
                    int doneIdx = i;
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        if (!_isClosing) SetStatus(string.Format(Strings.SshCtxPasteProgressFormat, doneIdx + 1, items.Count, capturedName), false);
                    }));

                    try
                    {
                        string dstPath = CombinePath(targetDir, item.Name);
                        if (isCut)
                        {
                            // 剪切来源本来就是目标目录：无需移动，直接算已处理（稍后从剪贴板移除）
                            if (string.Equals(GetParentPath(item.FullPath), targetDir, StringComparison.Ordinal))
                            {
                                res.Skipped++;
                                continue;
                            }
                            // 剪切绝不悄悄改名或覆盖别人的同名文件：冲突记失败并留在剪贴板
                            if (sftp.Exists(dstPath))
                                throw new IOException(string.Format(Strings.SshCtxRenameExistsFormat, item.Name));

                            sftp.RenameFile(item.FullPath, dstPath);
                        }
                        else
                        {
                            CopyOnServerViaCp(ssh, targetDir, item.FullPath, item.Name, item.IsDirectory);
                        }
                        res.Ok++;
                    }
                    catch (Exception ex)
                    {
                        res.Fail++;
                        res.LastError = ex.Message;
                        if (isCut) res.RemainingCut.Add(item); // 剪切失败的项保留在剪贴板供重试
                    }
                }
            }
            finally
            {
                SafeCloseStandaloneClient(sftp);
                SshClientFactory.SafeCloseClient(ssh);
            }
            return res;
        }

        // 在服务器本机执行 cp -a 复制文件或文件夹（支持递归、保留权限/属主/时间戳），目标同名在 shell 内自动加“ (1)”避让；
        // 所有外部拼进 shell 的字符串一律 ShellQuote 单引号转义，文件名含空格、$、引号等也不会注入或截断命令。
        private static void CopyOnServerViaCp(SshClient ssh, string targetDir, string srcFullPath, string name, bool isDir)
        {
            string baseName = name, ext = "";
            if (!isDir)
            {
                string candidateExt = Path.GetExtension(name) ?? "";
                // 避免“.bashrc”被 Path.GetExtension 当成纯扩展名导致主名为空
                if (!string.IsNullOrEmpty(candidateExt) && candidateExt.Length < name.Length)
                {
                    ext = candidateExt;
                    baseName = name.Substring(0, name.Length - ext.Length);
                }
            }

            string script =
                "d=" + ShellQuote(targetDir) +
                "; b=" + ShellQuote(baseName) +
                "; e=" + ShellQuote(ext) +
                "; i=1; p=\"$d/$b$e\"" +
                "; while [ -e \"$p\" ]; do p=\"$d/$b ($i)$e\"; i=$((i+1)); done" +
                "; cp -a -- " + ShellQuote(srcFullPath) + " \"$p\"";

            using (var cmd = ssh.CreateCommand(script))
            {
                cmd.CommandTimeout = TimeSpan.FromMinutes(10);
                string output = cmd.Execute();
                int exitCode = Convert.ToInt32(cmd.ExitStatus);
                if (exitCode != 0)
                    throw new IOException(string.IsNullOrWhiteSpace(cmd.Error) ? output : cmd.Error.Trim());
            }
        }

        // POSIX shell 单引号安全引用：内部单引号替换为 '\''（闭引号 + 转义单引号 + 重开引号）
        private static string ShellQuote(string s)
        {
            return "'" + (s ?? "").Replace("'", "'\\''") + "'";
        }
        // 删除远端路径的统一底层（文件 DeleteFile，目录递归清空后 DeleteDirectory）
        private static void DeleteAnyRemote(SftpClient sftp, string fullPath, bool isDir)
        {
            if (isDir)
            {
                foreach (var child in sftp.ListDirectory(fullPath))
                {
                    if (child == null || child.Name == "." || child.Name == "..") continue;
                    DeleteAnyRemote(sftp, CombinePath(fullPath, child.Name), child.IsDirectory);
                }
                sftp.DeleteDirectory(fullPath);
            }
            else
            {
                sftp.DeleteFile(fullPath);
            }
        }

        private async void RenameRemoteMenuItem_Click(object sender, RoutedEventArgs e)
        {
            if (_targetItem == null || string.IsNullOrWhiteSpace(_currentPath))
            {
                SetStatus(Strings.SshUploadTargetNotReady, true);
                return;
            }
            var entry = GetSelectedContextEntries(true).FirstOrDefault();
            if (entry == null)
            {
                SetStatus(Strings.SshSelectFileFirst, true);
                return;
            }

            string newName = ShowRenameInputDialog(entry.Name);
            if (string.IsNullOrEmpty(newName) || newName == entry.Name) return;

            string srcDir = _currentPath;
            string srcPath = CombinePath(srcDir, entry.Name);
            string dstPath = CombinePath(srcDir, newName);
            var item = _targetItem;

            // 返回 null 表示成功，非 null 为失败原因（"EXISTS:" 前缀代表目标已存在同名项，用于拼友好提示）
            string error = await Task.Run(() =>
            {
                SftpClient sftp = null;
                try
                {
                    sftp = CreateStandaloneSftpClient(item);
                    sftp.Connect();
                    if (sftp.Exists(dstPath)) return "EXISTS:" + newName;
                    sftp.RenameFile(srcPath, dstPath);
                    return (string)null;
                }
                catch (Exception ex) { return ex.Message; }
                finally { SafeCloseStandaloneClient(sftp); }
            });

            await RefreshAfterContextOpAsync(item);
            if (_isClosing) return;
            if (error == null) SetStatus(string.Format(Strings.SshCtxRenameDoneFormat, newName), false);
            else if (error.StartsWith("EXISTS:", StringComparison.Ordinal)) SetStatus(string.Format(Strings.SshCtxRenameExistsFormat, newName), true);
            else SetStatus(error, true);
        }

        // 轻量原生样式重命名输入框（仅输入文本，不碰服务器）：确定前先在弹窗内校验名称合法性
        private string ShowRenameInputDialog(string initialName)
        {
            var win = new Window
            {
                Title = Strings.SshCtxRename,
                Width = 420,
                SizeToContent = SizeToContent.Height,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                ResizeMode = ResizeMode.NoResize,
                Background = Brushes.White,
                FontFamily = new FontFamily("Microsoft YaHei UI"),
                ShowInTaskbar = false
            };
            var ownerWin = Window.GetWindow(this);
            if (ownerWin != null) win.Owner = ownerWin;

            var root = new StackPanel { Margin = new Thickness(20, 18, 20, 18) };
            root.Children.Add(new TextBlock { Text = Strings.SshCtxRenamePrompt, FontSize = 13, Foreground = new SolidColorBrush(Color.FromRgb(0x33, 0x41, 0x55)), Margin = new Thickness(0, 0, 0, 8) });
            var tb = new TextBox
            {
                Text = initialName,
                Height = 34,
                Padding = new Thickness(8, 5, 8, 5),
                FontSize = 13,
                BorderBrush = new SolidColorBrush(Color.FromRgb(0xCB, 0xD5, 0xE1)),
                VerticalContentAlignment = VerticalAlignment.Center
            };
            root.Children.Add(tb);

            var btnRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
            var okBtn = new Button { Content = Strings.SshCtxOk, Width = 88, Height = 32 };
            var cancelBtn = new Button { Content = Strings.Cancel, Width = 88, Height = 32, Margin = new Thickness(10, 0, 0, 0), IsCancel = true };
            var okStyle = Application.Current != null ? Application.Current.TryFindResource("PrimaryButton") as Style : null;
            var cancelStyle = Application.Current != null ? Application.Current.TryFindResource("GhostButton") as Style : null;
            if (okStyle != null) okBtn.Style = okStyle;
            if (cancelStyle != null) cancelBtn.Style = cancelStyle;

            string result = null;
            okBtn.Click += delegate
            {
                string candidate = (tb.Text ?? "").Trim();
                if (string.IsNullOrEmpty(candidate) || candidate == "." || candidate == ".." || candidate.IndexOf('/') >= 0)
                {
                    MessageBox.Show(win, Strings.SshCtxRenameInvalid, Strings.SshCtxRename, MessageBoxButton.OK, MessageBoxImage.Warning);
                    tb.Focus();
                    return;
                }
                result = candidate;
                win.DialogResult = true;
                win.Close();
            };
            btnRow.Children.Add(okBtn);
            btnRow.Children.Add(cancelBtn);
            root.Children.Add(btnRow);
            win.Content = root;
            win.Loaded += delegate
            {
                tb.Focus();
                // 文件默认选中扩展名之前的主文件名部分，改起来顺手；文件夹/点文件全选
                int dot = initialName.LastIndexOf('.');
                if (dot > 0) tb.Select(0, dot); else tb.SelectAll();
            };
            return win.ShowDialog() == true ? result : null;
        }

        private void DownloadSelectedMenuItem_Click(object sender, RoutedEventArgs e)
        {
            FilesRadio.IsChecked = true;
            if (_targetItem == null || string.IsNullOrWhiteSpace(_currentPath)) return;
            var files = GetSelectedContextEntries(false);
            if (files.Count == 0)
            {
                SetStatus(Strings.SshSelectFileFirst, true);
                return;
            }

            // 单文件：与底部“下载”按钮一致，弹另存为对话框
            if (files.Count == 1)
            {
                var saveDlg = new Microsoft.Win32.SaveFileDialog { FileName = files[0].Name };
                if (saveDlg.ShowDialog(Window.GetWindow(this)) != true) return;
                var singleTask = StartDownloadTask(files[0].Name, CombinePath(_currentPath, files[0].Name), saveDlg.FileName, _targetItem);
                if (singleTask != null) QueueRadio.IsChecked = true;
                return;
            }

            // 多文件：选一个本地目标文件夹批量入队，本地已有同名文件自动加 (1) 防误覆盖
            using (var folderDlg = new System.Windows.Forms.FolderBrowserDialog { Description = Strings.SshCtxDownloadFolderDesc, ShowNewFolderButton = true })
            {
                if (folderDlg.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
                string dir = folderDlg.SelectedPath;
                int started = 0;
                foreach (var f in files)
                {
                    string localPath = MakeUniqueLocalFilePath(dir, f.Name);
                    if (StartDownloadTask(f.Name, CombinePath(_currentPath, f.Name), localPath, _targetItem) != null) started++;
                }
                if (started > 0) QueueRadio.IsChecked = true;
            }
        }

        private static string MakeUniqueLocalFilePath(string dir, string name)
        {
            string ext = Path.GetExtension(name) ?? "";
            string baseName = ext.Length > 0 && ext.Length < name.Length ? name.Substring(0, name.Length - ext.Length) : name;
            string realExt = ext.Length > 0 && ext.Length < name.Length ? ext : "";
            for (int i = 0; i < 10000; i++)
            {
                string candidate = i == 0 ? name : (baseName + " (" + i + ")" + realExt);
                string full = Path.Combine(dir, candidate);
                if (!File.Exists(full)) return full;
            }
            return Path.Combine(dir, baseName + "_" + Guid.NewGuid().ToString("N").Substring(0, 8) + realExt);
        }

        private void RefreshRemoteMenuItem_Click(object sender, RoutedEventArgs e)
        {
            RefreshBtn_Click(sender, e); // 直接复用右上角刷新按钮逻辑
        }

        private async void DeleteRemoteMenuItem_Click(object sender, RoutedEventArgs e)
        {
            if (_targetItem == null || string.IsNullOrWhiteSpace(_currentPath)) return;
            var entries = GetSelectedContextEntries(true);
            if (entries.Count == 0)
            {
                SetStatus(Strings.SshSelectFileFirst, true);
                return;
            }

            // 二次确认：明确列出前几个名字并警告文件夹内容不可恢复
            string preview = string.Join("、", entries.Take(5).Select(x => x.Name)) + (entries.Count > 5 ? "…" : "");
            string confirmText = string.Format(Strings.SshCtxDeleteConfirmFormat, entries.Count, preview);
            if (MessageBox.Show(Window.GetWindow(this), confirmText, Strings.Delete, MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                return;

            var item = _targetItem;
            string srcDir = _currentPath;
            // 同时把绝对路径与“是否为目录”快照传给后台（值是目录布尔值，键是远端绝对路径）
            var targets = entries.Select(x => new KeyValuePair<string, bool>(CombinePath(srcDir, x.Name), x.IsDirectory)).ToList();

            ContextOpResult res = await Task.Run(() =>
            {
                var r = new ContextOpResult();
                SftpClient sftp = null;
                try
                {
                    sftp = CreateStandaloneSftpClient(item);
                    sftp.Connect();
                    foreach (var kv in targets)
                    {
                        string path = kv.Key;
                        // 安全兜底：绝不删除根目录、当前目录本身或指向 . / .. 的路径
                        if (string.IsNullOrWhiteSpace(path) || path == "/" || path == srcDir || path.EndsWith("/.", StringComparison.Ordinal) || path.EndsWith("/..", StringComparison.Ordinal))
                        {
                            r.Fail++;
                            continue;
                        }
                        try
                        {
                            DeleteAnyRemote(sftp, path, kv.Value);
                            r.Ok++;
                        }
                        catch (Exception ex) { r.Fail++; r.LastError = ex.Message; }
                    }
                }
                catch (Exception ex) { r.Fail += targets.Count; r.LastError = ex.Message; }
                finally { SafeCloseStandaloneClient(sftp); }
                return r;
            });

            await RefreshAfterContextOpAsync(item);
            if (_isClosing) return;
            string msg = string.Format(Strings.SshCtxDeleteDoneFormat, res.Ok, res.Fail);
            if (res.Fail > 0 && !string.IsNullOrWhiteSpace(res.LastError)) msg += "  ·  " + res.LastError;
            SetStatus(msg, res.Fail > 0);
        }

        // 操作完成后刷新面板“当前所在目录”（若用户中途切到别的标签则不刷新旧服务器，只保留结果提示）
        private async Task RefreshAfterContextOpAsync(ConfigModel.Items item)
        {
            if (_isClosing || _targetItem == null || item == null || _targetItem.id != item.id) return;
            string dir = _currentPath;
            if (string.IsNullOrWhiteSpace(dir)) return;
            await RunLoadAsync(item, dir, false, false);
        }

        // ==================== 右键“编辑”在线编辑 ====================
        // 流程：下载到本地临时目录 → 系统默认编辑器打开（无关联默认程序则退回记事本）
        // → 编辑器 Ctrl+S 保存 → 本地监听 + 2 秒防抖 + 哈希去重 → SFTP 截断覆盖写回服务器（保留原权限/属主）。

        private sealed class RemoteEditSession
        {
            public string RemotePath;
            public string RemoteName;
            public ConfigModel.Items Target; // 会话自带目标配置：切换终端标签后仍能正常回传本文件
            public string LocalDir;
            public string LocalFile;
            public string LastSyncedHash;
            public bool Ready;
            public volatile bool Closed;             // 面板已关闭清理：不再接受任何自动回传
            public volatile bool SuppressAutoSync;   // 关闭确认框手动补传期间：临时压住后台定时自动回传
            public int Syncing;                      // Interlocked 单飞标记：同一文件同一时刻只允许一趟上传
            public int DirtyPending;                 // Interlocked 脏标记：上传期间用户又保存了，完成后接着补传最新版
            public System.Threading.Timer DebounceTimer;
            public FileSystemWatcher Watcher;
        }

        private readonly Dictionary<string, RemoteEditSession> _activeEdits = new Dictionary<string, RemoteEditSession>();
        private readonly object _editSyncGate = new object();
        private const int EditDebounceMs = 2000;            // 保存后安静 2 秒再回传，避开编辑器连续触发/原子替换写一半
        private const long EditLargeConfirmBytes = 20L * 1024 * 1024;

        private void EditRemoteMenuItem_Click(object sender, RoutedEventArgs e)
        {
            BeginEditRemoteEntry(FileListBox.SelectedItem as SftpFileEntry, false);
        }

        private void OpenWithRemoteMenuItem_Click(object sender, RoutedEventArgs e)
        {
            BeginEditRemoteEntry(FileListBox.SelectedItem as SftpFileEntry, true);
        }

        private async void BeginEditRemoteEntry(SftpFileEntry entry, bool openWithPicker)
        {
            if (entry == null || entry.IsDirectory || entry.IsParent)
            {
                SetStatus(Strings.SshEditSelectFileFirst, true);
                return;
            }
            if (_targetItem == null || string.IsNullOrWhiteSpace(_currentPath))
            {
                SetStatus(Strings.SshUploadTargetNotReady, true);
                return;
            }

            if (entry.Length > EditLargeConfirmBytes)
            {
                double mb = entry.Length / 1048576.0;
                if (MessageBox.Show(Window.GetWindow(this), string.Format(Strings.SshEditLargeConfirmFormat, mb.ToString("F1")),
                    Strings.Tip, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            }

            string remotePath = CombinePath(_currentPath, entry.Name);
            RemoteEditSession existing = null;
            lock (_editSyncGate) _activeEdits.TryGetValue(remotePath, out existing);

            if (existing != null && existing.Ready && File.Exists(existing.LocalFile))
            {
                // 关键保护：已在本机编辑过的文件绝不重新下载覆盖本地未同步修改！
                // 先手动补传一次本地最新内容，再按入口类型唤起。
                SetStatus(string.Format(Strings.SshEditPreparingFormat, entry.Name), false);
                await TrySyncSessionAsync(existing, true, false);
                if (openWithPicker) await OpenSessionWithOpenWithDialogAsync(existing, true);
                else OpenSessionInLocalEditor(existing, false);
                return;
            }
            if (existing != null)
            {
                SetStatus(string.Format(Strings.SshEditPreparingFormat, entry.Name), false);
                return; // 首次下载尚未完成，忽略重复点击
            }

            var sess = new RemoteEditSession
            {
                RemotePath = remotePath,
                RemoteName = entry.Name,
                Target = _targetItem,
                LocalDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "LyRDM", "RemoteEdit", Guid.NewGuid().ToString("N").Substring(0, 12)),
                Ready = false
            };
            lock (_editSyncGate) _activeEdits[remotePath] = sess;
            SetStatus(string.Format(Strings.SshEditPreparingFormat, entry.Name), false);

            try
            {
                byte[] bytes = await Task.Run(() =>
                {
                    SftpClient sftp = null;
                    try
                    {
                        sftp = CreateStandaloneSftpClient(sess.Target);
                        sftp.Connect();
                        using (var src = sftp.OpenRead(sess.RemotePath))
                        using (var ms = new MemoryStream())
                        {
                            src.CopyTo(ms, 64 * 1024);
                            return ms.ToArray();
                        }
                    }
                    finally { SafeCloseStandaloneClient(sftp); }
                });

                sess.LocalFile = Path.Combine(sess.LocalDir, SanitizeLocalFileName(sess.RemoteName));
                await Task.Run(() =>
                {
                    Directory.CreateDirectory(sess.LocalDir);
                    string part = sess.LocalFile + ".dl";
                    File.WriteAllBytes(part, bytes); // 先写 .dl 再改名，避免后续监听器/编辑器读到半截文件
                    if (File.Exists(sess.LocalFile)) File.Delete(sess.LocalFile);
                    File.Move(part, sess.LocalFile);
                });

                sess.LastSyncedHash = ComputeSha256Hex(bytes);
                sess.Ready = true;
                StartEditFileWatcher(sess);
                if (openWithPicker) await OpenSessionWithOpenWithDialogAsync(sess, true);
                else OpenSessionInLocalEditor(sess, true);
            }
            catch (Exception ex)
            {
                StopEditSession(sess, true);
                SetStatus(ex.Message, true);
            }
        }

        private void OpenSessionInLocalEditor(RemoteEditSession sess, bool showOpenedTip)
        {
            bool usedFallback = false;
            try
            {
                // 默认按系统文件关联打开（“用默认编辑器编辑”）
                Process.Start(new ProcessStartInfo(sess.LocalFile) { UseShellExecute = true });
            }
            catch
            {
                // 服务器上很多 .conf/.service/无扩展名文件本机没有默认关联：退回 Windows 自带记事本兜底
                try
                {
                    Process.Start(new ProcessStartInfo("notepad.exe", "\"" + sess.LocalFile + "\"") { UseShellExecute = true });
                    usedFallback = true;
                }
                catch (Exception ex)
                {
                    SetStatus(ex.Message, true);
                    return;
                }
            }
            if (showOpenedTip || usedFallback)
            {
                string fmt = usedFallback ? Strings.SshEditFallbackNotepadFormat : Strings.SshEditOpenedFormat;
                SetStatus(string.Format(fmt, sess.RemoteName), false);
            }
        }

        // ======================= 打开方式（复用上面的下载/会话/2秒回传主链路） =======================

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct NativeOpenAsInfo
        {
            public string pcszFile;
            public string pcszClass;
            public uint dwFlags; // OAIF_EXEC = 0x4：用户选定后立即用所选程序打开该文件
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SHOpenWithDialog(IntPtr hwndParent, ref NativeOpenAsInfo pinfo);

        [DllImport("user32.dll", EntryPoint = "EnumWindows")]
        private static extern bool OwEnumWindows(OwEnumProc lpEnumFunc, IntPtr lParam);
        private delegate bool OwEnumProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll", EntryPoint = "IsWindowVisible")]
        private static extern bool OwIsWindowVisible(IntPtr hWnd);

        private const uint OpenWithExecFlag = 0x0004; // OAIF_EXEC
        private const int HrCancelled = unchecked((int)0x800704C7); // ERROR_CANCELLED：用户在系统弹窗里点了取消/关闭

        /// <summary>
        /// 复用 RemoteEditSession（此时文件已下载到临时目录且 FileSystemWatcher 已挂好），
        /// 调用 Windows 原生 SHOpenWithDialog 弹“打开方式”。若用户取消则不动；
        /// 若系统未弹出选择窗口（部分 Win11 商店版默认关联下会静默返回 S_OK），兜底用默认程序打开。
        /// </summary>
        private async Task OpenSessionWithOpenWithDialogAsync(RemoteEditSession sess, bool showStatus)
        {
            IntPtr ownerHwnd = IntPtr.Zero;
            try
            {
                var hostWindow = Window.GetWindow(this);
                if (hostWindow != null) ownerHwnd = new System.Windows.Interop.WindowInteropHelper(hostWindow).Handle;
            }
            catch { }

            // 调用前快照“非 Shell 噪音的新进程”与“可见顶层窗口句柄”，用于判断系统是否真的把文件交出去了
            HashSet<int> pidsBefore = SnapshotNonShellProcessIds();
            HashSet<long> hwndsBefore = SnapshotVisibleWindowHandles();

            // SHOpenWithDialog 是模态阻塞调用：用后台定时器每 150ms 探测“选取应用”窗口是否真实出现过
            int openWithWindowSeenFlag = 0;
            var seenTimer = new System.Threading.Timer(delegate
            {
                try { if (IsNativeOpenWithWindowVisible()) Interlocked.Exchange(ref openWithWindowSeenFlag, 1); } catch { }
            }, null, 0, 150);

            var info = new NativeOpenAsInfo { pcszFile = sess.LocalFile, pcszClass = null, dwFlags = OpenWithExecFlag };
            int hr = 0;
            try { hr = SHOpenWithDialog(ownerHwnd, ref info); }
            catch (Exception ex)
            {
                // P/Invoke 正常按 HRESULT 返回，走到这里属于极端异常
                hr = ex.HResult;
            }
            finally
            {
                seenTimer.Dispose();
            }

            // 不阻塞 UI 线程地等 1.2 秒，给系统刚拉起的编辑器留出建窗时间
            await Task.Delay(1200);
            bool windowEverSeen = Volatile.Read(ref openWithWindowSeenFlag) == 1;
            bool systemHandledIt = hr == 0 && (HasNewNonShellProcessSince(pidsBefore) || HasNewVisibleWindowSince(hwndsBefore));

            if (systemHandledIt)
            {
                if (showStatus) SetStatus(string.Format(Strings.SshOpenWithOpenedFormat, sess.RemoteName), false);
                return;
            }

            // 弹窗出现过且用户取消/关闭了它（或返回取消 HRESULT）：只提示，不擅自再开默认程序
            if (windowEverSeen || hr == HrCancelled)
            {
                SetStatus(Strings.SshOpenWithCancelled, false);
                return;
            }

            // 弹窗从未出现过（系统静默吞掉）：兜底退回默认程序打开；2 秒自动回传监听此前已挂好，依然生效
            OpenSessionInLocalEditor(sess, false);
            SetStatus(string.Format(Strings.SshOpenWithFallbackFormat, sess.RemoteName), false);
        }

        private static HashSet<int> SnapshotNonShellProcessIds()
        {
            var set = new HashSet<int>();
            foreach (Process p in Process.GetProcesses())
            {
                try
                {
                    if (!IsShellNoiseProcess(p.ProcessName)) set.Add(p.Id);
                }
                catch { }
                finally { p.Dispose(); }
            }
            return set;
        }

        private static bool HasNewNonShellProcessSince(HashSet<int> before)
        {
            foreach (Process p in Process.GetProcesses())
            {
                try
                {
                    if (!before.Contains(p.Id) && !IsShellNoiseProcess(p.ProcessName)) return true;
                }
                catch { }
                finally { p.Dispose(); }
            }
            return false;
        }

        private static bool IsShellNoiseProcess(string name)
        {
            switch (name)
            {
                case "ShellHost":
                case "ShellExperienceHost":
                case "StartMenuExperienceHost":
                case "explorer":
                case "conhost":
                case "rundll32":
                case "OpenWith":
                case "svchost":
                case "dllhost":
                case "sihost":
                case "ctfmon":
                case "RuntimeBroker":
                case "backgroundTaskHost":
                case "TextInputHost":
                    return true;
                default:
                    return false;
            }
        }

        private static HashSet<long> SnapshotVisibleWindowHandles()
        {
            var set = new HashSet<long>();
            OwEnumWindows(delegate(IntPtr h, IntPtr p)
            {
                if (OwIsWindowVisible(h)) set.Add(h.ToInt64());
                return true;
            }, IntPtr.Zero);
            return set;
        }

        private struct OwWindowRect { public int Left; public int Top; public int Right; public int Bottom; }

        [DllImport("user32.dll", EntryPoint = "GetWindowRect")]
        private static extern bool OwGetWindowRect(IntPtr hWnd, out OwWindowRect lpRect);

        [DllImport("user32.dll", EntryPoint = "GetWindowTextLength")]
        private static extern int OwGetWindowTextLength(IntPtr hWnd);

        [DllImport("user32.dll", EntryPoint = "GetClassNameW", CharSet = CharSet.Unicode)]
        private static extern int OwGetClassName(IntPtr hWnd, System.Text.StringBuilder lpClassName, int nMaxCount);

        private static bool IsNativeOpenWithWindowVisible()
        {
            bool found = false;
            OwEnumWindows(delegate(IntPtr h, IntPtr p)
            {
                if (OwIsWindowVisible(h))
                {
                    var cls = new System.Text.StringBuilder(128);
                    OwGetClassName(h, cls, cls.Capacity);
                    // Win11 原生“打开方式/选取应用”窗口的专属宿主类名（非通用弹窗类，不会误判）
                    if (cls.ToString().IndexOf("Open With", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        found = true;
                        return false;
                    }
                }
                return true;
            }, IntPtr.Zero);
            return found;
        }

        private static bool HasNewVisibleWindowSince(HashSet<long> before)
        {
            bool found = false;
            OwEnumWindows(delegate(IntPtr h, IntPtr p)
            {
                if (OwIsWindowVisible(h) && !before.Contains(h.ToInt64()) && OwGetWindowTextLength(h) > 0)
                {
                    // 排除输入法候选框、空标题气泡等伪新窗口：必须有非空标题且是 >150x100 的实际窗口
                    OwWindowRect r;
                    if (OwGetWindowRect(h, out r) && (r.Right - r.Left) > 150 && (r.Bottom - r.Top) > 100)
                    {
                        found = true;
                        return false;
                    }
                }
                return true;
            }, IntPtr.Zero);
            return found;
        }

        private void StartEditFileWatcher(RemoteEditSession sess)
        {
            sess.DebounceTimer = new System.Threading.Timer(
                delegate { if (!sess.Closed && !sess.SuppressAutoSync) _ = TrySyncSessionAsync(sess, false, true); },
                null, System.Threading.Timeout.Infinite, System.Threading.Timeout.Infinite);

            var fw = new FileSystemWatcher(sess.LocalDir, Path.GetFileName(sess.LocalFile))
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName,
                IncludeSubdirectories = false
            };
            fw.Changed += delegate { ScheduleAutoSync(sess); };
            fw.Created += delegate { ScheduleAutoSync(sess); };
            // VS Code 等编辑器常用“先写临时文件再重命名替换原文件”的原子保存，必须同时听 Renamed
            fw.Renamed += delegate { ScheduleAutoSync(sess); };
            fw.EnableRaisingEvents = true;
            sess.Watcher = fw;
        }

        private void ScheduleAutoSync(RemoteEditSession sess)
        {
            if (sess.Closed || sess.SuppressAutoSync || _isClosing) return;
            try { sess.DebounceTimer.Change(EditDebounceMs, System.Threading.Timeout.Infinite); } catch { }
        }

        private async Task<bool> TrySyncSessionAsync(RemoteEditSession sess, bool force, bool reportStatus)
        {
            if (!force && (sess.Closed || sess.SuppressAutoSync || _isClosing)) return false;
            if (!sess.Ready || string.IsNullOrEmpty(sess.LocalFile) || !File.Exists(sess.LocalFile)) return false;

            // 单飞锁：若上一趟还在上传，只记 DirtyPending=1 立即返回，由正在跑的那趟收尾后再补传最新内容
            if (Interlocked.CompareExchange(ref sess.Syncing, 1, 0) != 0)
            {
                Interlocked.Exchange(ref sess.DirtyPending, 1);
                return false;
            }

            bool anyOk = true;
            try
            {
                bool oneOk;
                do
                {
                    Interlocked.Exchange(ref sess.DirtyPending, 0);
                    oneOk = await SyncLatestContentOnceAsync(sess, reportStatus).ConfigureAwait(false);
                    anyOk = anyOk && oneOk;
                    if (!oneOk) break;
                } while (Volatile.Read(ref sess.DirtyPending) == 1 && (force || !sess.Closed));
            }
            finally
            {
                Interlocked.Exchange(ref sess.Syncing, 0);
            }

            // 释锁瞬间刚好又进来一笔保存的兜底补触发（间隔极短，不会并发写同一远端文件）
            if (Volatile.Read(ref sess.DirtyPending) == 1 && !sess.Closed && !sess.SuppressAutoSync && !_isClosing)
                _ = TrySyncSessionAsync(sess, false, reportStatus);
            return anyOk;
        }

        private async Task<bool> SyncLatestContentOnceAsync(RemoteEditSession sess, bool reportStatus)
        {
            try
            {
                byte[] bytes = await Task.Run(() =>
                {
                    // 编辑器刚落盘瞬间文件可能仍有短暂占用，做最多 6 次短重试共享读取（不独占锁文件）
                    for (int attempt = 0; attempt < 6; attempt++)
                    {
                        try
                        {
                            using (var fs = new FileStream(sess.LocalFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                            using (var ms = new MemoryStream())
                            {
                                fs.CopyTo(ms, 64 * 1024);
                                return ms.ToArray();
                            }
                        }
                        catch (IOException) when (attempt < 5) { Thread.Sleep(150); }
                    }
                    return new byte[0]; // 理论上上面 catch 已抛出/返回，保留兜底
                });

                string hash = ComputeSha256Hex(bytes);
                if (string.Equals(hash, sess.LastSyncedHash, StringComparison.Ordinal)) return true; // 内容没变（仅 touch 修改时间）直接跳过

                await Task.Run(() =>
                {
                    SftpClient sftp = null;
                    try
                    {
                        sftp = CreateStandaloneSftpClient(sess.Target);
                        sftp.Connect();
                        // 覆盖写而非删除重建：保留 Linux 权限位（如 750/755）与属主不变
                        using (var dst = sftp.Open(sess.RemotePath, System.IO.FileMode.OpenOrCreate, System.IO.FileAccess.Write))
                        {
                            dst.SetLength(0);
                            dst.Write(bytes, 0, bytes.Length);
                            dst.Flush();
                        }
                    }
                    finally { SafeCloseStandaloneClient(sftp); }
                });

                sess.LastSyncedHash = hash;
                if (reportStatus)
                    PostEditStatus(string.Format(Strings.SshEditSyncedFormat, sess.RemoteName, DateTime.Now.ToString("HH:mm:ss")), false);
                return true;
            }
            catch (Exception ex)
            {
                // 静默回传不弹窗打断用户：只在状态栏给出红色提示，本地未回传内容完整保留
                if (reportStatus)
                    PostEditStatus(string.Format(Strings.SshEditSyncFailedFormat, ex.Message), true);
                return false;
            }
        }

        private void PostEditStatus(string text, bool isError)
        {
            try
            {
                if (Dispatcher.CheckAccess()) { if (!_isClosing) SetStatus(text, isError); }
                else _ = Dispatcher.BeginInvoke(new Action(delegate { if (!_isClosing) SetStatus(text, isError); }));
            }
            catch { }
        }

        private static string ComputeSha256Hex(byte[] bytes)
        {
            using (var sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(bytes);
                var sb = new StringBuilder(hash.Length * 2);
                foreach (byte b in hash) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }

        // 关窗前处理未回传修改：返回 true 表示可以关闭；返回 false 表示用户点了取消，窗口保持打开
        private bool FlushAndCleanupRemoteEditsBeforeClose()
        {
            List<RemoteEditSession> sessions;
            lock (_editSyncGate) sessions = _activeEdits.Values.ToList();
            if (sessions.Count == 0) return true;

            Func<RemoteEditSession, bool> isDirty = delegate (RemoteEditSession s)
            {
                if (!s.Ready || string.IsNullOrEmpty(s.LocalFile) || !File.Exists(s.LocalFile)) return false;
                try
                {
                    byte[] b;
                    using (var fs = new FileStream(s.LocalFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    using (var ms = new MemoryStream()) { fs.CopyTo(ms, 64 * 1024); b = ms.ToArray(); }
                    return !string.Equals(ComputeSha256Hex(b), s.LastSyncedHash, StringComparison.Ordinal);
                }
                catch { return true; } // 读不出来宁可提示确认也不悄悄丢
            };

            List<RemoteEditSession> dirty = sessions.Where(isDirty).ToList();
            var keepDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (dirty.Count > 0)
            {
                var choice = MessageBox.Show(Window.GetWindow(this),
                    string.Format(Strings.SshEditUnsyncedCloseFormat, dirty.Count),
                    Strings.Tip, MessageBoxButton.YesNoCancel, MessageBoxImage.Warning);

                if (choice == MessageBoxResult.Cancel) return false; // 还没停监听、没删文件，现场原样保留

                if (choice == MessageBoxResult.Yes)
                {
                    foreach (var s in sessions) s.SuppressAutoSync = true;
                    foreach (var s in dirty)
                    {
                        try { s.DebounceTimer.Change(System.Threading.Timeout.Infinite, System.Threading.Timeout.Infinite); } catch { }
                        // 在后台线程执行 SFTP 上传，UI 只等结果（SyncLatestContentOnceAsync 内部不阻塞 Dispatcher）
                        try { Task.Run(() => TrySyncSessionAsync(s, true, false)).GetAwaiter().GetResult(); } catch { }
                    }
                    List<RemoteEditSession> stillDirty = dirty.Where(isDirty).ToList();
                    if (stillDirty.Count > 0)
                    {
                        string paths = string.Join("\r\n", stillDirty.Select(s => s.LocalDir));
                        MessageBox.Show(Window.GetWindow(this), string.Format(Strings.SshEditKeptLocalFormat, paths),
                            Strings.Tip, MessageBoxButton.OK, MessageBoxImage.Warning);
                        foreach (var s in stillDirty) keepDirs.Add(s.LocalDir); // 回传失败的不删本地目录，绝不丢用户修改
                    }
                }
                // choice == No：用户明确放弃未回传修改，下面统一清理临时目录
            }

            foreach (var s in sessions)
                StopEditSession(s, !keepDirs.Contains(s.LocalDir ?? ""));
            return true;
        }

        private void StopEditSession(RemoteEditSession sess, bool deleteLocalDir)
        {
            sess.Closed = true;
            try { if (sess.DebounceTimer != null) sess.DebounceTimer.Dispose(); } catch { }
            try
            {
                if (sess.Watcher != null)
                {
                    sess.Watcher.EnableRaisingEvents = false;
                    sess.Watcher.Dispose();
                }
            }
            catch { }

            lock (_editSyncGate) _activeEdits.Remove(sess.RemotePath);
            if (deleteLocalDir && !string.IsNullOrEmpty(sess.LocalDir))
            {
                try { if (Directory.Exists(sess.LocalDir)) Directory.Delete(sess.LocalDir, true); } catch { }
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
        /// 【二、拖拽下载：远程文件 -> 桌面/任意资源管理器文件夹（方案A/B预下载与就绪卡片已彻底弃用）】
        ///   所有大小的文件统一走“1KB 探针定位落点 + 直接下载到目标文件夹”：按下左键只记录起点不下载；
        ///   1. PreviewMouseMove 位移超过系统阈值才发起 1KB 探针的 DragDrop.DoDragDrop，拖到无效处/Esc 取消则不下载；
        ///   2. 资源管理器接住探针落盘后，后台定位探针所在目录（即用户松手的目标文件夹），核对暗号后【立刻删除探针】；
        ///   3. 直接把远端文件下载到该目标文件夹（先写临时后缀再改名），全程无悬浮就绪卡片、无预下载缓存残留。        /// </summary>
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


        }

        // 左键抬起（同时挂在整个 SftpPanel 根控件上，拖到列表外松手也能收到）：恢复单击单选并清空按住行记录（纯清理，不触发网络/下载）
        private void FileListBox_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (_preserveSelectionOnMouseUp && _dragEntry != null)
            {
                FileListBox.SelectedItems.Clear();
                FileListBox.SelectedItems.Add(_dragEntry);
            }
            _preserveSelectionOnMouseUp = false;
            _dragEntry = null;
        }

        // 按住移动：位移超过系统拖拽阈值才认定用户真的要拖出（普通单击/双击不触发任何下载），随后统一走 1KB 探针拖拽
        private void FileListBox_PreviewMouseMove(object sender, MouseEventArgs e)
        {
            if (e.LeftButton != MouseButtonState.Pressed) return;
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
            if (chosen.Count == 0) return;
            // 所有大小的文件统一走 1KB 探针定位目标文件夹后直接下载，绝不预先下载、不弹就绪卡片
            Mouse.Capture(null);
            _ = RunProbeDragOutAsync(_targetItem, _currentPath, chosen);
        }

        // ==================== 拖拽下载（全尺寸统一）：1KB 探针定位落点 + 直接落盘下载 ====================

        /// <summary>
        /// 拖拽下载（所有大小文件统一、不预下载）：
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