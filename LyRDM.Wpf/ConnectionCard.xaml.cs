using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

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
            UserText.Text = string.IsNullOrWhiteSpace(item.un) ? "（未设置用户名）" : item.un;
            RemarkText.Text = string.IsNullOrWhiteSpace(item.remark) ? "（无备注）" : item.remark;

            Root.MouseEnter += (s, e) => Animate(0, -6, true);
            Root.MouseLeave += (s, e) => Animate(0, 0, false);
        }

        private void Animate(double fromY, double toY, bool hover)
        {
            var anim = new DoubleAnimation
            {
                To = toY,
                Duration = TimeSpan.FromMilliseconds(160)
            };
            CardTransform.BeginAnimation(TranslateTransform.YProperty, anim);
            Root.Effect = hover
                ? FindResource("HoverShadow") as System.Windows.Media.Effects.DropShadowEffect
                : FindResource("SoftShadow") as System.Windows.Media.Effects.DropShadowEffect;
        }

        private void Connect_Click(object sender, RoutedEventArgs e) => ConnectRequested?.Invoke(this, Item);
        private void Edit_Click(object sender, RoutedEventArgs e) => EditRequested?.Invoke(this, Item);
        private void Delete_Click(object sender, RoutedEventArgs e) => DeleteRequested?.Invoke(this, Item);
    }
}
