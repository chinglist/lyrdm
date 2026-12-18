using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using System.Windows.Forms.Integration;
using AxMSTSCLib;

namespace LyRDM.Wpf
{
    public partial class RdpWindow : Window
    {
        private readonly Dictionary<Guid, TabItem> _tabs = new Dictionary<Guid, TabItem>();
        private readonly Dictionary<Guid, AxMsRdpClient8NotSafeForScripting> _clients = new Dictionary<Guid, AxMsRdpClient8NotSafeForScripting>();
        private readonly Dictionary<Guid, ConfigModel.Items> _items = new Dictionary<Guid, ConfigModel.Items>();
        private readonly Dictionary<Guid, SessionPopoutWindow> _popouts = new Dictionary<Guid, SessionPopoutWindow>();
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

            AddTabFor(item, host);
            _clients[item.id] = rdp;
            _items[item.id] = item;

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
                    CloseSession(item.id);   // 失败时移除残留的空标签页
                    MessageBox.Show($"初始化远程桌面失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }), DispatcherPriority.Loaded);
        }

        #region 标签页 / 独立窗口管理

        private void AddTabFor(ConfigModel.Items item, WindowsFormsHost host)
        {
            var tab = new TabItem { Tag = item.id };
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
        }

        private void PopOutSession(Guid id)
        {
            if (!_tabs.TryGetValue(id, out var tab)) return;
            if (!_clients.TryGetValue(id, out var rdp)) return;
            if (!(tab.Content is WindowsFormsHost host)) return;

            // 从标签页摘下控件，放入独立窗口（连接不中断）
            tab.Content = null;
            SessionTabs.Items.Remove(tab);
            _tabs.Remove(id);

            _items.TryGetValue(id, out var item);
            var pop = new SessionPopoutWindow(this, id, host, rdp, item);
            _popouts[id] = pop;
            pop.Show();
        }

        public void ReturnToTab(Guid id, WindowsFormsHost host)
        {
            if (!_items.TryGetValue(id, out var item)) return;
            AddTabFor(item, host);
            _popouts.Remove(id);
            if (_clients.TryGetValue(id, out var rdp)) MakeControlDpiAware(rdp);
        }

        private Guid? GetSelectedId()
        {
            if (SessionTabs.SelectedItem is TabItem t && t.Tag is Guid id) return id;
            return null;
        }

        private AxMsRdpClient8NotSafeForScripting GetSelectedRdp()
        {
            var id = GetSelectedId();
            return id.HasValue && _clients.TryGetValue(id.Value, out var r) ? r : null;
        }

        private void ToggleFullScreen(AxMsRdpClient8NotSafeForScripting rdp)
        {
            try { ((dynamic)rdp).FullScreen = !((dynamic)rdp).FullScreen; }
            catch { WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized; }
        }

        private void Menu_IndependentWindow(object sender, RoutedEventArgs e)
        {
            var id = GetSelectedId();
            HideMenu();
            if (id != null) PopOutSession(id.Value);
        }

        private void Menu_FullScreen(object sender, RoutedEventArgs e)
        {
            HideMenu();
            var rdp = GetSelectedRdp();
            if (rdp != null) ToggleFullScreen(rdp);
        }

        private void Menu_ReturnToTab(object sender, RoutedEventArgs e)
        {
            HideMenu();
            foreach (var id in _popouts.Keys.ToList())
                _popouts[id]?.ReturnToOwner();
        }

        #endregion

        /// <summary>
        /// 把 ActiveX 控件窗口设为 Per-Monitor DPI Aware，WPF 的 WindowsFormsHost 便不会再对其进行位图缩放。
        /// </summary>
        public void MakeControlDpiAware(AxMsRdpClient8NotSafeForScripting rdp)
        {
            try
            {
                if (rdp.Handle != IntPtr.Zero)
                    SetWindowDpiAwarenessContext(rdp.Handle, DPI_PM_V2);
            }
            catch { /* 部分系统/控件不支持时忽略，退化为原显示效果 */ }
        }

        #region 顶部悬浮菜单（鼠标移到会话顶端显示，移开隐藏）

        private bool _menuVisible;
        private bool _menuHover;

        private void SessionTabs_MouseMove(object sender, MouseEventArgs e)
        {
            var p = e.GetPosition(SessionTabs);
            if (p.Y <= 48 || _menuHover) ShowMenu();
            else HideMenu();
        }

