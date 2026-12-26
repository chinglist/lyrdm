using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace LyRDM.Wpf
{
    public partial class SshWindow : Window
    {
        private readonly Dictionary<Guid, TabItem> _tabs = new Dictionary<Guid, TabItem>();
        private readonly Dictionary<Guid, SshTerminalControl> _sessions = new Dictionary<Guid, SshTerminalControl>();

        public SshWindow()
        {
            InitializeComponent();
            SessionTabs.SelectionChanged += SessionTabs_SelectionChanged;
            Closing += SshWindow_Closing;
            SftpDrawer.CloseRequested += (s, e) => SetDrawerVisible(false);
        }

        private void FileTransferBtn_Click(object sender, RoutedEventArgs e)
        {
            SetDrawerVisible(SftpDrawer.Visibility != Visibility.Visible);
        }

        private void SetDrawerVisible(bool visible)
        {
            SftpDrawer.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            FileTransferBtn.Background = new SolidColorBrush(Color.FromRgb(
                visible ? (byte)0xEF : (byte)0xFF,
                visible ? (byte)0xF6 : (byte)0xFF,
                visible ? (byte)0xFF : (byte)0xFF));
            FileTransferBtn.BorderBrush = new SolidColorBrush(Color.FromRgb(
                visible ? (byte)0x2F : (byte)0xBF,
                visible ? (byte)0x6B : (byte)0xDB,
                visible ? (byte)0xFF : (byte)0xFE));
            FileTransferBtn.FontWeight = visible ? FontWeights.SemiBold : FontWeights.Normal;
            UpdateDrawerTarget();
        }

        private void UpdateDrawerTarget()
        {
            if (SftpDrawer == null) return;
            string name = null;
            ConfigModel.Items item = null;
            if (SessionTabs.SelectedItem is TabItem t && t.Content is SshTerminalControl ctrl)
            {
                item = ctrl.CurrentItem;
                if (item != null) name = item.name;
            }
            SftpDrawer.SetTargetSession(name, item);
        }

        public void Connect(ConfigModel.Items item)
        {
            if (item == null) return;
            WindowState = WindowState.Maximized;

            // 同一连接已打开时直接切到对应标签，不重复建立会话
            if (_tabs.TryGetValue(item.id, out var existing))
            {
                SessionTabs.SelectedItem = existing;
                if (existing.Content is SshTerminalControl ctrl)
                    ctrl.FocusTerminal();
                return;
            }

            var terminal = new SshTerminalControl();
            AddTabFor(item, terminal);
            terminal.StartSession(item);
        }

        private void AddTabFor(ConfigModel.Items item, SshTerminalControl terminal)
        {
            var tab = new TabItem { Tag = item.id };
            tab.Header = SessionTabHeader.Create(item.name, (s, e) =>
            {
                e.Handled = true;
                CloseSession(item.id);
            });
            tab.Content = terminal;

            SessionTabs.Items.Add(tab);
            SessionTabs.SelectedItem = tab;
            _tabs[item.id] = tab;
            _sessions[item.id] = terminal;
        }

        private void CloseSession(Guid id)
        {
            if (_sessions.TryGetValue(id, out var ctrl))
            {
                _sessions.Remove(id);
                try { ctrl.DisposeSession(); } catch { }
            }
            if (_tabs.TryGetValue(id, out var tab))
            {
                _tabs.Remove(id);
                SessionTabs.Items.Remove(tab);
            }

            // 所有标签关完时自动收起窗口，下次点连接再重新打开
            SftpDrawer?.ReleaseSession(id);
            if (SessionTabs.Items.Count == 0 && IsLoaded)
                Close();
        }

        private void SessionTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (SessionTabs.SelectedItem is TabItem t && t.Content is SshTerminalControl ctrl)
                ctrl.FocusTerminal();
            UpdateDrawerTarget();
        }

        private void SshWindow_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (SftpDrawer != null && !SftpDrawer.DisposePanel())
            {
                e.Cancel = true; // 用户在“未回传修改”确认框里点了取消：不关闭 SSH 窗口，保留现场
                return;
            }

            foreach (var ctrl in _sessions.Values)
            {
                try { ctrl.DisposeSession(); } catch { }
            }
            _sessions.Clear();
            _tabs.Clear();
        }

        private void MinimizeBtn_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

        private void RestoreBtn_Click(object sender, RoutedEventArgs e) =>
            WindowState = (WindowState == WindowState.Maximized) ? WindowState.Normal : WindowState.Maximized;

        private void CloseBtn_Click(object sender, RoutedEventArgs e) => Close();

        private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
            => WindowDragBehavior.OnHeaderMouseDown(this, e);
    }
}
