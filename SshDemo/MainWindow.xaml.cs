using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Renci.SshNet;

namespace SshDemo
{
    [DataContract]
    public class WebMessage
    {
        [DataMember(Name = "type")] public string Type { get; set; }
        [DataMember(Name = "data")] public string Data { get; set; }
        [DataMember(Name = "text")] public string Text { get; set; }
        [DataMember(Name = "cols")] public int Cols { get; set; }
        [DataMember(Name = "rows")] public int Rows { get; set; }
    }

    [DataContract]
    public class SavedProfile
    {
        [DataMember] public string Host { get; set; }
        [DataMember] public int Port { get; set; }
        [DataMember] public string User { get; set; }
        [DataMember] public int AuthType { get; set; }
        [DataMember] public string KeyPath { get; set; }
        [DataMember] public string EncryptedPassword { get; set; }
        [DataMember] public string EncryptedKeyPass { get; set; }
        [DataMember] public bool AutoConnect { get; set; }
    }

    public partial class MainWindow : Window
    {
        private static readonly DataContractJsonSerializer InboundJson = new DataContractJsonSerializer(typeof(WebMessage));
        private static readonly FieldInfo ShellDisposedField =
            typeof(ShellStream).GetField("_isDisposed", BindingFlags.Instance | BindingFlags.NonPublic);
        private readonly object _writeLock = new object();
        private readonly Queue<string> _pendingMessages = new Queue<string>();

        private SshClient _client;
        private ShellStream _shell;
        private CancellationTokenSource _shellCts;
        private bool _webReady;
        private int _cols = 120;
        private int _rows = 30;
        private bool _disconnecting;

        public MainWindow()
        {
            InitializeComponent();
            AuthTypeBox.SelectedIndex = 0;
            AuthTypeBox.SelectionChanged += (s, e) => UpdateAuthFields();
            Loaded += async (s, e) =>
            {
                await InitWebViewAsync();
                LoadProfile();
                if (AutoConnectBox.IsChecked == true && !string.IsNullOrWhiteSpace(UserBox.Text))
                    ConnectBtn_Click(null, null);
            };
            Closed += (s, e) =>
            {
                Disconnect(false);
                try { TerminalView.Dispose(); } catch { }
            };
        }

        private void UpdateAuthFields()
        {
            bool useKey = AuthTypeBox.SelectedIndex == 1;
            PwdBox.IsEnabled = !useKey;
            KeyPathBox.IsEnabled = useKey;
            BrowseKeyBtn.IsEnabled = useKey;
            KeyPassBox.IsEnabled = useKey;
        }

