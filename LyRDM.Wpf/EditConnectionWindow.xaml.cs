using System;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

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
                var isKeyAuth = isSsh && string.Equals(existing.sshAuthType, "key", StringComparison.OrdinalIgnoreCase);
                SshKeyRadio.IsChecked = isKeyAuth;
                SshPwdRadio.IsChecked = !isKeyAuth;
                RemarkBox.Text = existing.remark;
                ConfirmBox.IsChecked = existing.confirmConnect;
            }

            RefreshVisibility();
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
        }

        private void BrowseKeyBtn_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = Strings.PrivateKeyFile,
                Filter = "SSH Private Key (*.pem;*.key;id_rsa;id_ed25519)|*.pem;*.key;id_rsa;id_ed25519|All files (*.*)|*.*",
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

            if (string.IsNullOrWhiteSpace(port) || !int.TryParse(port, out _))
            {
                port = DefaultPort(protocol == "ssh");
            }

            var sshAuthType = useKey ? "key" : "password";

            ConfigManager.UpdateConfig(cfg =>
            {
                cfg.items = cfg.items ?? new System.Collections.Generic.List<ConfigModel.Items>();

                if (_existing == null)
                {
                    cfg.items.Add(new ConfigModel.Items
                    {
                        id = Guid.NewGuid(),
                        name = name,
                        address = $"{host}:{port}",
                        protocol = protocol,
                        username = user,
                        password = pwd,
                        sshAuthType = sshAuthType,
                        sshKeyPath = keyPath,
                        remark = remark,
                        confirmConnect = ConfirmBox.IsChecked == true
                    });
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
                    target.remark = remark;
                    target.confirmConnect = ConfirmBox.IsChecked == true;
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
