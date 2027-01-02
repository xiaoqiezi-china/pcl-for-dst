Imports System.ComponentModel
Imports System.Windows.Interop

Public Class FormMain

#Region "基础"


    '窗口加载
    Private IsWindowLoadFinished As Boolean = False
    Public Sub New()
        ApplicationStartTick = GetTimeMs()
        '窗体参数初始化
        FrmMain = Me
        FrmLaunchLeft = New PageLaunchLeft
        FrmLaunchRight = New PageLaunchRight
        '版本号改变
        Dim LastVersion As Integer = Settings.Get(Of Integer)("SystemLastVersionReg")
        If LastVersion < VersionCode Then
            '只记录更新版本变化；配置迁移由独立的迁移修订号控制。
            UpgradeSub(LastVersion)
        ElseIf LastVersion > VersionCode Then
            DowngradeSub(LastVersion)
        End If
        If DstMigrationPolicy.ShouldRun(Settings.Get(Of Integer)("SystemConfigMigrationVersion"), ConfigMigrationVersion) Then
            RunConfigMigrations(LastVersion)
        End If
        '版本隔离设置迁移
        If Not Settings.HasSaved("LaunchArgumentIndieV2") Then
            If Settings.HasSaved("LaunchArgumentIndie") Then
                Logger.Info("从老 DPCL 迁移版本隔离")
                Settings.Set("LaunchArgumentIndieV2", Settings.Get(Of Integer)("LaunchArgumentIndie"))
            ElseIf HasIniKey("Setup", "LaunchVersionSelect") Then
                Logger.Info("从老 DPCL 升级，但此前未调整版本隔离，使用老的版本隔离默认值")
                Settings.Set("LaunchArgumentIndieV2", Settings.GetDefault("LaunchArgumentIndie"))
            Else
                Logger.Info("全新的 DPCL，使用新的版本隔离默认值")
                Settings.Set("LaunchArgumentIndieV2", Settings.GetDefault("LaunchArgumentIndieV2"))
            End If
        End If
        '刷新主题
        ThemeCheckAll(False)
        ThemeRefresh(Settings.Get(Of Integer)("UiLauncherTheme"))
        '注册拖拽事件（不能直接加 Handles，否则没用；#6340）
        [AddHandler](DragDrop.DragEnterEvent, New DragEventHandler(AddressOf HandleDrag), handledEventsToo:=True)
        [AddHandler](DragDrop.DragOverEvent, New DragEventHandler(AddressOf HandleDrag), handledEventsToo:=True)
        '加载 UI
        InitializeComponent()
        RectLeftBorder.BorderThickness = New Thickness(0, 0, 1 / VisualTreeHelper.GetDpi(Me).DpiScaleX, 0)
        Opacity = 0
        '开启管理员权限下的文件拖拽
        If WindowsUtils.HasAdminRole() Then
            Static Helper As New DragHelper
            AddHandler SourceInitialized,
            Sub()
                Dim WpfHelper As New WindowInteropHelper(Me)
                Helper.HwndIntPtrSource = HwndSource.FromHwnd(WpfHelper.Handle)
                Helper.AddHook()
            End Sub
            AddHandler Closing, Sub() Helper.RemoveDragHook()
            AddHandler Helper.DragDrop, Sub() FileDrag(Helper.DropFilePaths)
        End If
        '切换到首页
        If Not IsNothing(FrmLaunchLeft.Parent) Then FrmLaunchLeft.SetValue(ContentPresenter.ContentProperty, Nothing)
        If Not IsNothing(FrmLaunchRight.Parent) Then FrmLaunchRight.SetValue(ContentPresenter.ContentProperty, Nothing)
        PanMainLeft.Child = FrmLaunchLeft
        PageLeft = FrmLaunchLeft
        PanMainRight.Child = FrmLaunchRight
        PageRight = FrmLaunchRight
        FrmLaunchRight.PageState = MyPageRight.PageStates.ContentStay
        '模式提醒
        If BuildType = BuildTypes.Debug Then Hint("[开发者模式] DPCL 正以开发者模式运行，这可能会造成严重的性能下降，请务必立即向开发者反馈此问题！", HintType.Red)
        If ModeDebug Then Hint("[调试模式] DPCL 正以调试模式运行，这可能会导致性能下降，若无必要请不要开启！")
        '尽早执行的加载池
        McFolderListLoader.Start(0) '为了让下载已存在文件检测可以正常运行，必须跑一次；为了让启动按钮尽快可用，需要尽早执行；为了与 PageLaunchLeft 联动，需要为 0 而不是 GetUuid
        '静默检查整合包更新：等版本列表就绪后自己跑一条线程，不阻塞启动
        ModModpackUpdate.CheckAllInBackground()

        Logger.Info($"第二阶段加载用时：{GetTimeMs() - ApplicationStartTick} ms")
    End Sub
    Private Sub FormMain_Loaded(sender As Object, e As RoutedEventArgs) Handles Me.Loaded
        ApplicationStartTick = GetTimeMs()
        Handle = New WindowInteropHelper(Me).Handle
        '读取设置
        ApplyAppearance()
        UpdateBackgroundAndTitleBar()
        RefreshTitleVersion()
        PageSetupUI.HiddenRefresh()
        PageSetupUI.BackgroundRefresh(False, True)
        MusicRefreshPlay(False, True)
        '扩展按钮
        BtnExtraDownload.ShowCheck = AddressOf BtnExtraDownload_ShowCheck
        BtnExtraBack.ShowCheck = AddressOf BtnExtraBack_ShowCheck
        BtnExtraApril.ShowCheck = AddressOf BtnExtraApril_ShowCheck
        BtnExtraShutdown.ShowCheck = AddressOf BtnExtraShutdown_ShowCheck
        BtnExtraOfflineHelp.ShowCheck = AddressOf BtnExtraOfflineHelp_ShowCheck
        BtnExtraApril.ShowRefresh()
        BtnExtraOfflineHelp.ShowRefresh()
        '初始化尺寸改变
        Dim Resizer As New MyResizer(Me)
        Resizer.addResizerDown(ResizerB)
        Resizer.addResizerLeft(ResizerL)
        Resizer.addResizerLeftDown(ResizerLB)
        Resizer.addResizerLeftUp(ResizerLT)
        Resizer.addResizerRight(ResizerR)
        Resizer.addResizerRightDown(ResizerRB)
        Resizer.addResizerRightUp(ResizerRT)
        Resizer.addResizerUp(ResizerT)

        '加载窗口
        '帝释天蓝黑：载入后强制重新套用一次配色，避免构造函数阶段调用失败导致顶栏仍是默认蓝
        ThemeNow = -1
        ThemeRefresh(Settings.Get(Of Integer)("UiLauncherTheme"))
        Logger.Info($"已应用主题 {Settings.Get(Of Integer)("UiLauncherTheme")}：Hue={ColorHue} Sat={ColorSat} Light={ColorLightAdjust} " &
                    $"Delta={ColorHueTopbarDelta.Switch(Function(I) I.ToString(), Function(A) String.Join("/", A))}")
        Try
            Height = Settings.Get(Of Integer)("WindowHeight")
            Width = Settings.Get(Of Integer)("WindowWidth")
        Catch ex As Exception '修复 #2019
            Logger.Error(ex, "读取窗口默认大小失败", LogBehavior.Toast)
            Height = MinHeight + 100
            Width = MinWidth + 100
        End Try
        'MinHeight = 50
        'MinWidth = 50
        Topmost = False
        If FrmStart IsNot Nothing Then FrmStart.Close(New TimeSpan(0, 0, 0, 0, 400 / AniSpeed))
        '更改窗口
        Top = (GetWPFSize(My.Computer.Screen.WorkingArea.Height) - Height) / 2
        Left = (GetWPFSize(My.Computer.Screen.WorkingArea.Width) - Width) / 2
        IsSizeSaveable = True
        ShowWindowToTop()
        Dim HwndSource As Interop.HwndSource = PresentationSource.FromVisual(Me)
        HwndSource.AddHook(New Interop.HwndSourceHook(AddressOf WndProc))
        AniStart({
            AaCode(Sub() AniControlEnabled -= 1, 50),
            AaOpacity(Me, 1, 250, 100),
            AaDouble(Sub(i) TransformPos.Y += i, -TransformPos.Y, 600, 100, New AniEaseOutBack(AniEasePower.Weak)),
            AaDouble(Sub(i) TransformRotate.Angle += i, -TransformRotate.Angle, 500, 100, New AniEaseOutBack(AniEasePower.Weak)),
            AaCode(
            Sub()
                PanBack.RenderTransform = Nothing
                IsWindowLoadFinished = True
                Logger.Info($"DPI：{DPI}，系统版本：{Environment.OSVersion.VersionString}，DPCL 位置：{PathExe}")
                '开关会持久化；启动完成后恢复用户上次开启的悬浮窗，隐藏状态不在这里主动重建。
                If Settings.Get(Of Boolean)("DstGameOverlayEnabled") Then DstGameOverlay.SetEnabled(True)
            End Sub, , True)
        }, "Form Show")
        'Timer 启动
        AniStart()
        TimerMainStart()
        '加载池
        RunInNewThread(
        Sub()
            'EULA 提示
            Const EulaVersion As Integer = 2
            If Settings.Get(Of Integer)("SystemEulaVersion") < EulaVersion Then
                Select Case MyMsgBox(
                    If(Settings.Get(Of Integer)("SystemEulaVersion") = 0,
                        "在使用 DPCL 前，请先阅读用户协议与免责声明。",
                        $"DPCL 的用户协议与免责声明已更新。{vbCrLf}请阅读更新后的用户协议与免责声明。"),
                        "协议授权", "同意", "拒绝", "查看用户协议与免责声明",
                        Button3Action:=Sub() OpenWebsite("https://shimo.im/docs/rGrd8pY8xWkt6ryW"))
                    Case 1
                        Settings.Set("SystemEulaVersion", EulaVersion)
                    Case 2
                        EndProgram(False)
                End Select
            End If
            Try
                DstAchievements.Initialize()
            Catch ex As Exception
                Logger.Warn(ex, "初始化启动成就失败")
            End Try
            '启动加载器池
            Try
                JavaInit() '延后到同意协议后再执行，避免在初次启动时进行进程操作
                PlayTimeInitialize() '接续上次启动器关闭时仍在运行的游戏计时
                GtnhStatisticsInitialize() '已安装过 GTNH 时一次性激活统计入口
                Thread.Sleep(100)
                DlClientListMojangLoader.Start(1) 'PCL 会同时根据这里的加载结果决定是否使用官方源进行下载
                RunCountSub()
                ServerLoader.Start()
                RunInNewThread(AddressOf TryClearTaskTemp, "TryClearTaskTemp", ThreadPriority.BelowNormal)
            Catch ex As Exception
                Logger.Error(ex, "初始化加载池运行失败")
            End Try
            '清理自动更新文件
            Try
                FileUtils.Delete(Paths.Base & "PCL\Plain Craft Launcher 2.exe")
            Catch ex As Exception
                Logger.Warn(ex, "清理自动更新文件失败")
            End Try
            '上报
            Telemetry("启动")
            '首次启动的免责声明（本机确认过就不再弹）
            RunInUi(
            Sub()
                Try
                    '顺序：免责声明 → 教程引导 → 首次外观选择 → 版本公告
                    '外观选择要在公告之前，因为它会改 DstAppearance，
                    '而公告只关心版本内容，两者互不影响
                    DstDisclaimer.ShowIfNeeded()
                    DstGuide.ShowIfNeeded()
                    DstAppearanceSetup.ShowIfNeeded()
                    DstAnnounce.ShowIfNeeded()
                Catch ex As Exception
                    Logger.Warn(ex, "显示启动提示失败")
                Finally
                    StartupPromptsFinished = True
                End Try
            End Sub)

            '每次启动检查一次启动器更新
            Try
                DstUpdate.AutoCheckOnStartup()
            Catch ex As Exception
                Logger.Warn(ex, "启动时检查更新失败")
            End Try
            '每次启动刷新一次绑定用户资料（头像 / 昵称）
            Try
                If DstBot.IsQqBound Then DstBot.FetchUserInfo()
            Catch ex As Exception
                Logger.Warn(ex, "启动时拉取用户信息失败")
            End Try
        End Sub, "初始化", ThreadPriority.Lowest)

        '通过联机页权限标签提权重启的实例：等单例释放后直接回到联机页面。
        If Environment.GetCommandLineArgs().Contains("--elevated-link") Then
            Logger.Info("管理员实例启动完成，返回联机页面")
            PageChange(FormMain.PageType.Link)
        End If

        Logger.Info($"第三阶段加载用时：{GetTimeMs() - ApplicationStartTick} ms")
    End Sub
    Private StartupPromptsFinished As Boolean

    '使用已有 UI 时钟串行展示，不在启动授权、引导或最小化时消耗通知。
    Friend Sub AchievementTick()
        If Not StartupPromptsFinished OrElse Not IsWindowLoadFinished OrElse
           AchievementToast.Visibility = Visibility.Visible OrElse Not IsVisible OrElse
           WindowState = WindowState.Minimized OrElse PanMsg.IsVisible OrElse Not WaitingMyMsgBox.IsEmpty Then Return
        Dim Item As DstAchievements.Achievement = Nothing
        If Not DstAchievements.TryTakeNotification(Item) Then Return
        Try
            AchievementToast.Content = Item
            Dim Offset = AchievementToast.Width
            AchievementToast.RenderTransform = New TranslateTransform(Offset, 0)
            AchievementToast.Visibility = Visibility.Visible
            AniStart({
                AaTranslateX(AchievementToast, -Offset, 320, Ease:=New AniEaseOutFluent),
                AaTranslateX(AchievementToast, Offset, 250, 320 + CInt(5000 * AniSpeed), New AniEaseInFluent),
                AaCode(Sub() AchievementToast.Visibility = Visibility.Collapsed,, True)
            }, "Achievement Toast")
        Catch ex As Exception
            AchievementToast.Visibility = Visibility.Collapsed
            Logger.Warn(ex, "显示成就提示失败")
        End Try
    End Sub

    Private Sub DismissAchievementToast()
        AniStop("Achievement Toast")
        AchievementToast.Visibility = Visibility.Collapsed
    End Sub

    Private Sub AchievementToast_Click(sender As Object, e As RoutedEventArgs) Handles AchievementToast.Click
        e.Handled = True
        Dim Target = TryCast(AchievementToast.Content, DstAchievements.Achievement)
        DismissAchievementToast()
        If Not PageMyLeft.OpenMyPage() Then
            Hint("「我的」页面已被隐藏")
            Return
        End If
        '用户可能取消了离开日志编辑器；已在成就页时也不重置画布。
        If PageCurrent.Page = PageType.My AndAlso FrmMyLeft IsNot Nothing Then
            If FrmMyLeft.PageID <> 4 Then FrmMyLeft.PageChange(4)
            If Target IsNot Nothing Then FrmMy.ShowAchievements(Target.IsGtnh, Target)
        End If
    End Sub

    Friend Sub ToggleAchievement(Item As DstAchievements.Achievement)
        Try
            If Not DstAchievements.ToggleForDebug(Item) Then Return
            If AchievementToast.Content Is Item AndAlso AchievementToast.IsVisible Then DismissAchievementToast()
            FrmMy?.RefreshAchievements()
        Catch ex As Exception
            Logger.Warn(ex, "修改成就失败", LogBehavior.Toast)
        End Try
    End Sub

    '根据打开次数触发的事件
    Private Sub RunCountSub()
        Settings.Set("SystemCount", Settings.Get(Of Integer)("SystemCount") + 1)
        If BuildType = BuildTypes.Snapshot Then
            Select Case Settings.Get(Of Integer)("SystemCount")
                Case 1
                    MyMsgBox("欢迎使用 DPCL 快照版！" & vbCrLf &
                             "快照版包含尚未在正式版发布的测试性功能，仅用于赞助者本人尝鲜。所以请不要发给其他人或者用于制作整合包哦！" & vbCrLf &
                             "如果你并非通过赞助或赞助者本人邀请进群获得的本程序，那么可能是有人在违规传播，记得提醒他一下啦。", "快照版使用说明")
            End Select
            If Settings.Get(Of Integer)("SystemCount") >= 99 Then
                If ThemeUnlock(6, False) Then
                    MyMsgBox("你已经使用了 99 次 DPCL 啦，感谢你长期以来的支持！" & vbCrLf &
                             "隐藏主题 铁杆粉 已解锁！", "提示")
                End If
            End If
        End If
    End Sub
    '升级与降级事件
    Private Sub UpgradeSub(LastVersionCode As Integer)
        Logger.Info($"版本号从 {LastVersionCode} 升高到 {VersionCode}")
        Settings.TrySet("SystemLastVersionReg", VersionCode)
        '检查有记录的最高版本号
        Const SettingKey = If(BuildType = BuildTypes.Snapshot, "SystemHighestAlphaVersionReg", "SystemHighestBetaVersionReg")
        Dim HighestVersionCode As Integer = Settings.Get(Of Integer)(SettingKey)
        If HighestVersionCode < VersionCode Then
            If Settings.TrySet(SettingKey, VersionCode) Then
                Logger.Info($"最高版本号从 {HighestVersionCode} 升高到 {VersionCode}")
            Else
                Logger.Warn("保存最高版本号失败")
            End If
        End If
    End Sub

    ''' <summary>
    ''' 配置迁移独立于展示版本和更新比较版本；每项完成状态单独保存，失败不前进总迁移版本。
    ''' </summary>
    Private Sub RunConfigMigrations(LastVersionCode As Integer)
        Dim CompletedVersion As Integer = Settings.Get(Of Integer)("SystemConfigMigrationVersion")
        If Not DstMigrationPolicy.ShouldRun(CompletedVersion, ConfigMigrationVersion) Then Return

        Dim AllOk As Boolean = True
        Dim HighestSettingKey As String = If(BuildType = BuildTypes.Snapshot, "SystemHighestAlphaVersionReg", "SystemHighestBetaVersionReg")
        Dim HighestVersionCode As Integer = Settings.Get(Of Integer)(HighestSettingKey)

        '被移除的窗口设置选项
        If Not Settings.Get(Of Boolean)("MigrationWindowType5Done") Then
            Dim BlockOk As Boolean = True
            If Settings.Get(Of Integer)("LaunchArgumentWindowType") = 5 Then
                BlockOk = Settings.TrySet("LaunchArgumentWindowType", 1)
            End If
            If BlockOk AndAlso Settings.Get(Of Integer)("LaunchArgumentWindowType") <> 5 Then
                BlockOk = Settings.TrySet("MigrationWindowType5Done", True)
            Else
                BlockOk = False
            End If
            If Not BlockOk Then AllOk = False
        End If

        '修改主题设置项名称
        If Not Settings.Get(Of Boolean)("MigrationThemeListV2Done") Then
            Dim BlockOk As Boolean = True
            If HighestVersionCode <= 207 Then
                Dim UnlockedTheme As New List(Of String) From {"2"}
                UnlockedTheme.AddRange(New List(Of String)(Settings.Get(Of String)("UiLauncherThemeHide").ToString.Split("|")))
                UnlockedTheme.AddRange(New List(Of String)(Settings.Get(Of String)("UiLauncherThemeHide2").ToString.Split("|")))
                BlockOk = Settings.TrySet("UiLauncherThemeHide2", UnlockedTheme.Distinct.ToList.Join("|"c))
            End If
            If BlockOk Then BlockOk = Settings.TrySet("MigrationThemeListV2Done", True)
            If Not BlockOk Then AllOk = False
        End If

        '重置欧皇彩
        If Not Settings.Get(Of Boolean)("MigrationTheme13ResetDone") Then
            Dim BlockOk As Boolean = True
            If LastVersionCode <= 115 AndAlso Settings.Get(Of String)("UiLauncherThemeHide2").ToString.Split("|").Contains("13") Then
                Dim UnlockedTheme As New List(Of String)(Settings.Get(Of String)("UiLauncherThemeHide2").ToString.Split("|"))
                UnlockedTheme.Remove("13")
                BlockOk = Settings.TrySet("UiLauncherThemeHide2", UnlockedTheme.Join("|"c))
                If BlockOk Then
                    MyMsgBox("由于新版 DPCL 修改了欧皇彩的解锁方式，你需要重新解锁欧皇彩。" & vbCrLf &
                             "多谢各位的理解啦！", "重新解锁提醒")
                End If
            End If
            If BlockOk Then BlockOk = Settings.TrySet("MigrationTheme13ResetDone", True)
            If Not BlockOk Then AllOk = False
        End If

        '重置滑稽彩
        If Not Settings.Get(Of Boolean)("MigrationTheme12ResetDone") Then
            Dim BlockOk As Boolean = True
            If LastVersionCode <= 152 AndAlso Settings.Get(Of String)("UiLauncherThemeHide2").ToString.Split("|").Contains("12") Then
                Dim UnlockedTheme As New List(Of String)(Settings.Get(Of String)("UiLauncherThemeHide2").ToString.Split("|"))
                UnlockedTheme.Remove("12")
                BlockOk = Settings.TrySet("UiLauncherThemeHide2", UnlockedTheme.Join("|"c))
                If BlockOk Then
                    MyMsgBox("由于新版 DPCL 修改了滑稽彩的解锁方式，你需要重新解锁滑稽彩。" & vbCrLf &
                             "多谢各位的理解啦！", "重新解锁提醒")
                End If
            End If
            If BlockOk Then BlockOk = Settings.TrySet("MigrationTheme12ResetDone", True)
            If Not BlockOk Then AllOk = False
        End If

        '移动自定义皮肤
        Try
            If LastVersionCode <= 161 AndAlso FileUtils.Exists(Paths.Base & "PCL\CustomSkin.png") AndAlso Not FileUtils.Exists(Paths.AppDataThenName & "CustomSkin.png") Then
                FileUtils.Copy(Paths.Base & "PCL\CustomSkin.png", Paths.AppDataThenName & "CustomSkin.png")
                Logger.Info("已移动离线自定义皮肤 (162)")
            End If
            If LastVersionCode <= 263 AndAlso FileUtils.Exists(PathTemp & "CustomSkin.png") AndAlso Not FileUtils.Exists(Paths.AppDataThenName & "CustomSkin.png") Then
                FileUtils.Copy(PathTemp & "CustomSkin.png", Paths.AppDataThenName & "CustomSkin.png")
                Logger.Info("已移动离线自定义皮肤 (264)")
            End If
        Catch ex As Exception
            AllOk = False
            Logger.Warn(ex, "迁移自定义皮肤失败，下次启动重试")
        End Try

        '解除帮助页面的隐藏
        If Not Settings.Get(Of Boolean)("MigrationHelpUnhidden") Then
            Dim BlockOk As Boolean = True
            If LastVersionCode <= 205 Then
                If Settings.TrySet("UiHiddenOtherHelp", False) Then Logger.Info("已解除帮助页面的隐藏") Else BlockOk = False
            End If
            If BlockOk Then BlockOk = Settings.TrySet("MigrationHelpUnhidden", True)
            If Not BlockOk Then AllOk = False
        End If

        '单向迁移微软登录结果（#4836）
        If Not Settings.Get(Of Boolean)("CacheMsV2Migrated") Then
            Dim Pairs As String(,) = {
                {"CacheMsOAuthRefresh", "CacheMsV2OAuthRefresh"},
                {"CacheMsAccess", "CacheMsV2Access"},
                {"CacheMsProfileJson", "CacheMsV2ProfileJson"},
                {"CacheMsUuid", "CacheMsV2Uuid"},
                {"CacheMsName", "CacheMsV2Name"}
            }
            Dim AllSaved As Boolean = True
            Dim DidMigrate As Boolean = False
            For i = 0 To Pairs.GetUpperBound(0)
                Dim NewValue As String = If(Settings.Get(Of String)(Pairs(i, 1)), "")
                If NewValue <> "" Then Continue For '已有新版有效值，绝不覆盖
                Dim OldValue As String = If(Settings.Get(Of String)(Pairs(i, 0)), "")
                If OldValue = "" Then Continue For
                If Not Settings.TrySet(Pairs(i, 1), OldValue) Then
                    AllSaved = False
                    Exit For
                End If
                DidMigrate = True
            Next
            If AllSaved Then
                If Settings.TrySet("CacheMsV2Migrated", True) Then
                    If DidMigrate Then Logger.Info("已从老版本迁移微软登录结果")
                Else
                    AllOk = False
                    Logger.Warn("写入微软登录迁移标记失败，下次启动继续重试")
                End If
            Else
                AllOk = False
                Logger.Warn("微软登录缓存迁移未全部成功，保留迁移标记以便下次重试")
            End If
        End If

        'Mod 命名设置迁移
        If Settings.HasSaved("ToolDownloadTranslate") AndAlso Not Settings.HasSaved("ToolDownloadTranslateV2") Then
            If Settings.TrySet("ToolDownloadTranslateV2", Settings.Get(Of Integer)("ToolDownloadTranslate") + 1) Then
                Logger.Info("已从老版本迁移 Mod 命名设置")
            Else
                AllOk = False
            End If
        End If

        '重置 JVM 参数设置
        If Not Settings.Get(Of Boolean)("MigrationJvmResetDone") Then
            Dim BlockOk As Boolean = True
            If LastVersionCode <= 381 AndAlso Settings.HasSaved("LaunchAdvanceJvm") AndAlso
               Settings.Get(Of String)("LaunchAdvanceJvm").ToString.Replace("-XX:+UseG1GC ", "").Replace("-XX:-UseAdaptiveSizePolicy ", "").Trim = Settings.GetDefault("LaunchAdvanceJvm") Then
                Try
                    Settings.Reset("LaunchAdvanceJvm")
                    If Settings.HasSaved("LaunchAdvanceJvm") Then BlockOk = False
                    If BlockOk Then Logger.Info("已重置 JVM 参数设置")
                Catch ex As Exception
                    BlockOk = False
                    Logger.Warn(ex, "重置 JVM 参数失败，下次启动重试")
                End Try
            End If
            If BlockOk Then BlockOk = Settings.TrySet("MigrationJvmResetDone", True)
            If Not BlockOk Then AllOk = False
        End If

        Dim NextVersion As Integer = DstMigrationPolicy.NextCompletedVersion(
            CompletedVersion, ConfigMigrationVersion, AllOk)
        If AllOk Then
            If Settings.TrySet("SystemConfigMigrationVersion", NextVersion) Then
                Logger.Info($"配置迁移已完成，修订号更新为 {NextVersion}")
            Else
                Logger.Warn("写入配置迁移版本失败，下次启动重试")
            End If
        Else
            Logger.Warn($"部分配置迁移未完成，保持修订号 {CompletedVersion}，下次启动重试")
        End If
    End Sub
    Private Sub DowngradeSub(LastVersionCode As Integer)
        Logger.Info($"版本号从 {LastVersionCode} 降低到 {VersionCode}")
        Settings.Set("SystemLastVersionReg", VersionCode)
    End Sub

#End Region

#Region "自定义窗口"

    '关闭
    Private Sub FormMain_Closing(sender As Object, e As CancelEventArgs) Handles Me.Closing
        EndProgram(True)
        e.Cancel = True
    End Sub
    ''' <summary>
    ''' 正常关闭程序。程序将在执行此方法后约 0.3s 退出。
    ''' </summary>
    ''' <param name="SendWarning">是否在还有下载任务未完成时发出警告。</param>
    Public Sub EndProgram(SendWarning As Boolean)
        '强行结束下载任务？
        If HasDownloadingTask() Then
            If SendWarning AndAlso MyMsgBox("还有下载任务尚未完成，是否确定退出？", "提示", "确定", "取消") = 2 Then Return
            RunInNewThread(
            Sub()
                Logger.Info("正在强行停止任务")
                For Each Task As LoaderBase In LoaderTaskbar.ToList()
                    Task.Cancel()
                Next
            End Sub, "强行停止下载任务")
        End If
        '关闭联机？
        If FrmLinkMain?.TryExit(Not SendWarning, True) Then Return
        '关闭
        RunInUiWait(
        Sub()
            DstGameOverlay.Shutdown()
            IsHitTestVisible = False
            If PanBack.RenderTransform Is Nothing Then
                Dim TransformPos As New TranslateTransform(0, 0)
                Dim TransformRotate As New RotateTransform(0)
                Dim TransformScale As New ScaleTransform(1, 1)
                PanBack.RenderTransform = New TransformGroup() With {.Children = New TransformCollection({TransformRotate, TransformPos, TransformScale})}
                AniStart({
                    AaOpacity(Me, -Opacity, 140, 40, New AniEaseOutFluent(AniEasePower.Weak)),
                    AaDouble(
                    Sub(i)
                        TransformScale.ScaleX += i
                        TransformScale.ScaleY += i
                    End Sub, 0.88 - TransformScale.ScaleX, 180),
                    AaDouble(Sub(i) TransformPos.Y += i, 20 - TransformPos.Y, 180, 0, New AniEaseOutFluent(AniEasePower.Weak)),
                    AaDouble(Sub(i) TransformRotate.Angle += i, 0.6 - TransformRotate.Angle, 180, 0, New AniEaseInoutFluent(AniEasePower.Weak)),
                    AaCode(
                    Sub()
                        IsHitTestVisible = False
                        Top = -10000
                        ShowInTaskbar = False
                    End Sub, 210),
                    AaCode(AddressOf EndProgramForce, 230)
                }, "Form Close")
            Else
                EndProgramForce()
            End If
            Logger.Info("收到关闭指令")
        End Sub)
    End Sub
    Private Shared IsLogShown As Boolean = False
    Public Shared Sub EndProgramForce(Optional ReturnCode As ProcessReturnValues = ProcessReturnValues.Success)
        On Error Resume Next
        IsProgramEnding = True
        AniControlEnabled += 1
        If IsUpdateWaitingRestart Then UpdateRestart(False)
        If ReturnCode = ProcessReturnValues.Exception Then
            If Not IsLogShown Then
                FeedbackInfo()
                Logger.Info("请在 https://github.com/xiaoqiezi-china/pcl-for-dst/issues 提交错误报告，以便于作者解决此问题！")
                IsLogShown = True
                StartProcess(Paths.Base & "PCL\Log1.txt")
            End If
            Thread.Sleep(500) '防止 PCL 在记事本打开前就被掐掉
        End If
        Logger.Info($"程序已退出，返回值：{ReturnCode}")
        ConfigUtils.SaveAll()
        Logger.Instance.Flush()
        If ReturnCode <> ProcessReturnValues.Success Then Environment.Exit(ReturnCode)
        Process.GetCurrentProcess.Kill()
    End Sub
    ''' <summary>
    ''' 重启启动器：先拉起一个新进程，再结束当前进程。
    ''' <para>
    ''' 用在新进程里读一遍配置就能呈现的改动（比如换外观）——
    ''' 比在运行中逐控件重推样式可靠得多，也比让用户手动关掉再开省事。
    ''' </para>
    ''' </summary>
    Public Shared Sub RestartProgram()
        Try
            Dim ExePath As String = PathExe
            If String.IsNullOrWhiteSpace(ExePath) OrElse Not FileUtils.Exists(ExePath) Then
                Logger.Warn("重启失败：找不到当前程序路径")
                Return
            End If
            Logger.Info("正在重启启动器：" & ExePath)
            '先保存配置，新进程才会读到刚改的设置
            ConfigUtils.SaveAll()
            '必须带 --wait：PCL 有单实例互斥锁，直接拉起新进程时旧进程还占着锁，
            '新进程会判定"已有实例在运行"→ 鸣笛 → 自行退出，看起来就像没重启。
            '带 --wait 后新进程会等锁释放（最多 10 秒）再继续启动。
            StartProcess(New ProcessStartInfo With {
                .FileName = ExePath,
                .Arguments = "--wait",
                .WorkingDirectory = IO.Path.GetDirectoryName(ExePath),
                .UseShellExecute = True
            })
            EndProgramForce(ProcessReturnValues.Success)
        Catch ex As Exception
            Logger.Error(ex, "重启启动器失败", LogBehavior.Toast)
        End Try
    End Sub

    Private Sub BtnTitleClose_Click(sender As Object, e As RoutedEventArgs) Handles BtnTitleClose.Click
        EndProgram(True)
    End Sub

    '移动
    Private Sub FormDragMove(sender As Object, e As MouseButtonEventArgs) Handles PanTitle.MouseLeftButtonDown, PanMsg.MouseLeftButtonDown
        On Error Resume Next
        If sender.IsMouseDirectlyOver Then DragMove()
    End Sub

    '改变大小
    ''' <summary>
    ''' 是否可以向注册表储存尺寸改变信息。以此避免初始化时误储存。
    ''' </summary>
    Public IsSizeSaveable As Boolean = False
    Private Sub FormMain_SizeChanged() Handles Me.SizeChanged, Me.Loaded
        If IsSizeSaveable Then
            Settings.Set("WindowHeight", Height)
            Settings.Set("WindowWidth", Width)
        End If
        '圆角裁剪是加在 PanForm 上的，尺寸就必须取 PanForm。
        '取 BorderForm 会大出 1px×2（它自己还含 BorderThickness），
        '圆角弧线于是整体外扩，四个角上深色内容会盖住那圈描边，只剩直边能看见。
        RectForm.Rect = New Rect(0, 0, PanForm.ActualWidth, PanForm.ActualHeight)
        '内容区尺寸交给 WPF 的 Stretch：PanMain 已经放在标题栏下方那一行里，
        '  这里再手工算 Width/Height 反而会在窗口缩放后算错（ 内容不跟着变宽，右侧留白 ）。
        '  左栏宽度由 ColRail 列自己占位，不需要从 PanMain 里再扣一次。
        If WindowState = WindowState.Maximized Then WindowState = WindowState.Normal '修复 #1938
    End Sub

    '最小化
    Private Sub BtnTitleMin_Click() Handles BtnTitleMin.Click
        WindowState = WindowState.Minimized
    End Sub

    '背景图片与标题栏
    Public Shared Function GetBackgroundOpacity() As Double
        Return Settings.Get(Of Integer)("UiLauncherTransparent").Clamp(0, 600) / 1000.0 + 0.4
    End Function
    Public Shared Function GetControlOpacity() As Double
        Return Settings.Get(Of Integer)("UiLauncherControlOpacity").Clamp(0, 600) / 1000.0 + 0.4
    End Function
    Public Shared Sub UpdateLauncherOpacity(Value) '从设置更新
        If FrmMain Is Nothing OrElse Not FrmMain.IsLoaded Then Return
        FrmMain.UpdateLauncherOpacity()
    End Sub
    ''' <summary>
    ''' 应用背景层与控件层的独立不透明度。背景层包含主背景、标题栏底图和背景图，
    ''' 控件层包含标题栏内容、侧栏、页面、提示与遮罩。
    ''' </summary>
    Public Sub UpdateLauncherOpacity()
        If Not IsLoaded OrElse Backdrop Is Nothing Then Return
        Dim BackgroundOpacity As Double = GetBackgroundOpacity()
        Dim ControlOpacity As Double = GetControlOpacity()
        Backdrop.Opacity = BackgroundOpacity
        TitleBackdrop.Opacity = BackgroundOpacity
        ImgTitle.Opacity = BackgroundOpacity * If(ThemeNow = 13, 0.25, 0.5)
        ImgBack.Opacity = BackgroundOpacity * Settings.Get(Of Integer)("UiBackgroundOpacity").Clamp(0, 1000) / 1000.0
        TitleDivider.Opacity = ControlOpacity
        PanTitle.Opacity = ControlOpacity
        PanBody.Opacity = ControlOpacity
        PanHint.Opacity = ControlOpacity
        PanExtra.Opacity = ControlOpacity
        PanMsg.Opacity = ControlOpacity
    End Sub
    Public Shared Sub UpdateBackgroundAndTitleBar(Value) '从设置更新
        If FrmMain Is Nothing OrElse Not FrmMain.IsLoaded Then Return
        FrmMain.UpdateBackgroundAndTitleBar()
    End Sub
    Public Sub UpdateBackgroundAndTitleBar()
        Logger.Info("从设置更新背景图片与标题栏样式")
        UpdateLauncherOpacity()
        '背景图片模糊
        Dim BlurRadius As Double = Settings.Get(Of Integer)("UiBackgroundBlur") + 1
        If BlurRadius = 1 Then
            ImgBack.Effect = Nothing
        Else
            ImgBack.Effect = New Effects.BlurEffect With {.Radius = BlurRadius}
        End If
        ImgBack.Margin = New Thickness(-BlurRadius / 1.8)
        '背景图片适应方式
        Dim BackgroundType As Integer = Settings.Get(Of Integer)("UiBackgroundSuit")
        If ImgBack.Background IsNot Nothing Then
            Dim Brush As ImageBrush = CType(ImgBack.Background, ImageBrush)
            If BackgroundType = 0 Then
                '智能：当图片较小时平铺，较大时适应
                If Brush.ImageSource.Width < PanMain.ActualWidth / 2 AndAlso Brush.ImageSource.Height < PanMain.ActualHeight / 2 Then
                    BackgroundType = 4 '平铺
                Else
                    BackgroundType = 2 '适应
                End If
            End If
            Brush.Stretch = Stretch.UniformToFill
            Brush.TileMode = TileMode.None
            Brush.Viewport = New Rect(0, 0, 1, 1)
            Brush.ViewportUnits = BrushMappingMode.RelativeToBoundingBox
            Brush.AlignmentX = AlignmentX.Center
            Brush.AlignmentY = AlignmentY.Center
            Select Case BackgroundType
                Case 1 '中
                    Brush.Stretch = Stretch.None
                Case 3 '拉伸
                    Brush.Stretch = Stretch.Fill
                Case 4 '平铺
                    Brush.Stretch = Stretch.None
                    Brush.TileMode = TileMode.Tile
                    Brush.Viewport = New Rect(0, 0, Brush.ImageSource.Width, Brush.ImageSource.Height)
                    Brush.ViewportUnits = BrushMappingMode.Absolute

                Case 2 '适应
                Case 5 '左上
                    Brush.AlignmentX = AlignmentX.Left
                    Brush.AlignmentY = AlignmentY.Top
                Case 6 '右上
                    Brush.AlignmentX = AlignmentX.Right
                    Brush.AlignmentY = AlignmentY.Top
                Case 7 '左下
                    Brush.AlignmentX = AlignmentX.Left
                    Brush.AlignmentY = AlignmentY.Bottom
                Case 8 '右下
                    Brush.AlignmentX = AlignmentX.Right
                    Brush.AlignmentY = AlignmentY.Bottom
                Case 9 '左
                    Brush.AlignmentX = AlignmentX.Left
                    Brush.AlignmentY = AlignmentY.Center
                Case 10 '右
                    Brush.AlignmentX = AlignmentX.Right
                    Brush.AlignmentY = AlignmentY.Center
                Case 11 '上
                    Brush.AlignmentX = AlignmentX.Center
                    Brush.AlignmentY = AlignmentY.Top
                Case 12 '下
                    Brush.AlignmentX = AlignmentX.Center
                    Brush.AlignmentY = AlignmentY.Bottom
            End Select
        End If
        '标题栏显示类型
        Select Case Settings.Get(Of Integer)("UiLogoType")
            Case 0 '无
                LabTitleLogo.Visibility = Visibility.Collapsed
                ImageTitleLogo.Visibility = Visibility.Collapsed
                If Not IsNothing(FrmSetupUI) Then 'TODO: 和 FrmSetupUI 解耦
                    FrmSetupUI.CheckLogoLeft.Visibility = Visibility.Visible
                    FrmSetupUI.PanLogoText.Visibility = Visibility.Collapsed
                    FrmSetupUI.PanLogoChange.Visibility = Visibility.Collapsed
                End If
            Case 1 '默认：显示产品名文字
                LabTitleLogo.Visibility = Visibility.Visible
                ImageTitleLogo.Visibility = Visibility.Collapsed
                If Not IsNothing(FrmSetupUI) Then
                    FrmSetupUI.CheckLogoLeft.Visibility = Visibility.Collapsed
                    FrmSetupUI.PanLogoText.Visibility = Visibility.Collapsed
                    FrmSetupUI.PanLogoChange.Visibility = Visibility.Collapsed
                End If
            Case 2 '文本
                LabTitleLogo.Visibility = Visibility.Visible
                ImageTitleLogo.Visibility = Visibility.Collapsed
                If Not IsNothing(FrmSetupUI) Then
                    FrmSetupUI.CheckLogoLeft.Visibility = Visibility.Collapsed
                    FrmSetupUI.PanLogoText.Visibility = Visibility.Visible
                    FrmSetupUI.PanLogoChange.Visibility = Visibility.Collapsed
                End If
            Case 3 '图片
                LabTitleLogo.Visibility = Visibility.Collapsed
                ImageTitleLogo.Visibility = Visibility.Visible
                If Not IsNothing(FrmSetupUI) Then
                    FrmSetupUI.CheckLogoLeft.Visibility = Visibility.Collapsed
                    FrmSetupUI.PanLogoText.Visibility = Visibility.Collapsed
                    FrmSetupUI.PanLogoChange.Visibility = Visibility.Visible
                End If
                Try
                    ImageTitleLogo.Source = Paths.Base & "PCL\Logo.png"
                Catch ex As Exception
                    ImageTitleLogo.Source = Nothing
                    Logger.Error(ex, "显示标题栏图片失败", LogBehavior.Alert)
                End Try
        End Select
        FrmSetupUI?.CardLogo.TriggerForceResize()
        '标题栏文本
        'Indra 外观用固定的产品名，其余情况沿用用户设置的标题文字
        '「默认」显示产品名；「文本」才用用户填的内容
        If Settings.Get(Of Integer)("UiLogoType") = 1 Then
            LabTitleLogo.Text = LauncherShortName
        ElseIf Appearance = AppearanceStyle.Indra Then
            LabTitleLogo.Text = "DPCL Indra"
        Else
            LabTitleLogo.Text = If(String.IsNullOrWhiteSpace(Settings.Get(Of String)("UiLogoText")), LauncherShortName, Settings.Get(Of String)("UiLogoText"))
        End If
        '标题栏文本是否居左
        PanTitleMain.ColumnDefinitions(0).Width = New GridLength(If(Settings.Get(Of Boolean)("UiLogoLeft") AndAlso Settings.Get(Of Integer)("UiLogoType") = 0, 0, 1), GridUnitType.Star)
    End Sub

#End Region

#Region "窗体事件"

    Private Sub DebugCommandShortcut(sender As Object, e As KeyEventArgs) Handles Me.PreviewKeyDown
        If e.Key <> Key.T OrElse Keyboard.Modifiers <> (ModifierKeys.Control Or ModifierKeys.Shift) Then Return
        e.Handled = True
        If e.IsRepeat OrElse PanMsg.Children.Count > 0 OrElse Not WaitingMyMsgBox.IsEmpty Then Return
        Try
            Dim Command = MyMsgBoxInput("调试命令",
                $"/ad admin　切换成就调试（当前{If(DstAchievements.IsAdmin, "开启", "关闭")}）" & vbCrLf &
                $"/bootcount [次数]　设置 Minecraft 启动次数（当前 {DstAchievements.BootCount} 次）",
                HintText:="输入调试命令", Button1:="执行", CustomInputValidator:=AddressOf DstAchievements.DebugCommandError)
            If Command Is Nothing Then Return
            Hint(DstAchievements.ExecuteDebugCommand(Command), HintType.Green)
            FrmMy?.RefreshAchievements()
        Catch ex As Exception
            Logger.Warn(ex, "执行调试命令失败", LogBehavior.Toast)
        End Try
    End Sub

    '按键事件
    Private Sub FormMain_KeyDown(sender As Object, e As KeyEventArgs) Handles Me.KeyDown
        If e.IsRepeat Then Return
        '修复按下 Alt 后误认为弹出系统菜单导致的冻结
        If e.SystemKey = Key.LeftAlt OrElse e.SystemKey = Key.RightAlt Then e.Handled = True
        '在有弹窗时：回车选择第一个，Esc 选择最后一个
        If PanMsg.Children.Any Then
            If e.Key = Key.Enter Then
                CType(PanMsg.Children(0), Object).Btn1_Click()
            ElseIf e.Key = Key.Escape Then
                Dim Msg As Object = PanMsg.Children(0)
                If TypeOf Msg IsNot MyMsgInput AndAlso TypeOf Msg IsNot MyMsgSelect AndAlso Msg.Btn3.Visibility = Visibility.Visible Then
                    Msg.Btn3_Click()
                ElseIf Msg.Btn2.Visibility = Visibility.Visible Then
                    Msg.Btn2_Click()
                Else
                    Msg.Btn1_Click()
                End If
            End If
            Return
        End If

        '==========================
        ' 在没有弹窗时：继续检查……
        '==========================

        '按 ESC 取消启动，或返回上一级
        If e.Key = Key.Escape Then
            If PageCurrent = FormMain.PageType.Launch AndAlso McLaunchLoader.State = LoadState.Loading Then
                FrmLaunchLeft.BtnCancel_Click()
                Return
            End If
            TriggerPageBack()
        End If
        '更改隐藏版本可见性
        If e.Key = Key.F11 AndAlso PageCurrent = FormMain.PageType.InstanceSelect Then
            FrmSelectRight.ShowHidden = Not FrmSelectRight.ShowHidden
            '隐藏版本只是显示过滤，直接按现有快照重画即可，不必重新加载版本列表
            FrmSelectRight.RefreshView()
            Return
        End If
        '更改功能隐藏可见性
        If e.Key = Key.F12 Then
            PageSetupUI.HiddenForceShow = Not PageSetupUI.HiddenForceShow
            If PageSetupUI.HiddenForceShow Then
                Hint("功能隐藏设置已暂时关闭！", HintType.Green)
            Else
                Hint("功能隐藏设置已重新开启！", HintType.Green)
            End If
            PageSetupUI.HiddenRefresh()
            Return
        End If
        '按 F5 刷新页面
        If e.Key = Key.F5 Then
            If TypeOf PageLeft Is IRefreshable Then CType(PageLeft, IRefreshable).Refresh()
            If TypeOf PageRight Is IRefreshable Then CType(PageRight, IRefreshable).Refresh()
            Return
        End If
        '调用启动游戏
        If e.Key = Key.Enter AndAlso PageCurrent = FormMain.PageType.Launch Then
            If IsAprilEnabled AndAlso Not IsAprilGiveup Then
                Hint("木大！")
            Else
                FrmLaunchLeft.LaunchButtonClick()
            End If
        End If
    End Sub
    Private Sub FormMain_MouseDown(sender As Object, e As MouseButtonEventArgs) Handles Me.MouseDown
        '鼠标侧键返回上一级
        If FrmMain.PanMsg.Children.Count > 0 OrElse WaitingMyMsgBox.Any Then Return '弹窗中（#5513）
        If e.ChangedButton = MouseButton.XButton1 OrElse e.ChangedButton = MouseButton.XButton2 Then TriggerPageBack()
    End Sub
    Private Sub TriggerPageBack()
        If PageCurrent = PageType.Download AndAlso PageCurrentSub = PageSubType.DownloadInstall AndAlso FrmDownloadInstall.IsInSelectPage Then
            FrmDownloadInstall.ExitSelectPage()
        Else
            PageBack()
        End If
    End Sub

    '切回窗口
    Private Sub FormMain_Activated() Handles Me.Activated
        '切回窗口时自动刷新
        Try
            If PageCurrent = PageType.InstanceSetup AndAlso PageCurrentSub = PageSubType.InstanceMod Then
                'Mod 管理
                FrmInstanceMod.ReloadModList()
            ElseIf PageCurrent = PageType.InstanceSetup AndAlso (PageCurrentSub = PageSubType.InstanceSetup OrElse PageCurrentSub = PageSubType.InstanceExport) Then
                '更新当前选用的 Java
                PageInstanceLeft.ReloadCurrentJava()
            ElseIf PageCurrent = PageType.InstanceSelect Then
                '版本选择
                LoaderFolderRun(McInstanceListLoader, McFolderSelected, LoaderFolderRunType.RunOnUpdated, MaxDepth:=1, ExtraPath:="versions\")
            End If
        Catch ex As Exception
            Logger.Error(ex, "切回窗口时出错")
        End Try
    End Sub

    '文件拖放
    Private Sub HandleDrag(sender As Object, e As DragEventArgs)
        Try
            If e.Handled AndAlso (e.Effects <> DragDropEffects.None) Then Return
            e.Handled = True
            '缓存
            Static PrevData As IDataObject, PrevEffects As DragDropEffects
            If e.Data Is PrevData Then
                e.Effects = PrevEffects
                Return
            End If
            '确定拖放效果
            e.Effects = DragDropEffects.None
            If e.Data.GetDataPresent(DataFormats.Text) Then
                Dim Str As String = e.Data.GetData(DataFormats.Text)
                If Str.StartsWithF("authlib-injector:yggdrasil-server:") Then
                    e.Effects = DragDropEffects.Copy
                ElseIf Str.StartsWithF("file:///") Then
                    e.Effects = DragDropEffects.Copy
                End If
            ElseIf e.Data.GetDataPresent(DataFormats.FileDrop) Then
                Dim Files As String() = e.Data.GetData(DataFormats.FileDrop)
                If Files IsNot Nothing AndAlso Files.Length > 0 Then
                    e.Effects = DragDropEffects.Link
                End If
            End If
            PrevData = e.Data
            PrevEffects = e.Effects
            Logger.Info($"设置拖放类型：{e.Effects}")
        Catch ex As Exception
            Logger.Error(ex, "处理拖放时出错")
        End Try
    End Sub
    Private Sub FrmMain_Drop(sender As Object, e As DragEventArgs) Handles Me.Drop
        Try
            '页面自己处理过的拖放（例如整合包版本页）不要再按整包安装走一遍
            If e.Handled Then Return
            ShowWindowToTop()
            If e.Data.GetDataPresent(DataFormats.Text) Then
                '获取文本
                Try
                    Dim Str As String = e.Data.GetData(DataFormats.Text)
                    Logger.Info($"接受文本拖拽：{Str}")
                    If Str.StartsWithF("authlib-injector:yggdrasil-server:") Then
                        'Authlib 拖拽
                        e.Handled = True
                        e.Effects = DragDropEffects.Copy
                        Dim AuthlibServer As String = StringUtils.FormUrlUnescape(Str.Substring("authlib-injector:yggdrasil-server:".Length))
                        Logger.Info($"Authlib 拖拽：{AuthlibServer}")
                        If Not String.IsNullOrEmpty(New ValidateHttp().Validate(AuthlibServer)) Then
                            Hint($"输入的 Authlib 验证服务器不符合网址格式（{AuthlibServer}）！", HintType.Red)
                            Return
                        End If
                        Dim Target = If(PageCurrent = PageType.InstanceSetup, PageInstanceLeft.Instance, McInstanceSelected)
                        If Target Is Nothing Then
                            Hint("请先下载游戏，再设置第三方登录！", HintType.Red)
                            Return
                        End If
                        If AuthlibServer = "https://littleskin.cn/api/yggdrasil" Then
                            'LittleSkin
                            If MyMsgBox($"是否要在版本 {Target.Name} 中开启 LittleSkin 登录？" & vbCrLf &
                                        "你可以在 版本设置 → 设置 → 服务器选项 中修改登录方式。", "第三方登录开启确认", "确定", "取消") = 2 Then
                                Return
                            End If
                            Settings.Set("VersionServerLogin", 4, Instance:=Target)
                            Settings.Set("VersionServerAuthServer", "https://littleskin.cn/api/yggdrasil", Instance:=Target)
                            Settings.Set("VersionServerAuthRegister", "https://littleskin.cn/auth/register", Instance:=Target)
                            Settings.Set("VersionServerAuthName", "LittleSkin 登录", Instance:=Target)
                        Else
                            '第三方 Authlib 服务器
                            If MyMsgBox($"是否要在版本 {Target.Name} 中开启第三方登录？" & vbCrLf &
                                        $"登录服务器：{AuthlibServer}" & vbCrLf & vbCrLf &
                                        "你可以在 版本设置 → 设置 → 服务器选项 中修改登录方式。", "第三方登录开启确认", "确定", "取消") = 2 Then
                                Return
                            End If
                            Settings.Set("VersionServerLogin", 4, Instance:=Target)
                            Settings.Set("VersionServerAuthServer", AuthlibServer, Instance:=Target)
                            Settings.Set("VersionServerAuthRegister", AuthlibServer.Replace("api/yggdrasil", "auth/register"), Instance:=Target)
                            Settings.Set("VersionServerAuthName", "", Instance:=Target)
                        End If
                        If PageCurrent = PageType.InstanceSetup AndAlso PageCurrentSub = PageSubType.InstanceSetup Then
                            '正在服务器选项页，需要刷新设置项显示
                            FrmInstanceSetup.Reload()
                        ElseIf PageCurrent = PageType.Launch Then
                            '正在主页，需要刷新左边栏
                            FrmLaunchLeft.RefreshPage(True, False)
                        End If
                    ElseIf Str.StartsWithF("file:///") Then
                        '文件拖拽（例如从浏览器下载窗口拖入）
                        Dim FilePath = Net.WebUtility.UrlDecode(Str).Substring("file:///".Length).Replace("/", "\")
                        e.Handled = True
                        e.Effects = DragDropEffects.Copy
                        FileDrag(New List(Of String) From {FilePath})
                    End If
                Catch ex As Exception
                    Logger.Warn(ex, "无法接取文本拖拽事件")
                    Return
                End Try
            ElseIf e.Data.GetDataPresent(DataFormats.FileDrop) Then
                '获取文件并检查
                Dim FilePathRaw = e.Data.GetData(DataFormats.FileDrop)
                If FilePathRaw Is Nothing Then '#2690
                    Hint("请将文件解压后再拖入！", HintType.Red)
                    Return
                End If
                e.Handled = True
                e.Effects = DragDropEffects.Link
                FileDrag(CType(FilePathRaw, IEnumerable(Of String)))
            End If
        Catch ex As Exception
            Logger.Error(ex, "接取拖拽事件失败")
        End Try
    End Sub
    Private Sub FileDrag(FilePathList As IEnumerable(Of String))
        RunInNewThread(
        Sub()
            Dim FilePath As String = FilePathList.First
            Logger.Warn($"接受文件拖拽：{FilePath}{If(FilePathList.Any, $" 等 {FilePathList.Count} 个文件", "")}")
            '基础检查
            If DirectoryUtils.Exists(FilePathList.First) AndAlso Not FileUtils.Exists(FilePathList.First) Then
                Hint("请拖入一个文件，而非文件夹！", HintType.Red)
                Return
            ElseIf Not FileUtils.Exists(FilePathList.First) Then
                Hint("拖入的文件不存在：" & FilePathList.First, HintType.Red)
                Return
            End If
            '多文件拖拽
            Dim PathList As List(Of String) = FilePathList.ToList()
            If FilePathList.Count > 1 Then
                '必须要求全部为 jar 文件
                For Each File In PathList
                    If Not {"jar", "litemod", "disabled", "old"}.Contains(PathUtils.GetExtension(File)) Then
                        Hint("一次请只拖入一个文件！", HintType.Red)
                        Return
                    End If
                Next
            End If
            '主页
            Dim Extension As String = PathUtils.GetExtension(FilePath)
            If Extension = "xaml" Then
                Logger.Info("文件后缀为 XAML，作为主页加载")
                If FileUtils.Exists(Paths.Base & "PCL\Custom.xaml") Then
                    If MyMsgBox("已存在一个主页文件，是否要将它覆盖？", "覆盖确认", "覆盖", "取消") = 2 Then
                        Return
                    End If
                End If
                FileUtils.Copy(FilePath, Paths.Base & "PCL\Custom.xaml")
                RunInUi(
                Sub()
                    Settings.Set("UiCustomType", 1)
                    FrmLaunchRight.ForceRefresh()
                    Hint("已加载主页自定义文件！", HintType.Green)
                End Sub)
                Return
            End If
            '安装 Mod
            If PageInstanceMod.InstallMods(PathList) Then Return
            '安装整合包
            If {"zip", "rar", "mrpack"}.Any(Function(t) t = Extension) Then '部分压缩包是 zip 格式但后缀为 rar，总之试一试
                Hint("正在读取压缩包……")
                Try
                    Logger.Info("文件为压缩包，尝试作为整合包安装")
                    ModpackInstall(FilePath)
                    RunInUi(Sub() FrmMain.PageChange(FormMain.PageType.TaskManager))
                    Return
                Catch ex As Exception
                    If (RestrictMcDownload AndAlso ex.Message = "为遵守相关法律法规，DPCL 暂时不再提供 MC 下载功能，非常抱歉 qwq……") OrElse
                       (Not CanDownloadMc AndAlso ex.Message = McDownloadLoginRequiredMessage) Then
                        Hint(ex.Message, HintType.Red)
                        Return
                    End If
                    If ex.IsCanceled Then Return
                    '安装失败，继续往后尝试
                End Try
            End If
            'RAR 处理
            If Extension = "rar" Then
                Hint("DPCL 无法处理 rar 格式的压缩包，请在解压后重新压缩为 zip 格式再试！", HintType.Red)
                Return
            End If
            '错误报告分析
            Try
                Logger.Info("尝试进行错误报告分析")
                Dim Analyzer As New CrashAnalyzer
                Analyzer.Import(FilePath)
                If Not Analyzer.Prepare() Then Exit Try
                Analyzer.Analyze()
                Analyzer.Output(True, New List(Of String))
                Return
            Catch ex As Exception
                Logger.Error(ex, "自主错误报告分析失败")
            End Try
            '未知操作
            Hint("DPCL 无法确定适合的操作……", HintType.Red)
        End Sub, "文件拖拽")
    End Sub

    '接受到 Windows 窗体事件
    Public IsSystemTimeChanged As Boolean = False
    Private Function WndProc(hwnd As IntPtr, msg As Integer, wParam As IntPtr, lParam As IntPtr, ByRef handled As Boolean) As IntPtr
        If msg = 30 Then
            Dim NowDate = Date.Now
            If NowDate.Date = ApplicationOpenTime.Date Then
                Logger.Info($"系统时间微调为：{NowDate.ToLongDateString} {NowDate.ToLongTimeString}")
                IsSystemTimeChanged = False
            Else
                Logger.Info($"系统时间修改为：{NowDate.ToLongDateString} {NowDate.ToLongTimeString}")
                IsSystemTimeChanged = True
            End If
        ElseIf msg = 400 * 16 + 2 Then
            Logger.Info($"收到置顶信息：{hwnd.ToInt64}")
            If Not IsWindowLoadFinished Then
                Logger.Info("窗口尚未加载完成，忽略置顶请求")
                Return IntPtr.Zero
            End If
            ShowWindowToTop()
            handled = True
        End If
        Return IntPtr.Zero
    End Function

    '窗口隐藏与置顶
    Private _Hidden As Boolean = False
    Public Property Hidden As Boolean
        Get
            Return _Hidden
        End Get
        Set(value As Boolean)
            If _Hidden = value Then Return
            _Hidden = value
            If value Then
                '隐藏
                Left -= 10000
                ShowInTaskbar = False
                Visibility = Visibility.Hidden
                Logger.Info($"窗口已隐藏，位置：({Left},{Top})")
            Else
                '取消隐藏
                If Left < -2000 Then Left += 10000
                ShowWindowToTop()
            End If
        End Set
    End Property
    ''' <summary>
    ''' 把当前窗口拖到最前面。
    ''' </summary>
    Public Sub ShowWindowToTop()
        RunInUi(
        Sub()
            '这一坨乱七八糟的，别改，改了指不定就炸了，自己电脑还复现不出来
            Visibility = Visibility.Visible
            ShowInTaskbar = True
            WindowState = WindowState.Normal
            Hidden = False
            Topmost = True '偶尔 SetForegroundWindow 失效
            Topmost = False
            SetForegroundWindow(Handle)
            Focus()
            Logger.Info($"窗口已置顶，位置：({Left}, {Top}), {Width} x {Height}")
        End Sub)
    End Sub

