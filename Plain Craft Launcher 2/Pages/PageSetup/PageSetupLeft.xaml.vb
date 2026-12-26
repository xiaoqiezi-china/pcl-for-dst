Public Class PageSetupLeft

    Private UserAvatarGeneration As Integer = 0
    Private IsLoad As Boolean = False
    Private IsPageSwitched As Boolean = False '如果在 Loaded 前切换到其他页面，会导致触发 Loaded 时再次切换一次
    Private Sub PageSetupLeft_Loaded(sender As Object, e As RoutedEventArgs) Handles Me.Loaded
        RefreshUserAvatar()
        '是否处于隐藏的子页面
        Dim IsHiddenPage As Boolean = False
        If ItemLaunch.Checked AndAlso Settings.Get(Of Boolean)("UiHiddenSetupLaunch") Then IsHiddenPage = True
        If ItemUI.Checked AndAlso Settings.Get(Of Boolean)("UiHiddenSetupUi") Then IsHiddenPage = True
        If ItemSystem.Checked AndAlso Settings.Get(Of Boolean)("UiHiddenSetupSystem") Then IsHiddenPage = True
        If ItemLink.Checked AndAlso Settings.Get(Of Boolean)("UiHiddenSetupLink") Then IsHiddenPage = True
        If ItemDst.Checked AndAlso Settings.Get(Of Boolean)("UiHiddenSetupDst") Then IsHiddenPage = True
        If PageSetupUI.HiddenForceShow Then IsHiddenPage = False
        '若页面错误，或尚未加载，则继续
        If IsLoad AndAlso Not IsHiddenPage Then Return
        IsLoad = True
        '刷新子页面隐藏情况
        PageSetupUI.HiddenRefresh()
        '选择第一个未被禁用的子页面
        If IsPageSwitched Then Return
        If Not Settings.Get(Of Boolean)("UiHiddenSetupLaunch") Then
            ItemLaunch.SetChecked(True, False, False)
        ElseIf Not Settings.Get(Of Boolean)("UiHiddenSetupUi") Then
            ItemUI.SetChecked(True, False, False)
        ElseIf Not Settings.Get(Of Boolean)("UiHiddenSetupSystem") Then
            ItemSystem.SetChecked(True, False, False)
        ElseIf Not Settings.Get(Of Boolean)("UiHiddenSetupLink") Then
            ItemLink.SetChecked(True, False, False)
        ElseIf Not Settings.Get(Of Boolean)("UiHiddenSetupDst") Then
            ItemDst.SetChecked(True, False, False)
        Else
            ItemLaunch.SetChecked(True, False, False)
        End If
    End Sub
    Private Sub PageOtherLeft_Unloaded(sender As Object, e As RoutedEventArgs) Handles Me.Unloaded
        IsPageSwitched = False
        '脱离主窗口后，旧的后台头像请求不得再覆盖已经隐藏的入口。
        UserAvatarGeneration += 1
    End Sub

