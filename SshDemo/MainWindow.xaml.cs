using System;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Renci.SshNet;

namespace SshDemo
{
    public partial class MainWindow : Window
    {
        private static readonly Regex AnsiSgr = new Regex(@"\x1b\[([0-9;]*)m", RegexOptions.Compiled);

        private SshClient _client;

        public MainWindow()
        {
            InitializeComponent();
            Closed += (s, e) => Disconnect();
        }

        private void SetStatus(string text, Brush color = null)
        {
            StatusText.Text = text;
            StatusText.Foreground = color ?? new SolidColorBrush(Color.FromRgb(0x6B, 0x72, 0x80));
        }

        private static readonly Brush DefaultFore = new SolidColorBrush(Color.FromRgb(0xE5, 0xE7, 0xEB));

        private void AppendLine(string text, Brush color = null)
        {
            AppendSegment(text + "\n", color ?? DefaultFore);
            OutputBox.ScrollToEnd();
        }

        private void AppendAnsi(string text, Brush defaultColor)
        {
            int last = 0;
            var current = defaultColor;
            foreach (Match m in AnsiSgr.Matches(text))
            {
                if (m.Index > last)
                    AppendSegment(text.Substring(last, m.Index - last), current);

                foreach (var code in m.Groups[1].Value.Split(';'))
                {
                    switch (code)
                    {
                        case "0": case "": current = defaultColor; break;
                        case "31": current = Brushes.Salmon; break;
                        case "32": current = Brushes.LightGreen; break;
                        case "33": current = Brushes.Khaki; break;
                        case "34": current = Brushes.LightSkyBlue; break;
                        case "35": current = Brushes.Plum; break;
                        case "36": current = Brushes.LightCyan; break;
                        case "37": current = Brushes.White; break;
                        case "90": current = Brushes.Gray; break;
                        case "91": current = Brushes.LightCoral; break;
                        case "92": current = Brushes.LimeGreen; break;
                        case "93": current = Brushes.LightYellow; break;
                        case "94": current = Brushes.DeepSkyBlue; break;
                        case "95": current = Brushes.Orchid; break;
                        case "96": current = Brushes.Aquamarine; break;
                        case "97": current = Brushes.White; break;
                    }
                }
                last = m.Index + m.Length;
            }
            if (last < text.Length)
                AppendSegment(text.Substring(last), current);
            OutputBox.AppendText("\n");
            OutputBox.ScrollToEnd();
        }

        private void AppendSegment(string segment, Brush color)
        {
            var end = OutputBox.Document.ContentEnd;
            var range = new System.Windows.Documents.TextRange(end, end);
            range.Text = segment;
            range.ApplyPropertyValue(System.Windows.Documents.TextElement.ForegroundProperty, color);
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
            if (!int.TryParse(portText, out int port))
                port = 22;

            Disconnect();
            ConnectBtn.IsEnabled = false;
            SetStatus("正在连接...", Brushes.DodgerBlue);

            try
            {
                var client = new SshClient(host, port, user, pwd) { KeepAliveInterval = TimeSpan.FromSeconds(30) };
                await Task.Run(() => client.Connect());
                _client = client;
                SetStatus($"已连接 {user}@{host}:{port}", Brushes.LimeGreen);
                ConnectBtn.IsEnabled = false;
                DisconnectBtn.IsEnabled = true;
                CmdBox.IsEnabled = true;
                RunBtn.IsEnabled = true;
                CmdBox.Focus();
            }
            catch (Exception ex)
            {
                SetStatus("连接失败", Brushes.Salmon);
                AppendLine("[连接失败] " + ex.Message, Brushes.Salmon);
                ConnectBtn.IsEnabled = true;
            }
        }

        private void DisconnectBtn_Click(object sender, RoutedEventArgs e) => Disconnect();

        private void Disconnect()
        {
            var client = _client;
            _client = null;
            if (client != null)
            {
                try { client.Disconnect(); } catch { }
                try { client.Dispose(); } catch { }
            }
            ConnectBtn.IsEnabled = true;
            DisconnectBtn.IsEnabled = false;
            CmdBox.IsEnabled = false;
            RunBtn.IsEnabled = false;
            SetStatus("未连接");
        }

        private void RunBtn_Click(object sender, RoutedEventArgs e) => RunCommand();

        private void CmdBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                RunCommand();
            }
        }

        private async void RunCommand()
        {
            var client = _client;
            var cmdText = CmdBox.Text.Trim();
            if (client == null || !client.IsConnected || string.IsNullOrWhiteSpace(cmdText)) return;

            CmdBox.Clear();
            AppendLine("$ " + cmdText, Brushes.LightSkyBlue);
            RunBtn.IsEnabled = false;

            try
            {
                var result = await Task.Run(() => client.RunCommand(cmdText));
                var defaultColor = new SolidColorBrush(Color.FromRgb(0xE5, 0xE7, 0xEB));
                if (!string.IsNullOrEmpty(result.Result)) AppendAnsi(result.Result, defaultColor);
                if (!string.IsNullOrEmpty(result.Error))
                    AppendAnsi(result.Error, new SolidColorBrush(Color.FromRgb(0xF8, 0x71, 0x71)));
                AppendLine($"[exit {result.ExitStatus}]", Brushes.Gray);
            }
            catch (Exception ex)
            {
                AppendLine("[执行失败] " + ex.Message, Brushes.Salmon);
                Disconnect();
            }
            finally
            {
                if (_client != null) RunBtn.IsEnabled = true;
            }
        }
    }
}
