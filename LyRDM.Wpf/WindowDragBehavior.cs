using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace LyRDM.Wpf
{
    /// <summary>
    /// 自绘标题栏的通用交互：避开按钮、双击最大化/还原、普通状态下拖拽。
    /// </summary>
    public static class WindowDragBehavior
    {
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

            if (window.WindowState != WindowState.Maximized)
                window.DragMove();
        }
    }
}
