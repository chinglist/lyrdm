using System.Resources;

namespace LyRDM.Wpf
{
    /// <summary>
    /// 强类型字符串资源入口，读取 Resources/Strings.resx 及对应语言的卫星程序集。
    /// 语言由 App.OnStartup 根据配置设置到 CurrentUICulture。
    /// </summary>
    public static class Strings
    {
        private static readonly ResourceManager Manager =
            new ResourceManager("LyRDM.Wpf.Resources.Strings", typeof(Strings).Assembly);

        private static string Get(string key) => Manager.GetString(key) ?? key;

        // 通用
        public static string AppTitle => Get(nameof(AppTitle));
        public static string AppSubtitle => Get(nameof(AppSubtitle));
        public static string Settings => Get(nameof(Settings));
        public static string Save => Get(nameof(Save));
        public static string Cancel => Get(nameof(Cancel));
        public static string Close => Get(nameof(Close));
        public static string Tip => Get(nameof(Tip));
        public static string Error => Get(nameof(Error));
        public static string Minimize => Get(nameof(Minimize));
        public static string Maximize => Get(nameof(Maximize));
        public static string Connect => Get(nameof(Connect));
        public static string Edit => Get(nameof(Edit));
        public static string Delete => Get(nameof(Delete));

        // 主窗口
        public static string SearchTip => Get(nameof(SearchTip));
        public static string NewConnection => Get(nameof(NewConnection));
        public static string CountFormat => Get(nameof(CountFormat));
        public static string CountMatchFormat => Get(nameof(CountMatchFormat));
        public static string EmptyTitle => Get(nameof(EmptyTitle));
        public static string EmptyHint => Get(nameof(EmptyHint));
        public static string QuickNew => Get(nameof(QuickNew));
        public static string ConnectConfirmTitle => Get(nameof(ConnectConfirmTitle));
        public static string ConnectConfirmFormat => Get(nameof(ConnectConfirmFormat));
        public static string DeleteConfirmTitle => Get(nameof(DeleteConfirmTitle));
        public static string DeleteConfirmFormat => Get(nameof(DeleteConfirmFormat));
        public static string SshNotImplemented => Get(nameof(SshNotImplemented));

        // 连接卡片
        public static string NoPreview => Get(nameof(NoPreview));
        public static string AutoGeneratePreview => Get(nameof(AutoGeneratePreview));
        public static string NamePlaceholder => Get(nameof(NamePlaceholder));
        public static string RemarkPlaceholder => Get(nameof(RemarkPlaceholder));
        public static string NoUsername => Get(nameof(NoUsername));
        public static string NoRemark => Get(nameof(NoRemark));

        // 新建/编辑连接
        public static string NewConnectionTitle => Get(nameof(NewConnectionTitle));
        public static string NewConnectionHeader => Get(nameof(NewConnectionHeader));
        public static string EditConnectionTitle => Get(nameof(EditConnectionTitle));
        public static string EditConnectionHeader => Get(nameof(EditConnectionHeader));
        public static string ConnectionType => Get(nameof(ConnectionType));
        public static string ProtocolRdp => Get(nameof(ProtocolRdp));
        public static string ProtocolSsh => Get(nameof(ProtocolSsh));
        public static string FieldName => Get(nameof(FieldName));
        public static string HostAddress => Get(nameof(HostAddress));
        public static string Port => Get(nameof(Port));
        public static string Username => Get(nameof(Username));
        public static string Password => Get(nameof(Password));
        public static string SshAuthType => Get(nameof(SshAuthType));
        public static string SshAuthPassword => Get(nameof(SshAuthPassword));
        public static string SshAuthKey => Get(nameof(SshAuthKey));
        public static string PrivateKeyFile => Get(nameof(PrivateKeyFile));
        public static string Browse => Get(nameof(Browse));
        public static string KeyPathRequired => Get(nameof(KeyPathRequired));
        public static string Remark => Get(nameof(Remark));
        public static string ConfirmBeforeConnect => Get(nameof(ConfirmBeforeConnect));
        public static string NameRequired => Get(nameof(NameRequired));
        public static string HostRequired => Get(nameof(HostRequired));

        // 会话窗口
        public static string RdpWindowTitle => Get(nameof(RdpWindowTitle));
        public static string SessionTitle => Get(nameof(SessionTitle));
        public static string IndependentWindow => Get(nameof(IndependentWindow));
        public static string RemoteFullScreen => Get(nameof(RemoteFullScreen));
        public static string RemoteFullScreenToggle => Get(nameof(RemoteFullScreenToggle));
        public static string ReturnToTab => Get(nameof(ReturnToTab));
        public static string CloseSession => Get(nameof(CloseSession));
        public static string InitRdpFailedFormat => Get(nameof(InitRdpFailedFormat));
        public static string ConnectingFormat => Get(nameof(ConnectingFormat));
        public static string DisconnectedFormat => Get(nameof(DisconnectedFormat));

        // 设置
        public static string Language => Get(nameof(Language));
        public static string LanguageSystem => Get(nameof(LanguageSystem));
        public static string LanguageZhCN => Get(nameof(LanguageZhCN));
        public static string LanguageEnUS => Get(nameof(LanguageEnUS));
        public static string CredSsp => Get(nameof(CredSsp));
        public static string CredSspSwitch => Get(nameof(CredSspSwitch));
        public static string CredSspDesc => Get(nameof(CredSspDesc));
        public static string RestartRequired => Get(nameof(RestartRequired));
        public static string CredSspApplyFailed => Get(nameof(CredSspApplyFailed));
        public static string VersionFormat => Get(nameof(VersionFormat));
        public static string SshWindowTitle => Get(nameof(SshWindowTitle));
        public static string SshReconnect => Get(nameof(SshReconnect));
    }
}
