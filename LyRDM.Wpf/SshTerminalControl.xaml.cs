using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Renci.SshNet;

namespace LyRDM.Wpf
{
    [DataContract]
    public class SshWebMessage
    {
        [DataMember(Name = "type")] public string Type { get; set; }
        [DataMember(Name = "data")] public string Data { get; set; }
        [DataMember(Name = "text")] public string Text { get; set; }
        [DataMember(Name = "cols")] public int Cols { get; set; }
        [DataMember(Name = "rows")] public int Rows { get; set; }
    }

    /// <summary>
    /// 单个 SSH 标签页内的 xterm.js 终端控件。
    /// 会话与数据传输逻辑移植自 SshDemo（DataReceived 推送 + MonitorSession 监测断开 + 反射同步 PTY 尺寸）。
    /// </summary>
    public partial class SshTerminalControl : UserControl
    {
        private static readonly DataContractJsonSerializer InboundJson = new DataContractJsonSerializer(typeof(SshWebMessage));
        private static readonly FieldInfo ShellDisposedField =
            typeof(ShellStream).GetField("_isDisposed", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo ShellChannelField =
            typeof(ShellStream).GetField("_channel", BindingFlags.Instance | BindingFlags.NonPublic);

        private readonly object _writeLock = new object();
        private readonly Queue<string> _pendingMessages = new Queue<string>();

        private ConfigModel.Items _item;
        private SshClient _client;
        private ShellStream _shell;
        private CancellationTokenSource _shellCts;
        private bool _webReady;
        private bool _webInitStarted;
        private bool _connecting;
        private int _cols = 120;
        private int _rows = 30;
        private bool _disconnecting;
        private bool _disposedControl;

        public SshTerminalControl()
        {
            InitializeComponent();
            Loaded += async (s, e) =>
            {
                if (!_webInitStarted)
                {
                    _webInitStarted = true;
                    await InitWebViewAsync();
                }
            };
        }

        public void StartSession(ConfigModel.Items item)
        {
            _item = item;
            _ = StartConnectAsync();
        }

        public void FocusTerminal()
        {
            if (TerminalView.CoreWebView2 != null)
                PostToPage(new { type = "focus" });
        }

        private void ReconnectBtn_Click(object sender, RoutedEventArgs e)
        {
            ReconnectBtn.Visibility = Visibility.Collapsed;
            _ = StartConnectAsync();
        }

        private async Task InitWebViewAsync()
        {
            try
            {
                var userDataDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "LyRDM", "WebView2Data");
                var env = await CoreWebView2Environment.CreateAsync(null, userDataDir);
                if (_disposedControl) return;
                await TerminalView.EnsureCoreWebView2Async(env);
                if (_disposedControl) return;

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
                WriteLocalTip($"\x1b[31m[WebView2 初始化失败] {ex.Message}\x1b[0m\r\n");
            }
        }

        private void PostToPage(object payload)
        {
            if (_disposedControl) return;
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
                    var msg = InboundJson.ReadObject(ms) as SshWebMessage;
                    if (msg?.Type == null) return;

                    switch (msg.Type)
                    {
                        case "ready":
                            _webReady = true;
                            if (msg.Cols > 0) _cols = msg.Cols;
                            if (msg.Rows > 0) _rows = msg.Rows;
                            while (_pendingMessages.Count > 0)
                            {
                                TerminalView.CoreWebView2?.PostWebMessageAsString(_pendingMessages.Dequeue());
                            }
                            if (_shell != null)
                            {
                                ResizeShellPty(_cols, _rows);
                                PostToPage(new { type = "focus" });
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
                    // 断开由 MonitorSession 统一处理
                }
            }
        }

        private void ResizeShellPty(int cols, int rows)
        {
            var shell = _shell;
            if (shell == null || cols <= 0 || rows <= 0) return;

            try
            {
                var channel = ShellChannelField?.GetValue(shell);
                var method = channel?.GetType().GetMethod("SendWindowChangeRequest");
                method?.Invoke(channel, new object[] { (uint)cols, (uint)rows, 0u, 0u });
            }
            catch
            {
                // 忽略非关键缩放失败
            }
        }

