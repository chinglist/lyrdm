using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Forms.Integration;
using AxMSTSCLib;

namespace LyRDM.Wpf
{
    /// <summary>
    /// 独立窗口：把一个会话标签页“拆”出来单独显示（RDP 控件直接 reparent，连接不中断）。
    /// </summary>
    public partial class SessionPopoutWindow : Window
    {
        private readonly RdpWindow _owner;
        private readonly Guid _id;
        private readonly AxMsRdpClient8NotSafeForScripting _rdp;
        private readonly WindowsFormsHost _host;

        public SessionPopoutWindow(RdpWindow owner, Guid id, WindowsFormsHost host,
                                   AxMsRdpClient8NotSafeForScripting rdp, ConfigModel.Items item)
        {
            InitializeComponent();
            _owner = owner;
            _id = id;
            _rdp = rdp;
            _host = host;
            TitleTb.Text = item?.name ?? "远程桌面会话";
            HostGrid.Children.Add(host);
            _owner.MakeControlDpiAware(_rdp);
        }

        /// <summary>把会话交还给主窗口的标签页（由“返回标签页”按钮调用）。</summary>
        public void ReturnToOwner()
        {
            HostGrid.Children.Remove(_host);
            _owner.ReturnToTab(_id, _host);
            this.Close();
        }

        private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            var src = e.OriginalSource as DependencyObject;
            while (src != null && !(src is Button))
                src = VisualTreeHelper.GetParent(src);
            if (src is Button) return;
            if (WindowState == WindowState.Maximized)
                WindowState = WindowState.Normal;
            this.DragMove();
        }

        private void FullBtn_Click(object sender, RoutedEventArgs e) => ToggleFullScreen();

        private void ReturnBtn_Click(object sender, RoutedEventArgs e) => ReturnToOwner();

        private void CloseBtn_Click(object sender, RoutedEventArgs e)
        {
            // 关闭即结束该会话（断开连接并关闭本窗口）
            _owner.CloseSession(_id);
        }

        private void ToggleFullScreen()
        {
            try { ((dynamic)_rdp).FullScreen = !((dynamic)_rdp).FullScreen; }
            catch { WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized; }
        }
    }
}
