''' <summary>
''' 版本设置 - 整合包版本页。
''' <para>
''' 从资源站下载的整合包会列出同一游戏版本下的全部整合包文件，点一项就把版本整体切换到那一版
''' （模组、配置、加载器一起换）。没有来源记录的版本不显示版本列表，改为把整合包文件拖进来覆盖。
''' 存档与个人文件不在切换范围内，也不做任何备份。
''' </para>
''' </summary>
Public Class PageInstanceModpackVersion
    Implements IRefreshable

    ''' <summary>
    ''' 页面上这份列表实际是用哪个输入键加载出来的，用来判断重新进入页面时是否已经过期。
    ''' </summary>
    Private LoadedKey As String = ""
    ''' <summary>点过一次「切换」之后，页面上的按钮要重新可用。</summary>
    Private IsSwitching As Boolean = False

    Private Sub LoaderInit() Handles Me.Initialized
        '接管整页的文件拖放，让整合包能直接拖进来更新
        AllowDrop = True
        '必须让加载器自己跑起来：PageLoaderRestart 在 AutoRun 为 False 时会直接返回，
        '那样「检查更新」与切换完成后的刷新就全成了空操作。
        '未识别为整合包的版本会立刻返回空列表，不会真的发请求。
        PageLoaderInit(Load, PanLoad, PanAllBack, Nothing, VersionsLoader, AddressOf LoadVersions,
                       AddressOf GetLoaderInput)
        'PageLoaderInit 已经用当时的键跑过一遍，先把它记下来，
        '否则紧接着的 PageEnter 会认为「键不一致」而把刚起的请求重新发起一次
        LoadedKey = GetLoaderInput()
    End Sub

    ''' <summary>
    ''' 加载器的输入键：版本路径 + 当前记录的整合包版本 ID。
    ''' <para>
    ''' 不能用 McInstance 当输入键：它的 Equals 只比较 PathVersion，
    ''' 切换整合包版本时路径不变，加载器会认为「输入没变」而拒绝重跑，
    ''' 界面就会一直停在旧的版本列表上，把「当前」标在旧版本那一行。
    ''' </para>
    ''' </summary>
    Private Function GetLoaderInput() As String
        Dim Instance As McInstance = PageInstanceLeft.Instance
        If Instance Is Nothing Then Return ""
        Dim Source As ModpackSource = Instance.ModpackSource
        Return Instance.PathVersion & "|" & If(Source?.VersionId, "")
    End Function

    ''' <summary>
    ''' 拉取整合包的全部版本文件。非整合包时直接返回空列表。
    ''' </summary>
    Private ReadOnly VersionsLoader As New LoaderTask(Of String, List(Of ResourceVersion))(
        "整合包版本列表",
        Sub(Task)
            Dim Instance As McInstance = PageInstanceLeft.Instance
            If Instance Is Nothing Then Return
            Dim Source As ModpackSource = Instance.ModpackSource
            If Source Is Nothing Then Return
            Task.Output = ModModpackUpdate.ListPackVersions(Source)
        End Sub)

    ''' <summary>
    ''' 每次进入页面时补一次顶部信息，并检查列表是否已经过期。
    ''' <para>
    ''' 用 PageEnter 而不是 Loaded：Loaded 只在控件接入可视树时触发，
    ''' 而页面被任务管理器顶掉再回来时，真正可靠的「又显示出来了」的信号是 PageEnter。
    ''' 它比 PageOnEnter 里的状态判断更早执行，在这里重起加载器能让页面直接进入加载环。
    ''' </para>
    ''' </summary>
    Private Sub PageModpackVersion_PageEnter() Handles Me.PageEnter
        AniControlEnabled += 1
        Try
            RefreshIntro()
            RefreshListIfChanged()
        Finally
            AniControlEnabled -= 1
        End Try
    End Sub

    ''' <summary>
    ''' 页面上的列表与当前版本记录的整合包对不上时，重新拉一次。
    ''' <para>
    ''' 比对的是加载键（路径 + 版本 ID）而不是路径：切换整合包版本时路径不变，
    ''' 只比路径会把「列表过期」当成「没变化」，「当前」标识就一直停在切换前那一行。
    ''' </para>
    ''' </summary>
    Private Sub RefreshListIfChanged()
        If LoadedKey = GetLoaderInput() Then Return
        '不做「正在加载就放过」的优化：那样一旦错过这次机会，
        '页面上就会一直留着旧列表，直到下次重新进入页面才可能自愈。
        '文件列表本身由资源层缓存，重复发起不会真的重复请求。
        PageLoaderRestart(IsForceRestart:=True)
    End Sub

    Public Sub RefreshAll() Implements IRefreshable.Refresh
        If PageInstanceLeft.Instance Is Nothing Then Return
        PanBack.ScrollToHome()
        RefreshIntro()
        '不能加 IsLoaded 判断：切换任务结束时页面通常已经被任务管理器顶掉，
        '那时这里若直接跳过，列表就再也刷新不到，只有重新进入页面才有机会补上。
        '页面真正重新可见时 PageModpackVersion_PageEnter 还会再比对一次。
        PageLoaderRestart(IsForceRestart:=True)
    End Sub

    Private Sub Refresh_Click(sender As Object, e As EventArgs) '由边栏按钮匿名调用
        RefreshAll()
    End Sub

