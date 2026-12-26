using System;
using System.Windows;
using System.Windows.Threading;
using LyRDM.Wpf;

namespace LyRDM.Wpf
{
    public partial class HostKeyWindow : Window
    {
        public bool Accepted { get; private set; }
        private readonly DispatcherTimer _timeoutTimer;

        public HostKeyWindow(string host, int port, string algorithm, string oldFingerprint, string newFingerprint)
        {
            InitializeComponent();

            bool isMismatch = !string.IsNullOrEmpty(oldFingerprint);
            string endpoint = host + ":" + port;

            if (isMismatch)
            {
                Title = Strings.HostKeyMismatchTitle;
                TitleText.Text = Strings.HostKeyMismatchTitle;
                TitleText.Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xB9, 0x1C, 0x1C));
                BodyText.Text = Strings.HostKeyMismatchBody;
                OldBox.Visibility = Visibility.Visible;
                OldLabel.Text = Strings.HostKeyOldLabel;
                OldFpText.Text = oldFingerprint;
                NewLabel.Text = Strings.HostKeyNewLabel;
                NewFpText.Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xB9, 0x1C, 0x1C));
                TipText.Text = Strings.HostKeyMismatchTip;
                NoBtn.Content = Strings.HostKeyRejectBtn;
                YesBtn.Content = Strings.HostKeyUpdateBtn;
                // 安全默认：默认焦点与回车都在“拒绝连接”上
                NoBtn.IsDefault = true;
                YesBtn.IsCancel = true;
            }
            else
            {
                Title = Strings.HostKeyTrustTitle;
                TitleText.Text = Strings.HostKeyTrustTitle;
                TitleText.Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x1F, 0x29, 0x37));
                BodyText.Text = Strings.HostKeyFirstBody;
                OldBox.Visibility = Visibility.Collapsed;
                NewLabel.Text = Strings.HostKeyFingerprintLabel;
                TipText.Text = Strings.HostKeyFirstTip;
                NoBtn.Content = Strings.HostKeyCancelBtn;
                YesBtn.Content = Strings.HostKeyTrustSaveBtn;
            }

            AddrText.Text = string.Format(Strings.HostKeyAddressFormat, endpoint);
            AlgText.Text = string.IsNullOrWhiteSpace(algorithm) ? "" : string.Format(Strings.HostKeyAlgFormat, algorithm);
            NewFpText.Text = newFingerprint ?? "";

            // 5 分钟无操作按取消处理，防止后台握手线程无限挂起
            _timeoutTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(5) };
            _timeoutTimer.Tick += (s, e) => { _timeoutTimer.Stop(); Close(); };
            Closed += (s, e) => _timeoutTimer.Stop();
            Loaded += (s, e) =>
            {
                _timeoutTimer.Start();
                Topmost = true;
                Activate();
                if (isMismatch) NoBtn.Focus();
            };
        }

        private void YesBtn_Click(object sender, RoutedEventArgs e)
        {
            Accepted = true;
            Close();
        }

        private void NoBtn_Click(object sender, RoutedEventArgs e)
        {
            Accepted = false;
            Close();
        }
    }
}
