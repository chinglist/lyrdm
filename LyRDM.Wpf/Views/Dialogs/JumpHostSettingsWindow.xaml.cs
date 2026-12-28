using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace LyRDM.Wpf
{
    public partial class JumpHostSettingsWindow : Window
    {
        public bool JumpEnabled { get; private set; }
        public string JumpHost { get; private set; }
        public string JumpPort { get; private set; }
        public string JumpUser { get; private set; }
        public string JumpAuthType { get; private set; }
        public string JumpPassword { get; private set; }
        public string JumpKeyPath { get; private set; }
        public string JumpKeyPassPlain { get; private set; }

        public JumpHostSettingsWindow(bool enabled, string host, string port, string user,
            string authType, string password, string keyPath, string keyPassPlain)
        {
            InitializeComponent();
            Loaded += JumpHostSettingsWindow_Loaded;

            EnableCheck.IsChecked = enabled;
            JumpHostBox.Text = host ?? "";
            JumpPortBox.Text = string.IsNullOrWhiteSpace(port) ? "22" : port;
            JumpUserBox.Text = user ?? "";
            bool isKey = string.Equals(authType, "key", StringComparison.OrdinalIgnoreCase);
            JumpKeyRadio.IsChecked = isKey;
            JumpPwdRadio.IsChecked = !isKey;
            JumpPwdBox.Password = password ?? "";
            JumpKeyPathBox.Text = keyPath ?? "";
            JumpKeyPassBox.Password = keyPassPlain ?? "";

            JumpPwdBox.PasswordChanged += (s, e) =>
            {
                if (_syncingPass) return;
                _syncingPass = true;
                JumpPwdPlainText.Text = JumpPwdBox.Password;
                _syncingPass = false;
            };
            JumpPwdPlainText.TextChanged += (s, e) =>
            {
                if (_syncingPass) return;
                _syncingPass = true;
                JumpPwdBox.Password = JumpPwdPlainText.Text;
                _syncingPass = false;
            };
            JumpKeyPassBox.PasswordChanged += (s, e) =>
            {
                if (_syncingPass) return;
                _syncingPass = true;
                JumpKeyPassPlainText.Text = JumpKeyPassBox.Password;
                _syncingPass = false;
            };
            JumpKeyPassPlainText.TextChanged += (s, e) =>
            {
                if (_syncingPass) return;
                _syncingPass = true;
                JumpKeyPassBox.Password = JumpKeyPassPlainText.Text;
                _syncingPass = false;
            };
            JumpPwdPlainText.Text = JumpPwdBox.Password ?? "";
            JumpKeyPassPlainText.Text = JumpKeyPassBox.Password ?? "";

            RefreshVisibility();
            UpdateEyeUi();
        }

        private bool _pwdShown;
        private bool _keyPassShown;
        private bool _syncingPass;

        private void EnableCheck_Changed(object sender, RoutedEventArgs e)
        {
            if (FieldsPanel != null && EnableCheck != null)
                FieldsPanel.IsEnabled = EnableCheck.IsChecked == true;
        }

        private void JumpAuth_Checked(object sender, RoutedEventArgs e)
        {
            RefreshVisibility();
        }

        private void RefreshVisibility()
        {
            if (JumpPasswordPanel == null || JumpKeyPanel == null) return;
            bool isKey = JumpKeyRadio.IsChecked == true;
            JumpPasswordPanel.Visibility = isKey ? Visibility.Collapsed : Visibility.Visible;
            JumpKeyPanel.Visibility = isKey ? Visibility.Visible : Visibility.Collapsed;
        }

        private void PasswordEye_Click(object sender, RoutedEventArgs e)
        {
            if (ReferenceEquals(sender, JumpPwdEyeBtn))
            {
                _pwdShown = !_pwdShown;
                SetPlainMode(JumpPwdBox, JumpPwdPlainText, _pwdShown);
            }
            else if (ReferenceEquals(sender, JumpKeyPassEyeBtn))
            {
                _keyPassShown = !_keyPassShown;
                SetPlainMode(JumpKeyPassBox, JumpKeyPassPlainText, _keyPassShown);
            }
            UpdateEyeUi();
        }

        private void SetPlainMode(PasswordBox box, TextBox plain, bool show)
        {
            _syncingPass = true;
            plain.Text = box.Password ?? "";
            _syncingPass = false;

            box.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
            plain.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (show)
            {
                plain.Focus();
                plain.CaretIndex = plain.Text.Length;
            }
            else
            {
                box.Focus();
            }
        }

        private void UpdateEyeUi()
        {
            JumpPwdEyeSlash.Visibility = _pwdShown ? Visibility.Collapsed : Visibility.Visible;
            JumpKeyPassEyeSlash.Visibility = _keyPassShown ? Visibility.Collapsed : Visibility.Visible;
            JumpPwdEyeBtn.ToolTip = _pwdShown ? Strings.PwdHidePlain : Strings.PwdShowPlain;
            JumpKeyPassEyeBtn.ToolTip = _keyPassShown ? Strings.PwdHidePlain : Strings.PwdShowPlain;
        }

        private void BrowseKeyBtn_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = Strings.PrivateKeyFile,
                Filter = Strings.SshKeyFileFilter,
                CheckFileExists = true
            };
            if (!string.IsNullOrWhiteSpace(JumpKeyPathBox.Text) && File.Exists(JumpKeyPathBox.Text))
                dlg.InitialDirectory = Path.GetDirectoryName(JumpKeyPathBox.Text);

            if (dlg.ShowDialog(this) == true)
                JumpKeyPathBox.Text = dlg.FileName;
        }

        private void Ok_Click(object sender, RoutedEventArgs e)
        {
            bool enabled = EnableCheck.IsChecked == true;
            string host = JumpHostBox.Text.Trim();
            string keyPath = JumpKeyPathBox.Text.Trim();
            bool useKey = JumpKeyRadio.IsChecked == true;

            if (enabled && string.IsNullOrWhiteSpace(host))
            {
                MessageBox.Show(Strings.HostRequired, Strings.Tip, MessageBoxButton.OK, MessageBoxImage.Information);
                JumpHostBox.Focus();
                return;
            }
            if (enabled && useKey && (string.IsNullOrWhiteSpace(keyPath) || !File.Exists(keyPath)))
            {
                MessageBox.Show(Strings.KeyPathRequired, Strings.Tip, MessageBoxButton.OK, MessageBoxImage.Information);
                JumpKeyPathBox.Focus();
                return;
            }

            string port = JumpPortBox.Text.Trim();
            if (!int.TryParse(port, out int portNum) || portNum < 1 || portNum > 65535)
                port = "22";

            JumpEnabled = enabled;
            JumpHost = host;
            JumpPort = port;
            JumpUser = JumpUserBox.Text.Trim();
            JumpAuthType = useKey ? "key" : "password";
            JumpPassword = useKey ? "" : JumpPwdBox.Password;
            JumpKeyPath = keyPath;
            JumpKeyPassPlain = useKey ? JumpKeyPassBox.Password : "";

            DialogResult = true;
            Close();
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }

        private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
            => WindowDragBehavior.OnHeaderMouseDown(this, e, allowDoubleClickMaximize: false);

        private void JumpHostSettingsWindow_Loaded(object sender, RoutedEventArgs e)
        {
            // 无边框窗口 CenterOwner 不生效，按实际尺寸居中到父窗口
            if (Owner != null && Owner.IsLoaded)
            {
                var ownerPoint = Owner.PointToScreen(new Point(0, 0));
                Left = ownerPoint.X + (Owner.ActualWidth - ActualWidth) / 2;
                Top = ownerPoint.Y + (Owner.ActualHeight - ActualHeight) / 2;
            }
            else
            {
                var area = SystemParameters.WorkArea;
                Left = area.Left + (area.Width - ActualWidth) / 2;
                Top = area.Top + (area.Height - ActualHeight) / 2;
            }
        }
    }
}