#End Region

#Region "切换页面"

    '页面种类与属性
    ''' <summary>
    ''' 页面种类。
    ''' 该枚举在自定义事件中使用，是公开 API 的一部分。
    ''' </summary>
    Public Enum PageType
        ''' <summary>
        ''' 启动。
        ''' </summary>
        Launch = 0
        ''' <summary>
        ''' 下载。
        ''' </summary>
        Download = 1
        ''' <summary>
        ''' 联机。
        ''' </summary>
        Link = 2
        ''' <summary>
        ''' 设置。
        ''' </summary>
        Setup = 3
        ''' <summary>
        ''' 更多。
        ''' </summary>
        Other = 4
        ''' <summary>
        ''' 版本选择。这是一个副页面。
        ''' </summary>
        InstanceSelect = 6
        ''' <summary>
        ''' 任务管理。这是一个副页面。
        ''' </summary>
        TaskManager = 7
        ''' <summary>
        ''' 版本设置。这是一个副页面。
        ''' </summary>
        InstanceSetup = 8
        ''' <summary>
        ''' 社区资源详情。这是一个副页面。
        ''' </summary>
        ResourceDetail = 9
        ''' <summary>
        ''' 帮助详情。这是一个副页面。
        ''' </summary>
        HelpDetail = 10
        ''' <summary>
        ''' 播放器设置。这是一个副页面。
        ''' </summary>
        MusicSetup = 11
        ''' <summary>
        ''' 存档详情。这是一个副页面。
        ''' </summary>
        InstanceSaveDetail = 12
        ''' <summary>
        ''' 联机设置。这是一个副页面。
        ''' </summary>
        LinkSettings = 13
        ''' <summary>
        ''' 我的。这是一个副页面。
        ''' </summary>
        My = 14
        ''' <summary>
        ''' 游戏悬浮窗设置。这是一个副页面。
        ''' </summary>
        GameOverlaySetup = 15
        ''' <summary>
        ''' CMS 蓝图详情。这是一个副页面。
        ''' </summary>
        BlueprintDetail = 16
        ''' <summary>
        ''' 资源包独立管理页。这是一个副页面。
        ''' </summary>
        InstanceResourcePackDetail = 17
        InstanceLogDetail = 18
    End Enum
    ''' <summary>
    ''' 次要页面种类。其数值必须与 StackPanel 中的下标一致。
    ''' 该枚举在自定义事件中使用，是公开 API 的一部分。
    ''' </summary>
    Public Enum PageSubType
        [Default] = 0
        DownloadInstall = 0
        DownloadMod = 2
        DownloadPack = 3
        DownloadDataPack = 4
        DownloadResourcePack = 5
        DownloadShader = 6
        DownloadMap = 7
        DownloadStar = 8
        DownloadBlueprint = 9
        SetupLaunch = 0
        SetupLink = 1
        SetupUI = 2
        SetupSystem = 3
        SetupDst = 4
        ' 皮肤页已合并进「个性化」：5 这个编号保留占位，避免老配置/老代码里出现 5 时含义漂移
        LinkMain = 0
        OtherHelp = 0
        OtherAbout = 1
        OtherTest = 2
        OtherChat = 3
        OtherReport = 4
        InstanceOverall = 0
        InstanceSetup = 1
        InstanceModify = 2
        InstanceMod = 3
        InstanceModDisabled = 4
        InstanceExport = 5
        InstanceSaves = 6
        InstanceResourcePack = 7
        InstanceShaderPack = 8
        InstanceFavorites = 9
        InstanceScreenshot = 10
        InstanceModpackVersion = 11
        InstanceLogs = 12
    End Enum
    ''' <summary>
    ''' 获取次级页面的名称。若并非次级页面则返回空字符串，故可以以此判断是否为次级页面。
    ''' </summary>
    Private Function PageNameGet(Stack As PageStackData) As String
        Select Case Stack.Page
            Case PageType.InstanceSelect
                Return "版本选择"
            Case PageType.TaskManager
                Return "任务管理"
            Case PageType.InstanceSetup
                Return "版本设置 - " & If(PageInstanceLeft.Instance Is Nothing, "未知版本", PageInstanceLeft.Instance.Name)
            Case PageType.ResourceDetail
                Return CType(Stack.Additional(0), ResourceProject).TranslatedName
            Case PageType.BlueprintDetail
                Dim Post As ModCmsBlueprint.BlueprintSummary = TryCast(Stack.Additional, ModCmsBlueprint.BlueprintSummary)
                Return If(Post Is Nothing OrElse String.IsNullOrWhiteSpace(Post.Title), "蓝图详情", Post.Title)
            Case PageType.HelpDetail
                Return CType(Stack.Additional(0), HelpEntry).Title
            Case PageType.MusicSetup
                Return "播放器设置"
            Case PageType.GameOverlaySetup
                Return "游戏悬浮窗设置"
            Case PageType.InstanceSaveDetail
                Return "存档详情 - " & If(PageInstanceSaveDetail.TargetSave = "", "未知存档", PathUtils.GetLastPart(PageInstanceSaveDetail.TargetSave))
            Case PageType.InstanceLogDetail
                Return "日志管理 - " & DirectCast(Stack.Additional, DstGameLogs.LogEntry).Name
            Case PageType.InstanceResourcePackDetail
                Dim PackName As String = PageInstanceResourcePackDetail.TargetPackName
                If String.IsNullOrWhiteSpace(PackName) Then
                    PackName = ModResourcePackContent.GetPackDisplayName(PageInstanceResourcePackDetail.TargetPackPath)
                End If
                Return "资源包管理 - " & If(String.IsNullOrWhiteSpace(PackName), "未知资源包", PackName)
            Case PageType.LinkSettings
                Return "联机设置"
            Case PageType.My
                Return "我的"
            Case Else
                Return ""
        End Select
    End Function
    ''' <summary>
    ''' 刷新次级页面的名称。
    ''' </summary>
    Public Sub PageNameRefresh(Type As PageStackData)
        LabTitleInner.Text = PageNameGet(Type)
    End Sub
    ''' <summary>
    ''' 刷新次级页面的名称。
    ''' </summary>
    Public Sub PageNameRefresh()
        PageNameRefresh(PageCurrent)
    End Sub

    '页面状态存储
    ''' <summary>
    ''' 当前的主页面。
    ''' </summary>
    Public PageCurrent As PageStackData = PageType.Launch
    ''' <summary>
    ''' 上一个主页面。
    ''' </summary>
    Public PageLast As PageStackData = PageType.Launch
    ''' <summary>
    ''' 当前的子页面。
    ''' </summary>
    Public ReadOnly Property PageCurrentSub As PageSubType
        Get
            Select Case PageCurrent
                Case PageType.Download
                    If FrmDownloadLeft Is Nothing Then FrmDownloadLeft = New PageDownloadLeft
                    Return FrmDownloadLeft.PageID
                Case PageType.Setup
                    If FrmSetupLeft Is Nothing Then FrmSetupLeft = New PageSetupLeft
                    Return FrmSetupLeft.PageID
                Case PageType.Other
                    If FrmOtherLeft Is Nothing Then FrmOtherLeft = New PageOtherLeft
                    Return FrmOtherLeft.PageID
                Case PageType.InstanceSetup
                    If FrmInstanceLeft Is Nothing Then FrmInstanceLeft = New PageInstanceLeft
                    Return FrmInstanceLeft.PageID
                Case PageType.InstanceSaveDetail
                    If FrmSaveDetailLeft Is Nothing Then FrmSaveDetailLeft = New PageSaveDetailLeft
                    Return FrmSaveDetailLeft.PageID
                Case Else
                    Return 0 '没有子页面
            End Select
        End Get
    End Property
    ''' <summary>
    ''' 上层页面的编号堆栈，用于返回。
    ''' </summary>
    Public PageStack As New List(Of PageStackData)
    Public Class PageStackData

        Public Page As PageType
        Public Additional As Object

        Public Overrides Function Equals(other As Object) As Boolean
            If other Is Nothing Then Return False
            If TypeOf other Is PageStackData Then
                Dim PageOther As PageStackData = other
                If Page <> PageOther.Page Then Return False
                If Additional Is Nothing Then
                    Return PageOther.Additional Is Nothing
                Else
                    Return PageOther.Additional IsNot Nothing AndAlso Additional.Equals(PageOther.Additional)
                End If
            ElseIf TypeOf other Is Integer Then
                If Page <> other Then Return False
                Return Additional Is Nothing
            Else
                Return False
            End If
        End Function
        Public Shared Operator =(left As PageStackData, right As PageStackData) As Boolean
            Return EqualityComparer(Of PageStackData).Default.Equals(left, right)
        End Operator
        Public Shared Operator <>(left As PageStackData, right As PageStackData) As Boolean
            Return Not left = right
        End Operator
        Public Shared Widening Operator CType(Value As PageType) As PageStackData
            Return New PageStackData With {.Page = Value}
        End Operator
        Public Shared Widening Operator CType(Value As PageStackData) As PageType
            Return Value.Page
        End Operator
    End Class
    Public PageLeft As MyPageLeft, PageRight As MyPageRight

    '引发实际页面切换的入口
    Private IsChangingPage As Boolean = False
    ''' <summary>
    ''' 切换页面，并引起对应选择 UI 的改变。
    ''' </summary>
    Public Sub PageChange(Stack As PageStackData, Optional SubType As PageSubType = PageSubType.Default)
        If PageNameGet(Stack) = "" Then
            '切换到主页面
            PageChangeExit()
            IsChangingPage = True '防止下面的勾选直接触发了 PageChangeActual
            CType(PanTitleSelect.Children(Stack), MyRadioButton).SetChecked(True, True, PageNameGet(PageCurrent) = "")
            IsChangingPage = False
            Select Case Stack.Page
                Case PageType.Download
                    If FrmDownloadLeft Is Nothing Then FrmDownloadLeft = New PageDownloadLeft
                    FrmDownloadLeft.PanItem.Children.OfType(Of MyListItem).First(Function(item) CInt(item.Tag) = SubType).SetChecked(True, True, Stack = PageCurrent)
                Case PageType.Setup
                    If FrmSetupLeft Is Nothing Then FrmSetupLeft = New PageSetupLeft
                    CType(FrmSetupLeft.PanItem.Children(SubType), MyListItem).SetChecked(True, True, Stack = PageCurrent)
                Case PageType.Other
                    If FrmOtherLeft Is Nothing Then FrmOtherLeft = New PageOtherLeft
                    CType(FrmOtherLeft.PanItem.Children(SubType), MyListItem).SetChecked(True, True, Stack = PageCurrent)
            End Select
            PageChangeActual(Stack, SubType)
        Else
            '切换到次页面
            Select Case Stack.Page
                Case PageType.InstanceSetup
                    If FrmInstanceLeft Is Nothing Then FrmInstanceLeft = New PageInstanceLeft
                    FrmInstanceLeft.PanItem.Children.OfType(Of MyListItem).First(Function(item) CInt(item.Tag) = SubType).SetChecked(True, True, Stack = PageCurrent)
            End Select
            PageChangeActual(Stack, SubType)
        End If
    End Sub


    ''' <summary>界面当前实际生效的外观（不是设置项里的值）。</summary>
    Friend Property AppliedAppearance As AppearanceStyle = AppearanceStyle.Pcl

    ''' <summary>
    ''' 按当前外观风格切换窗口骨架。
    ''' <para>
    ''' 两套导航在 XAML 里各放一份，这里只切可见性与列宽：
    ''' PCL 用标题栏里的横排按钮，Indra 用左栏的竖排按钮。
    ''' 两套绑的是同一个页面切换入口，因此状态只会有一份。
    ''' </para>
    ''' </summary>
    Public Sub ApplyAppearance()
        If PanTitleSelect Is Nothing OrElse PanRailSelect Is Nothing Then Return
        Dim IsIndra As Boolean = Appearance = AppearanceStyle.Indra
        '记下"界面当前实际用的是哪套外观"。
        '设置项随时可能被单选按钮改掉，只有这个值才代表屏幕上的真实状态，
        '判断要不要提示重启时必须以它为准。
        AppliedAppearance = Appearance

        If ColRail IsNot Nothing Then ColRail.Width = New GridLength(If(IsIndra, 68, 0))
        If PanRail IsNot Nothing Then PanRail.Visibility = If(IsIndra, Visibility.Visible, Visibility.Collapsed)

        PanTitleSelect.Visibility = If(IsIndra, Visibility.Collapsed, Visibility.Visible)
        PanRailSelect.Visibility = If(IsIndra, Visibility.Visible, Visibility.Collapsed)

        '标题栏显隐统一由 UiLogoType 决定（见 UpdateTitleBar），这里不再按外观另做一套，
        '否则会覆盖掉「默认」的文字标。
    End Sub

    ''' <summary>
    ''' 标题栏版本号：显示当前版本，点击检查更新。
    ''' 内容与 DstUpdate 的自动检查共用同一套逻辑，避免两处判断口径不一致。
    ''' </summary>
    Private Sub RefreshTitleVersion()
        If LabTitleChip Is Nothing Then Return
        LabTitleChip.Text = "v" & VersionReleaseName
        If PanTitleChip IsNot Nothing Then
            PanTitleChip.ToolTip = $"当前版本 {VersionDisplay}，点击检查更新"
        End If
    End Sub

    ''' <summary>
    ''' 点版本号 = 检查更新。
    ''' <para>
    ''' 事件由 XAML 里的 PreviewMouseLeftButtonDown 绑定，这里不能再写 Handles：
    ''' 之前同时挂了 MouseLeftButtonUp，一次点击会触发两遍，弹出两个检查窗口。
    ''' </para>
    ''' </summary>
    Private Sub PanTitleChip_MouseLeftButtonDown(sender As Object, e As MouseButtonEventArgs)
        e.Handled = True
        DstUpdate.CheckLauncherUpdateByButton()
    End Sub

    ''' <summary>
    ''' 左栏竖排导航的点击处理。
    ''' <para>
    ''' 两套导航共用同一个页面切换入口，只是控件类型不同
    ''' （顶栏是 MyRadioButton，左栏是 MyRailButton）。
    ''' 选中态由 PageChange 反推回来，所以点左栏时要把顶栏对应按钮也勾上，
    ''' 否则切回 PCL 外观会看到高亮停在旧页面。
    ''' </para>
    ''' </summary>
    Private Sub BtnRailSelect_Click(sender As Object, raiseByMouse As Boolean) Handles BtnRailSelect0.Check, BtnRailSelect1.Check, BtnRailSelect2.Check, BtnRailSelect3.Check, BtnRailSelect4.Check
        If IsChangingPage Then Return
        Dim Rail = TryCast(sender, MyRailButton)
        If Rail Is Nothing Then Return
        Dim Index As Integer = Val(Rail.Tag)
        '同步顶栏按钮的选中态
        Dim TopButton As MyRadioButton = Nothing
        Select Case Index
            Case 0 : TopButton = BtnTitleSelect0
            Case 1 : TopButton = BtnTitleSelect1
            Case 2 : TopButton = BtnTitleSelect2
            Case 3 : TopButton = BtnTitleSelect3
            Case 4 : TopButton = BtnTitleSelect4
        End Select
        If TopButton IsNot Nothing AndAlso Not TopButton.Checked Then
            '先设顶栏的勾选，让它走原本的 Check 逻辑把页面切过去
            TopButton.SetChecked(True, raiseByMouse, True)
        Else
            PageChangeActual(Index)
        End If
    End Sub

    Private Sub BtnTitleSelect_Click(sender As MyRadioButton, raiseByMouse As Boolean) Handles BtnTitleSelect0.Check, BtnTitleSelect1.Check, BtnTitleSelect2.Check, BtnTitleSelect3.Check, BtnTitleSelect4.Check
        If IsChangingPage Then Return
        PageChangeActual(Val(sender.Tag))
    End Sub
    ''' <summary>
    ''' 通过点击返回按钮或手动触发返回来改变页面。
    ''' </summary>
    Public Sub PageBack() Handles BtnTitleInner.Click
        If PageStack.Any() Then
            PageChangeActual(PageStack(0))
        Else
            PageChange(PageType.Launch)
        End If
    End Sub

    '实际处理页面切换
    ''' <summary>
    ''' 切换现有页面的实际方法。
    ''' </summary>
    Private Sub PageChangeActual(Stack As PageStackData, Optional SubType As PageSubType = -1)
        If PageCurrent = Stack AndAlso (PageCurrentSub = SubType OrElse SubType = -1) Then Return
        If TypeOf PageRight Is PageInstanceLogDetail AndAlso Not DirectCast(PageRight, PageInstanceLogDetail).CanDiscard() Then Return
        If Stack.Page = PageType.InstanceSetup AndAlso PageInstanceLeft.Instance IsNot Nothing AndAlso McInstanceLock.IsLocked(PageInstanceLeft.Instance) Then
            Hint("该版本正在被修改，暂时无法进入版本设置！", HintType.Red)
            Return
        End If
        AniControlEnabled += 1
        Try