#Region "顶部信息"

    Private Sub RefreshIntro()
        Dim Instance As McInstance = PageInstanceLeft.Instance
        Dim Source As ModpackSource = Instance.ModpackSource
        CardEmpty.Visibility = Visibility.Collapsed
        If Source Is Nothing Then
            '未识别的版本：不显示版本信息，只留一条说明和拖入入口
            CardIntro.Visibility = Visibility.Collapsed
            CardVersions.Visibility = Visibility.Collapsed
            CardUnknown.Visibility = Visibility.Visible
            LabUnknown.Text = "这个版本未识别为整合包。"
            PanLoad.Visibility = Visibility.Collapsed
            Return
        End If
        CardUnknown.Visibility = Visibility.Collapsed
        CardIntro.Visibility = Visibility.Visible
        CardVersions.Visibility = Visibility.Visible
        LabIntroTitle.Text = $"{Source.ProjectName} · {If(String.IsNullOrWhiteSpace(Source.VersionName), "未知版本", Source.VersionName)}"
        LabIntroSub.Text = $"当前版本的游戏版本：{If(String.IsNullOrWhiteSpace(Source.GameVersion), "未知", Source.GameVersion)}"
        BtnOpenProject.Visibility = If(String.IsNullOrWhiteSpace(Source.Url), Visibility.Collapsed, Visibility.Visible)
    End Sub

    ''' <summary>选择更新包：与拖入完全等价，只是走文件选择对话框。</summary>
    Private Sub BtnDropPack_Click(sender As Object, e As EventArgs) Handles BtnDropPack.Click
        Dim File As String = Dialogs.SelectFile("选择整合包文件", False, filter:={({"zip", "mrpack"}, "整合包文件")}).FirstOrDefault()
        If String.IsNullOrWhiteSpace(File) Then Return
        ApplyPack(File)
    End Sub

    ''' <summary>把用户给的整合包套用到当前版本上。</summary>
    Private Sub ApplyPack(File As String)
        If PageInstanceLeft.Instance Is Nothing OrElse IsSwitching Then Return
        Try
            If Not ModModpackUpdate.StartApplyPack(PageInstanceLeft.Instance, File, OnDone:=AddressOf OnSwitchDone) Then Return
            IsSwitching = True
        Catch ex As Exception
            IsSwitching = False
            Logger.Error(ex, "用整合包文件更新失败")
        End Try
    End Sub

