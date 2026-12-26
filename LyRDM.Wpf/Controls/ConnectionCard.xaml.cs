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

            if (isSsh) ShowSshPlaceholder();
            else LoadThumbnail();

            Root.MouseEnter += (s, e) => Animate(-6, true);
            Root.MouseLeave += (s, e) => Animate(0, false);
        }

        public void RefreshThumbnail()
        {
            if (IsSshItem) ShowSshPlaceholder();
            else LoadThumbnail();
        }

        private bool IsSshItem =>
            Item != null && string.Equals(Item.protocol, "ssh", StringComparison.OrdinalIgnoreCase);

        private void ShowSshPlaceholder()
        {
            PreviewImage.Source = null;
            PreviewImage.Visibility = Visibility.Collapsed;
            PreviewPlaceholder.Visibility = Visibility.Collapsed;
            SshPreview.Visibility = Visibility.Visible;

            // 深色终端底，区分于 RDP 的桌面缩略图
            PreviewBorder.Background = new SolidColorBrush(Color.FromRgb(0x0F, 0x17, 0x2A));
            PreviewBorder.BorderBrush = new SolidColorBrush(Color.FromRgb(0x1E, 0x29, 0x3B));

            var addr = Item.address ?? "";
            var parts = addr.Split(':');
            var host = parts.Length > 0 && !string.IsNullOrWhiteSpace(parts[0]) ? parts[0] : addr;
            var port = parts.Length > 1 ? parts[1] : "22";
            var userPart = string.IsNullOrWhiteSpace(Item.username) ? "" : Item.username + "@";
            var portPart = port != "22" ? $" -p {port}" : "";
            SshCommandRun.Text = $"ssh {userPart}{host}{portPart}";

            var useKey = string.Equals(Item.sshAuthType, "key", StringComparison.OrdinalIgnoreCase);
            SshAuthBadgeText.Text = useKey ? "KEY" : "PWD";
            SshSubTextRun.Text = useKey ? Strings.SshAuthKey : Strings.SshAuthPassword;
        }

        private void LoadThumbnail()
        {
            if (IsSshItem)
            {
                ShowSshPlaceholder();
                return;
            }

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