#Region "子页面处理"
            Dim PageName As String = PageNameGet(Stack)
            If PageName = "" Then
                '即将切换到一个顶级页面
                PageChangeExit()
            Else
                '即将切换到一个子页面
                If PageStack.Any Then
                    '子页面 → 另一个子页面，更新
                    AniStart({
                        AaOpacity(LabTitleInner, -LabTitleInner.Opacity, 130),
                        AaCode(Sub() LabTitleInner.Text = PageName,, True),
                        AaOpacity(LabTitleInner, 1, 150, 30)
                    }, "FrmMain Titlebar SubLayer")
                    If PageStack.Contains(Stack) Then
                        '返回到更上层的子页面
                        Do While PageStack.Contains(Stack)
                            PageStack.RemoveAt(0)
                        Loop
                    Else
                        '进入更深层的子页面
                        PageStack.Insert(0, PageCurrent)
                    End If
                Else
                    '主页面 → 子页面，进入
                    PanTitleInner.Visibility = Visibility.Visible
                    PanTitleMain.IsHitTestVisible = False
                    PanTitleInner.IsHitTestVisible = True
                    PageNameRefresh(Stack)
                    AniStart({
                        AaOpacity(PanTitleMain, -PanTitleMain.Opacity, 150),
                        AaX(PanTitleMain, 12 - PanTitleMain.Margin.Left, 150,, New AniEaseInFluent(AniEasePower.Weak)),
                        AaOpacity(PanTitleInner, 1 - PanTitleInner.Opacity, 150, 200),
                        AaX(PanTitleInner, -PanTitleInner.Margin.Left, 350, 200, New AniEaseOutBack),
                        AaCode(Sub() PanTitleMain.Visibility = Visibility.Collapsed,, True)
                    }, "FrmMain Titlebar FirstLayer")
                    PageStack.Insert(0, PageCurrent)
                End If
            End If