        private void Grid_MouseLeave(object sender, MouseEventArgs e)
        {
            if (!_menuHover) HideMenu();
        }

        private void SessionMenu_MouseEnter(object sender, MouseEventArgs e) => _menuHover = true;

        private void SessionMenu_MouseLeave(object sender, MouseEventArgs e) => _menuHover = false;

        private void ShowMenu()
        {
            if (_menuVisible) return;
            _menuVisible = true;
            SessionMenu.Visibility = Visibility.Visible;
            SessionMenu.BeginAnimation(UIElement.OpacityProperty,
                new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(150)));
        }

        private void HideMenu()
        {
            if (!_menuVisible) return;
            _menuVisible = false;
            var anim = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(150));
            anim.Completed += (s, e2) => SessionMenu.Visibility = Visibility.Collapsed;
            SessionMenu.BeginAnimation(UIElement.OpacityProperty, anim);
        }

        #endregion

        private void ConfigureAndConnect(AxMsRdpClient8NotSafeForScripting rdp, ConfigModel.Items item)
        {
            var parts = (item.address ?? ":").Split(':');
            rdp.Server = parts.Length > 0 ? parts[0] : "";
            rdp.AdvancedSettings2.RDPPort = (parts.Length > 1 && int.TryParse(parts[1], out int p) && p > 0) ? p : 3389;
            rdp.UserName = item.username;
            rdp.AdvancedSettings2.ClearTextPassword = item.password;
            rdp.AdvancedSettings9.SmartSizing = true;
            rdp.AdvancedSettings9.EnableCredSspSupport = true;
            rdp.ColorDepth = 32;

            // 画质：尽可能开到最高；逐项单独尝试，老系统 RDP 控件不支持的属性直接跳过，不中断连接
            try { rdp.AdvancedSettings2.PerformanceFlags = 0; } catch { }  // 不关闭任何体验特性
            try { dynamic adv8 = rdp.AdvancedSettings8; adv8.ConnectionType = 6; }  // 6=LAN：字体平滑/桌面合成/全窗口拖拽
            catch { }  // 老版本控件无此属性，用默认连接类型

            // 连接前把桌面分辨率设为当前屏幕物理像素，防止被锁成小尺寸
            var screen = System.Windows.Forms.Screen.FromHandle(new WindowInteropHelper(this).Handle);
            rdp.DesktopWidth = screen.Bounds.Width;
            rdp.DesktopHeight = screen.Bounds.Height;

            // 让 Windows 键组合（Win、Alt+Tab 等）在会话有焦点时转发到远程，而不是被本地系统截获
            // 0=仅本地；1=会话有焦点即转发到远程；2=仅全屏时转发（默认值，正是窗口模式下 Win 键失效的原因）
            // 注意：KeyboardHookMode 在 SecuredSettings2 上，老的 SecuredSettings 接口没有该属性
            try { rdp.SecuredSettings2.KeyboardHookMode = 1; }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"设置 KeyboardHookMode 失败: {ex.Message}"); }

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

        public void CloseSession(Guid id)
        {
            if (_clients.TryGetValue(id, out var rdp))
            {
                try { if (rdp.Connected == 2) rdp.Disconnect(); } catch { }
                _clients.Remove(id);
            }
            _items.Remove(id);
            if (_tabs.TryGetValue(id, out var tab))
            {
                SessionTabs.Items.Remove(tab);
                _tabs.Remove(id);
            }
            if (_popouts.TryGetValue(id, out var pop))
            {
                _popouts.Remove(id);
                try { if (pop != null && pop.IsLoaded) pop.Close(); } catch { }
            }
        }

        private void RdpWindow_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            foreach (var rdp in _clients.Values)
            {
                try { if (rdp.Connected == 2) rdp.Disconnect(); } catch { }
            }
            foreach (var pop in _popouts.Values)
            {
                try { pop.Close(); } catch { }
            }
            _clients.Clear();
            _tabs.Clear();
            _items.Clear();
            _popouts.Clear();
        }

        private void RestoreBtn_Click(object sender, RoutedEventArgs e)
        {
            WindowState = (WindowState == WindowState.Maximized)
                ? WindowState.Normal
                : WindowState.Maximized;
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
