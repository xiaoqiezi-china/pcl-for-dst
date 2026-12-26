Public Class PageDownloadLeft
    Implements IRefreshable

#Region "页面切换"

    ''' <summary>
    ''' 当前页面的编号。
    ''' </summary>
    Public PageID As FormMain.PageSubType = FormMain.PageSubType.DownloadInstall

    ''' <summary>
    ''' 勾选事件改变页面。
    ''' </summary>
    Private Sub PageCheck(sender As FrameworkElement, e As RouteEventArgs) Handles ItemInstall.Check, ItemMod.Check, ItemPack.Check, ItemResourcePack.Check, ItemShader.Check, ItemDataPack.Check, ItemMap.Check, ItemStar.Check
        '尚未初始化控件属性时，sender.Tag 为 Nothing，会导致切换到页面 0
        '若使用 IsLoaded，则会导致模拟点击不被执行（模拟点击切换页面时，控件的 IsLoaded 为 False）
        If sender.Tag IsNot Nothing Then PageChange(Val(sender.Tag))
    End Sub

    Public Function PageGet(Optional ID As FormMain.PageSubType = -1)
        If ID = -1 Then ID = PageID
        Select Case ID
            Case FormMain.PageSubType.DownloadInstall
                If FrmDownloadInstall Is Nothing Then FrmDownloadInstall = New PageDownloadInstall
                Return FrmDownloadInstall
            Case FormMain.PageSubType.DownloadMod
                If FrmDownloadMod Is Nothing Then FrmDownloadMod = New PageDownloadMod
                Return FrmDownloadMod
            Case FormMain.PageSubType.DownloadPack
                If FrmDownloadPack Is Nothing Then FrmDownloadPack = New PageDownloadPack
                Return FrmDownloadPack
            Case FormMain.PageSubType.DownloadResourcePack
                If FrmDownloadResourcePack Is Nothing Then FrmDownloadResourcePack = New PageDownloadResourcePack
                Return FrmDownloadResourcePack
            Case FormMain.PageSubType.DownloadShader
                If FrmDownloadShader Is Nothing Then FrmDownloadShader = New PageDownloadShader
                Return FrmDownloadShader
            Case FormMain.PageSubType.DownloadMap
                If FrmDownloadMap Is Nothing Then FrmDownloadMap = New PageDownloadMap
                Return FrmDownloadMap
            Case FormMain.PageSubType.DownloadDataPack
                If FrmDownloadDataPack Is Nothing Then FrmDownloadDataPack = New PageDownloadDataPack
                Return FrmDownloadDataPack
            Case FormMain.PageSubType.DownloadStar
                If FrmGroupStar Is Nothing Then FrmGroupStar = New PageGroupStar
                Return FrmGroupStar
            Case Else
                Throw New Exception("未知的下载子页面种类：" & ID)
        End Select
    End Function

    ''' <summary>
    ''' 切换现有页面。
    ''' </summary>
    Public Sub PageChange(ID As FormMain.PageSubType)
        If PageID = ID Then Return
        AniControlEnabled += 1
        Try
            PageChangeRun(PageGet(ID))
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

    '强制刷新
    Public Sub Refresh_Click(sender As Object, e As EventArgs) '由边栏按钮匿名调用
        Refresh(Val(sender.Tag))
    End Sub
    Public Sub Refresh() Implements IRefreshable.Refresh
        Refresh(FrmMain.PageCurrentSub)
    End Sub
    Public Sub Refresh(SubType As FormMain.PageSubType)
        ResourceProject.Cache.Clear()
        ResourceVersion.ProjectFilesCache.Clear()
        Select Case SubType
            Case FormMain.PageSubType.DownloadInstall
                DlClientListLoader.Start(IsForceRestart:=True)
                DlOptiFineListLoader.Start(IsForceRestart:=True)
                DlForgeListLoader.Start(IsForceRestart:=True)
                DlNeoForgeListLoader.Start(IsForceRestart:=True)
                DlLiteLoaderListLoader.Start(IsForceRestart:=True)
                DlFabricListLoader.Start(IsForceRestart:=True)
                DlFabricApiLoader.Start(IsForceRestart:=True)
                DlOptiFabricLoader.Start(IsForceRestart:=True)
                DlCleanroomListLoader.Start(IsForceRestart:=True)
                ItemInstall.Checked = True
            Case FormMain.PageSubType.DownloadMod
                If FrmDownloadMod IsNot Nothing Then
                    FrmDownloadMod.Content.Storage = New ResourceSearcher.SearchResult
                    FrmDownloadMod.Content.Page = 0
                    FrmDownloadMod.PageLoaderRestart()
                End If
                ItemMod.Checked = True
            Case FormMain.PageSubType.DownloadPack
                If FrmDownloadPack IsNot Nothing Then
                    FrmDownloadPack.Content.Storage = New ResourceSearcher.SearchResult
                    FrmDownloadPack.Content.Page = 0
                    FrmDownloadPack.PageLoaderRestart()
                End If
                ItemPack.Checked = True
            Case FormMain.PageSubType.DownloadResourcePack
                If FrmDownloadResourcePack IsNot Nothing Then
                    FrmDownloadResourcePack.Content.Storage = New ResourceSearcher.SearchResult
                    FrmDownloadResourcePack.Content.Page = 0
                    FrmDownloadResourcePack.PageLoaderRestart()
                End If
                ItemResourcePack.Checked = True
            Case FormMain.PageSubType.DownloadShader
                If FrmDownloadShader IsNot Nothing Then
                    FrmDownloadShader.Content.Storage = New ResourceSearcher.SearchResult
                    FrmDownloadShader.Content.Page = 0
                    FrmDownloadShader.PageLoaderRestart()
                End If
                ItemShader.Checked = True
            Case FormMain.PageSubType.DownloadMap
                If FrmDownloadMap IsNot Nothing Then
                    FrmDownloadMap.Content.Storage = New ResourceSearcher.SearchResult
                    FrmDownloadMap.Content.Page = 0
                    FrmDownloadMap.PageLoaderRestart()
                End If
                ItemMap.Checked = True
            Case FormMain.PageSubType.DownloadDataPack
                If FrmDownloadDataPack IsNot Nothing Then
                    FrmDownloadDataPack.Content.Storage = New ResourceSearcher.SearchResult
                    FrmDownloadDataPack.Content.Page = 0
                    FrmDownloadDataPack.PageLoaderRestart()
                End If
                ItemDataPack.Checked = True
            Case FormMain.PageSubType.DownloadStar
                If FrmGroupStar IsNot Nothing Then FrmGroupStar.RefreshList()
                ItemStar.Checked = True
        End Select
        Hint("正在刷新……", Log:=False)
    End Sub

#Region "我的入口"

    Private UserAvatarGeneration As Integer = 0

    ''' <summary>每次回到下载分类时重新按当前登录状态选择头像；不缓存在页面实例中，退出正版或绑定 QQ 后能正确切换。</summary>
    Private Sub PageDownloadLeft_Loaded(sender As Object, e As RoutedEventArgs) Handles Me.Loaded
        RefreshUserAvatar()
    End Sub

    Private Sub PageDownloadLeft_Unloaded(sender As Object, e As RoutedEventArgs) Handles Me.Unloaded
        '脱离主窗口后，旧的后台头像请求不得再覆盖已经隐藏的入口。
        UserAvatarGeneration += 1
    End Sub

    Private Sub ItemMyAccount_Click(sender As Object, e As MouseButtonEventArgs) Handles ItemMyAccount.Click
        PageMyLeft.OpenMyPage()
    End Sub

    ''' <summary>
    ''' 优先当前正版账号的皮肤脸部；未登录正版时才使用已绑定 QQ 的头像；其余及加载期间显示内置史蒂夫。
    ''' 正版皮肤由启动页已有加载器获取，QQ 头像由机器人模块的本地缓存/下载器提供，不新增网络接口。
    ''' </summary>
    Private Sub RefreshUserAvatar()
        UserAvatarGeneration += 1
        Dim Generation As Integer = UserAvatarGeneration
        ItemMyAccount.Visibility = If(PageSetupUI.FeatureHidden("UiHiddenFunctionMy"), Visibility.Collapsed, Visibility.Visible)
        If ItemMyAccount.Visibility <> Visibility.Visible Then
            ItemMyAccount.AvatarSource = Nothing
            Return
        End If
        '先显示可离线使用的默认头像；网络头像就绪后在 UI 线程替换。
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
            Logger.Warn(ex, "启动正版头像皮肤加载失败")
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

    '点击返回
    Private Sub ItemInstall_Click(sender As Object, e As MouseButtonEventArgs) Handles ItemInstall.Click
        If Not ItemInstall.Checked Then Return
        FrmDownloadInstall.ExitSelectPage()
    End Sub

End Class
