using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace LyRDM.Wpf
{
    /// <summary>
    /// 自绘标题栏的通用交互：避开按钮、双击最大化/还原、拖拽移动。
    /// 使用系统原生 HTCAPTION 拖动，最大化窗口由 Windows 自动还原并跟随鼠标，
    /// 避免在 WPF 侧反复改 WindowState 触发 ActiveX 控件的尺寸消息异常。
    /// </summary>
    public static class WindowDragBehavior
    {
        [DllImport("user32.dll")]
        private static extern bool ReleaseCapture();

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

        private const uint WM_NCLBUTTONDOWN = 0x00A1;
        private const int HTCAPTION = 2;

        public static void OnHeaderMouseDown(Window window, MouseButtonEventArgs e, bool allowDoubleClickMaximize = true)
        {
            var src = e.OriginalSource as DependencyObject;
            while (src != null && !(src is Button))
                src = VisualTreeHelper.GetParent(src);
            if (src is Button) return;

            if (allowDoubleClickMaximize && e.ClickCount == 2)
            {
                window.WindowState = window.WindowState == WindowState.Maximized
                    ? WindowState.Normal
                    : WindowState.Maximized;
                return;
            }

            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;

            ReleaseCapture();
            SendMessage(hwnd, WM_NCLBUTTONDOWN, (IntPtr)HTCAPTION, IntPtr.Zero);
            e.Handled = true;
        }
    }
}