#Region "拖入更新包"

    Private Sub PageModpackVersion_DragEnter(sender As Object, e As DragEventArgs) Handles Me.DragEnter, Me.DragOver
        If Not IsPackDrag(e) Then Return
        '接管这次拖拽：窗口级的 HandleDrag 只负责给效果，真正落到哪个控件由这里决定
        e.Handled = True
        e.Effects = DragDropEffects.Link
    End Sub

    Private Sub PageModpackVersion_Drop(sender As Object, e As DragEventArgs) Handles Me.Drop
        If Not IsPackDrag(e) Then Return
        e.Handled = True
        Dim Files As String() = CType(e.Data.GetData(DataFormats.FileDrop), String())
        If Files Is Nothing OrElse Files.Length = 0 Then Return
        If Files.Length > 1 Then
            Hint("一次只能拖入一个整合包文件", HintType.Red)
            Return
        End If
        ApplyPack(Files(0))
    End Sub

    ''' <summary>只接压缩包：拖别的东西进来还是交给主窗口按原有逻辑处理。</summary>
    Private Function IsPackDrag(e As DragEventArgs) As Boolean
        If PageInstanceLeft.Instance Is Nothing Then Return False
        If e.Data Is Nothing OrElse Not e.Data.GetDataPresent(DataFormats.FileDrop) Then Return False
        Dim Files As String() = TryCast(e.Data.GetData(DataFormats.FileDrop), String())
        If Files Is Nothing OrElse Files.Length <> 1 Then Return False
        Return {"zip", "mrpack"}.Contains(PathUtils.GetExtension(Files(0)))
    End Function

#End Region

    Private Sub BtnOpenProject_Click(sender As Object, e As EventArgs) Handles BtnOpenProject.Click
        Dim Source As ModpackSource = PageInstanceLeft.Instance?.ModpackSource
        If Source Is Nothing OrElse String.IsNullOrWhiteSpace(Source.Url) Then Return
        OpenWebsite(Source.Url)
    End Sub

    ''' <summary>检查更新：查到新版本直接弹切换确认，和原来的手感一致。</summary>
    Private Sub BtnCheckUpdate_Click(sender As Object, e As EventArgs) Handles BtnCheckUpdate.Click
        If PageInstanceLeft.Instance Is Nothing Then Return
        If ModModpackUpdate.GetUpdateResult(PageInstanceLeft.Instance.PathVersion).State = PackUpdateStates.Checking Then Return
        BtnCheckUpdate.IsEnabled = False
        ModModpackUpdate.CheckOne(PageInstanceLeft.Instance, ShowHint:=False)
        'CheckOne 自己会弹切换确认或提示，这里只把按钮放开
        RunInThread(
        Sub()
            Dim Waited As Integer = 0
            Do While ModModpackUpdate.GetUpdateResult(PageInstanceLeft.Instance.PathVersion).State = PackUpdateStates.Checking
                Thread.Sleep(100)
                Waited += 1
                If Waited > 600 Then Exit Do
            Loop
            RunInUi(
            Sub()
                BtnCheckUpdate.IsEnabled = True
                PageLoaderRestart(IsForceRestart:=True)
            End Sub)
        End Sub)
    End Sub

#End Region

