Imports System.Globalization
Imports System.Security.Cryptography

Public Class Settings

    ''' <summary>
    ''' 常规模式的初始值。
    ''' <para>
    ''' 优先看 config.ini 里的 Offline：预设版释放时写 False（开箱直连），
    ''' 开源版写 True。这样发布版接手预设版留下的配置时，也能正确进入直连状态，
    ''' 而不是因为「自己没有内置预设」就退回常规模式。
    ''' </para>
    ''' <para>
    ''' 配置里没写时才退回编译期判断。用户手动改过的话，设置项本身会覆盖这个默认值。
    ''' </para>
    ''' </summary>
    Private Shared Function DpclDefaultOffline() As Boolean
        Try
            Dim FromFile As String = ModConfigFile.Read(ModConfigFile.SectionCloud, "Offline").Trim()
            If FromFile <> "" Then Return FromFile.Equals("True", StringComparison.OrdinalIgnoreCase)
        Catch
        End Try
        Return DstBotPresetApi = ""
    End Function
    ''' <summary>标题栏默认文本。</summary>
    Private Const DpclDefaultLogoText As String = "DPCL"
    Public Shared ReadOnly Entries As Dictionary(Of String, Setting) = (New List(Of Setting) From {
        New Setting("Identify", "", Source:=Sources.Registry),
        New Setting("WindowHeight", 550),
        New Setting("WindowWidth", 900),
        New Setting("AprilYear", 0, Source:=Sources.Registry, Encrypted:=True),
        New Setting("Potatoes", "", Source:=Sources.Registry, Encrypted:=True),
        New Setting("HintDownloadThread", False, Source:=Sources.Registry),
        New Setting("HintNotice", 0, Source:=Sources.Registry),
        New Setting("HintDownload", 0, Source:=Sources.Registry),
        New Setting("HintHide", False, Source:=Sources.Registry),
        New Setting("HintHandInstall", False, Source:=Sources.Registry),
        New Setting("HintBuy", False, Source:=Sources.Registry),
        New Setting("HintClearRubbish", 0, Source:=Sources.Registry),
        New Setting("HintUpdateMod", False, Source:=Sources.Registry),
        New Setting("HintCustomCommand", False, Source:=Sources.Registry),
        New Setting("HintCustomWarn", False, Source:=Sources.Registry),
        New Setting("HintMoreAdvancedSetup", False, Source:=Sources.Registry),
        New Setting("HintIndieSetup", False, Source:=Sources.Registry),
        New Setting("HintExportConfig", False, Source:=Sources.Registry),
        New Setting("HintSnapshot", False, Source:=Sources.Registry),
        New Setting("SystemEulaVersion", 0, Source:=Sources.Registry),
        New Setting("SystemCount", 0, Source:=Sources.Registry, Encrypted:=True),
        New Setting("SystemLaunchCount", 0, Source:=Sources.Registry, Encrypted:=True),
        New Setting("SystemLastVersionReg", 0, Source:=Sources.Registry, Encrypted:=True),
        New Setting("SystemConfigMigrationVersion", 0, Source:=Sources.Registry),
        New Setting("MigrationWindowType5Done", False, Source:=Sources.Registry),
        New Setting("MigrationThemeListV2Done", False, Source:=Sources.Registry),
        New Setting("MigrationTheme13ResetDone", False, Source:=Sources.Registry),
        New Setting("MigrationTheme12ResetDone", False, Source:=Sources.Registry),
        New Setting("MigrationHelpUnhidden", False, Source:=Sources.Registry),
        New Setting("MigrationJvmResetDone", False, Source:=Sources.Registry),
        New Setting("SystemHighestBetaVersionReg", 0, Source:=Sources.Registry, Encrypted:=True),
        New Setting("SystemHighestAlphaVersionReg", 0, Source:=Sources.Registry, Encrypted:=True),
        New Setting("SystemHelpVersion", 0, Source:=Sources.Registry),
        New Setting("SystemDebugMode", False, Source:=Sources.Registry, OnChanged:=Sub() Logger.Instance.MinLevel = If(ModeDebug, LogLevel.Trace, LogLevel.Info)),
        New Setting("SystemDebugAnim", 9, Source:=Sources.Registry),
        New Setting("SystemDebugDelay", False, Source:=Sources.Registry),
        New Setting("SystemDebugSkipCopy", False, Source:=Sources.Registry),
        New Setting("SystemSystemCache", "", Source:=Sources.Registry),
        New Setting("SystemSystemUpdate", 0), '0=仅正式版，1=尝鲜预览版（包含预发布）
        New Setting("SystemInstalledReleaseVersion", "", Source:=Sources.Registry), '上次自动更新安装的完整 Release 标签，用于比较同核心预览版与正式版
        New Setting("SystemSystemTelemetry", True, Source:=Sources.Registry),
        New Setting("CacheDrops", "", Source:=Sources.Registry),
        New Setting("CacheConfig", 0, Source:=Sources.Registry),
        New Setting("CacheExportConfig", "", Source:=Sources.Registry),
        New Setting("CacheSavedPageUrl", "", Source:=Sources.Registry),
        New Setting("CacheSavedPageVersion", "", Source:=Sources.Registry),
        New Setting("CacheMsOAuthRefresh", "", Source:=Sources.Registry, Encrypted:=True),
        New Setting("CacheMsAccess", "", Source:=Sources.Registry, Encrypted:=True),
        New Setting("CacheMsProfileJson", "", Source:=Sources.Registry, Encrypted:=True),
        New Setting("CacheMsUuid", "", Source:=Sources.Registry, Encrypted:=True),
        New Setting("CacheMsName", "", Source:=Sources.Registry, Encrypted:=True),
        New Setting("CacheMsV2Migrated", False, Source:=Sources.Registry),
        New Setting("CacheMsV2OAuthRefresh", "", Source:=Sources.Registry, Encrypted:=True),
        New Setting("CacheMsV2Access", "", Source:=Sources.Registry, Encrypted:=True),
        New Setting("CacheMsV2ProfileJson", "", Source:=Sources.Registry, Encrypted:=True),
        New Setting("CacheMsV2Uuid", "", Source:=Sources.Registry, Encrypted:=True),
        New Setting("CacheMsV2Name", "", Source:=Sources.Registry, Encrypted:=True),
        New Setting("CacheMsV2Expires", 0L, Source:=Sources.Registry, Encrypted:=True),
        New Setting("CacheNideAccess", "", Source:=Sources.Registry, Encrypted:=True),
        New Setting("CacheNideClient", "", Source:=Sources.Registry, Encrypted:=True),
        New Setting("CacheNideUuid", "", Source:=Sources.Registry, Encrypted:=True),
        New Setting("CacheNideName", "", Source:=Sources.Registry, Encrypted:=True),
        New Setting("CacheNideUsername", "", Source:=Sources.Registry, Encrypted:=True),
        New Setting("CacheNidePass", "", Source:=Sources.Registry, Encrypted:=True),
        New Setting("CacheNideServer", "", Source:=Sources.Registry, Encrypted:=True),
        New Setting("CacheAuthAccess", "", Source:=Sources.Registry, Encrypted:=True),
        New Setting("CacheAuthClient", "", Source:=Sources.Registry, Encrypted:=True),
        New Setting("CacheAuthUuid", "", Source:=Sources.Registry, Encrypted:=True),
        New Setting("CacheAuthName", "", Source:=Sources.Registry, Encrypted:=True),
        New Setting("CacheAuthUsername", "", Source:=Sources.Registry, Encrypted:=True),
        New Setting("CacheAuthPass", "", Source:=Sources.Registry, Encrypted:=True),
        New Setting("CacheAuthServerServer", "", Source:=Sources.Registry, Encrypted:=True),
        New Setting("CacheAuthServerName", "", Source:=Sources.Registry, Encrypted:=True),
        New Setting("CacheAuthServerRegister", "", Source:=Sources.Registry, Encrypted:=True),
        New Setting("CacheDownloadFolder", "", Source:=Sources.Registry),
        New Setting("CacheJavaListVersion", 0, Source:=Sources.Registry),
        New Setting("LoginRemember", True, Source:=Sources.Registry, Encrypted:=True),
        New Setting("LoginLegacyName", "", Source:=Sources.Registry, Encrypted:=True),
        New Setting("LoginMsJson", "{}", Source:=Sources.Registry, Encrypted:=True), '{UserName: OAuthToken, ...}
        New Setting("LoginNideEmail", "", Source:=Sources.Registry, Encrypted:=True),
        New Setting("LoginNidePass", "", Source:=Sources.Registry, Encrypted:=True),
        New Setting("LoginAuthEmail", "", Source:=Sources.Registry, Encrypted:=True),
        New Setting("LoginAuthPass", "", Source:=Sources.Registry, Encrypted:=True),
        New Setting("LoginType", McLoginType.Legacy, Source:=Sources.Registry),
        New Setting("LoginPageType", 0),
        New Setting("LaunchSkinID", "", Source:=Sources.Registry, OnChanged:=Sub() PageLaunchLeft.SkinLegacy.Start()),
        New Setting("LaunchSkinType", 0, Source:=Sources.Registry, OnChanged:=AddressOf PageSetupUI.UpdateSkinType),
        New Setting("LaunchSkinSlim", False, Source:=Sources.Registry),
        New Setting("LaunchFolderSelect", ""),
        New Setting("LaunchFolders", "", Source:=Sources.Registry),
        New Setting("LaunchArgumentTitle", ""),
        New Setting("LaunchArgumentInfo", "DPCL"),
        New Setting("LaunchArgumentJavaSelect", "", Source:=Sources.Registry),
        New Setting("LaunchArgumentJavaAll", "[]", Source:=Sources.Registry),
        New Setting("LaunchArgumentIndie", 0),
        New Setting("LaunchArgumentIndieV2", 4),
        New Setting("LaunchArgumentVisible", 5, Source:=Sources.Registry),
        New Setting("LaunchArgumentPriority", 1, Source:=Sources.Registry),
        New Setting("LaunchArgumentWindowWidth", 854),
        New Setting("LaunchArgumentWindowHeight", 480),
        New Setting("LaunchArgumentWindowType", 1),
        New Setting("LaunchArgumentHanhua", 0), '默认不自动下载或启用汉化；用户可在设置中自行选择。档位见 ModHanhua.HanhuaMode：0 无，1 仅汉化资源包，2 全部启用，3 仅通用拼音搜索
        New Setting("LaunchArgumentHanhuaDefaultOffMigrated", False), '旧版本自动保存的“全部启用”默认值是否已迁移为不自动汉化
        New Setting("LaunchArgumentRam", False, Source:=Sources.Registry),
        New Setting("LaunchAdvanceJvm", "-XX:-OmitStackTraceInFastThrow -Djdk.lang.Process.allowAmbiguousCommands=True -Dfml.ignoreInvalidMinecraftCertificates=True -Dfml.ignorePatchDiscrepancies=True"),
        New Setting("LaunchAdvanceGame", ""),
        New Setting("LaunchAdvanceRun", ""),
        New Setting("LaunchAdvanceRunWait", True),
        New Setting("LaunchAdvanceDisableJLW", False),
        New Setting("LaunchAdvanceDisableLUA", False),
        New Setting("LaunchAdvanceGraphicCard", True, Source:=Sources.Registry),
        New Setting("LaunchAdvanceGC", 4),
        New Setting("LaunchRamType", 0, OnChanged:=AddressOf PageSetupLaunch.UpdateRamType),
        New Setting("LaunchRamCustom", 15),
        New Setting("LinkLastAutoJoinInviteCode", "", Source:=Sources.Registry),
        New Setting("LinkLatencyMode", 0, Source:=Sources.Registry),
        New Setting("LinkCustomPeer", ""),
        New Setting("LinkPreferredPeer", ""),
        New Setting("LinkEasyTierVersion", -1, Source:=Sources.Registry),
        New Setting("ToolHelpChinese", True, Source:=Sources.Registry),
        New Setting("ToolDownloadThread", 63, Source:=Sources.Registry),
        New Setting("ToolDownloadSpeed", 42, Source:=Sources.Registry, OnChanged:=AddressOf UpdateNetTaskSpeedLimitHigh),
        New Setting("ToolDownloadSource", 1, Source:=Sources.Registry),
        New Setting("ToolDownloadVersion", 1, Source:=Sources.Registry),
        New Setting("ToolDownloadIpProtocol", 0, Source:=Sources.Registry),
        New Setting("ToolDownloadTranslate", 0, Source:=Sources.Registry),
        New Setting("ToolDownloadTranslateV2", 1, Source:=Sources.Registry),
        New Setting("ToolDownloadCert", True, Source:=Sources.Registry, OnChanged:=AddressOf ShouldValidateSslCertificateOnLogin),
        New Setting("ToolDownloadMod", 2, Source:=Sources.Registry),
        New Setting("ToolModLocalNameStyle", 0, Source:=Sources.Registry),
        New Setting("ToolDownloadTranslateDescription", True, Source:=Sources.Registry),
        New Setting("ToolUpdateRelease", False, Source:=Sources.Registry),
        New Setting("ToolUpdateSnapshot", False, Source:=Sources.Registry),
        New Setting("ToolUpdateReleaseLast", "", Source:=Sources.Registry),
        New Setting("ToolUpdateSnapshotLast", "", Source:=Sources.Registry),
        New Setting("UiLauncherTransparent", 600, OnChanged:=AddressOf FormMain.UpdateLauncherOpacity), '背景不透明度，沿用旧键避免丢配置
        New Setting("UiLauncherControlOpacity", 600, OnChanged:=AddressOf FormMain.UpdateLauncherOpacity),
        New Setting("UiLauncherHue", 180, OnChanged:=AddressOf RefreshCustomThemePalette),
        New Setting("UiLauncherSat", 80, OnChanged:=AddressOf RefreshCustomThemePalette),
        New Setting("UiLauncherDelta", 90, OnChanged:=AddressOf RefreshCustomThemePalette),
        New Setting("UiLauncherLight", 20, OnChanged:=AddressOf RefreshCustomThemePalette),
        New Setting("UiLauncherTheme", 0, OnChanged:=AddressOf ThemeRefresh),
        New Setting("UiLauncherCustomColor1", "", OnChanged:=AddressOf RefreshCustomThemePalette), '9 个主题色的定制覆盖：0xRRGGBB，空串表示不覆盖
        New Setting("UiLauncherCustomColor2", "", OnChanged:=AddressOf RefreshCustomThemePalette),
        New Setting("UiLauncherCustomColor3", "", OnChanged:=AddressOf RefreshCustomThemePalette),
        New Setting("UiLauncherCustomColor4", "", OnChanged:=AddressOf RefreshCustomThemePalette),
        New Setting("UiLauncherCustomColor5", "", OnChanged:=AddressOf RefreshCustomThemePalette),
        New Setting("UiLauncherCustomColor6", "", OnChanged:=AddressOf RefreshCustomThemePalette),
        New Setting("UiLauncherCustomColor7", "", OnChanged:=AddressOf RefreshCustomThemePalette),
        New Setting("UiLauncherCustomColor8", "", OnChanged:=AddressOf RefreshCustomThemePalette),
        New Setting("UiLauncherCustomColor9", "", OnChanged:=AddressOf RefreshCustomThemePalette),
        New Setting("UiLauncherHighContrastAccent", "", OnChanged:=AddressOf RefreshHighContrastAccent), '高对比度强调亮色：0xRRGGBB，空串使用内置黑底白字金黄配色
        New Setting("UiLauncherThemeHide", "0|1|2|3|4", Source:=Sources.Registry, Encrypted:=True),
        New Setting("UiLauncherThemeHide2", "0|1|2|3|4", Source:=Sources.Registry, Encrypted:=True),
        New Setting("UiLauncherLogo", True),
        New Setting("UiLauncherEmail", False),
        New Setting("UiBackgroundColorful", False, OnChanged:=Sub() ThemeRefresh()), '不传入参数
        New Setting("UiBackgroundOpacity", 1000, OnChanged:=AddressOf FormMain.UpdateBackgroundAndTitleBar),
        New Setting("UiBackgroundBlur", 0, OnChanged:=AddressOf FormMain.UpdateBackgroundAndTitleBar),
        New Setting("UiBackgroundSuit", 0, OnChanged:=AddressOf FormMain.UpdateBackgroundAndTitleBar),
        New Setting("UiCustomType", 0, OnChanged:=AddressOf PageSetupUI.OnMainPageTypeChanged),
        New Setting("UiCustomPreset", 0),
        New Setting("UiCustomNet", ""),
        New Setting("UiLogoType", 2, OnChanged:=AddressOf FormMain.UpdateBackgroundAndTitleBar),
        New Setting("UiLogoText", DpclDefaultLogoText, OnChanged:=AddressOf FormMain.UpdateBackgroundAndTitleBar),
        New Setting("UiLogoLeft", False, OnChanged:=AddressOf FormMain.UpdateBackgroundAndTitleBar),
        New Setting("UiMusicVolume", 500),
        New Setting("UiMusicStop", False),
        New Setting("UiMusicStart", False),
        New Setting("UiMusicRandom", True),
        New Setting("UiMusicAuto", True),
        New Setting("DstOAuthClientId", "", Source:=Sources.Registry, Encrypted:=True), '凭据走加密注册表，留空则用内置值
        New Setting("DstCurseForgeKey", "", Source:=Sources.Registry, Encrypted:=True),
        New Setting("DstSyncedClientId", "", Source:=Sources.Registry, Encrypted:=True), '预设服务器下发的那份，优先级低于用户手填
        New Setting("DstSyncedCurseForgeKey", "", Source:=Sources.Registry, Encrypted:=True),
         New Setting("DstBotApiUrl", ""),
        New Setting("DstBotGroupId", ""),
        New Setting("DstGroupId", ""),
        New Setting("DstGroupName", ""),
        New Setting("DstOfflineMode", DpclDefaultOffline()),
        New Setting("DstOfflineShowServers", True),
        New Setting("DstNeMusicLevel", "standard"),
        New Setting("DstDisclaimerAgreed", False),
        New Setting("DstGuideSeen", False),
        New Setting("DstGtnhProgressPlayer", ""),
        New Setting("DstLastAnnounceVersion", ""),
        New Setting("DstHomeOrder", "servers,report,bot"),
        New Setting("DstSeenReports", ""),
        New Setting("DstQqMode", False),
        New Setting("DstDarkMode", False),
        New Setting("DstAppearance", 0),
        New Setting("DstAppearanceAsked", False),
        New Setting("DstAppearanceAskedVersion", ""),
        New Setting("MsClientId", ""),
        New Setting("DstHomeShowServers", True),
        New Setting("DstHomeShowReport", True),
        New Setting("DstHomeShowBot", True),
        New Setting("DstShowPing", True, OnChanged:=AddressOf PageLaunchRight.OnShowPingChanged),
        New Setting("DstScreenshotFavMode", 1), '截图收藏策略：0=只记路径 1=复制到启动器目录 2=复制到系统图片目录
        New Setting("DstAiInvokeMode", 0), '调用 Deepseek CE 的方式：0=仅填充内容 1=填充并发送
        New Setting("DstAiEnabled", True), '是否启用 Deepseek CE 的 AI 功能（百宝箱里的总开关）；默认开，用户不想要再自己关
        New Setting("DstGameOverlayEnabled", False, Source:=Sources.AppData, OnChanged:=AddressOf DstGameOverlay.OnRuntimeSettingChanged), '悬浮窗总开关，默认关闭；仅保存在 AppData 启动器数据目录
        New Setting("DstGameOverlayMode", "game", Source:=Sources.AppData, OnChanged:=AddressOf DstGameOverlay.OnRuntimeSettingChanged), '悬浮窗显示时机：resident=始终显示，game=当游戏启动时（默认）
        New Setting("DstGameOverlayShowDuration", True, Source:=Sources.AppData), '游戏悬浮窗是否显示正在运行的游戏时长；False 时保留悬浮窗但隐藏时长文本
        New Setting("DstGameOverlayDurationFormat", 0, Source:=Sources.AppData, OnChanged:=AddressOf DstGameOverlay.OnDurationFormatSettingChanged), '悬浮窗游戏时长的显示方式：0=时:分:秒，1=时:分:秒.毫秒，2=秒，3=毫秒
        New Setting("DstGameOverlayShowTimer", False, Source:=Sources.AppData), '悬浮窗是否显示独立纯计时器；点击计时标签会清零
        New Setting("DstGameOverlayTimerFormat", 0, Source:=Sources.AppData), '纯计时器的显示方式：0=时:分:秒，1=时:分:秒.毫秒，2=秒，3=毫秒
        New Setting("DstGameOverlayShowCpu", False, Source:=Sources.AppData, OnChanged:=AddressOf DstGameOverlay.OnDisplaySettingChanged), '悬浮窗是否显示全系统 CPU 占用百分比
        New Setting("DstGameOverlayShowGpu", False, Source:=Sources.AppData, OnChanged:=AddressOf DstGameOverlay.OnDisplaySettingChanged), '悬浮窗是否显示 GPU 占用百分比
        New Setting("DstGameOverlayShowMemory", False, Source:=Sources.AppData, OnChanged:=AddressOf DstGameOverlay.OnDisplaySettingChanged), '悬浮窗是否显示物理内存占用百分比
        New Setting("DstGameOverlayShowNetwork", False, Source:=Sources.AppData, OnChanged:=AddressOf DstGameOverlay.OnDisplaySettingChanged), '悬浮窗是否显示网络上传与下载速度
        New Setting("DstGameOverlayShowBackground", True, Source:=Sources.AppData, OnChanged:=AddressOf DstGameOverlay.OnAppearanceSettingChanged), '悬浮窗是否绘制背景；False 时仅显示文字
        New Setting("DstGameOverlayTextRgbEnabled", False, Source:=Sources.AppData, OnChanged:=AddressOf DstGameOverlay.OnAppearanceSettingChanged), '文字彩色开关：开启时前景使用流动多色RGB光谱；关闭时使用DstGameOverlayTextColor实色，与发光开关互相独立
        New Setting("DstGameOverlayTextRgbGlowEnabled", False, Source:=Sources.AppData, OnChanged:=AddressOf DstGameOverlay.OnAppearanceSettingChanged), '文字发光开关：开启时文字外叠加流动彩色RGB光晕；关闭时移除Effect；旧版单开关开启状态首次升级时复制到本项
        New Setting("DstGameOverlayFontFamily", "Consolas", Source:=Sources.AppData, OnChanged:=AddressOf DstGameOverlay.OnAppearanceSettingChanged), '悬浮窗时长文本字体族名称
        New Setting("DstGameOverlayFontSize", 18, Source:=Sources.AppData, OnChanged:=AddressOf DstGameOverlay.OnAppearanceSettingChanged), '悬浮窗时长文本字号（8..48）
        New Setting("DstGameOverlayTextColor", &H4A3D34, Source:=Sources.AppData, OnChanged:=AddressOf DstGameOverlay.OnAppearanceSettingChanged), '普通文字颜色，WinAPI COLORREF（0x00BBGGRR），默认 #343D4A；启用RGB光效时由流动光谱覆盖
        New Setting("DstGameOverlayBackgroundColor", &HFFFFFF, Source:=Sources.AppData, OnChanged:=AddressOf DstGameOverlay.OnAppearanceSettingChanged), '背景卡片颜色，WinAPI COLORREF，默认白色；始终以该实色绘制背景（不再提供毛玻璃/液态玻璃）
        New Setting("DstGameOverlayOverallScale", 100, Source:=Sources.AppData, OnChanged:=AddressOf DstGameOverlay.OnAppearanceSettingChanged), '悬浮窗整体缩放百分比（50..200），包括文字、背景和阴影留白
        New Setting("DstGameOverlayBackgroundScale", 65, Source:=Sources.AppData, OnChanged:=AddressOf DstGameOverlay.OnAppearanceSettingChanged), '悬浮窗背景横向缩放百分比（15..150），默认65%；沿用旧键名兼容已有配置
        New Setting("DstGameOverlayBackgroundScaleY", 65, Source:=Sources.AppData, OnChanged:=AddressOf DstGameOverlay.OnAppearanceSettingChanged), '悬浮窗背景纵向缩放百分比（15..150），默认65%；文字不随背景缩放
        New Setting("DstGameOverlayMoveMode", "follow", Source:=Sources.AppData, OnChanged:=AddressOf DstGameOverlay.OnMoveModeSettingChanged), '悬浮窗移动方式：follow=跟随游戏（默认），free=自由移动
        New Setting("DstGameOverlayFollowXPercent", 82.0, Source:=Sources.AppData), '跟随游戏时悬浮窗中心相对游戏窗口宽度的百分比（0..100，可带小数）
        New Setting("DstGameOverlayFollowYPercent", 16.0, Source:=Sources.AppData), '跟随游戏时悬浮窗中心相对游戏窗口高度的百分比（0..100，可带小数）
        New Setting("DstGameOverlayHasFreePosition", False, Source:=Sources.AppData), '是否已保存过自由移动模式的绝对屏幕位置
        New Setting("DstGameOverlayFreeLeft", 0.0, Source:=Sources.AppData), '自由移动模式独立保存的绝对 Left（WPF DIP）
        New Setting("DstGameOverlayFreeTop", 0.0, Source:=Sources.AppData), '自由移动模式独立保存的绝对 Top（WPF DIP）
        New Setting("DstPopupMode", 1), '弹窗模式：0=无弹窗（只屏蔽通知，确认框照常） 1=免打扰（不弹群公告） 2=全部
        New Setting("DstBotToken", "", Source:=Sources.Registry, Encrypted:=True),
        New Setting("DstPresetBotToken", "", Source:=Sources.Registry, Encrypted:=True), '预设服务的 API 令牌，不再明文写入 config.ini
        New Setting("DstBotUseCustom", False),
        New Setting("DstQqNumber", ""),
        New Setting("DstQqUserKey", "", Source:=Sources.Registry, Encrypted:=True),
        New Setting("DstQqBoundService", ""), '该 user_key 绑定的服务指纹；换服务后旧 key 不得复用
        New Setting("DstModeName", ""), 'QQ 登录上次用的游戏名
        New Setting("DstModeCredential", "", Source:=Sources.Registry, Encrypted:=True), 'QQ 登录凭据缓存（有效期内复用）
        New Setting("DstQqLastOkTicks", 0L),
        New Setting("DstQqBindDay", 0),
        New Setting("DstQqBindCount", 0),
        New Setting("DstQqBindToken", "", Source:=Sources.Registry, Encrypted:=True),
        New Setting("DstFavCloud", False),
        New Setting("DstPlayTimeCloud", True), '是否自动同步游戏时长到个人云变量 mcPlayTime
        New Setting("DstPlayTimeCloudLastSuccess", 0L), '最近一次游戏时长同步成功的本地时间 Ticks
        New Setting("DstPlayTimeCloudLastContext", ""), '最近一次成功同步所属的服务/账号指纹
        New Setting("DstFavorites", ""),
        New Setting("UiHiddenPageDownload", False, OnChanged:=AddressOf PageSetupUI.HiddenRefresh),
        New Setting("UiHiddenPageLink", False, OnChanged:=AddressOf PageSetupUI.HiddenRefresh),
        New Setting("UiHiddenPageSetup", False, OnChanged:=AddressOf PageSetupUI.HiddenRefresh),
        New Setting("UiHiddenPageOther", False, OnChanged:=AddressOf PageSetupUI.HiddenRefresh),
        New Setting("UiHiddenFunctionSelect", False, OnChanged:=AddressOf PageSetupUI.HiddenRefresh),
        New Setting("UiHiddenFunctionModUpdate", False, OnChanged:=AddressOf PageSetupUI.HiddenRefresh),
        New Setting("UiHiddenFunctionInstanceModify", False, OnChanged:=AddressOf PageSetupUI.HiddenRefresh),
        New Setting("UiHiddenFunctionHidden", False, OnChanged:=AddressOf PageSetupUI.HiddenRefresh),
        New Setting("UiHiddenSetupLaunch", False, OnChanged:=AddressOf PageSetupUI.HiddenRefresh),
        New Setting("UiHiddenSetupUi", False, OnChanged:=AddressOf PageSetupUI.HiddenRefresh),
        New Setting("UiHiddenSetupLink", False, OnChanged:=AddressOf PageSetupUI.HiddenRefresh),
        New Setting("UiHiddenSetupSystem", False, OnChanged:=AddressOf PageSetupUI.HiddenRefresh),
        New Setting("UiHiddenOtherHelp", False, OnChanged:=AddressOf PageSetupUI.HiddenRefresh),
        New Setting("UiHiddenOtherFeedback", False, OnChanged:=AddressOf PageSetupUI.HiddenRefresh),
        New Setting("UiHiddenOtherVote", False, OnChanged:=AddressOf PageSetupUI.HiddenRefresh),
        New Setting("UiHiddenOtherAbout", False, OnChanged:=AddressOf PageSetupUI.HiddenRefresh),
        New Setting("UiHiddenOtherTest", False, OnChanged:=AddressOf PageSetupUI.HiddenRefresh),
        New Setting("UiHiddenSetupDst", False, OnChanged:=AddressOf PageSetupUI.HiddenRefresh),
        New Setting("UiHiddenOtherChat", False, OnChanged:=AddressOf PageSetupUI.HiddenRefresh),
        New Setting("UiHiddenOtherReport", False, OnChanged:=AddressOf PageSetupUI.HiddenRefresh),
        New Setting("UiHiddenInstanceModpackVersion", False, OnChanged:=AddressOf PageSetupUI.HiddenRefresh),
        New Setting("UiHiddenInstanceSaves", False, OnChanged:=AddressOf PageSetupUI.HiddenRefresh),
        New Setting("UiHiddenInstanceResourcePack", False, OnChanged:=AddressOf PageSetupUI.HiddenRefresh),
        New Setting("UiHiddenInstanceShaderPack", False, OnChanged:=AddressOf PageSetupUI.HiddenRefresh),
        New Setting("UiHiddenInstanceFavorites", False, OnChanged:=AddressOf PageSetupUI.HiddenRefresh),
        New Setting("UiHiddenInstanceScreenshot", False, OnChanged:=AddressOf PageSetupUI.HiddenRefresh),
        New Setting("UiHiddenInstanceLogs", False, OnChanged:=AddressOf PageSetupUI.HiddenRefresh),
        New Setting("UiHiddenFunctionMy", False, OnChanged:=AddressOf PageSetupUI.HiddenRefresh),
        New Setting("UiHiddenLinkSettings", False, OnChanged:=AddressOf PageSetupUI.HiddenRefresh),
        New Setting("UiHiddenFunctionSaveDetail", False, OnChanged:=AddressOf PageSetupUI.HiddenRefresh),
        New Setting("UiHiddenToolDeepseek", False, OnChanged:=AddressOf PageSetupUI.HiddenRefresh),
        New Setting("UiHiddenToolMusic", False, OnChanged:=AddressOf PageSetupUI.HiddenRefresh),
        New Setting("UiHiddenToolDownloader", False, OnChanged:=AddressOf PageSetupUI.HiddenRefresh),
        New Setting("UiHiddenToolMemory", False, OnChanged:=AddressOf PageSetupUI.HiddenRefresh),
        New Setting("UiHiddenToolI18n", False, OnChanged:=AddressOf PageSetupUI.HiddenRefresh),
        New Setting("UiHiddenFunctionAutoHanhua", False, OnChanged:=AddressOf PageSetupUI.HiddenRefresh),
        New Setting("VersionAdvanceJvm", "", Source:=Sources.Instance),
        New Setting("VersionAdvanceGame", "", Source:=Sources.Instance),
        New Setting("VersionAdvanceAssets", 0, Source:=Sources.Instance),
        New Setting("VersionAdvanceAssetsV2", False, Source:=Sources.Instance),
        New Setting("VersionAdvanceRun", "", Source:=Sources.Instance),
        New Setting("VersionAdvanceRunWait", True, Source:=Sources.Instance),
        New Setting("VersionAdvanceDisableJLW", False, Source:=Sources.Instance),
        New Setting("VersionAdvanceDisableLUA", False, Source:=Sources.Instance),
        New Setting("VersionAdvanceDisableModUpdate", False, Source:=Sources.Instance),
        New Setting("VersionAdvanceGC", 0, Source:=Sources.Instance),
        New Setting("VersionRamType", 2, Source:=Sources.Instance, OnChanged:=AddressOf PageInstanceSetup.OnVersionRamTypeChanged),
        New Setting("VersionRamCustom", 15, Source:=Sources.Instance),
        New Setting("VersionRamOptimize", 0, Source:=Sources.Instance),
        New Setting("VersionArgumentTitle", "", Source:=Sources.Instance),
        New Setting("VersionArgumentInfo", "", Source:=Sources.Instance),
        New Setting("VersionArgumentIndie", -1, Source:=Sources.Instance),
        New Setting("VersionArgumentIndieV2", False, Source:=Sources.Instance),
        New Setting("VersionArgumentJavaSelect", "使用全局设置", Source:=Sources.Instance),
        New Setting("VersionArgumentJavaV2", 0, Source:=Sources.Instance),
        New Setting("VersionArgumentJavaRange", "", Source:=Sources.Instance),
        New Setting("VersionServerEnter", "", Source:=Sources.Instance),
        New Setting("VersionServerLogin", 0, Source:=Sources.Instance) With {.OnTransition = AddressOf PageInstanceSetup.OnVersionServerLoginChanged},
        New Setting("VersionServerNide", "", Source:=Sources.Instance),
        New Setting("VersionServerAuthRegister", "", Source:=Sources.Instance),
        New Setting("VersionServerAuthName", "", Source:=Sources.Instance),
        New Setting("VersionServerAuthServer", "", Source:=Sources.Instance)
    }).ToDictionary(Function(e) e.Key)

    ''' <summary>
    ''' 可能影响安全性的设置列表。
    ''' </summary>
    Public Shared UnsafeSettings As String() = {
        "LaunchAdvanceRun", "LaunchAdvanceJvm", "LaunchAdvanceGame", "UiCustomNet", "HintCustomCommand", "LaunchArgumentJavaAll", "LaunchArgumentJavaSelect",
        "SystemSystemCache", "LaunchFolderSelect", "LaunchFolders", "ToolDownloadCert", "CacheAuthServerServer",
        "VersionAdvanceRun", "VersionAdvanceJvm", "VersionAdvanceGame", "VersionArgumentJavaSelect", "VersionServerNide", "VersionServerAuthServer"
    }

    Public Enum Sources
        Normal
        Registry
        Instance
        ''' <summary>悬浮窗专用：写入 %AppData%\PCL\GameOverlay.ini，不随启动器位置或 Setup.ini 迁移丢失。</summary>
        AppData
    End Enum
    Public Class Setting
        Public Key As String
        Public Encrypted As Boolean
        Public DefaultValue As Object
        Public Source As Sources
        ''' <summary>
        ''' 当设置项的值实际被改变时触发，参数为新值。
        ''' </summary>
        Public OnChanged As Action(Of Object)
        ''' <summary>仅在需要区分切换前后状态时使用，参数依次为旧值和新值。</summary>
        Public OnTransition As Action(Of Object, Object)

        Public Sub NotifyChanged(OldValue As Object, NewValue As Object)
            OnChanged?.Invoke(NewValue)
            OnTransition?.Invoke(OldValue, NewValue)
        End Sub
        ''' <summary>
        ''' 该设置的值的实际类型。
        ''' </summary>
        Public Type As Type
        Public Sub New(Key As String, Value As Object, Optional Source As Sources = Sources.Normal, Optional Encrypted As Boolean = False, Optional OnChanged As Action(Of Object) = Nothing)
            Try
                Me.Key = Key
                Me.DefaultValue = Value
                Me.Encrypted = Encrypted
                Me.Source = Source
                Me.Type = If(Value, "").GetType
                Me.OnChanged = OnChanged
            Catch ex As Exception
                Logger.Error(ex, "初始化设置项失败") '#5095 的 fallback
            End Try
        End Sub

        ''' <summary>
        ''' 读取过的设置的缓存，若从未读取过则为 Nothing。
        ''' 若为版本独立设置，键为版本路径；否则，键为空字符串。
        ''' </summary>
        Public ValueCache As New ConcurrentDictionary(Of String, Object)
        Public Function GetCache(Instance As McInstance)
            Dim Key As String = If(Source = Sources.Instance, Instance.PathVersion, "")
            Dim Result = Nothing
            Return If(ValueCache.TryGetValue(Key, Result), Result, Nothing)
        End Function
        Public Sub [Set](Value As Object, Instance As McInstance)
            Dim Key As String = If(Source = Sources.Instance, Instance.PathVersion, "")
            ValueCache(Key) = Value
        End Sub

        ''' <summary>
        ''' 立即将当前的 Value 写入对应的注册表或文件。
        ''' </summary>
        Public Function Save(Optional Instance As McInstance = Nothing) As Boolean
            Dim Value As String = GetCache(Instance)
            Logger.Trace($"保存设置：{Key} {If(Encrypted, "", "= " & Value)}{If(Instance Is Nothing, "", $"（实例：{Instance?.PathVersion}）")}")
            If Encrypted Then
                Try
                    If Value Is Nothing Then Value = ""
                    Value = DesEncrypt(Value, "PCL" & Identify)
                Catch ex As Exception
                    Logger.Warn(ex, $"加密设置失败：{Key}")
                    Return False
                End Try
            End If
            Select Case Source
                Case Sources.Normal
                    Return WriteIni("Setup", Key, Value)
                Case Sources.Registry
                    Try
                        RegistryUtils.Write($"HKEY_CURRENT_USER\Software\{RegFolderOf(Key)}", Key, Value)
                        Return True
                    Catch ex As Exception
                        Logger.Warn(ex, $"写入注册表失败（{Key} → {Value}）", LogBehavior.Toast)
                        Return False
                    End Try
                Case Sources.Instance
                    If Instance Is Nothing Then Throw New Exception($"保存版本独立设置 {Key} 时未提供目标版本")
                    Return WriteIni(Instance.PathVersion & "PCL\Setup.ini", Key, Value)
                Case Sources.AppData
                    EnsureGameOverlayDataFolder()
                    Return WriteIni(GameOverlayDataPath(), Key, Value)
            End Select
            Return False
        End Function

    End Class

    ''' <summary>悬浮窗在 AppData 启动器数据目录中的持久化文件（独立于启动器目录的 Setup.ini）。</summary>
    Public Shared Function GameOverlayDataPath() As String
        Return Paths.AppData & "PCL\GameOverlay.ini"
    End Function
    Private Shared Sub EnsureGameOverlayDataFolder()
        DirectoryUtils.Create(Paths.AppData & "PCL\")
    End Sub

    ''' <summary>把旧版本误存于 Setup.ini 的同名悬浮窗键迁到 AppData；跟随坐标旧千分比换算为百分比。</summary>
    Private Shared Function TryMigrateGameOverlaySetting(Key As String, DefaultValue As String) As String
        If Key = "DstGameOverlayTextRgbGlowEnabled" Then
            '旧版本只有一个RGB开关，同时控制彩色和发光；升级时沿用旧开关状态作为发光初值，之后两项独立保存。
            Dim OverlayFile As String = GameOverlayDataPath()
            Dim PreviousRgb As String = ReadIni(OverlayFile, "DstGameOverlayTextRgbEnabled", "")
            If PreviousRgb <> "" Then
                Dim WasEnabled As Boolean
                If Boolean.TryParse(PreviousRgb, WasEnabled) Then
                    Dim Migrated As String = WasEnabled.ToString()
                    If Not WriteIni(OverlayFile, Key, Migrated) Then Return ""
                    Return Migrated
                End If
            End If
        End If
        If Key = "DstGameOverlayBackgroundColor" Then
            '旧版本把背景颜色拆成 R/G/B 三键：首次升级时合成 COLORREF 并移除旧键，保留用户原选择。
            Dim OverlayFile As String = GameOverlayDataPath()
            Dim OldR As String = ReadIni(OverlayFile, "DstGameOverlayBackgroundR", "")
            Dim OldG As String = ReadIni(OverlayFile, "DstGameOverlayBackgroundG", "")
            Dim OldB As String = ReadIni(OverlayFile, "DstGameOverlayBackgroundB", "")
            If OldR <> "" OrElse OldG <> "" OrElse OldB <> "" Then
                Dim R As Integer = 255, G As Integer = 255, B As Integer = 255
                If OldR <> "" Then Integer.TryParse(OldR, NumberStyles.Integer, CultureInfo.InvariantCulture, R)
                If OldG <> "" Then Integer.TryParse(OldG, NumberStyles.Integer, CultureInfo.InvariantCulture, G)
                If OldB <> "" Then Integer.TryParse(OldB, NumberStyles.Integer, CultureInfo.InvariantCulture, B)
                Dim Composed As Integer = Math.Max(0, Math.Min(255, R)) Or (Math.Max(0, Math.Min(255, G)) << 8) Or (Math.Max(0, Math.Min(255, B)) << 16)
                Dim ComposedText As String = Composed.ToString(CultureInfo.InvariantCulture)
                '目标先原子落盘，成功后才删除旧三键；写入失败时保留旧数据以便下次重试。
                If Not WriteIni(OverlayFile, Key, ComposedText) Then Return ""
                DeleteIniKey(OverlayFile, "DstGameOverlayBackgroundR")
                DeleteIniKey(OverlayFile, "DstGameOverlayBackgroundG")
                DeleteIniKey(OverlayFile, "DstGameOverlayBackgroundB")
                Return ComposedText
            End If
        End If
        Dim LegacyKey As String = Key
        If Key = "DstGameOverlayFollowXPercent" Then LegacyKey = "DstGameOverlayFollowXPermille"
        If Key = "DstGameOverlayFollowYPercent" Then LegacyKey = "DstGameOverlayFollowYPermille"
        Dim LegacyValue As String = ReadIni("Setup", LegacyKey, "")
        If LegacyValue = "" Then Return ""
        If LegacyKey.EndsWith("Permille", StringComparison.Ordinal) Then
            Dim OldPermille As Double
            If Not Double.TryParse(LegacyValue, NumberStyles.Float, CultureInfo.InvariantCulture, OldPermille) Then Return ""
            LegacyValue = (OldPermille / 10.0).ToString("0.###", CultureInfo.InvariantCulture)
        End If
        If Not WriteIni(GameOverlayDataPath(), Key, LegacyValue) Then Return ""
        DeleteIniKey("Setup", LegacyKey)
        Return LegacyValue
    End Function

    ''' <summary>
    ''' 改变某个设置项的值。
    ''' </summary>
    Public Shared Sub [Set](Key As String, Value As Object, Optional Instance As McInstance = Nothing)
        TrySet(Key, Value, Instance)
    End Sub

    ''' <summary>
    ''' 改变设置并返回是否真正落盘。持久化失败时回滚内存缓存，不触发变更事件。
    ''' </summary>
    Public Shared Function TrySet(Key As String, Value As Object, Optional Instance As McInstance = Nothing) As Boolean
        Dim Entry As Setting = Nothing
        If Not Entries.TryGetValue(Key, Entry) Then Throw New KeyNotFoundException("未找到设置项：" & Key)
        Try
            '判断是否一致
            Value = CTypeDynamic(Value, Entry.Type)
            If Entry.GetCache(Instance) Is Nothing Then [Get](Key, Instance)
            Dim OldValue As Object = Entry.GetCache(Instance)
            If OldValue = Value Then Return True
            '设置新值
            Entry.Set(Value, Instance)
            If Not Entry.Save(Instance) Then
                '持久化失败时回滚缓存，避免迁移逻辑误以为新值已经安全落盘。
                Entry.Set(OldValue, Instance)
                Logger.Warn($"设置未保存，已回滚内存值：{Key}")
                Return False
            End If
            '触发改变事件（必须在保存之后，以保证 VersionServerLogin 之类的在事件中读取到的是最新的值）
            Entry.NotifyChanged(OldValue, Value)
            Return True
        Catch ex As Exception
            Logger.Error(ex, $"设置设置项时出错（{Key}, {Value}）")
            Return False
        End Try
    End Function
    ''' <summary>
    ''' 写入某个未经加密的设置项。
    ''' 若该设置项经过了加密，则会抛出异常。
    ''' </summary>
    Public Shared Sub SetSafe(Key As String, Value As Object, Optional Instance As McInstance = Nothing)
        Dim Entry As Setting = Nothing
        If Not Entries.TryGetValue(Key, Entry) Then Throw New KeyNotFoundException("未找到设置项：" & Key)
        If Entry.Encrypted Then Throw New InvalidOperationException("禁止写入加密设置项：" & Key)
        If UnsafeSettings.Contains(Key) AndAlso Not CustomEvent.SafetyConfirm("即将修改设置：" & Key & " → " & Value) Then Return
        [Set](Key, Value, Instance)
    End Sub

    ''' <summary>
    ''' 获取某个设置项的值。
    ''' </summary>
    Public Shared Function [Get](Key As String, Optional Instance As McInstance = Nothing)
        Dim Entry As Setting = Nothing
        If Not Entries.TryGetValue(Key, Entry) Then Throw New KeyNotFoundException("未找到设置项：" & Key)
        Dim Value = Entry.GetCache(Instance)
        If Value IsNot Nothing Then Return Value
        '对部分设置强制赋值
        '联机页不再强制隐藏。
        Static ForcedSettings As New Dictionary(Of String, Object) From {}
        Dim ForcedSetting As Object = Nothing
        If ForcedSettings.TryGetValue(Key, ForcedSetting) Then
            Entry.Set(ForcedSetting, Instance)
            Return ForcedSetting
        End If
        '正常读取
        Try
            Dim GotValue As String = Nothing '先用 String 储存，避免类型转换
            Dim DefaultValue As String = If(Entry.Encrypted, DesEncrypt(Entry.DefaultValue, "PCL" & Identify), Entry.DefaultValue)
            Select Case Entry.Source
                Case Sources.Normal
                    GotValue = ReadIni("Setup", Key, DefaultValue)
                Case Sources.Registry
                    GotValue = RegistryUtils.TryRead($"HKEY_CURRENT_USER\Software\{RegFolderOf(Key)}", Key, DefaultValue)
                Case Sources.Instance
                    If Instance Is Nothing Then
                        Throw New Exception($"读取版本设置 {Key} 时未提供目标版本")
                    Else
                        GotValue = ReadIni(Instance.PathVersion & "PCL\Setup.ini", Key, DefaultValue)
                    End If
                Case Sources.AppData
                    EnsureGameOverlayDataFolder()
                    Dim OverlayFile As String = GameOverlayDataPath()
                    GotValue = ReadIni(OverlayFile, Key, "")
                    If GotValue = "" Then GotValue = TryMigrateGameOverlaySetting(Key, DefaultValue)
                    If GotValue = "" Then GotValue = DefaultValue
            End Select
            If Entry.Encrypted Then
                If GotValue = DefaultValue Then
                    GotValue = Entry.DefaultValue
                Else
                    Try
                        GotValue = DesDecrypt(GotValue, "PCL" & Identify)
                    Catch ex As Exception
                        '统一到 Software\PCL 之后，这里会读到其它 PCL 版本用不同识别码写下的密文，
                        '解不开是预期行为：本次只回落默认值，不能因为读取失败就把默认值写回覆盖原密文
                        Logger.Info($"设置项 {Key} 无法解密（可能来自其它 DPCL 版本），本次使用默认值而不覆盖原密文")
                        GotValue = Entry.DefaultValue
                    End Try
                End If
            End If
            Entry.Set(CTypeDynamic(GotValue, Entry.Type), Instance)
        Catch ex As Exception
            Logger.Error(ex, $"读取设置失败：{Key}", LogBehavior.Toast)
            Entry.Set(CTypeDynamic(Entry.DefaultValue, Entry.Type), Instance)
        End Try
        Return Entry.GetCache(Instance)
    End Function
    Public Shared Function [Get](Of T)(Key As String, Optional Instance As McInstance = Nothing) As T
        Return [Get](Key, Instance)
    End Function
    ''' <summary>
    ''' 获取某个未经加密的设置项的值。
    ''' 若该设置项经过了加密，则会抛出异常。
    ''' </summary>
    Public Shared Function GetSafe(Key As String, Optional Instance As McInstance = Nothing)
        Dim Entry As Setting = Nothing
        If Not Entries.TryGetValue(Key, Entry) Then Throw New KeyNotFoundException("未找到设置项：" & Key)
        If Entry.Encrypted Then Throw New InvalidOperationException("禁止读取加密设置项：" & Key)
        Return [Get](Key, Instance)
    End Function

    ''' <summary>
    ''' 初始化某个设置项的值。
    ''' </summary>
    Public Shared Sub Reset(Key As String, Optional Instance As McInstance = Nothing)
        Dim Entry As Setting = Nothing
        If Not Entries.TryGetValue(Key, Entry) Then Throw New KeyNotFoundException("未找到设置项：" & Key)
        Try
            '判断是否一致
            If Entry.GetCache(Instance) Is Nothing Then [Get](Key, Instance)
            Dim OldValue As Object = Entry.GetCache(Instance)
            If OldValue = Entry.DefaultValue Then Return
            '先确认旧值确实能从持久化位置删除，再更新内存与事件。
            Dim Removed As Boolean
            Select Case Entry.Source
                Case Sources.Normal
                    Removed = TryDeleteIniKey("Setup", Key)
                Case Sources.Registry
                    Try
                        RegistryUtils.Delete($"HKEY_CURRENT_USER\Software\{RegFolderOf(Key)}", Key)
                        Removed = True
                    Catch ex As Exception
                        Logger.Warn(ex, $"删除注册表失败（{Key}）", LogBehavior.Toast)
                        Removed = False
                    End Try
                Case Sources.Instance
                    If Instance Is Nothing Then Throw New Exception($"重置版本设置 {Key} 时未提供目标版本")
                    Removed = TryDeleteIniKey(Instance.PathVersion & "PCL\Setup.ini", Key)
                Case Sources.AppData
                    Removed = TryDeleteIniKey(GameOverlayDataPath(), Key)
            End Select
            If Not Removed Then
                Logger.Warn($"重置设置失败，已保留原值：{Key}")
                Return
            End If
            Entry.Set(Entry.DefaultValue, Instance)
            '触发改变事件
            Entry.NotifyChanged(OldValue, Entry.DefaultValue)
        Catch ex As Exception
            Logger.Error(ex, $"重置设置项时出错（{Key}）")
        End Try
    End Sub

    ''' <summary>
    ''' 获取某个设置项的默认值。
    ''' </summary>
    Public Shared Function GetDefault(Key As String) As String
        Return Entries(Key).DefaultValue
    End Function

    ''' <summary>
    ''' 对应的注册表或文件是否已经储存了某个设置项。
    ''' 若改成了和默认值一样的，在 2.12.3- 会储存更改，在 2.12.4+ 不会储存更改。
    ''' </summary>
    Public Shared Function HasSaved(Key As String, Optional Instance As McInstance = Nothing) As Boolean
        Select Case Entries(Key).Source
            Case Sources.Normal
                Return HasIniKey("Setup", Key)
            Case Sources.Registry
                Try
                    Return RegistryUtils.Has($"HKEY_CURRENT_USER\Software\{RegFolderOf(Key)}", Key)
                Catch ex As Exception
                    Logger.Warn(ex, $"判断注册表 {Key} 是否存在时出错")
                    Return False
                End Try
            Case Else 'Source.Instance
                If Instance Is Nothing Then Throw New Exception($"判断版本设置 {Key} 是否存在时未提供目标版本")
                Return HasIniKey(Instance.PathVersion & "PCL\Setup.ini", Key)
        End Select
    End Function

    ''' <summary>旧版本曾将自动汉化的默认“全部启用”写入配置。升级时将其改回不自动汉化一次。
    ''' 用户升级后仍可在设置中重新选择任意档位；迁移标记避免覆盖之后主动选择的“全部启用”。</summary>
    Public Shared Sub EnsureAutoLocalizationDefaultOff()
        Try
            If Settings.Get(Of Boolean)("LaunchArgumentHanhuaDefaultOffMigrated") Then Return
            If Settings.Get(Of Integer)("LaunchArgumentHanhua") = 2 Then
                If Not Settings.TrySet("LaunchArgumentHanhua", 0) Then
                    Logger.Warn("迁移自动汉化默认值失败，保留迁移标记以便下次重试")
                    Return
                End If
            End If
            If Settings.TrySet("LaunchArgumentHanhuaDefaultOffMigrated", True) Then
                Logger.Info("已将旧版自动保存的自动汉化默认值改为不自动汉化；可在启动设置中重新启用")
            Else
                Logger.Warn("写入自动汉化迁移标记失败，下次启动继续重试")
            End If
        Catch ex As Exception
            Logger.Warn(ex, "迁移自动汉化默认值失败")
        End Try
    End Sub

#Region "DES 加密"

    Private Shared ReadOnly desInitialVector As Byte() = Encoding.UTF8.GetBytes("95168702")

    ''' <summary>
    ''' 使用 DES 对称加密算法加密字符串。
    ''' </summary>
    Private Shared Function DesEncrypt(sourceString As String, Optional key As String = Nothing) As String
        key = If(key Is Nothing, "@;$ Abv2", key.GetStableHashCode().ToString().EnsureLength("X"c, 8).Substring(0, 8))
        Dim btKey As Byte() = Encoding.UTF8.GetBytes(key)
        Using des As New DESCryptoServiceProvider()
            Using ms As New MemoryStream()
                Using cs As New CryptoStream(ms, des.CreateEncryptor(btKey, desInitialVector), CryptoStreamMode.Write)
                    Dim inData As Byte() = Encoding.UTF8.GetBytes(sourceString)
                    cs.Write(inData, 0, inData.Length)
                    cs.FlushFinalBlock()
                    Return Convert.ToBase64String(ms.ToArray())
                End Using
            End Using
        End Using
    End Function

    ''' <summary>
    ''' 使用 DES 对称加密算法解密字符串。
    ''' </summary>
    Private Shared Function DesDecrypt(encryptedString As String, Optional key As String = Nothing) As String
        key = If(key Is Nothing, "@;$ Abv2", key.GetStableHashCode().ToString().EnsureLength("X"c, 8).Substring(0, 8))
        Dim btKey As Byte() = Encoding.UTF8.GetBytes(key)
        Using des As New DESCryptoServiceProvider()
            Using ms As New MemoryStream()
                Using cs As New CryptoStream(ms, des.CreateDecryptor(btKey, desInitialVector), CryptoStreamMode.Write)
                    Dim inData As Byte() = Convert.FromBase64String(encryptedString)
                    cs.Write(inData, 0, inData.Length)
                    cs.FlushFinalBlock()
                    Return Encoding.UTF8.GetString(ms.ToArray())
                End Using
            End Using
        End Using
    End Function

#End Region

End Class
