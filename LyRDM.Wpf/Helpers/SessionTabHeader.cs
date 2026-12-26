using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace LyRDM.Wpf
{
    /// <summary>
    /// 会话标签头（标题文本 + 关闭按钮）的公共构建方法，供 SshWindow / RdpWindow 复用。
    /// 注意：标题始终是 Children[0] 的 TextBlock，关闭按钮回调由调用方指定。
    /// </summary>
    internal static class SessionTabHeader
    {
        public static StackPanel Create(string title, RoutedEventHandler onCloseClick)
        {
            var header = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(2, 0, 2, 0)
            };
            var nameTb = new TextBlock
            {
                Text = title,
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
                Cursor = Cursors.Hand,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Foreground = new SolidColorBrush(Color.FromRgb(0x94, 0xA3, 0xB8))
            };
            closeBtn.Click += onCloseClick;
            header.Children.Add(nameTb);
            header.Children.Add(closeBtn);
            return header;
        }
    }
}