#Region "我的入口"

    Private Sub ItemMyAccount_Click(sender As Object, e As MouseButtonEventArgs) Handles ItemMyAccount.Click
        PageMyLeft.OpenMyPage()
    End Sub

    ''' <summary>
    ''' 只决定设置页底部“我的”入口头像：正版已登录时取其皮肤脸，未登录正版才尝试已绑定 QQ，均无则内置史蒂夫。
    ''' 不改动正版账号卡片、皮肤加载器或 QQ 的登录与资料策略。
    ''' </summary>
    Private Sub RefreshUserAvatar()
        UserAvatarGeneration += 1
        Dim Generation As Integer = UserAvatarGeneration
        ItemMyAccount.Visibility = If(PageSetupUI.FeatureHidden("UiHiddenFunctionMy"), Visibility.Collapsed, Visibility.Visible)
        If ItemMyAccount.Visibility <> Visibility.Visible Then
            ItemMyAccount.AvatarSource = Nothing
            Return
        End If
        '先显示可离线使用的默认头像；外部头像就绪后在 UI 线程替换。
        ItemMyAccount.AvatarSource = UserAvatarLoadImage(UserAvatarDefaultPath())
        Dim MsName As String = Settings.Get(Of String)("CacheMsV2Name").Trim()
        Dim Qq As String = DstBot.SelfQq
        Select Case UserAvatarSelectSource(MsName, DstBot.IsQqBound, Qq)
            Case ModUserAvatar.UserAvatarKind.Microsoft
                LoadMicrosoftUserAvatar(Generation)
            Case ModUserAvatar.UserAvatarKind.Qq
                LoadQqUserAvatar(Generation, Qq)
        End Select
    End Sub

    Private Sub LoadMicrosoftUserAvatar(Generation As Integer)
        Dim Loader As LoaderTask(Of (String, String), String) = PageLaunchLeft.SkinMs
        Try
            If Loader.State = LoadState.Waiting Then Loader.Start()
        Catch ex As Exception
            Logger.Warn(ex, "启动主界面头像皮肤加载失败")
            Return
        End Try
        RunInNewThread(
        Sub()
            Try
                Loader.WaitForExit()
                If Generation <> UserAvatarGeneration OrElse Loader.State <> LoadState.Finished Then Return
                Dim TexturePath As String = Loader.Output
                If String.IsNullOrWhiteSpace(TexturePath) Then Return
                Dim FaceFile As String = PathTemp & "DstAvatar\LauncherMs.png"
                If Not UserAvatarPrepareMicrosoftFace(TexturePath, FaceFile) Then Return
                Dim Face As ImageSource = UserAvatarLoadImage(FaceFile)
                If Face Is Nothing Then Return
                RunInUi(
                Sub()
                    If Generation = UserAvatarGeneration Then ItemMyAccount.AvatarSource = Face
                End Sub)
            Catch ex As Exception
                Logger.Info("加载主界面正版头像失败：" & ex.Message)
            End Try
        End Sub, "User Avatar Microsoft")
    End Sub

    Private Sub LoadQqUserAvatar(Generation As Integer, Qq As String)
        '聊天头像缓存已存在时同步使用，避免先闪一下默认头像。
        Dim Cached As String = DstBot.AvatarCacheFile(Qq)
        If FileUtils.Exists(Cached) Then
            Dim CachedFace As ImageSource = UserAvatarLoadImage(Cached)
            If CachedFace IsNot Nothing Then
                ItemMyAccount.AvatarSource = CachedFace
                Return
            End If
        End If
        RunInNewThread(
        Sub()
            Try
                Dim Saved As String = DstBot.EnsureAvatarFile(Qq)
                If Saved = "" OrElse Generation <> UserAvatarGeneration Then Return
                Dim Face As ImageSource = UserAvatarLoadImage(Saved)
                If Face Is Nothing Then Return
                RunInUi(
                Sub()
                    If Generation = UserAvatarGeneration Then ItemMyAccount.AvatarSource = Face
                End Sub)
            Catch ex As Exception
                Logger.Info("加载主界面 QQ 头像失败：" & ex.Message)
            End Try
        End Sub, "User Avatar QQ")
    End Sub

#End Region


