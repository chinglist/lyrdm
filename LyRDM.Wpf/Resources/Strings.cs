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
        public static string SshKeyPassLabel => Get(nameof(SshKeyPassLabel));
        public static string SshKeyPassHint => Get(nameof(SshKeyPassHint));
        public static string PwdShowPlain => Get(nameof(PwdShowPlain));
        public static string PwdHidePlain => Get(nameof(PwdHidePlain));
        public static string SshKeyPassTestTooltip => Get(nameof(SshKeyPassTestTooltip));
        public static string SshKeyPassTestSuccess => Get(nameof(SshKeyPassTestSuccess));
        public static string SshTestRunning => Get(nameof(SshTestRunning));
        public static string SshTestKeyLocalFailFormat => Get(nameof(SshTestKeyLocalFailFormat));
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
        public static string SshKeyFileFilter => Get(nameof(SshKeyFileFilter));
        public static string SshMsgWebViewInitFail => Get(nameof(SshMsgWebViewInitFail));
        public static string SshMsgMsgError => Get(nameof(SshMsgMsgError));
        public static string SshMsgHostUserEmpty => Get(nameof(SshMsgHostUserEmpty));
        public static string SshMsgKeyFileNotFound => Get(nameof(SshMsgKeyFileNotFound));
        public static string SshMsgKeyPassDecryptFail => Get(nameof(SshMsgKeyPassDecryptFail));
        public static string SshMsgConnectingFormat => Get(nameof(SshMsgConnectingFormat));
        public static string SshMsgConnectFailed => Get(nameof(SshMsgConnectFailed));
        public static string SshMsgSessionClosed => Get(nameof(SshMsgSessionClosed));
        public static string SshFileTransfer => Get(nameof(SshFileTransfer));
        public static string SshCurrentTargetFormat => Get(nameof(SshCurrentTargetFormat));
        public static string SshTransferFiles => Get(nameof(SshTransferFiles));
        public static string SshTransferQueue => Get(nameof(SshTransferQueue));
        public static string SshColName => Get(nameof(SshColName));
        public static string SshColSize => Get(nameof(SshColSize));
        public static string SshColModified => Get(nameof(SshColModified));
        public static string SshUpload => Get(nameof(SshUpload));
        public static string SshDownload => Get(nameof(SshDownload));
        public static string SshCtxCopy => Get(nameof(SshCtxCopy));
        public static string SshCtxCut => Get(nameof(SshCtxCut));
        public static string SshCtxPaste => Get(nameof(SshCtxPaste));
        public static string SshCtxRename => Get(nameof(SshCtxRename));
        public static string SshEditSelectFileFirst => Get(nameof(SshEditSelectFileFirst));
        public static string SshEditLargeConfirmFormat => Get(nameof(SshEditLargeConfirmFormat));
        public static string SshEditPreparingFormat => Get(nameof(SshEditPreparingFormat));
        public static string SshEditOpenedFormat => Get(nameof(SshEditOpenedFormat));
        public static string SshEditFallbackNotepadFormat => Get(nameof(SshEditFallbackNotepadFormat));
        public static string SshEditSyncedFormat => Get(nameof(SshEditSyncedFormat));
        public static string SshEditSyncFailedFormat => Get(nameof(SshEditSyncFailedFormat));
        public static string SshEditUnsyncedCloseFormat => Get(nameof(SshEditUnsyncedCloseFormat));
        public static string SshEditKeptLocalFormat => Get(nameof(SshEditKeptLocalFormat));
        public static string SshCtxOpenWith => Get(nameof(SshCtxOpenWith));
        public static string SshCtxCopiedFormat => Get(nameof(SshCtxCopiedFormat));
        public static string SshCtxCutFormat => Get(nameof(SshCtxCutFormat));
        public static string SshCtxPasteProgressFormat => Get(nameof(SshCtxPasteProgressFormat));
        public static string SshCtxPasteDoneFormat => Get(nameof(SshCtxPasteDoneFormat));
        public static string SshCtxPasteSkippedSuffix => Get(nameof(SshCtxPasteSkippedSuffix));
        public static string SshCtxRenamePrompt => Get(nameof(SshCtxRenamePrompt));
        public static string SshCtxRenameInvalid => Get(nameof(SshCtxRenameInvalid));
        public static string SshCtxRenameExistsFormat => Get(nameof(SshCtxRenameExistsFormat));
        public static string SshCtxRenameDoneFormat => Get(nameof(SshCtxRenameDoneFormat));
        public static string SshCtxOk => Get(nameof(SshCtxOk));
        public static string SshCtxDeleteConfirmFormat => Get(nameof(SshCtxDeleteConfirmFormat));
        public static string SshCtxDeleteDoneFormat => Get(nameof(SshCtxDeleteDoneFormat));
        public static string SshCtxDownloadFolderDesc => Get(nameof(SshCtxDownloadFolderDesc));
        public static string SshCtxPasteSameServerOnly => Get(nameof(SshCtxPasteSameServerOnly));
        public static string SshOpenWithCancelled => Get(nameof(SshOpenWithCancelled));
        public static string SshOpenWithFallbackFormat => Get(nameof(SshOpenWithFallbackFormat));
        public static string SshOpenWithOpenedFormat => Get(nameof(SshOpenWithOpenedFormat));
        public static string SshDirConnecting => Get(nameof(SshDirConnecting));
        public static string SshDirLoading => Get(nameof(SshDirLoading));
        public static string SshDirLoadFailedFormat => Get(nameof(SshDirLoadFailedFormat));
        public static string SshDirEmpty => Get(nameof(SshDirEmpty));
        public static string SshDirUp => Get(nameof(SshDirUp));
        public static string SshDirRefresh => Get(nameof(SshDirRefresh));
        public static string SshDirNoTarget => Get(nameof(SshDirNoTarget));
        public static string SshTransferCancel => Get(nameof(SshTransferCancel));
        public static string SshTransferStateCanceled => Get(nameof(SshTransferStateCanceled));
        public static string SshTransferStateFailedFormat => Get(nameof(SshTransferStateFailedFormat));
        public static string SshSelectFileFirst => Get(nameof(SshSelectFileFirst));
        public static string SshUploadTargetNotReady => Get(nameof(SshUploadTargetNotReady));
        public static string SshQueueEmpty => Get(nameof(SshQueueEmpty));
        public static string HostKeyTrustTitle => Get(nameof(HostKeyTrustTitle));
        public static string HostKeyMismatchTitle => Get(nameof(HostKeyMismatchTitle));
        public static string HostKeyFirstBody => Get(nameof(HostKeyFirstBody));
        public static string HostKeyMismatchBody => Get(nameof(HostKeyMismatchBody));
        public static string HostKeyAddressFormat => Get(nameof(HostKeyAddressFormat));
        public static string HostKeyAlgFormat => Get(nameof(HostKeyAlgFormat));
        public static string HostKeyOldLabel => Get(nameof(HostKeyOldLabel));
        public static string HostKeyNewLabel => Get(nameof(HostKeyNewLabel));
        public static string HostKeyFingerprintLabel => Get(nameof(HostKeyFingerprintLabel));
        public static string HostKeyFirstTip => Get(nameof(HostKeyFirstTip));
        public static string HostKeyMismatchTip => Get(nameof(HostKeyMismatchTip));
        public static string HostKeyTrustSaveBtn => Get(nameof(HostKeyTrustSaveBtn));
        public static string HostKeyCancelBtn => Get(nameof(HostKeyCancelBtn));
        public static string HostKeyRejectBtn => Get(nameof(HostKeyRejectBtn));
        public static string HostKeyUpdateBtn => Get(nameof(HostKeyUpdateBtn));
        public static string SshHostKeyRejectedTip => Get(nameof(SshHostKeyRejectedTip));
        public static string SshDropUploadHintFormat => Get(nameof(SshDropUploadHintFormat));
        public static string SshDropNoFiles => Get(nameof(SshDropNoFiles));
        public static string SshDragOutDirTip => Get(nameof(SshDragOutDirTip));
        public static string SshDragPreparing => Get(nameof(SshDragPreparing));
        public static string SshDragPreparingTitleFormat => Get(nameof(SshDragPreparingTitleFormat));
        public static string SshDragReadyTitle => Get(nameof(SshDragReadyTitle));
        public static string SshDragPreparingPctFormat => Get(nameof(SshDragPreparingPctFormat));
        public static string SshDragReleasedContinueFormat => Get(nameof(SshDragReleasedContinueFormat));
        public static string SshDragHoldToTarget => Get(nameof(SshDragHoldToTarget));
        public static string SshDragOpenCache => Get(nameof(SshDragOpenCache));
        public static string SshDragProbeTip => Get(nameof(SshDragProbeTip));
        public static string SshOverwriteAskFormat => Get(nameof(SshOverwriteAskFormat));
        public static string SshOverwriteTitle => Get(nameof(SshOverwriteTitle));
        public static string JumpHostSectionTitle => Get(nameof(JumpHostSectionTitle));
        public static string JumpHostNotSet => Get(nameof(JumpHostNotSet));
        public static string JumpHostSetFormat => Get(nameof(JumpHostSetFormat));
        public static string JumpHostSettingsBtn => Get(nameof(JumpHostSettingsBtn));
        public static string JumpHostWindowTitle => Get(nameof(JumpHostWindowTitle));
        public static string JumpHostWindowHeader => Get(nameof(JumpHostWindowHeader));
        public static string JumpHostEnableLabel => Get(nameof(JumpHostEnableLabel));
        public static string JumpHostEnableHint => Get(nameof(JumpHostEnableHint));
        // 在线编辑（本地编辑器 + 保存自动回传）
    }
}
