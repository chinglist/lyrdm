using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using System.Windows.Forms.Integration;
using AxMSTSCLib;
using Microsoft.Win32;

namespace LyRDM.Wpf
{
    public partial class RdpWindow : Window
    {
        private readonly Dictionary<Guid, TabItem> _tabs = new Dictionary<Guid, TabItem>();
        private readonly Dictionary<Guid, AxMsRdpClient8NotSafeForScripting> _clients = new Dictionary<Guid, AxMsRdpClient8NotSafeForScripting>();
        private System.Windows.Forms.Screen _lastScreen;

        // Per-Monitor DPI Aware v2 上下文句柄（让 WPF 不再位图缩放该控件）
        private static readonly IntPtr DPI_PM_V2 = new IntPtr(-4);

        [DllImport("user32.dll")]
        private static extern IntPtr SetWindowDpiAwarenessContext(IntPtr hwnd, IntPtr dpiContext);

        public RdpWindow()
        {
            InitializeComponent();
            Closing += RdpWindow_Closing;
            LocationChanged += RdpWindow_LocationChanged;
            SourceInitialized += RdpWindow_SourceInitialized;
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
            var host = new WindowsFormsHost { Child = rdp };

            var tab = new TabItem();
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
            tab.Content = host;

            SessionTabs.Items.Add(tab);
            SessionTabs.SelectedItem = tab;
            _tabs[item.id] = tab;
            _clients[item.id] = rdp;

            // 等窗口/控件拿到句柄后再初始化并连接
            Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    rdp.CreateControl();
                    MakeControlDpiAware(rdp);   // 关键：避免 WPF 把它位图拉伸导致模糊
                    ConfigureAndConnect(rdp, item);
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"初始化远程桌面失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }), DispatcherPriority.Loaded);
        }

        /// <summary>
        /// 把 ActiveX 控件窗口设为 Per-Monitor DPI Aware，WPF 的 WindowsFormsHost 便不会再对其进行位图缩放。
        /// </summary>
        private void MakeControlDpiAware(AxMsRdpClient8NotSafeForScripting rdp)
        {
            try
            {
                if (rdp.Handle != IntPtr.Zero)
                    SetWindowDpiAwarenessContext(rdp.Handle, DPI_PM_V2);
            }
            catch { /* 部分系统/控件不支持时忽略，退化为原显示效果 */ }
        }

        private void ConfigureAndConnect(AxMsRdpClient8NotSafeForScripting rdp, ConfigModel.Items item)
        {
            var parts = (item.address ?? ":").Split(':');
            rdp.Server = parts.Length > 0 ? parts[0] : "";
            rdp.AdvancedSettings2.RDPPort = (parts.Length > 1 && int.TryParse(parts[1], out int p) && p > 0) ? p : 3389;
            rdp.UserName = item.un;
            rdp.AdvancedSettings2.ClearTextPassword = item.pwd;
            rdp.AdvancedSettings9.SmartSizing = true;
            rdp.AdvancedSettings9.EnableCredSspSupport = true;
            rdp.ColorDepth = 32;

            // 画质：强制局域网最高质量，避免 RDP 自动降质导致远程画面模糊
            dynamic adv = rdp.AdvancedSettings2;
            adv.ConnectionType = 7;          // LAN：自动开启字体平滑/桌面合成/全窗口拖拽
            adv.PerformanceFlags = 0;        // 不关闭任何体验特性（壁纸/动画/合成等）

            // 连接前把桌面分辨率设为当前屏幕物理像素，防止被锁成小尺寸
            var screen = System.Windows.Forms.Screen.FromHandle(new WindowInteropHelper(this).Handle);
            rdp.DesktopWidth = screen.Bounds.Width;
            rdp.DesktopHeight = screen.Bounds.Height;

            rdp.ConnectingText = $"正在连接[{item.name}]，请稍等...";
            rdp.DisconnectedText = $"[{item.name}]，已断开连接";
            rdp.Connect();
        }

        #region 跨屏 / DPI 变化自动适配分辨率

        private void RdpWindow_SourceInitialized(object sender, EventArgs e)
        {
            var hwndSource = HwndSource.FromVisual(this) as HwndSource;
            hwndSource?.AddHook(WndProc);
            _lastScreen = System.Windows.Forms.Screen.FromHandle(new WindowInteropHelper(this).Handle);
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            const int WM_DPICHANGED = 0x02E0;
            if (msg == WM_DPICHANGED) UpdateResolutionForCurrentScreen();
            return IntPtr.Zero;
        }

        private void RdpWindow_LocationChanged(object sender, EventArgs e)
        {
            var screen = System.Windows.Forms.Screen.FromHandle(new WindowInteropHelper(this).Handle);
            if (_lastScreen == null || screen.DeviceName != _lastScreen.DeviceName)
            {
                _lastScreen = screen;
                UpdateResolutionForCurrentScreen();
            }
        }

        private void UpdateResolutionForCurrentScreen()
        {
            var screen = System.Windows.Forms.Screen.FromHandle(new WindowInteropHelper(this).Handle);
            int w = screen.Bounds.Width;
            int h = screen.Bounds.Height;

            foreach (var rdp in _clients.Values)
            {
                if (rdp.Connected != 2) continue;
                // RDP 8.1+ 动态改分辨率，无需断开重连
                try
                {
                    dynamic ocx = rdp.GetOcx();
                    ocx.UpdateSessionDisplaySettings((uint)w, (uint)h, (uint)w, (uint)h, 0u, 0u, 0u);
                }
                catch { /* 远端不支持时忽略，窗口仍按比例缩放显示 */ }
                try { rdp.DesktopWidth = w; rdp.DesktopHeight = h; } catch { }
            }
        }

        #endregion

        private void CloseSession(Guid id)
        {
            if (!_clients.TryGetValue(id, out var rdp)) return;
            try { if (rdp.Connected == 2) rdp.Disconnect(); } catch { }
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
                try { if (rdp.Connected == 2) rdp.Disconnect(); } catch { }
            }
            _clients.Clear();
            _tabs.Clear();
        }

        private void RestoreBtn_Click(object sender, RoutedEventArgs e)
        {
            if (WindowState == WindowState.Maximized)
            {
                WindowState = WindowState.Normal;
                RestoreBtn.Content = "全屏";
            }
            else
            {
                WindowState = WindowState.Maximized;
                RestoreBtn.Content = "退出全屏";
            }
        }

        private void CloseBtn_Click(object sender, RoutedEventArgs e) => this.Close();

        private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            // 点在按钮上不触发拖拽
            var src = e.OriginalSource as DependencyObject;
            while (src != null && !(src is Button))
                src = VisualTreeHelper.GetParent(src);
            if (src is Button) return;

            if (WindowState == WindowState.Maximized)
                WindowState = WindowState.Normal;
            this.DragMove();
        }
    }
}
