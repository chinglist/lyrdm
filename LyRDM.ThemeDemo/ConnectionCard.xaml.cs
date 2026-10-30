using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace LyRDM.ThemeDemo
{
    public partial class ConnectionCard : UserControl
    {
        public string ConnectionName
        {
            get => NameText.Text;
            set => NameText.Text = value;
        }

        public string Address
        {
            get => AddrText.Text;
            set => AddrText.Text = value;
        }

        public string User
        {
            get => UserText.Text;
            set => UserText.Text = string.IsNullOrWhiteSpace(value) ? "（未设置用户名）" : value;
        }

        public string Remark
        {
            get => RemarkText.Text;
            set => RemarkText.Text = string.IsNullOrWhiteSpace(value) ? "（无备注）" : value;
        }

        public ConnectionCard()
        {
            InitializeComponent();
            Root.MouseEnter += (s, e) => Animate(-6, true);
            Root.MouseLeave += (s, e) => Animate(0, false);
        }

        private void Animate(double toY, bool hover)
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

        private void Connect_Click(object sender, RoutedEventArgs e) { }
        private void Edit_Click(object sender, RoutedEventArgs e) { }
        private void Delete_Click(object sender, RoutedEventArgs e) { }
    }
}
