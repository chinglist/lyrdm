using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Renci.SshNet;

namespace LyRDM.Wpf
{
    public partial class EditConnectionWindow : Window
    {
        private readonly ConfigModel.Items _existing;

        public EditConnectionWindow(ConfigModel.Items existing)
        {
            InitializeComponent();
            _existing = existing;
            Loaded += EditConnectionWindow_Loaded;

            if (existing != null)
            {
                TitleText.Text = Strings.EditConnectionHeader;
                Title = Strings.EditConnectionTitle;
                var isSsh = string.Equals(existing.protocol, "ssh", StringComparison.OrdinalIgnoreCase);
                RdpRadio.IsChecked = !isSsh;
                SshRadio.IsChecked = isSsh;
                var parts = (existing.address ?? ":").Split(':');
                NameBox.Text = existing.name;
                HostBox.Text = parts.Length > 0 ? parts[0] : "";
                PortBox.Text = parts.Length > 1 && !string.IsNullOrWhiteSpace(parts[1])
                    ? parts[1]
                    : DefaultPort(isSsh);
                UserBox.Text = existing.username;
                PwdBox.Password = existing.password;
                KeyPathBox.Text = existing.sshKeyPath;
                KeyPassBox.Password = SecretProtector.Unprotect(existing.sshKeyPass);
                var isKeyAuth = isSsh && string.Equals(existing.sshAuthType, "key", StringComparison.OrdinalIgnoreCase);
                SshKeyRadio.IsChecked = isKeyAuth;
                SshPwdRadio.IsChecked = !isKeyAuth;
                RemarkBox.Text = existing.remark;
                ConfirmBox.IsChecked = existing.confirmConnect;

                _jumpEnabled = existing.jumpHostEnabled;
                _jumpHost = existing.jumpHostHost ?? "";
                _jumpPort = string.IsNullOrWhiteSpace(existing.jumpHostPort) ? "22" : existing.jumpHostPort;
                _jumpUser = existing.jumpHostUser ?? "";
                _jumpAuthType = string.Equals(existing.jumpHostAuthType, "key", StringComparison.OrdinalIgnoreCase) ? "key" : "password";
                _jumpPassword = existing.jumpHostPassword ?? "";
                _jumpKeyPath = existing.jumpHostKeyPath ?? "";
                _jumpKeyPass = SecretProtector.Unprotect(existing.jumpHostKeyPass);
            }

            RefreshVisibility();
            UpdateJumpHostSummary();
            InitPasswordEyes();
        }

        // 跳板机配置在编辑窗口内先暂存，点主窗口“保存”才统一落盘（取消主窗口不会留下半截配置）
        private bool _jumpEnabled;
        private string _jumpHost = "";
        private string _jumpPort = "22";
        private string _jumpUser = "";
        private string _jumpAuthType = "password";
        private string _jumpPassword = "";
        private string _jumpKeyPath = "";
        private string _jumpKeyPass = "";

        private bool _pwdShown;
        private bool _keyPassShown;
        private bool _syncingPass;

        private void InitPasswordEyes()
        {
            PwdBox.PasswordChanged += (s, e) =>
            {
                if (_syncingPass) return;
                _syncingPass = true;
                PwdPlainText.Text = PwdBox.Password;
                _syncingPass = false;
            };
            PwdPlainText.TextChanged += (s, e) =>
            {
                if (_syncingPass) return;
                _syncingPass = true;
                PwdBox.Password = PwdPlainText.Text;
                _syncingPass = false;
            };
            KeyPassBox.PasswordChanged += (s, e) =>
            {
                if (_syncingPass) return;
                _syncingPass = true;
                KeyPassPlainText.Text = KeyPassBox.Password;
                _syncingPass = false;
            };
            KeyPassPlainText.TextChanged += (s, e) =>
            {
                if (_syncingPass) return;
                _syncingPass = true;
                KeyPassBox.Password = KeyPassPlainText.Text;
                _syncingPass = false;
            };
            PwdPlainText.Text = PwdBox.Password ?? "";
            KeyPassPlainText.Text = KeyPassBox.Password ?? "";
            UpdateEyeUi();
        }