#Region "页面切换"

    ''' <summary>
    ''' 当前页面的编号。从左往右从 0 开始计算。
    ''' </summary>
    Public PageID As FormMain.PageSubType
    Public Sub New()
        InitializeComponent()
        '选择第一个未被禁用的子页面
        If Not Settings.Get(Of Boolean)("UiHiddenSetupLaunch") Then
            PageID = FormMain.PageSubType.SetupLaunch
        ElseIf Not Settings.Get(Of Boolean)("UiHiddenSetupUi") Then
            PageID = FormMain.PageSubType.SetupUI
        ElseIf Not Settings.Get(Of Boolean)("UiHiddenSetupSystem") Then
            PageID = FormMain.PageSubType.SetupSystem
        ElseIf Not Settings.Get(Of Boolean)("UiHiddenSetupLink") Then
            PageID = FormMain.PageSubType.SetupLink
        ElseIf Not Settings.Get(Of Boolean)("UiHiddenSetupDst") Then
            PageID = FormMain.PageSubType.SetupDst
        Else
            PageID = FormMain.PageSubType.SetupLaunch
        End If
    End Sub

    ''' <summary>
    ''' 勾选事件改变页面。
    ''' </summary>
    Private Sub PageCheck(sender As MyListItem, e As EventArgs) Handles ItemLaunch.Check, ItemSystem.Check, ItemUI.Check, ItemLink.Check, ItemDst.Check
        '尚未初始化控件属性时，sender.Tag 为 Nothing，会跳过切换，且由于 PageID 默认为 0 而切换到第一个页面
        '若使用 IsLoaded，则会导致模拟点击不被执行（模拟点击切换页面时，控件的 IsLoaded 为 False）
        If sender.Tag IsNot Nothing Then PageChange(Val(sender.Tag))
    End Sub

    ''' <summary>
    ''' 获取当前导航指定的右页面。
    ''' </summary>
    Public Function PageGet(Optional ID As FormMain.PageSubType = -1)
        If ID = -1 Then ID = PageID
        Select Case ID
            Case FormMain.PageSubType.SetupLaunch
                If FrmSetupLaunch Is Nothing Then FrmSetupLaunch = New PageSetupLaunch
                Return FrmSetupLaunch
            Case FormMain.PageSubType.SetupUI
                If FrmSetupUI Is Nothing Then FrmSetupUI = New PageSetupUI
                Return FrmSetupUI
            Case FormMain.PageSubType.SetupLink
                If FrmSetupLink Is Nothing Then FrmSetupLink = New PageSetupLink
                Return FrmSetupLink
            Case FormMain.PageSubType.SetupSystem
                If FrmSetupSystem Is Nothing Then FrmSetupSystem = New PageSetupSystem
                Return FrmSetupSystem
            Case FormMain.PageSubType.SetupDst
                If FrmSetupDst Is Nothing Then FrmSetupDst = New PageSetupDst
                Return FrmSetupDst
            Case Else
                Throw New Exception("未知的设置子页面种类：" & ID)
        End Select
    End Function

    ''' <summary>
    ''' 切换现有页面。
    ''' </summary>
    Public Sub PageChange(ID As FormMain.PageSubType)
        If PageID = ID Then Return
        AniControlEnabled += 1
        IsPageSwitched = True
        Try

            Select Case ID
                Case FormMain.PageSubType.SetupLaunch
                    If IsNothing(FrmSetupLaunch) Then FrmSetupLaunch = New PageSetupLaunch
                    PageChangeRun(FrmSetupLaunch)
                Case FormMain.PageSubType.SetupUI
                    If IsNothing(FrmSetupUI) Then FrmSetupUI = New PageSetupUI
                    PageChangeRun(FrmSetupUI)
                Case FormMain.PageSubType.SetupLink
                    If IsNothing(FrmSetupLink) Then FrmSetupLink = New PageSetupLink
                    PageChangeRun(FrmSetupLink)
                Case FormMain.PageSubType.SetupSystem
                    If IsNothing(FrmSetupSystem) Then FrmSetupSystem = New PageSetupSystem
                    PageChangeRun(FrmSetupSystem)
                Case FormMain.PageSubType.SetupDst
                    If IsNothing(FrmSetupDst) Then FrmSetupDst = New PageSetupDst
                    PageChangeRun(FrmSetupDst)
                Case Else
                    Throw New Exception("未知的设置子页面种类：" & ID)
            End Select

            PageID = ID
        Catch ex As Exception
            Logger.Error(ex, $"切换分页面失败（ID {ID}）")
        Finally
            AniControlEnabled -= 1
        End Try
    End Sub
    Private Shared Sub PageChangeRun(Target As MyPageRight)
        AniStop("FrmMain PageChangeRight") '停止主页面的右页面切换动画，防止它与本动画一起触发多次 PageOnEnter
        If Target.Parent IsNot Nothing Then Target.SetValue(ContentPresenter.ContentProperty, Nothing)
        FrmMain.PageRight = Target
        CType(FrmMain.PanMainRight.Child, MyPageRight).PageOnExit()
        AniStart({
            AaCode(
            Sub()
                CType(FrmMain.PanMainRight.Child, MyPageRight).PageOnForceExit()
                FrmMain.PanMainRight.Child = FrmMain.PageRight
                FrmMain.PageRight.Opacity = 0
            End Sub, 130),
            AaCode(
            Sub()
                '延迟触发页面通用动画，以使得在 Loaded 事件中加载的控件得以处理
                FrmMain.PageRight.Opacity = 1
                FrmMain.PageRight.PageOnEnter()
            End Sub, 30, True)
        }, "PageLeft PageChange")
    End Sub

#End Region

    Public Sub Reset(sender As Object, e As EventArgs)
        Select Case Val(sender.Tag)
            Case FormMain.PageSubType.SetupLaunch
                If MyMsgBox("是否要初始化 启动 页面的所有设置？该操作不可撤销。", "初始化确认",, "取消", IsWarn:=True) = 1 Then
                    If IsNothing(FrmSetupLaunch) Then FrmSetupLaunch = New PageSetupLaunch
                    FrmSetupLaunch.Reset()
                    ItemLaunch.Checked = True
                End If
            Case FormMain.PageSubType.SetupUI
                If MyMsgBox("是否要初始化 个性化 页面的所有设置？该操作不可撤销。" & vbCrLf & "（背景图片与音乐、主页等外部文件不会被删除）", "初始化确认",, "取消", IsWarn:=True) = 1 Then
                    If IsNothing(FrmSetupUI) Then FrmSetupUI = New PageSetupUI
                    FrmSetupUI.Reset()
                    ItemUI.Checked = True
                End If
            Case FormMain.PageSubType.SetupSystem
                If MyMsgBox("是否要初始化 其他 页面的所有设置？该操作不可撤销。", "初始化确认",, "取消", IsWarn:=True) = 1 Then
                    If IsNothing(FrmSetupSystem) Then FrmSetupSystem = New PageSetupSystem
                    FrmSetupSystem.Reset()
                    ItemSystem.Checked = True
                End If
            Case FormMain.PageSubType.SetupLink
                If MyMsgBox("是否要初始化 联机 页面的所有设置？该操作不可撤销。", "初始化确认",, "取消", IsWarn:=True) = 1 Then
                    If IsNothing(FrmSetupLink) Then FrmSetupLink = New PageSetupLink
                    FrmSetupLink.Reset()
                    ItemLink.Checked = True
                End If
        End Select
    End Sub

End Class
