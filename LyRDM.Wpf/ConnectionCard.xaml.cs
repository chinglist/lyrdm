using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace LyRDM.Wpf
{
    public partial class ConnectionCard : UserControl
    {
        public ConfigModel.Items Item { get; private set; }

        public event EventHandler<ConfigModel.Items> ConnectRequested;
        public event EventHandler<ConfigModel.Items> EditRequested;
        public event EventHandler<ConfigModel.Items> DeleteRequested;

        public ConnectionCard(ConfigModel.Items item)
        {
            InitializeComponent();
            Item = item;
            NameText.Text = item.name;
            AddrText.Text = item.address;
            var isSsh = string.Equals(item.protocol, "ssh", StringComparison.OrdinalIgnoreCase);
            ProtocolBadgeText.Text = isSsh ? "SSH" : "RDP";
            if (isSsh)
            {
                ProtocolBadge.Background = new SolidColorBrush(Color.FromRgb(0xEC, 0xFD, 0xF5));
                ProtocolBadgeText.Foreground = new SolidColorBrush(Color.FromRgb(0x0D, 0x94, 0x88));
            }
            UserText.Text = string.IsNullOrWhiteSpace(item.username) ? Strings.NoUsername : item.username;
            RemarkText.Text = string.IsNullOrWhiteSpace(item.remark) ? Strings.NoRemark : item.remark;
            LoadThumbnail();

            Root.MouseEnter += (s, e) => Animate(-6, true);
            Root.MouseLeave += (s, e) => Animate(0, false);
        }

        public void RefreshThumbnail() => LoadThumbnail();

        private void LoadThumbnail()
        {
            PreviewImage.Source = null;
            var path = Item?.thumbnail;
            if (string.IsNullOrWhiteSpace(path))
            {
                ShowThumbnailPlaceholder();
                return;
            }

            var fullPath = Path.IsPathRooted(path) ? path : Path.Combine(AppDomain.CurrentDomain.BaseDirectory, path);
            if (!File.Exists(fullPath))
            {
                ShowThumbnailPlaceholder();
                return;
            }

            try
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.UriSource = new Uri(fullPath, UriKind.Absolute);
                bmp.EndInit();
                bmp.Freeze();

                PreviewImage.Source = bmp;
                PreviewImage.Visibility = Visibility.Visible;
                PreviewPlaceholder.Visibility = Visibility.Collapsed;
            }
            catch
            {
                ShowThumbnailPlaceholder();
            }
        }

        private void ShowThumbnailPlaceholder()
        {
            PreviewImage.Source = null;
            PreviewImage.Visibility = Visibility.Collapsed;
            PreviewPlaceholder.Visibility = Visibility.Visible;
        }

        private void Animate(double toY, bool hover)
        {
            var anim = new DoubleAnimation
            {
                To = toY,
                Duration = TimeSpan.FromMilliseconds(160)
            };
            CardTransform.BeginAnimation(TranslateTransform.YProperty, anim);
            ShadowBorder.Effect = hover
                ? FindResource("HoverShadow") as System.Windows.Media.Effects.DropShadowEffect
                : FindResource("SoftShadow") as System.Windows.Media.Effects.DropShadowEffect;
        }

        private void Connect_Click(object sender, RoutedEventArgs e) => ConnectRequested?.Invoke(this, Item);
        private void Edit_Click(object sender, RoutedEventArgs e) => EditRequested?.Invoke(this, Item);
        private void Delete_Click(object sender, RoutedEventArgs e) => DeleteRequested?.Invoke(this, Item);
    }
}
