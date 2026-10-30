using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using System.Windows.Forms.Integration;
using AxMSTSCLib;

namespace LyRDM.Wpf
{
    public partial class RdpWindow : Window
    {
        private readonly Dictionary<Guid, TabItem> _tabs = new Dictionary<Guid, TabItem>();
        private readonly Dictionary<Guid, AxMsRdpClient8NotSafeForScripting> _clients = new Dictionary<Guid, AxMsRdpClient8NotSafeForScripting>();

        public RdpWindow()
        {
            InitializeComponent();
            Closing += RdpWindow_Closing;
        }

        public void Connect(ConfigModel.Items item)
        {
            if (item == null) return;

            if (_tabs.ContainsKey(item.id))
            {
                SessionTabs.SelectedItem = _tabs[item.id];
                return;
            }

            var rdp = new AxMsRdpClient8NotSafeForScripting();
            var tab = new TabItem();

            // 标签头部：名称 + 关闭按钮
            var header = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(2, 0, 2, 0) };
            var nameTb = new TextBlock
            {
                Text = item.name,
                FontSize = 13,
                Foreground = new SolidColorBrush(Color.FromRgb(0x1F, 0x29, 0x37)),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 10, 0),
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 180
            };
            var closeBtn = new Button
            {
                Content = "✕",
                Width = 20,
                Height = 20,
                FontSize = 11,
                Cursor = System.Windows.Input.Cursors.Hand,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Foreground = new SolidColorBrush(Color.FromRgb(0x6B, 0x72, 0x80))
            };
            closeBtn.Click += (s, e) => CloseSession(item.id);
            header.Children.Add(nameTb);
            header.Children.Add(closeBtn);
            tab.Header = header;

            var host = new WindowsFormsHost();
            host.Child = rdp;
            tab.Content = host;

            SessionTabs.Items.Add(tab);
            SessionTabs.SelectedItem = tab;
            _tabs[item.id] = tab;
            _clients[item.id] = rdp;

            // 等待窗口加载完成、控件获得句柄后再初始化并连接
            Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    rdp.CreateControl();
                    ConfigureAndConnect(rdp, item);
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"初始化远程桌面失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }), DispatcherPriority.Loaded);
        }

        private void ConfigureAndConnect(AxMsRdpClient8NotSafeForScripting rdp, ConfigModel.Items item)
        {
            var parts = (item.address ?? ":").Split(':');
            rdp.Server = parts.Length > 0 ? parts[0] : "";
            rdp.AdvancedSettings2.RDPPort = (parts.Length > 1 && !string.IsNullOrWhiteSpace(parts[1]) && int.TryParse(parts[1], out int p)) ? p : 3389;
            rdp.UserName = item.un;
            rdp.AdvancedSettings2.ClearTextPassword = item.pwd;
            rdp.AdvancedSettings9.SmartSizing = true;
            rdp.AdvancedSettings9.EnableCredSspSupport = true;
            rdp.ConnectingText = $"正在连接[{item.name}]，请稍等...";
            rdp.DisconnectedText = $"[{item.name}]，已断开连接";
            rdp.Connect();
        }

        private void CloseSession(Guid id)
        {
            if (!_clients.TryGetValue(id, out var rdp)) return;
            try
            {
                if (rdp.Connected == 2)
                {
                    rdp.Disconnect();
                }
            }
            catch { }
            _clients.Remove(id);
            if (_tabs.TryGetValue(id, out var tab))
            {
                SessionTabs.Items.Remove(tab);
                _tabs.Remove(id);
            }
        }

        private void RdpWindow_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            foreach (var rdp in _clients.Values)
            {
                try
                {
                    if (rdp.Connected == 2) rdp.Disconnect();
                }
                catch { }
            }
            _clients.Clear();
            _tabs.Clear();
        }
    }
}
