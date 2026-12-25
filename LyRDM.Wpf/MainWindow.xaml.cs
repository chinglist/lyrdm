using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace LyRDM.Wpf
{
    public partial class MainWindow : Window
    {
        private List<ConfigModel.Items> _allItems = new List<ConfigModel.Items>();
        private RdpWindow _rdpWindow;
        private SshWindow _sshWindow;

        public MainWindow()
        {
            InitializeComponent();
            Loaded += MainWindow_Loaded;
        }

        private void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            RefreshCards();
        }

        private void RefreshCards()
        {
            var cfg = ConfigManager.LoadConfig();
            _allItems = cfg?.items ?? new List<ConfigModel.Items>();
            ApplyFilter(SearchBox.Text);
        }

        private void UpdateCardThumbnail(Guid id, string path)
        {
            var card = CardsPanel.Children.OfType<ConnectionCard>()
                .FirstOrDefault(c => c.Item?.id == id);
            if (card == null)
            {
                RefreshCards();
                return;
            }

            if (card.Item != null)
                card.Item.thumbnail = path;
            card.RefreshThumbnail();
        }

        private void ApplyFilter(string keyword)
        {
            CardsPanel.Children.Clear();
            var kw = (keyword ?? "").Trim().ToLower();
            var list = _allItems.Where(it =>
                string.IsNullOrEmpty(kw) ||
                (it.name ?? "").ToLower().Contains(kw) ||
                (it.address ?? "").ToLower().Contains(kw) ||
                (it.remark ?? "").ToLower().Contains(kw) ||
                (it.username ?? "").ToLower().Contains(kw)
            ).ToList();

            CountText.Text = string.Format(Strings.CountFormat, _allItems.Count)
                + (list.Count != _allItems.Count ? string.Format(Strings.CountMatchFormat, list.Count) : "");
            EmptyState.Visibility = _allItems.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            foreach (var item in list)
            {
                var card = new ConnectionCard(item);
                card.ConnectRequested += Card_ConnectRequested;
                card.EditRequested += Card_EditRequested;
                card.DeleteRequested += Card_DeleteRequested;
                CardsPanel.Children.Add(card);
            }
        }

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            ApplyFilter(SearchBox.Text);
        }

        private void NewBtn_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new EditConnectionWindow(null);
            if (dlg.ShowDialog() == true)
            {
                RefreshCards();
            }
        }

        private void Card_ConnectRequested(object sender, ConfigModel.Items item)
        {
            if (item.confirmConnect)
            {
                var result = MessageBox.Show(string.Format(Strings.ConnectConfirmFormat, item.name), Strings.ConnectConfirmTitle,
                    MessageBoxButton.OKCancel, MessageBoxImage.Warning);
                if (result != MessageBoxResult.OK) return;
            }

            if (string.Equals(item.protocol, "ssh", StringComparison.OrdinalIgnoreCase))
            {
                if (_sshWindow == null || !_sshWindow.IsLoaded)
                {
                    _sshWindow = new SshWindow();
                    _sshWindow.Closed += (s, ev) => { _sshWindow = null; };
                    _sshWindow.Show();
                }
                else if (_sshWindow.WindowState == WindowState.Minimized)
                {
                    _sshWindow.WindowState = WindowState.Maximized;
                }
                _sshWindow.Activate();
                _sshWindow.Connect(item);
                return;
            }

            if (_rdpWindow == null || !_rdpWindow.IsLoaded)
            {
                _rdpWindow = new RdpWindow();
                _rdpWindow.ThumbnailCaptured += (id, path) => UpdateCardThumbnail(id, path);
                _rdpWindow.Closed += (s, ev) => { _rdpWindow = null; };
                _rdpWindow.Show();
            }
            _rdpWindow.Activate();
            _rdpWindow.Connect(item);
        }

        private void Card_EditRequested(object sender, ConfigModel.Items item)
        {
            var dlg = new EditConnectionWindow(item);
            if (dlg.ShowDialog() == true)
            {
                RefreshCards();
            }
        }

        private void Card_DeleteRequested(object sender, ConfigModel.Items item)
        {
            var result = MessageBox.Show(string.Format(Strings.DeleteConfirmFormat, item.name), Strings.DeleteConfirmTitle,
                MessageBoxButton.OKCancel, MessageBoxImage.Question);
            if (result != MessageBoxResult.OK) return;

            ConfigManager.UpdateConfig(cfg => cfg.items.RemoveAll(a => a.id == item.id));
            RefreshCards();
        }

        private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
            => WindowDragBehavior.OnHeaderMouseDown(this, e);

        private void TitleBar_Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

        private void TitleBar_Maximize_Click(object sender, RoutedEventArgs e) => ToggleMaximize();

        private void SettingsBtn_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new SettingsWindow { Owner = this };
            dlg.ShowDialog();
        }

        private void TitleBar_Close_Click(object sender, RoutedEventArgs e) => Close();

        private void ToggleMaximize()
        {
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        }
    }
}
