using System;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace LyRDM.Wpf
{
    public partial class SettingsWindow : Window
    {
        public SettingsWindow()
        {
            InitializeComponent();
            Loaded += SettingsWindow_Loaded;

            var lang = ConfigManager.LoadConfig()?.language;
            var item = LanguageCombo.Items.OfType<ComboBoxItem>()
                .FirstOrDefault(i => string.Equals(i.Tag as string, lang ?? "", StringComparison.OrdinalIgnoreCase));
            LanguageCombo.SelectedItem = item ?? LanguageCombo.Items[0];
            CredSspSwitch.IsChecked = CredSspHelper.IsCompatEnabled();

            var asm = Assembly.GetExecutingAssembly();
            var version = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                ?? asm.GetName().Version?.ToString(3)
                ?? "1.0.0";
            VersionText.Text = string.Format(Strings.VersionFormat, version);
        }

        private void SettingsWindow_Loaded(object sender, RoutedEventArgs e)
        {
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

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            var lang = (LanguageCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "";
            ConfigManager.UpdateConfig(cfg => cfg.language = lang);

            var wantCredSsp = CredSspSwitch.IsChecked == true;
            if (wantCredSsp != CredSspHelper.IsCompatEnabled())
            {
                if (!CredSspHelper.Apply(wantCredSsp))
                {
                    MessageBox.Show(Strings.CredSspApplyFailed, Strings.Tip,
                        MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }

            MessageBox.Show(Strings.RestartRequired, Strings.Tip,
                MessageBoxButton.OK, MessageBoxImage.Information);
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

        private void TitleBar_Close_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }
    }
}