        private void PasswordEye_Click(object sender, RoutedEventArgs e)
        {
            if (ReferenceEquals(sender, PwdEyeBtn))
            {
                _pwdShown = !_pwdShown;
                SetPlainMode(PwdBox, PwdPlainText, _pwdShown);
            }
            else if (ReferenceEquals(sender, KeyPassEyeBtn))
            {
                _keyPassShown = !_keyPassShown;
                SetPlainMode(KeyPassBox, KeyPassPlainText, _keyPassShown);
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
            PwdEyeSlash.Visibility = _pwdShown ? Visibility.Collapsed : Visibility.Visible;
            KeyPassEyeSlash.Visibility = _keyPassShown ? Visibility.Collapsed : Visibility.Visible;
            PwdEyeBtn.ToolTip = _pwdShown ? Strings.PwdHidePlain : Strings.PwdShowPlain;
            KeyPassEyeBtn.ToolTip = _keyPassShown ? Strings.PwdHidePlain : Strings.PwdShowPlain;
        }

        private static string DefaultPort(bool isSsh) => isSsh ? "22" : "3389";

        private void Protocol_Checked(object sender, RoutedEventArgs e)
        {
            // InitializeComponent 期间其它控件可能尚未创建
            if (PortBox == null || SshRadio == null) return;
            var isSsh = SshRadio.IsChecked == true;
            var current = PortBox.Text.Trim();
            var otherDefault = DefaultPort(!isSsh);
            if (string.IsNullOrWhiteSpace(current) || current == otherDefault)
                PortBox.Text = DefaultPort(isSsh);

            RefreshVisibility();
        }

        private void SshAuth_Checked(object sender, RoutedEventArgs e)
        {
            RefreshVisibility();
        }

        private void RefreshVisibility()
        {
            // InitializeComponent 期间面板尚未创建，忽略早期触发
            if (SshAuthPanel == null || PasswordPanel == null || KeyPathPanel == null || SshRadio == null)
                return;

            bool isSsh = SshRadio.IsChecked == true;
            bool isKey = isSsh && SshKeyRadio.IsChecked == true;

            SshAuthPanel.Visibility = isSsh ? Visibility.Visible : Visibility.Collapsed;
            PasswordPanel.Visibility = isKey ? Visibility.Collapsed : Visibility.Visible;
            KeyPathPanel.Visibility = isKey ? Visibility.Visible : Visibility.Collapsed;
            if (JumpHostPanel != null)
                JumpHostPanel.Visibility = Visibility.Collapsed; // 跳板机跳转逻辑未接入前先隐藏入口；接入后改为 isSsh ? Visibility.Visible : Visibility.Collapsed
        }

        private void UpdateJumpHostSummary()
        {
            if (JumpHostSummaryText == null) return;
            bool showActive = _jumpEnabled && !string.IsNullOrWhiteSpace(_jumpHost);
            JumpHostSummaryText.Text = showActive
                ? string.Format(Strings.JumpHostSetFormat, _jumpUser, _jumpHost, _jumpPort)
                : Strings.JumpHostNotSet;
            JumpHostSummaryText.Foreground = showActive
                ? (Brush)FindResource("PrimaryBrush")
                : (Brush)FindResource("SubTextBrush");
        }

        private void JumpHostSettingsBtn_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new JumpHostSettingsWindow(_jumpEnabled, _jumpHost, _jumpPort, _jumpUser,
                _jumpAuthType, _jumpPassword, _jumpKeyPath, _jumpKeyPass) { Owner = this };
            if (dlg.ShowDialog() != true) return;

            _jumpEnabled = dlg.JumpEnabled;
            _jumpHost = dlg.JumpHost;
            _jumpPort = dlg.JumpPort;
            _jumpUser = dlg.JumpUser;
            _jumpAuthType = dlg.JumpAuthType;
            _jumpPassword = dlg.JumpPassword;
            _jumpKeyPath = dlg.JumpKeyPath;
            _jumpKeyPass = dlg.JumpKeyPassPlain;
            UpdateJumpHostSummary();
        }

        private void BrowseKeyBtn_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = Strings.PrivateKeyFile,
                Filter = Strings.SshKeyFileFilter,
                CheckFileExists = true
            };
            if (!string.IsNullOrWhiteSpace(KeyPathBox.Text) && File.Exists(KeyPathBox.Text))
                dlg.InitialDirectory = Path.GetDirectoryName(KeyPathBox.Text);