        private static void ParseAddress(string address, out string host, out int port)
        {
            host = (address ?? "").Trim();
            port = 22;
            var firstColon = host.IndexOf(':');
            var lastColon = host.LastIndexOf(':');
            if (firstColon > 0 && firstColon == lastColon)
            {
                var portText = host.Substring(lastColon + 1);
                int parsed;
                if (int.TryParse(portText, out parsed) && parsed > 0 && parsed <= 65535)
                {
                    port = parsed;
                    host = host.Substring(0, lastColon);
                }
            }
        }

        private async Task StartConnectAsync()
        {
            if (_connecting || _disposedControl || _item == null) return;

            string host; int port;
            ParseAddress(_item.address, out host, out port);
            var user = (_item.username ?? "").Trim();
            if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(user))
            {
                WriteLocalTip("\x1b[31m[配置错误] 主机或用户名不能为空。\x1b[0m\r\n");
                return;
            }

            bool useKey = string.Equals(_item.sshAuthType, "key", StringComparison.OrdinalIgnoreCase);
            var keyPath = (_item.sshKeyPath ?? "").Trim();
            if (useKey && (string.IsNullOrEmpty(keyPath) || !File.Exists(keyPath)))
            {
                WriteLocalTip($"\x1b[31m[配置错误] 私钥文件不存在：{keyPath}\x1b[0m\r\n");
                ReconnectBtn.Visibility = Visibility.Visible;
                return;
            }

            _connecting = true;
            Disconnect(false);
            ReconnectBtn.Visibility = Visibility.Collapsed;
            WriteLocalTip($"正在连接 {user}@{host}:{port}（{(useKey ? "私钥认证" : "密码认证")}）...\r\n");

            int cols = _cols, rows = _rows;
            try
            {
                var pwd = _item.password ?? "";
                var result = await Task.Run(() =>
                {
                    SshClient client;
                    if (useKey)
                    {
                        var keyFile = new PrivateKeyFile(keyPath);
                        client = new SshClient(host, port, user, keyFile);
                    }
                    else
                    {
                        client = new SshClient(host, port, user, pwd);
                    }
                    client.KeepAliveInterval = TimeSpan.FromSeconds(30);
                    client.Connect();
                    var shell = client.CreateShellStream("xterm-256color", (uint)cols, (uint)rows, 0, 0, 32768);
                    return new { Client = client, Shell = shell };
                });

                if (_disposedControl)
                {
                    try { result.Shell.Dispose(); } catch { }
                    try { result.Client.Dispose(); } catch { }
                    return;
                }

                _client = result.Client;
                _shell = result.Shell;
                _shellCts = new CancellationTokenSource();
                _disconnecting = false;

                var token = _shellCts.Token;
                var shellRef = result.Shell;
                var clientRef = result.Client;

                // SSH.NET 2023 的 ShellStream.Read() 是非阻塞读取，队列空返回 0 不代表 EOF；
                // 必须使用 DataReceived 事件推送原始字节，并用后台循环监测连接存活。
                shellRef.DataReceived += (s, ev) =>
                {
                    if (ev?.Data != null && ev.Data.Length > 0)
                        WriteRawToTerminal(ev.Data);
                };
                _ = Task.Run(() => MonitorSession(clientRef, shellRef, token));

                ResizeShellPty(_cols, _rows);
                PostToPage(new { type = "focus" });
            }
            catch (Exception ex)
            {
                if (!_disposedControl)
                {
                    WriteLocalTip($"\x1b[31m[连接失败] {ex.Message}\x1b[0m\r\n");
                    ReconnectBtn.Visibility = Visibility.Visible;
                }
            }
            finally
            {
                _connecting = false;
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
                        if (ReferenceEquals(_shell, shell) && !_disconnecting && !_disposedControl)
                        {
                            Disconnect(true);
                        }
                    }));
                    return;
                }

                Thread.Sleep(200);
            }
        }

        public void DisposeSession()
        {
            _disposedControl = true;
            Disconnect(false);
            try { TerminalView.Dispose(); } catch { }
        }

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

            if (!_disposedControl)
            {
                ReconnectBtn.Visibility = showNotice ? Visibility.Visible : Visibility.Collapsed;
                if (showNotice && (shell != null || client != null))
                    WriteLocalTip("\r\n\x1b[90m[会话已断开]\x1b[0m\r\n");
            }
        }
    }
}