        private void BrowseKeyBtn_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "选择 SSH 私钥文件",
                Filter = "私钥文件 (*.pem;*.key;id_rsa;id_ed25519)|*.pem;*.key;id_rsa;id_ed25519|所有文件 (*.*)|*.*",
                CheckFileExists = true
            };
            if (dlg.ShowDialog(this) == true)
                KeyPathBox.Text = dlg.FileName;
        }

        private static string ProfileFilePath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "SshDemo", "profile.json");

        // Windows DPAPI：用当前 Windows 账户的密钥加密，换电脑或换 Windows 账户无法解密
        private static string ProtectText(string plain)
        {
            if (string.IsNullOrEmpty(plain)) return "";
            var bytes = ProtectedData.Protect(Encoding.UTF8.GetBytes(plain), null, DataProtectionScope.CurrentUser);
            return Convert.ToBase64String(bytes);
        }

        private static string UnprotectText(string encrypted)
        {
            if (string.IsNullOrEmpty(encrypted)) return "";
            try
            {
                var bytes = ProtectedData.Unprotect(Convert.FromBase64String(encrypted), null, DataProtectionScope.CurrentUser);
                return Encoding.UTF8.GetString(bytes);
            }
            catch { return ""; }
        }

        private void SaveProfile()
        {
            try
            {
                var dir = Path.GetDirectoryName(ProfileFilePath);
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);

                int port;
                if (!int.TryParse(PortBox.Text.Trim(), out port)) port = 22;

                var profile = new SavedProfile
                {
                    Host = HostBox.Text.Trim(),
                    Port = port,
                    User = UserBox.Text.Trim(),
                    AuthType = AuthTypeBox.SelectedIndex,
                    KeyPath = KeyPathBox.Text.Trim(),
                    EncryptedPassword = ProtectText(PwdBox.Password),
                    EncryptedKeyPass = ProtectText(KeyPassBox.Password),
                    AutoConnect = AutoConnectBox.IsChecked == true
                };

                using (var fs = File.Create(ProfileFilePath))
                {
                    new DataContractJsonSerializer(typeof(SavedProfile)).WriteObject(fs, profile);
                }
            }
            catch (Exception ex)
            {
                WriteLocalTip($"\x1b[33m[保存连接配置失败] {ex.Message}\x1b[0m\r\n");
            }
        }

        private void LoadProfile()
        {
            try
            {
                if (!File.Exists(ProfileFilePath))
                {
                    UpdateAuthFields();
                    return;
                }

                SavedProfile p;
                using (var fs = File.OpenRead(ProfileFilePath))
                {
                    p = (SavedProfile)new DataContractJsonSerializer(typeof(SavedProfile)).ReadObject(fs);
                }
                if (p == null) { UpdateAuthFields(); return; }

                HostBox.Text = p.Host ?? "";
                PortBox.Text = p.Port > 0 ? p.Port.ToString() : "22";
                UserBox.Text = p.User ?? "";
                PwdBox.Password = UnprotectText(p.EncryptedPassword);
                KeyPathBox.Text = p.KeyPath ?? "";
                KeyPassBox.Password = UnprotectText(p.EncryptedKeyPass);
                AuthTypeBox.SelectedIndex = (p.AuthType == 1) ? 1 : 0;
                AutoConnectBox.IsChecked = p.AutoConnect;
                UpdateAuthFields();
            }
            catch
            {
                UpdateAuthFields();
            }
        }

        private async Task InitWebViewAsync()
        {
            try
            {
                var userDataDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "SshDemo", "WebView2Data");
                var env = await CoreWebView2Environment.CreateAsync(null, userDataDir);
                await TerminalView.EnsureCoreWebView2Async(env);

                var settings = TerminalView.CoreWebView2.Settings;
                settings.AreBrowserAcceleratorKeysEnabled = false;
                settings.IsStatusBarEnabled = false;
                settings.AreDefaultContextMenusEnabled = false;

                TerminalView.CoreWebView2.WebMessageReceived += OnWebMessageReceived;

                var htmlPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Assets", "index.html");
                TerminalView.CoreWebView2.Navigate(new Uri(htmlPath).AbsoluteUri);
            }
            catch (Exception ex)
            {
                SetStatus("WebView2 初始化失败", Brushes.Salmon);
                MessageBox.Show("WebView2 初始化失败：\n" + ex.Message, "错误");
            }
        }

        private void SetStatus(string text, Brush color = null)
        {
            StatusText.Text = text;
            StatusText.Foreground = color ?? new SolidColorBrush(Color.FromRgb(0x6B, 0x72, 0x80));
        }

        private void PostToPage(object payload)
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(new Action(() => PostToPage(payload)));
                return;
            }

            string json;
            var typeProp = payload.GetType().GetProperty("type");
            var typeName = typeProp?.GetValue(payload) as string;
            if (typeName == "output")
            {
                var data = payload.GetType().GetProperty("data").GetValue(payload) as string;
                json = "{\"type\":\"output\",\"data\":\"" + data + "\"}";
            }
            else
            {
                json = "{\"type\":\"" + typeName + "\"}";
            }

            if (!_webReady || TerminalView.CoreWebView2 == null)
            {
                _pendingMessages.Enqueue(json);
                return;
            }

            try { TerminalView.CoreWebView2.PostWebMessageAsString(json); } catch { }
        }

        private void WriteRawToTerminal(byte[] bytes)
        {
            PostToPage(new { type = "output", data = Convert.ToBase64String(bytes) });
        }

        private void WriteLocalTip(string text)
        {
            WriteRawToTerminal(Encoding.UTF8.GetBytes(text));
        }

        private void OnWebMessageReceived(object sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            try
            {
                using (var ms = new MemoryStream(Encoding.UTF8.GetBytes(e.TryGetWebMessageAsString())))
                {
                    var msg = InboundJson.ReadObject(ms) as WebMessage;
                    if (msg?.Type == null) return;

                    switch (msg.Type)
                    {
                        case "ready":
                            _webReady = true;
                            if (msg.Cols > 0) _cols = msg.Cols;
                            if (msg.Rows > 0) _rows = msg.Rows;
                            while (_pendingMessages.Count > 0)
                            {
                                TerminalView.CoreWebView2.PostWebMessageAsString(_pendingMessages.Dequeue());
                            }
                            break;

                        case "data":
                            if (!string.IsNullOrEmpty(msg.Data))
                                WriteToShell(Convert.FromBase64String(msg.Data));
                            break;

                        case "resize":
                            _cols = msg.Cols;
                            _rows = msg.Rows;
                            ResizeShellPty(_cols, _rows);
                            break;

                        case "copy":
                            if (!string.IsNullOrEmpty(msg.Text))
                                Clipboard.SetText(msg.Text);
                            break;

                        case "paste":
                            if (Clipboard.ContainsText())
                                WriteToShell(Encoding.UTF8.GetBytes(Clipboard.GetText()));
                            break;
                    }
                }
            }
            catch (Exception ex)
            {
                WriteLocalTip("\r\n\x1b[33m[消息处理异常] " + ex.Message + "\x1b[0m\r\n");
            }
        }

        private void WriteToShell(byte[] data)
        {
            lock (_writeLock)
            {
                var shell = _shell;
                if (shell == null) return;
                try
                {
                    shell.Write(data, 0, data.Length);
                    shell.Flush();
                }
                catch
                {
                    // 连接断开时由读循环统一处理断开逻辑
                }
            }
        }

        // SSH.NET 2023.0.0 的 ShellStream 未公开 resize 方法，通过底层 _channel 发送 window-change 请求
        private void ResizeShellPty(int cols, int rows)
        {
            var shell = _shell;
            if (shell == null || cols <= 0 || rows <= 0) return;

            try
            {
                var field = typeof(ShellStream).GetField("_channel", BindingFlags.Instance | BindingFlags.NonPublic);
                var channel = field?.GetValue(shell);
                var method = channel?.GetType().GetMethod("SendWindowChangeRequest");
                method?.Invoke(channel, new object[] { (uint)cols, (uint)rows, 0u, 0u });
            }
            catch
            {
                // 忽略非关键缩放失败
            }
        }

        private async void ConnectBtn_Click(object sender, RoutedEventArgs e)
        {
            var host = HostBox.Text.Trim();
            var portText = PortBox.Text.Trim();
            var user = UserBox.Text.Trim();
            var pwd = PwdBox.Password;

            if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(user))
            {
                MessageBox.Show("请填写主机和用户名。", "提示");
                return;
            }
            if (!int.TryParse(portText, out int port)) port = 22;

            bool useKey = AuthTypeBox.SelectedIndex == 1;
            var keyPath = KeyPathBox.Text.Trim();
            var keyPass = KeyPassBox.Password;
            if (useKey && (string.IsNullOrEmpty(keyPath) || !File.Exists(keyPath)))
            {
                MessageBox.Show("请选择有效的私钥文件路径。", "提示");
                return;
            }

            Disconnect(false);
            ConnectBtn.IsEnabled = false;
            SetStatus("正在连接...", Brushes.DodgerBlue);

            int cols = _cols, rows = _rows;
            try
            {
                var result = await Task.Run(() =>
                {
                    SshClient client;
                    if (useKey)
                    {
                        var keyFile = string.IsNullOrEmpty(keyPass)
                            ? new PrivateKeyFile(keyPath)
                            : new PrivateKeyFile(keyPath, keyPass);
                        client = new SshClient(host, port, user, keyFile);
                    }
                    else
                    {
                        client = new SshClient(host, port, user, pwd);
                    }
                    client.KeepAliveInterval = TimeSpan.FromSeconds(30);
                    client.Connect();
                    // 伪终端声明 xterm-256color，支持完整颜色、vim/top 全屏交互
                    var shell = client.CreateShellStream("xterm-256color", (uint)cols, (uint)rows, 0, 0, 32768);
                    return new { Client = client, Shell = shell };
                });

                _client = result.Client;
                _shell = result.Shell;
                _shellCts = new CancellationTokenSource();
                _disconnecting = false;

                SetStatus($"已连接 {user}@{host}:{port}（{(useKey ? "私钥认证" : "密码认证")}）", Brushes.LimeGreen);
                SaveProfile();
                ConnectBtn.IsEnabled = false;
                DisconnectBtn.IsEnabled = true;
                CmdBox.IsEnabled = true;
                RunBtn.IsEnabled = true;

                WriteLocalTip($"已连接 {user}@{host}:{port}，可直接在此输入命令（Ctrl+Shift+C 复制，右键粘贴）\r\n");

                var token = _shellCts.Token;
                var shellRef = result.Shell;
                var clientRef = result.Client;

                // ShellStream.Read 是非阻塞读取（队列空时立即返回 0），
                // 不能直接拿返回值 0 当 EOF，否则欢迎信息读完就会被误判为断开。
                // 改用官方 DataReceived 事件接收原始字节。
                shellRef.DataReceived += (s, ev) =>
                {
                    if (ev?.Data != null && ev.Data.Length > 0)
                        WriteRawToTerminal(ev.Data);
                };
                _ = Task.Run(() => MonitorSession(clientRef, shellRef, token));

                ResizeShellPty(cols, rows);
                PostToPage(new { type = "focus" });
            }
            catch (Exception ex)
            {
                SetStatus("连接失败", Brushes.Salmon);
                WriteLocalTip($"\x1b[31m[连接失败] {ex.Message}\x1b[0m\r\n");
                ConnectBtn.IsEnabled = true;
            }
        }

        private void MonitorSession(SshClient client, ShellStream shell, CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                bool alive;
                try
                {
                    bool isDisposed = ShellDisposedField != null &&
                        (bool)ShellDisposedField.GetValue(shell);
                    alive = !isDisposed && client.IsConnected;
                }
                catch
                {
                    alive = false;
                }

                if (!alive)
                {
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (ReferenceEquals(_shell, shell) && !_disconnecting)
                        {
                            Disconnect(true);
                        }
                    }));
                    return;
                }

                Thread.Sleep(200);
            }
        }

        private void DisconnectBtn_Click(object sender, RoutedEventArgs e) => Disconnect(true);

        private void Disconnect(bool showNotice)
        {
            _disconnecting = true;
            var client = _client;
            var shell = _shell;
            var cts = _shellCts;

            _client = null;
            _shell = null;
            _shellCts = null;

            try { cts?.Cancel(); } catch { }
            try { shell?.Close(); } catch { }
            try { shell?.Dispose(); } catch { }
            if (client != null)
            {
                Task.Run(() =>
                {
                    try { client.Disconnect(); } catch { }
                    try { client.Dispose(); } catch { }
                });
            }

            ConnectBtn.IsEnabled = true;
            DisconnectBtn.IsEnabled = false;
            CmdBox.IsEnabled = false;
            RunBtn.IsEnabled = false;
            SetStatus("未连接");

            if (showNotice && (shell != null || client != null))
                WriteLocalTip("\r\n\x1b[90m[会话已断开]\x1b[0m\r\n");
        }

        private void RunBtn_Click(object sender, RoutedEventArgs e) => SendLine();

        private void CmdBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                SendLine();
            }
        }

        private void SendLine()
        {
            var cmdText = CmdBox.Text;
            if (string.IsNullOrEmpty(cmdText) || _shell == null) return;

            CmdBox.Clear();
            WriteToShell(Encoding.UTF8.GetBytes(cmdText + "\r"));
            PostToPage(new { type = "focus" });
        }
    }
}