            if (dlg.ShowDialog(this) == true)
                KeyPathBox.Text = dlg.FileName;
        }

        private void EditConnectionWindow_Loaded(object sender, RoutedEventArgs e)
        {
            // 无边框窗口（WindowStyle=None）下 CenterOwner 不生效，手动居中到父窗口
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

        private bool _testingKeyPass;

        private async void KeyPassTestBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_testingKeyPass) return;

            var brushRunning = FindResource("SubTextBrush") as Brush ?? Brushes.Gray;
            var keyPath = (KeyPathBox.Text ?? "").Trim();
            var keyPass = KeyPassBox.Password ?? "";

            if (string.IsNullOrWhiteSpace(keyPath) || !File.Exists(keyPath))
            {
                SetKeyPassTestStatus(string.Format(Strings.SshMsgKeyFileNotFound, keyPath),
                    new SolidColorBrush(Color.FromRgb(0xDC, 0x26, 0x26)));
                return;
            }

            _testingKeyPass = true;
            KeyPassTestBtn.IsEnabled = false;
            SetKeyPassTestStatus(Strings.SshTestRunning, brushRunning);

            try
            {
                // 只测本地私钥能否被当前口令解开，不发起任何网络连接
                string resultMsg = await Task.Run(() =>
                {
                    try
                    {
                        var probe = SshClientFactory.CreatePrivateKeyFileFromPlain(keyPath, keyPass);
                        GC.KeepAlive(probe);
                        return null;
                    }
                    catch (Exception ex)
                    {
                        return string.Format(Strings.SshTestKeyLocalFailFormat, ex.Message);
                    }
                });

                if (resultMsg == null)
                    SetKeyPassTestStatus(Strings.SshKeyPassTestSuccess,
                        new SolidColorBrush(Color.FromRgb(0x16, 0xA3, 0x4A)));
                else
                    SetKeyPassTestStatus(resultMsg,
                        new SolidColorBrush(Color.FromRgb(0xDC, 0x26, 0x26)));
            }
            finally
            {
                _testingKeyPass = false;
                KeyPassTestBtn.IsEnabled = true;
            }
        }

        private void SetKeyPassTestStatus(string text, Brush brush)
        {
            if (KeyPassTestStatusText == null) return;
            KeyPassTestStatusText.Text = text;
            KeyPassTestStatusText.Foreground = brush;
            KeyPassTestStatusText.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            var name = NameBox.Text.Trim();
            var host = HostBox.Text.Trim();
            var port = PortBox.Text.Trim();
            var user = UserBox.Text.Trim();
            var pwd = PwdBox.Password;
            var remark = RemarkBox.Text.Trim();

            if (string.IsNullOrWhiteSpace(name))
            {
                MessageBox.Show(Strings.NameRequired, Strings.Tip, MessageBoxButton.OK, MessageBoxImage.Information);
                NameBox.Focus();
                return;
            }
            if (string.IsNullOrWhiteSpace(host))
            {
                MessageBox.Show(Strings.HostRequired, Strings.Tip, MessageBoxButton.OK, MessageBoxImage.Information);
                HostBox.Focus();
                return;
            }
            var protocol = RdpRadio.IsChecked == true ? "rdp" : "ssh";
            var useKey = protocol == "ssh" && SshKeyRadio.IsChecked == true;
            var keyPath = KeyPathBox.Text.Trim();
            if (useKey)
            {
                if (string.IsNullOrWhiteSpace(keyPath) || !File.Exists(keyPath))
                {
                    MessageBox.Show(Strings.KeyPathRequired, Strings.Tip, MessageBoxButton.OK, MessageBoxImage.Information);
                    KeyPathBox.Focus();
                    return;
                }
            }
            if (useKey) pwd = "";
            // 私钥口令只在 SSH 私钥认证下保存，并以 DPAPI 密文写入配置；切回密码认证时清空
            var keyPassEncrypted = useKey ? SecretProtector.Protect(KeyPassBox.Password) : "";

            if (string.IsNullOrWhiteSpace(port) || !int.TryParse(port, out _))
            {
                port = DefaultPort(protocol == "ssh");
            }

            var sshAuthType = useKey ? "key" : "password";

            // 统一生成跳板机持久化字段（私钥口令用 DPAPI 加密，切回密码认证清空口令）
            bool jumpUseKey = string.Equals(_jumpAuthType, "key", StringComparison.OrdinalIgnoreCase);
            string jumpKeyPassEnc = jumpUseKey ? SecretProtector.Protect(_jumpKeyPass) : "";
            Action<ConfigModel.Items> applyJumpHost = j =>
            {
                j.jumpHostEnabled = protocol == "ssh" && _jumpEnabled;
                j.jumpHostHost = _jumpHost.Trim();
                j.jumpHostPort = _jumpPort.Trim();
                j.jumpHostUser = _jumpUser.Trim();
                j.jumpHostAuthType = jumpUseKey ? "key" : "password";
                j.jumpHostPassword = jumpUseKey ? "" : _jumpPassword;
                j.jumpHostKeyPath = _jumpKeyPath.Trim();
                j.jumpHostKeyPass = jumpKeyPassEnc;
            };

            ConfigManager.UpdateConfig(cfg =>
            {
                cfg.items = cfg.items ?? new System.Collections.Generic.List<ConfigModel.Items>();

                if (_existing == null)
                {
                    var created = new ConfigModel.Items
                    {
                        id = Guid.NewGuid(),
                        name = name,
                        address = $"{host}:{port}",
                        protocol = protocol,
                        username = user,
                        password = pwd,
                        sshAuthType = sshAuthType,
                        sshKeyPath = keyPath,
                        sshKeyPass = keyPassEncrypted,
                        remark = remark,
                        confirmConnect = ConfirmBox.IsChecked == true
                    };
                    applyJumpHost(created);
                    cfg.items.Add(created);
                }
                else
                {
                    var target = cfg.items.Find(a => a.id == _existing.id);
                    if (target == null)
                    {
                        target = _existing;
                        cfg.items.Add(target);
                    }
                    target.name = name;
                    target.address = $"{host}:{port}";
                    target.protocol = protocol;
                    target.username = user;
                    target.password = pwd;
                    target.sshAuthType = sshAuthType;
                    target.sshKeyPath = keyPath;
                    target.sshKeyPass = keyPassEncrypted;
                    target.remark = remark;
                    target.confirmConnect = ConfirmBox.IsChecked == true;
                    applyJumpHost(target);
                }
            });
            DialogResult = true;
            Close();
        }

        private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
            => WindowDragBehavior.OnHeaderMouseDown(this, e, allowDoubleClickMaximize: false);

        private void TitleBar_Close_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }
    }
}
