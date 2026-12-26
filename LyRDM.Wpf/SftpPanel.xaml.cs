using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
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
    }

    /// <summary>
    /// 右侧文件传输抽屉：远程目录浏览已接入真实 SFTP（独立 SftpClient，按标签记忆浏览目录）；
    /// 上传/下载传输逻辑在下一阶段接入。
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

        public void DisposePanel()
        {
            if (_isClosing) return;
            _isClosing = true;
            _loadVersion++;            foreach (var t in _transferTasks.ToList()) t.Cancel();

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
            var result = new List<SftpTransferTask>();
            if (item == null || string.IsNullOrWhiteSpace(remoteDir) || localFiles == null) return result;

            foreach (var local in localFiles)
            {
                if (string.IsNullOrWhiteSpace(local) || !File.Exists(local)) continue;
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
                _ = Task.Run(() => RunTransferTaskGuarded(captured));
            }
            return result;
        }

        public SftpTransferTask StartDownloadTask(string remoteName, string remotePath, string localSavePath, ConfigModel.Items item)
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
            const int chunkSize = 64 * 1024;

            try
            {
                sftp = CreateStandaloneSftpClient(task.OwnerItem);
                sftp.Connect();
                byte[] buffer = new byte[chunkSize];

                if (task.IsUpload)
                {
                    long total = new FileInfo(task.LocalPath).Length;
                    using (var src = File.OpenRead(task.LocalPath))
                    using (var dst = sftp.Open(task.RemotePath, FileMode.Create, FileAccess.Write))
                    {
                        long done = 0;
                        var state = new TransferProgressState();
                        int read;
                        while ((read = src.Read(buffer, 0, chunkSize)) > 0)
                        {
                            token.ThrowIfCancellationRequested();
                            dst.Write(buffer, 0, read);
                            done += read;
                            ReportProgress(task, state, done, total);
                        }
                    }
                }
                else
                {
                    long total = sftp.Get(task.RemotePath).Length;
                    using (var src = sftp.OpenRead(task.RemotePath))
                    using (var dst = File.Create(task.LocalPath))
                    {
                        long done = 0;
                        var state = new TransferProgressState();
                        int read;
                        while ((read = src.Read(buffer, 0, chunkSize)) > 0)
                        {
                            token.ThrowIfCancellationRequested();
                            dst.Write(buffer, 0, read);
                            done += read;
                            ReportProgress(task, state, done, total);
                        }
                    }
                }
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
                if (!isCanceled && errorMsg == null && task.IsUpload && !_isClosing &&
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
                    string msg = ex.Message;
                    bool canceled = task.Token.IsCancellationRequested;
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        task.AccentBrush = canceled ? MutedBrush : ErrorBrush;
                        task.StatusText = canceled ? Strings.SshTransferStateCanceled : string.Format(Strings.SshTransferStateFailedFormat, msg);
                        task.CanCancel = false;
                    }));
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

        private static PrivateKeyFile CreatePrivateKeyFile(ConfigModel.Items item)
        {
            var keyPath = (item.sshKeyPath ?? "").Trim();
            var cipher = item.sshKeyPass ?? "";
            var keyPass = SecretProtector.Unprotect(cipher);
            if (!string.IsNullOrEmpty(cipher) && string.IsNullOrEmpty(keyPass))
                throw new InvalidOperationException(Strings.SshMsgKeyPassDecryptFail);
            return string.IsNullOrEmpty(keyPass)
                ? new PrivateKeyFile(keyPath)
                : new PrivateKeyFile(keyPath, keyPass);
        }

        private static SftpClient CreateStandaloneSftpClient(ConfigModel.Items item)
        {
            string host; int port;
            SshTerminalControl.ParseAddress(item.address, out host, out port);
            string user = (item.username ?? "").Trim();
            SftpClient client;
            if (string.Equals(item.sshAuthType, "key", StringComparison.OrdinalIgnoreCase))
                client = new SftpClient(host, port, user, CreatePrivateKeyFile(item));
            else
                client = new SftpClient(host, port, user, item.password ?? "");
            client.HostKeyReceived += (s, ev) => 
            HostKeyManager.Handle(host, port, ev);
            client.KeepAliveInterval = TimeSpan.FromSeconds(30);
            return client;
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
            string host; int port;
            SshTerminalControl.ParseAddress(item.address, out host, out port);
            string user = (item.username ?? "").Trim();

            SftpClient client;
            if (string.Equals(item.sshAuthType, "key", StringComparison.OrdinalIgnoreCase))
            {
                client = new SftpClient(host, port, user, CreatePrivateKeyFile(item));
            }
            else
            {
                client = new SftpClient(host, port, user, item.password ?? "");
            }

            client.HostKeyReceived += (s, ev) => HostKeyManager.Handle(host, port, ev);
            client.KeepAliveInterval = TimeSpan.FromSeconds(30);
            client.Connect();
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
                    Title = "📁  ..", SizeText = "--", ModifiedText = "--"
                });
            }

            foreach (var f in raw.Where(f => f.Name != "." && f.Name != ".." && f.IsDirectory)
                                 .OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase))
            {
                list.Add(new SftpFileEntry
                {
                    Name = f.Name, IsDirectory = true, IsParent = false,
                    Title = "📁  " + f.Name, SizeText = "--",
                    ModifiedText = f.LastWriteTime.ToString("MM-dd HH:mm")
                });
            }

            foreach (var f in raw.Where(f => f.Name != "." && f.Name != ".." && !f.IsDirectory)
                                 .OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase))
            {
                list.Add(new SftpFileEntry
                {
                    Name = f.Name, IsDirectory = false, IsParent = false,
                    Title = "📄  " + f.Name, SizeText = FormatSize(f.Length),
                    ModifiedText = f.LastWriteTime.ToString("MM-dd HH:mm")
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