#End Region

#Region "实际更改页面框架 UI"
            PageLast = PageCurrent
            PageCurrent = Stack
            Select Case Stack.Page
                Case PageType.Launch '启动
                    PageChangeAnim(FrmLaunchLeft, FrmLaunchRight)
                Case PageType.Download '下载
                    If FrmDownloadLeft Is Nothing Then FrmDownloadLeft = New PageDownloadLeft
                    'PageGet 方法会在未设置 SubType 时指定默认值，并建立相关页面的实例
                    PageChangeAnim(FrmDownloadLeft, FrmDownloadLeft.PageGet(SubType))
                Case PageType.Link '联机
                    If FrmLinkMain Is Nothing Then FrmLinkMain = New PageLinkMain
                    PageChangeAnim(New MyPageLeft, FrmLinkMain)
                Case PageType.LinkSettings '联机设置（副页面，没有左栏）
                    If FrmLinkSettings Is Nothing Then FrmLinkSettings = New PageLinkSettings
                    PageChangeAnim(New MyPageLeft, FrmLinkSettings)
                Case PageType.My '我的（副页面，带左侧分类）
                    If FrmMyLeft Is Nothing Then FrmMyLeft = New PageMyLeft
                    If FrmMy Is Nothing Then FrmMy = New PageMy
                    FrmMyLeft.ResetSection()
                    PageChangeAnim(FrmMyLeft, FrmMy)
                Case PageType.Setup '设置
                    If FrmSetupLeft Is Nothing Then FrmSetupLeft = New PageSetupLeft
                    PageChangeAnim(FrmSetupLeft, FrmSetupLeft.PageGet(SubType))
                Case PageType.Other '更多
                    If FrmOtherLeft Is Nothing Then FrmOtherLeft = New PageOtherLeft
                    PageChangeAnim(FrmOtherLeft, FrmOtherLeft.PageGet(SubType))
                Case PageType.InstanceSelect '版本选择
                    If FrmSelectLeft Is Nothing Then FrmSelectLeft = New PageSelectLeft
                    If FrmSelectRight Is Nothing Then FrmSelectRight = New PageSelectRight
                    PageChangeAnim(FrmSelectLeft, FrmSelectRight)
                Case PageType.TaskManager '任务管理
                    If FrmSpeedLeft Is Nothing Then FrmSpeedLeft = New PageSpeedLeft
                    If FrmSpeedRight Is Nothing Then FrmSpeedRight = New PageSpeedRight
                    PageChangeAnim(FrmSpeedLeft, FrmSpeedRight)
                Case PageType.InstanceSetup '版本设置
                    If FrmInstanceLeft Is Nothing Then FrmInstanceLeft = New PageInstanceLeft
                    PageChangeAnim(FrmInstanceLeft, FrmInstanceLeft.PageGet(SubType))
                Case PageType.ResourceDetail '社区资源详情
                    If FrmDownloadResourceDetail Is Nothing Then FrmDownloadResourceDetail = New PageDownloadResourceDetail
                    PageChangeAnim(New MyPageLeft, FrmDownloadResourceDetail)
                Case PageType.BlueprintDetail '蓝图详情
                    If FrmDownloadBlueprintDetail Is Nothing Then FrmDownloadBlueprintDetail = New PageDownloadBlueprintDetail
                    PageChangeAnim(New MyPageLeft, FrmDownloadBlueprintDetail)
                Case PageType.HelpDetail '帮助详情
                    PageChangeAnim(New MyPageLeft, Stack.Additional(1))
                Case PageType.MusicSetup '播放器设置
                    If FrmMusicSetup Is Nothing Then FrmMusicSetup = New PageMusicSetup
                    PageChangeAnim(New MyPageLeft, FrmMusicSetup)
                Case PageType.GameOverlaySetup '游戏悬浮窗设置
                    If FrmGameOverlaySetup Is Nothing Then FrmGameOverlaySetup = New PageGameOverlaySetup
                    PageChangeAnim(New MyPageLeft, FrmGameOverlaySetup)
                Case PageType.InstanceSaveDetail '存档详情
                    If FrmSaveDetailLeft Is Nothing Then FrmSaveDetailLeft = New PageSaveDetailLeft
                    If FrmInstanceSaveDetail Is Nothing Then FrmInstanceSaveDetail = New PageInstanceSaveDetail
                    FrmSaveDetailLeft.ResetSection()
                    PageChangeAnim(FrmSaveDetailLeft, FrmInstanceSaveDetail)
                Case PageType.InstanceLogDetail
                    PageChangeAnim(New MyPageLeft, New PageInstanceLogDetail(DirectCast(Stack.Additional, DstGameLogs.LogEntry)))
                Case PageType.InstanceResourcePackDetail '资源包独立管理页
                    If FrmResourcePackDetailLeft Is Nothing Then FrmResourcePackDetailLeft = New PageResourcePackDetailLeft
                    If FrmInstanceResourcePackDetail Is Nothing Then FrmInstanceResourcePackDetail = New PageInstanceResourcePackDetail
                    FrmResourcePackDetailLeft.ResetSection()
                    PageChangeAnim(FrmResourcePackDetailLeft, FrmInstanceResourcePackDetail)
            End Select