#Region "版本列表"

    ''' <summary>
    ''' 把加载结果画成卡片里的列表。沿用下载页的版本项样式：同一套图标、
    ''' 同一套缓动进入，不另造一套列表外观。
    ''' </summary>
    Private Sub LoadVersions(Task As LoaderTask(Of String, List(Of ResourceVersion)))
        '记下这次画出来的列表对应哪个加载键，供重新进入页面时判断是否过期
        LoadedKey = If(Task.Input, "")
        PanVersions.Children.Clear()
        '不能从 Task.Input 取 Instance：它现在是字符串键，实例要从页面拿最新的
        Dim Instance As McInstance = PageInstanceLeft.Instance
        If Instance Is Nothing Then Return
        Dim Source As ModpackSource = Instance.ModpackSource
        If Source Is Nothing Then Return '未识别的版本由 RefreshIntro 接管显示，这里不画列表
        Dim Versions As List(Of ResourceVersion) = Task.Output
        If Versions Is Nothing OrElse Versions.Count = 0 Then
            CardVersions.Visibility = Visibility.Collapsed
            LabEmpty.Text = "资源站上没有取到 " & Source.GameVersion & " 下的版本。"
            CardEmpty.Visibility = Visibility.Visible
            Return
        End If
        CardEmpty.Visibility = Visibility.Collapsed
        CardVersions.Visibility = Visibility.Visible
        '同名文件会出现多次，标题里补上文件名区分
        Dim HasDuplicates As Boolean = Versions.DistinctBy(Function(V) V.Display).Count <> Versions.Count
        For Each Version In Versions
            Dim IsCurrent As Boolean = String.Equals(Version.Id, Source.VersionId, StringComparison.OrdinalIgnoreCase)
            PanVersions.Children.Add(BuildVersionItem(Instance, Version, IsCurrent, HasDuplicates))
        Next
        PanVersions.Children.Add(New FrameworkElement With {.Height = 8})
    End Sub

    ''' <summary>
    ''' 建一个版本项。视觉沿用 ResourceVersion.ToListItem：发布状态图标、加粗标题、灰色信息行，
    ''' 只是把点击行为从「下载安装」换成「切换到这个版本」。
    ''' </summary>
    Private Function BuildVersionItem(Instance As McInstance, Version As ResourceVersion,
                                      IsCurrent As Boolean, IsBadDisplay As Boolean) As MyVirtualizingElement(Of MyListItem)
        Return New MyVirtualizingElement(Of MyListItem)(
        Function()
            Dim Item As New MyListItem With {
                .SnapsToDevicePixels = True,
                .Height = 42,
                .Type = MyListItem.CheckType.Clickable,
                .Tag = Version,
                .Logo = PathImage & "ReleaseTypes/" & Version.ReleaseType.ToString & ".png",
                .Title = VersionText(Version, IsBadDisplay)
            }
            Item.Info = BuildVersionInfo(Version, IsCurrent)
            If IsCurrent Then
                Item.Badge = "当前"
            Else
                Dim BtnSwitch As New MyIconButton With {.Logo = Logo.IconButtonSetup, .LogoScale = 1.0, .ToolTip = "切换到这个版本"}
                AddHandler BtnSwitch.Click, Sub() StartSwitch(Instance, Version)
                Item.Buttons = {BtnSwitch}
            End If
            AddHandler Item.Click,
                Sub(sender As Object, e As MouseButtonEventArgs)
                    If IsCurrent Then
                        Hint("当前已经是这个版本了", HintType.Blue)
                        Return
                    End If
                    StartSwitch(Instance, Version)
                End Sub
            Return Item
        End Function) With {.Height = 42}
    End Function

    ''' <summary>版本项的标题：优先用版本号，没有版本号就用文件名，和下载页保持一致。</summary>
    Private Function VersionText(Version As ResourceVersion, IsBadDisplay As Boolean) As String
        Return If(IsBadDisplay, Version.FileName, Version.Display).
            BeforeLastOfAny({".zip", ".jar", ".mrpack", ".litemod"}, True)
    End Function

    ''' <summary>版本项的第二行：加载器、文件大小、发布时间。</summary>
    Private Function BuildVersionInfo(Version As ResourceVersion, IsCurrent As Boolean) As String
        Dim Parts As New List(Of String)
        If Version.ModLoaders <> ModLoaders.None Then Parts.Add(Version.ModLoaders.Flags.Join("、"c))
        If Version.FileName IsNot Nothing Then Parts.Add(Version.FileName)
        If Version.Size > 0 Then Parts.Add(FormatSize(Version.Size))
        Parts.Add($"发布于 {Version.ReleaseDate:yyyy-MM-dd}")
        If Version.ReleaseType <> ResourceVersion.ReleaseTypes.Release Then Parts.Add(Version.ReleaseTypeDisplay)
        If IsCurrent Then Parts.Add("正在使用")
        Return Parts.Join("，"c)
    End Function

    Private Function FormatSize(Bytes As Long) As String
        If Bytes < 1024 Then Return Bytes & " B"
        If Bytes < 1024 * 1024 Then Return Math.Round(Bytes / 1024, 1) & " KB"
        If Bytes < 1024L * 1024 * 1024 Then Return Math.Round(Bytes / 1024 / 1024, 1) & " MB"
        Return Math.Round(Bytes / 1024 / 1024 / 1024, 2) & " GB"
    End Function

    ''' <summary>
    ''' 确认并切换到这个版本。切换本身在 ModModpackUpdate 里完成，
    ''' 结束后回到本页重新加载，让「当前」标识跟着走。
    ''' </summary>
    Private Sub StartSwitch(Instance As McInstance, Version As ResourceVersion)
        If IsSwitching Then Return
        Try
            '用户取消或前置检查没过时不会建立任务，这时不必刷新页面
            If Not ModModpackUpdate.StartSwitch(Instance, Version, OnDone:=AddressOf OnSwitchDone) Then Return
            IsSwitching = True
        Catch ex As Exception
            IsSwitching = False
            Logger.Error(ex, "切换整合包版本失败")
        End Try
    End Sub

    ''' <summary>
    ''' 切换任务结束（无论成败）。重读页面，让「当前」标识对上真实状态。
    ''' </summary>
    Private Sub OnSwitchDone()
        IsSwitching = False
        RefreshAll()
    End Sub

#End Region

End Class
