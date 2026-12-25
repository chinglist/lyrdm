using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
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
        private readonly Dictionary<Guid, WindowsFormsHost> _hosts = new Dictionary<Guid, WindowsFormsHost>();
        private readonly Dictionary<Guid, Size> _lastAppliedSizes = new Dictionary<Guid, Size>();
        private System.Windows.Forms.Screen _lastScreen;

        public event Action<Guid, string> ThumbnailCaptured;

        // Per-Monitor DPI Aware v2 上下文句柄（让 WPF 不再位图缩放该控件）
        private static readonly IntPtr DPI_PM_V2 = new IntPtr(-4);

        [DllImport("user32.dll")]
        private static extern IntPtr SetWindowDpiAwarenessContext(IntPtr hwnd, IntPtr dpiContext);

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int X;
            public int Y;
        }

        [DllImport("user32.dll")]
        private static extern bool GetClientRect(IntPtr hWnd, out RECT rect);

        [DllImport("user32.dll")]
        private static extern bool ClientToScreen(IntPtr hWnd, ref POINT point);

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

            // 每次打开会话都保持最大化，避免 RDP 客户区过小导致灰边/缩放
            WindowState = WindowState.Maximized;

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
            _hosts[item.id] = host;

            // 等 host 真正拿到客户区尺寸后再连接：远端桌面按控件实际像素设置，避免 SmartSizing 二次缩放发虚
            bool configured = false;
            EventHandler layoutHandler = null;
            layoutHandler = (s, e) =>
            {
                if (configured || !_clients.ContainsKey(item.id) || host.ActualWidth <= 0 || host.ActualHeight <= 0) return;
                configured = true;
                host.LayoutUpdated -= layoutHandler;

                try
                {
                    rdp.CreateControl();
                    MakeControlDpiAware(rdp);
                    var size = GetRdpClientSize(host);
                    _lastAppliedSizes[item.id] = size;
                    rdp.OnConnected += (sender2, args2) =>
                        Dispatcher.BeginInvoke(new Action(() =>
                        {
                            UpdateSessionResolution(item.id, force: true);
                            _ = CaptureThumbnailAfterConnect(item.id, rdp);
                        }), DispatcherPriority.Loaded);
                    ConfigureAndConnect(rdp, item, (int)size.Width, (int)size.Height);
                }
                catch (Exception ex)
                {
                    CloseSession(item.id);   // 失败时移除残留的空标签页
                    MessageBox.Show(string.Format(Strings.InitRdpFailedFormat, ex.Message), Strings.Error, MessageBoxButton.OK, MessageBoxImage.Error);
                }
            };
            host.LayoutUpdated += layoutHandler;
            host.LayoutUpdated += (s, e) =>
            {
                if (_clients.TryGetValue(item.id, out var current) && current.Connected == 2)
                    UpdateSessionResolution(item.id);
            };
            host.Dispatcher.BeginInvoke(new Action(() => layoutHandler(host, EventArgs.Empty)), DispatcherPriority.Loaded);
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
                Foreground = new SolidColorBrush(Color.FromRgb(0x94, 0xA3, 0xB8))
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
            UpdateSessionResolutionWhenReady(id, host);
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
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine("[Rdp] 切换远程全屏失败: " + ex); }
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

        /// <summary>
        /// 以 WindowsFormsHost 的实际布局尺寸为准换算成物理像素；不再读取早期 HWND 的默认尺寸。
        /// </summary>
        private static Size GetRdpClientSize(WindowsFormsHost host)
        {
            var source = PresentationSource.FromVisual(host);
            var transform = source?.CompositionTarget?.TransformToDevice;
            double sx = transform?.M11 ?? 1.0;
            double sy = transform?.M22 ?? 1.0;
            return new Size(
                Math.Max(1, (int)Math.Round(host.ActualWidth * sx)),
                Math.Max(1, (int)Math.Round(host.ActualHeight * sy)));
        }

        private static void ApplySessionDisplaySettings(AxMsRdpClient8NotSafeForScripting rdp, Size size)
        {
            int w = Math.Max(1, (int)size.Width);
            int h = Math.Max(1, (int)size.Height);

            // RDP 8.1+ 动态改分辨率，无需断开重连
            try
            {
                dynamic ocx = rdp.GetOcx();
                ocx.UpdateSessionDisplaySettings((uint)w, (uint)h, (uint)w, (uint)h, 0u, 0u, 0u);
            }
            catch { /* 远端不支持时忽略 */ }
            try { rdp.DesktopWidth = w; rdp.DesktopHeight = h; } catch { }
        }

        /// <summary>
        /// 按当前 host 显示区重新设置远端桌面分辨率；force 用于连接完成或 reparent 后强制纠正。
        /// </summary>
        public void UpdateSessionResolution(Guid id, bool force = false)
        {
            if (!_clients.TryGetValue(id, out var rdp)) return;
            if (!_hosts.TryGetValue(id, out var host)) return;
            if (rdp.Connected != 2) return;

            var size = GetRdpClientSize(host);
            if (!force && _lastAppliedSizes.TryGetValue(id, out var last) && last == size) return;

            ApplySessionDisplaySettings(rdp, size);
            _lastAppliedSizes[id] = size;
        }

        private void UpdateAllSessionResolutions()
        {
            foreach (var id in _clients.Keys.ToList())
                UpdateSessionResolution(id);
        }

        private void UpdateSessionResolutionWhenReady(Guid id, WindowsFormsHost host)
        {
            if (host.ActualWidth > 0 && host.ActualHeight > 0)
            {
                host.Dispatcher.BeginInvoke(new Action(() => UpdateSessionResolution(id, force: true)), DispatcherPriority.Loaded);
                return;
            }

            EventHandler handler = null;
            handler = (s, e) =>
            {
                if (host.ActualWidth <= 0 || host.ActualHeight <= 0) return;
                host.LayoutUpdated -= handler;
                UpdateSessionResolution(id, force: true);
            };
            host.LayoutUpdated += handler;
        }

        private async Task CaptureThumbnailAfterConnect(Guid id, AxMsRdpClient8NotSafeForScripting rdp)
        {
            // 等远程桌面画面真正渲染出来再截
            await Task.Delay(3000);
            CaptureLog($"开始截图 id={id}, connected={rdp.Connected}, handle={rdp.Handle}");

            try
            {
                if (rdp.Handle == IntPtr.Zero)
                {
                    CaptureLog("Handle 为 0，放弃截图");
                    return;
                }

                if (!IsActive)
                {
                    CaptureLog("窗口不在前台，跳过本次截图，避免截错");
                    return;
                }
                if (!_tabs.TryGetValue(id, out var tab) || !ReferenceEquals(SessionTabs.SelectedItem, tab))
                {
                    CaptureLog("目标会话不是当前标签，跳过本次截图，避免截错");
                    return;
                }

                var rect = default(RECT);
                var gotRect = false;
                for (var i = 0; i < 3; i++)
                {
                    if (GetClientRect(rdp.Handle, out rect) && rect.Right > rect.Left && rect.Bottom > rect.Top)
                    {
                        gotRect = true;
                        break;
                    }
                    CaptureLog($"GetClientRect 第 {i + 1} 次失败");
                    await Task.Delay(300);
                }
                if (!gotRect)
                {
                    CaptureLog("GetClientRect 最终失败，放弃截图");
                    return;
                }

                int w = rect.Right - rect.Left;
                int h = rect.Bottom - rect.Top;
                CaptureLog($"客户区尺寸 {w}x{h}");

                var origin = new POINT { X = 0, Y = 0 };
                if (!ClientToScreen(rdp.Handle, ref origin))
                {
                    CaptureLog("ClientToScreen 失败，放弃截图");
                    return;
                }
                CaptureLog($"屏幕原点 {origin.X},{origin.Y}");

                var dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "thumbnails");
                Directory.CreateDirectory(dir);
                var file = $"{id}.jpg";
                var fullPath = Path.Combine(dir, file);

                using (var bmp = new System.Drawing.Bitmap(w, h))
                using (var g = System.Drawing.Graphics.FromImage(bmp))
                {
                    g.CopyFromScreen(origin.X, origin.Y, 0, 0,
                        new System.Drawing.Size(w, h),
                        System.Drawing.CopyPixelOperation.SourceCopy);
                    bmp.Save(fullPath, System.Drawing.Imaging.ImageFormat.Jpeg);
                }
                CaptureLog($"截图已保存 {fullPath}");

                var relativePath = Path.Combine("thumbnails", file);
                ConfigManager.UpdateConfig(cfg =>
                {
                    var item = cfg.items?.FirstOrDefault(a => a.id == id);
                    if (item != null)
                        item.thumbnail = relativePath;
                    else
                        CaptureLog("配置中未找到该连接，未写回 thumbnail");
                });

                ThumbnailCaptured?.Invoke(id, relativePath);
                CaptureLog("已触发 ThumbnailCaptured");
            }
            catch (Exception ex)
            {
                CaptureLog("截图异常: " + ex);
            }
        }

        private static void CaptureLog(string message)
        {
            try
            {
                var dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "thumbnails");
                Directory.CreateDirectory(dir);
                File.AppendAllText(Path.Combine(dir, "capture.log"),
                    $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {message}{Environment.NewLine}");
                System.Diagnostics.Debug.WriteLine("[Thumb] " + message);
            }
            catch
            {
                // 日志失败不影响截图主流程
            }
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

        private void ConfigureAndConnect(AxMsRdpClient8NotSafeForScripting rdp, ConfigModel.Items item, int desktopWidth, int desktopHeight)
        {
            var parts = (item.address ?? ":").Split(':');
            rdp.Server = parts.Length > 0 ? parts[0] : "";
            rdp.AdvancedSettings2.RDPPort = (parts.Length > 1 && int.TryParse(parts[1], out int p) && p > 0) ? p : 3389;
            rdp.UserName = item.username;
            rdp.AdvancedSettings2.ClearTextPassword = item.password;
            rdp.AdvancedSettings9.SmartSizing = true;   // 远端尺寸与客户区一致时不会触发重采样
            rdp.AdvancedSettings9.EnableCredSspSupport = true;
            rdp.ColorDepth = 32;

            // 画质：尽可能开到最高；逐项单独尝试，老系统 RDP 控件不支持的属性直接跳过，不中断连接
            try { rdp.AdvancedSettings2.PerformanceFlags = 0; } catch { }  // 不关闭任何体验特性
            try { dynamic adv8 = rdp.AdvancedSettings8; adv8.ConnectionType = 6; }  // 6=LAN：字体平滑/桌面合成/全窗口拖拽
            catch { }  // 老版本控件无此属性，用默认连接类型

            // 连接前把远端桌面分辨率设为 RDP 控件实际客户区物理像素，保证 SmartSizing 缩放比接近 1:1
            rdp.DesktopWidth = Math.Max(1, desktopWidth);
            rdp.DesktopHeight = Math.Max(1, desktopHeight);

            // 让 Windows 键组合（Win、Alt+Tab 等）在会话有焦点时转发到远程，而不是被本地系统截获
            // 0=仅本地；1=会话有焦点即转发到远程；2=仅全屏时转发（默认值，正是窗口模式下 Win 键失效的原因）
            // 注意：KeyboardHookMode 在 SecuredSettings2 上，老的 SecuredSettings 接口没有该属性
            try { rdp.SecuredSettings2.KeyboardHookMode = 1; }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"设置 KeyboardHookMode 失败: {ex.Message}"); }

            rdp.ConnectingText = string.Format(Strings.ConnectingFormat, item.name);
            rdp.DisconnectedText = string.Format(Strings.DisconnectedFormat, item.name);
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
            if (msg == WM_DPICHANGED) UpdateAllSessionResolutions();
            return IntPtr.Zero;
        }

        private void RdpWindow_LocationChanged(object sender, EventArgs e)
        {
            var screen = System.Windows.Forms.Screen.FromHandle(new WindowInteropHelper(this).Handle);
            if (_lastScreen == null || screen.DeviceName != _lastScreen.DeviceName)
            {
                _lastScreen = screen;
                UpdateAllSessionResolutions();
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
            _hosts.Remove(id);
            _lastAppliedSizes.Remove(id);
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
            _hosts.Clear();
            _lastAppliedSizes.Clear();
            _popouts.Clear();
        }

        private void MinimizeBtn_Click(object sender, RoutedEventArgs e)
        {
            WindowState = WindowState.Minimized;
        }

        private void RestoreBtn_Click(object sender, RoutedEventArgs e)
        {
            WindowState = (WindowState == WindowState.Maximized)
                ? WindowState.Normal
                : WindowState.Maximized;
        }

        private void CloseBtn_Click(object sender, RoutedEventArgs e) => this.Close();

        private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
            => WindowDragBehavior.OnHeaderMouseDown(this, e);
    }
}