#End Region

#Region "设置为最新状态"
            BtnExtraDownload.ShowRefresh()
            BtnExtraApril.ShowRefresh()
#End Region

            Logger.Info($"切换主要页面：{Stack.Page}, {SubType}")
        Catch ex As Exception
            Logger.Error(ex, $"切换主要页面失败（ID {PageCurrent.Page}）")
        Finally
            AniControlEnabled -= 1
        End Try
    End Sub
    Private Sub PageChangeAnim(TargetLeft As FrameworkElement, TargetRight As FrameworkElement)
        AniStop("FrmMain LeftChange")
        AniStop("PageLeft PageChange") '停止左边栏变更导致的右页面切换动画，防止它与本动画一起触发多次 PageOnEnter
        AniControlEnabled += 1
        '清除新页面关联性
        If TargetLeft.Parent IsNot Nothing Then TargetLeft.SetValue(ContentPresenter.ContentProperty, Nothing)
        If TargetRight IsNot Nothing AndAlso TargetRight.Parent IsNot Nothing Then TargetRight.SetValue(ContentPresenter.ContentProperty, Nothing)
        PageLeft = TargetLeft
        PageRight = TargetRight
        '触发页面通用动画
        CType(PanMainLeft.Child, MyPageLeft).TriggerHideAnimation()
        CType(PanMainRight.Child, MyPageRight).PageOnExit()
        AniControlEnabled -= 1
        '执行动画
        AniStart({
            AaCode(
            Sub()
                AniControlEnabled += 1
                '把新页面添加进容器
                PanMainLeft.Child = PageLeft
                PageLeft.Opacity = 0
                PanMainLeft.Background = Nothing
                AniControlEnabled -= 1
                RunInUi(Sub() PanMainLeft_Resize(PanMainLeft.ActualWidth), True)
            End Sub, 110),
            AaCode(
            Sub()
                '延迟触发页面通用动画，以使得在 Loaded 事件中加载的控件得以处理
                PageLeft.Opacity = 1
                PageLeft.TriggerShowAnimation()
            End Sub, 30, True)
        }, "FrmMain PageChangeLeft")
        AniStart({
            AaCode(
            Sub()
                AniControlEnabled += 1
                CType(PanMainRight.Child, MyPageRight).PageOnForceExit()
                '把新页面添加进容器
                PanMainRight.Child = PageRight
                PageRight.Opacity = 0
                PanMainRight.Background = Nothing
                AniControlEnabled -= 1
                RunInUi(Sub() BtnExtraBack.ShowRefresh(), True)
            End Sub, 110),
            AaCode(
            Sub()
                '延迟触发页面通用动画，以使得在 Loaded 事件中加载的控件得以处理
                PageRight.Opacity = 1
                PageRight.PageOnEnter()
            End Sub, 30, True)
        }, "FrmMain PageChangeRight")
    End Sub
    ''' <summary>
    ''' 退出子界面。
    ''' </summary>
    Private Sub PageChangeExit()
        If PageStack.Any Then
            '子页面 → 主页面，退出
            PanTitleMain.Visibility = Visibility.Visible
            PanTitleMain.IsHitTestVisible = True
            PanTitleInner.IsHitTestVisible = False
            AniStart({
                AaOpacity(PanTitleInner, -PanTitleInner.Opacity, 150),
                AaX(PanTitleInner, -18 - PanTitleInner.Margin.Left, 150,, New AniEaseInFluent),
                AaOpacity(PanTitleMain, 1 - PanTitleMain.Opacity, 150, 200),
                AaX(PanTitleMain, -PanTitleMain.Margin.Left, 350, 200, New AniEaseOutBack(AniEasePower.Weak)),
                AaCode(Sub() PanTitleInner.Visibility = Visibility.Collapsed,, True)
            }, "FrmMain Titlebar FirstLayer")
            PageStack.Clear()
        Else
            '主页面 → 主页面，无事发生
        End If
    End Sub

    '左边栏改变
    Protected Overrides Sub OnDpiChanged(oldDpi As DpiScale, newDpi As DpiScale)
        MyBase.OnDpiChanged(oldDpi, newDpi)
        RectLeftBorder.BorderThickness = New Thickness(0, 0, 1 / newDpi.DpiScaleX, 0)
    End Sub
    Private Sub PanMainLeft_SizeChanged(sender As Object, e As SizeChangedEventArgs) Handles PanMainLeft.SizeChanged
        If Not e.WidthChanged Then Return
        PanMainLeft_Resize(e.NewSize.Width)
    End Sub
    Private Sub PanMainLeft_Resize(NewWidth As Double)
        Dim Delta As Double = NewWidth - PanLeft.Width
        If Math.Abs(Delta) > 0.1 AndAlso AniControlEnabled = 0 Then
            If PanMain.Opacity < 0.1 Then PanMainLeft.IsHitTestVisible = False '避免左边栏指向背景未能完美覆盖左边栏
            If NewWidth > 0 Then
                '宽度足够，显示
                AniStart({
                    AaWidth(PanLeft, Delta, 180,, New AniEaseOutFluent(AniEasePower.ExtraStrong)),
                    AaOpacity(RectLeftShadow, 1 - RectLeftShadow.Opacity, 180),
                    AaCode(Sub() PanMainLeft.IsHitTestVisible = True, 150)
                }, "FrmMain LeftChange", True)
            Else
                '宽度不足，隐藏
                AniStart({
                    AaWidth(PanLeft, -PanLeft.Width, 180,, New AniEaseOutFluent),
                    AaOpacity(RectLeftShadow, -RectLeftShadow.Opacity, 180),
                    AaCode(Sub() PanMainLeft.IsHitTestVisible = True, 150)
                }, "FrmMain LeftChange", True)
            End If
        Else
            PanLeft.Width = NewWidth
            RectLeftShadow.Opacity = If(NewWidth > 0, 1, 0)
            PanMainLeft.IsHitTestVisible = True
            AniStop("FrmMain LeftChange")
        End If
    End Sub

#End Region

#Region "控件拖动"

    '在时钟中调用，使得即使鼠标在窗口外松开，也可以释放控件
    Public Sub DragTick()
        If DragControl Is Nothing Then Return
        If Not Mouse.LeftButton = MouseButtonState.Pressed Then
            DragStop()
        End If
    End Sub
    '在鼠标移动时调用，以改变 Slider 位置
    Public Sub DragDoing() Handles PanBack.MouseMove
        If DragControl Is Nothing Then Return
        If Mouse.LeftButton = MouseButtonState.Pressed Then
            DragControl.DragDoing()
        Else
            DragStop()
        End If
    End Sub
    Public Sub DragStop()
        '存在其他线程调用的可能性，因此需要确保在 UI 线程运行
        RunInUi(Sub()
                    If DragControl Is Nothing Then Return
                    Dim Control = DragControl
                    DragControl = Nothing
                    Control.DragStop() '控件会在该事件中判断 DragControl，所以得放在后面
                End Sub)
    End Sub

#End Region

#Region "附加按钮"

    '音乐
    Private Sub BtnExtraMusic_Click(sender As Object, e As EventArgs) Handles BtnExtraMusic.Click
        MusicControlPause()
    End Sub
    Private Sub BtnExtraMusic_RightClick(sender As Object, e As EventArgs) Handles BtnExtraMusic.RightClick
        MusicControlNext()
    End Sub
    '滚轮调音量
    Private Sub BtnExtraMusic_Wheel(sender As Object, Delta As Integer) Handles BtnExtraMusic.Wheel
        MusicWheelVolume(Delta)
    End Sub

    '任务管理
    Private Sub BtnExtraDownload_Click(sender As Object, e As EventArgs) Handles BtnExtraDownload.Click
        PageChange(PageType.TaskManager)
    End Sub
    Private Function BtnExtraDownload_ShowCheck() As Boolean
        Return HasDownloadingTask() AndAlso Not PageCurrent = PageType.TaskManager
    End Function

    '投降
    Public Sub AprilGiveup() Handles BtnExtraApril.Click
        If IsAprilEnabled AndAlso Not IsAprilGiveup Then
            Hint("=D", HintType.Green)
            IsAprilGiveup = True
            FrmLaunchLeft.AprilScaleTrans.ScaleX = 1
            FrmLaunchLeft.AprilScaleTrans.ScaleY = 1
            BtnExtraApril.ShowRefresh()
        End If
    End Sub
    Public Function BtnExtraApril_ShowCheck() As Boolean
        Return IsAprilEnabled AndAlso Not IsAprilGiveup AndAlso PageCurrent = PageType.Launch
    End Function

    '常规模式帮助
    Private Sub BtnExtraOfflineHelp_Click(sender As Object, e As EventArgs) Handles BtnExtraOfflineHelp.Click
        Dim PlainText As String =
            "您当前正处于常规模式，此模式下启动器会尽力提供加强版的 PCL 体验。" & vbCrLf &
            "连接云服务：如果你需要使用启动器的云服务，请按以下步骤操作：" & vbCrLf &
            "1. 前往 设置 → 机器人 选择一个服务器；" & vbCrLf &
            "2. 如果选择后仍未激活云服务，前往 设置 → 个性化 关闭常规模式；" & vbCrLf &
            "3. 若仍无效，请前往 GitHub 页面反馈。" & vbCrLf &
            "云服务主要包括：收藏夹同步 · QQ 登入 · 消息同步 · 服务器同步" & vbCrLf &
            "如果你并不是从某个服务器运营者手中得到此启动器，则通常无需开启云服务。" & vbCrLf &
            "按钮说明：" & vbCrLf &
            "· 连接至服务器：关闭常规模式并连接云服务（尚未配置服务器时会前往 设置 → 机器人）" & vbCrLf &
            "· 取消：关闭本弹窗" & vbCrLf &
            "· 不再显示：隐藏此按钮；从线上再次进入常规模式时，按钮仍会重新出现。"
        Dim Result As Integer = MyMsgBox(PlainText, "常规模式", "连接至服务器", "取消", "不再显示",
                                         RichContent:=AddressOf BuildOfflineHelpContent)
        If Result = 1 Then
            If Not DstBot.HasService Then
                PageChange(PageType.Setup, PageSubType.SetupDst)
            Else
                ConnectFromOfflineHelp()
            End If
        ElseIf Result = 3 Then
            DstBot.OfflineHelpDismissed = True
            BtnExtraOfflineHelp.ShowRefresh()
        End If
    End Sub
    ''' <summary>常规模式帮助弹窗的富文本排版：关键操作、路径与按钮名做高亮加粗。</summary>
    Private Sub BuildOfflineHelpContent(Block As TextBlock)
        Block.LineHeight = 24
        Block.Inlines.Clear()
        '当前状态
        AddHelpRun(Block, "您当前正处于 ")
        AddHelpRun(Block, "常规模式", "ColorBrush2", Bold:=True)
        AddHelpRun(Block, "，此模式下启动器会尽力提供加强版的 PCL 体验。")
        Block.Inlines.Add(New LineBreak())
        '操作步骤
        AddHelpRun(Block, "连接云服务", "ColorBrush2", Bold:=True)
        AddHelpRun(Block, "：如果你需要使用启动器的云服务，请按以下步骤操作：")
        Block.Inlines.Add(New LineBreak())
        AddHelpRun(Block, "1. 前往 ")
        AddHelpRun(Block, "设置 → 机器人", "ColorBrush3", Bold:=True)
        AddHelpRun(Block, " 选择一个服务器；")
        Block.Inlines.Add(New LineBreak())
        AddHelpRun(Block, "2. 如果选择后仍未激活云服务，前往 ")
        AddHelpRun(Block, "设置 → 个性化", "ColorBrush3", Bold:=True)
        AddHelpRun(Block, " 关闭常规模式；")
        Block.Inlines.Add(New LineBreak())
        AddHelpRun(Block, "3. 若仍无效，请前往 ")
        AddHelpRun(Block, "GitHub 页面", "ColorBrush3", Bold:=True)
        AddHelpRun(Block, " 反馈。")
        Block.Inlines.Add(New LineBreak())
        '云服务范围
        AddHelpRun(Block, "云服务主要包括", "ColorBrush2", Bold:=True)
        AddHelpRun(Block, "：收藏夹同步 · QQ 登入 · 消息同步 · 服务器同步")
        Block.Inlines.Add(New LineBreak())
        '提示
        AddHelpRun(Block, "如果你并不是从某个服务器运营者手中得到此启动器，则通常无需开启云服务。", "ColorBrushGray3")
        Block.Inlines.Add(New LineBreak())
        Block.Inlines.Add(New LineBreak())
        '按钮说明
        AddHelpRun(Block, "按钮说明", "ColorBrush2", Bold:=True)
        AddHelpRun(Block, "：")
        Block.Inlines.Add(New LineBreak())
        AddHelpRun(Block, "· 「")
        AddHelpRun(Block, "连接至服务器", "ColorBrush2", Bold:=True)
        AddHelpRun(Block, "」：关闭常规模式并连接云服务（尚未配置服务器时会前往 设置 → 机器人）")
        Block.Inlines.Add(New LineBreak())
        AddHelpRun(Block, "· 「取消」：关闭本弹窗")
        Block.Inlines.Add(New LineBreak())
        AddHelpRun(Block, "· 「")
        AddHelpRun(Block, "不再显示", "ColorBrushGray2", Bold:=True)
        AddHelpRun(Block, "」：隐藏此按钮；从线上再次进入常规模式时，按钮仍会重新出现。")
    End Sub

    Private Shared Sub AddHelpRun(Block As TextBlock, Text As String, Optional BrushKey As String = "", Optional Bold As Boolean = False)
        Dim Item As New Run(Text) With {
            .FontWeight = If(Bold, FontWeights.Bold, FontWeights.Normal)
        }
        If BrushKey <> "" Then Item.SetResourceReference(TextElement.ForegroundProperty, BrushKey)
        Block.Inlines.Add(Item)
    End Sub

    ''' <summary>已配置机器人服务器时，从帮助按钮直接关闭常规模式并尝试上线。</summary>
    Private Sub ConnectFromOfflineHelp()
        If Not DstBot.IsOffline Then Return
        RunInThread(
        Sub()
            Dim Ok As Boolean = DstBot.GoOnline()
            RunInUi(
            Sub()
                If Ok Then
                    Hint("已关闭常规模式并回到在线模式", HintType.Green, False)
                Else
                    Hint("远程服务不可用，继续保持常规模式", HintType.Red)
                End If
                If FrmLaunchLeft IsNot Nothing Then FrmLaunchLeft.RefreshDependentViewsAfterModeChange()
            End Sub)
        End Sub)
    End Sub
    Private Function BtnExtraOfflineHelp_ShowCheck() As Boolean
        Return DstBot.IsOffline AndAlso Not DstBot.OfflineHelpDismissed
    End Function

    '关闭 Minecraft
    Public Sub BtnExtraShutdown_Click() Handles BtnExtraShutdown.Click
        Try
            If McLaunchLoaderReal IsNot Nothing Then McLaunchLoaderReal.Cancel()
            For Each Watcher In McWatcherList
                Watcher.Kill()
            Next
            Hint("已关闭运行中的 Minecraft！", HintType.Green)
        Catch ex As Exception
            Logger.Error(ex, "强制关闭所有 Minecraft 失败")
        End Try
    End Sub
    Public Function BtnExtraShutdown_ShowCheck() As Boolean
        Return HasRunningMinecraft
    End Function

    ''' <summary>
    ''' 返回顶部。
    ''' </summary>
    Public Sub BackToTop() Handles BtnExtraBack.Click
        Dim RealScroll As MyScrollViewer = BtnExtraBack_GetRealChild()
        If RealScroll IsNot Nothing Then
            RealScroll.PerformVerticalOffsetDelta(-RealScroll.VerticalOffset)
        Else
            Logger.Error("无法返回顶部，未找到合适的 RealScroll", LogBehavior.Toast)
        End If
    End Sub
    Private Function BtnExtraBack_ShowCheck() As Boolean
        Dim RealScroll As MyScrollViewer = BtnExtraBack_GetRealChild()
        Return RealScroll IsNot Nothing AndAlso RealScroll.Visibility = Visibility.Visible AndAlso RealScroll.VerticalOffset > Height + If(BtnExtraBack.Show, 0, 700)
    End Function
    Private Function BtnExtraBack_GetRealChild() As MyScrollViewer
        If PanMainRight.Child Is Nothing OrElse TypeOf PanMainRight.Child IsNot MyPageRight Then Return Nothing
        Dim Page As MyPageRight = PanMainRight.Child
        Return Page.FindName(Page.PanScroll)
    End Function

#End Region

    '愚人节鼠标位置
    Public lastMouseArg As MouseEventArgs = Nothing
    Private Sub FormMain_MouseMove(sender As Object, e As MouseEventArgs) Handles Me.MouseMove
        lastMouseArg = e
    End Sub

End Class
