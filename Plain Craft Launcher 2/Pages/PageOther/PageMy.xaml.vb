Imports System.Windows.Threading
Imports System.Windows.Controls.Primitives
Imports System.Text.RegularExpressions

''' <summary>
''' 我的页面。左侧选择分类，右侧显示对应内容。
''' <para>
''' 这是 <see cref="FormMain.PageType.My"/> 副页面，从启动页的登录头像进入，
''' 标题栏与返回箭头由 FormMain 统一提供。
''' </para>
''' </summary>
Public Class PageMy

    Private PlayTimeTimer As DispatcherTimer
    ''' <summary>
    ''' 统计列表当前的行走项，键为总表稳定 VersionKey（云端无路径版本也不会冲突）。
    ''' </summary>
    Private ReadOnly PlayTimeRows As New Dictionary(Of String, MyListItem)
    ''' <summary>
    ''' 多选时保存被选中版本的稳定键。
    ''' </summary>
    Private ReadOnly SelectedVersionKeys As New HashSet(Of String)
    'GTNH 任务书进度：进入对应页时后台读取，展开状态只存在本页实例内，指定玩家持久化到 Settings。
    Private GtnhProgressData As GtnhProgressSnapshot = Nothing
    Private GtnhProgressLoading As Boolean = False
    Private GtnhProgressGeneration As Integer = 0
    Private ReadOnly GtnhExpandedVersions As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
    Private ReadOnly GtnhExpandedSaves As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)

    '衣柜
    ''' <summary>
    ''' 衣柜列表当前显示的数据。
    ''' </summary>
    Private WardrobeSkins As New List(Of ModWardrobe.WardrobeSkin)
    Private WardrobeSelectedId As String = ""
    Private WardrobeApplying As Boolean = False
    Private WardrobeImportingMs As Boolean = False
    Private OfficialSkinLoading As Boolean = False
    ''' <summary>正版皮肤卡片预览对应的皮肤地址，用于判断是否需要重新生成。</summary>
    Private OfficialThumbnailSource As String = ""
    '皮肤层菜单
    Private LayerMenu As ContextMenu = Nothing
    ''' <summary>皮肤层菜单当前是否开着。由菜单自身的事件维护，避免被 WPF 提前关闭时误判。</summary>
    Private LayerMenuOpen As Boolean

    ''' <summary>
    ''' 切换到指定分类：0 账号、1 统计、2 衣柜、3 GTNH、4 成就。
    ''' </summary>
    Public Sub SetSection(Id As Integer)
        If PanAccount Is Nothing Then Return
        'GTNH 是激活后才出现的独立分类；未激活时任何入口都不能打开它。
        If Id = 3 AndAlso Not GtnhStatisticsIsActivated() Then Id = 0
        Dim Animate As Boolean = IsLoaded
        PanAccount.Visibility = If(Id = 0, Visibility.Visible, Visibility.Collapsed)
        PanStatistics.Visibility = If(Id = 1, Visibility.Visible, Visibility.Collapsed)
        PanWardrobe.Visibility = If(Id = 2, Visibility.Visible, Visibility.Collapsed)
        PanGtnh.Visibility = If(Id = 3, Visibility.Visible, Visibility.Collapsed)
        PanAchievements.Visibility = If(Id = 4, Visibility.Visible, Visibility.Collapsed)
        '页面切换动画会把当时可见的卡片隐藏；这里还原显示状态，页面内切换时补上同样的进入动画
        Dim Target As Panel
        Select Case Id
            Case 0 : Target = PanAccount
            Case 1 : Target = PanStatistics
            Case 2 : Target = PanWardrobe
            Case 4 : Target = PanAchievements
            Case Else : Target = PanGtnh
        End Select
        ShowSectionCards(Target, Animate)
        PanBack.ScrollToHome()
        'GTNH 页会在进入后重建动态卡片；等本轮布局完成再归零滚动位置，避免复用上次内容的偏移。
        Dispatcher.BeginInvoke(Sub() PanBack.ScrollToHome(), DispatcherPriority.Loaded)
        Select Case Id
            Case 3
                RefreshGtnhStatistics(Rebuild:=True)
                SelectedVersionKeys.Clear()
                RefreshSelectBar()
            Case 1
                RefreshStatistics(Rebuild:=True)
            Case 2
                RefreshWardrobe(Rebuild:=True)
            Case Else
                '离开统计页时结束多选
                SelectedVersionKeys.Clear()
                RefreshSelectBar()
                If Id = 4 Then
                    RefreshAchievements()
                    If ShowingGtnhAchievements Then QueueGtnhQuestCheck()
                End If
        End Select
    End Sub

    Private ShowingGtnhAchievements As Boolean

    Friend Sub ShowAchievements(Gtnh As Boolean, Optional Target As Achievement = Nothing)
        If ShowingGtnhAchievements = Gtnh AndAlso Target Is Nothing Then Return
        ShowingGtnhAchievements = Gtnh
        RefreshAchievements(Target)
        If Gtnh Then QueueGtnhQuestCheck()
    End Sub

    Friend Sub RefreshAchievements(Optional Target As Achievement = Nothing)
        If PanAchievements.Visibility <> Visibility.Visible Then Return
        Try
            AchievementBoard.Content = New AchievementView(ShowingGtnhAchievements, Target)
        Catch ex As Exception
            Logger.Warn(ex, "读取启动器成就失败")
            Hint("无法读取成就记录", HintType.Red)
        End Try
    End Sub

    ''' <summary>
    ''' 显示分类内的卡片。Animate 为 True 时使用与 PCL 页面切换一致的逐个进入动画。
    ''' </summary>
    Private Sub ShowSectionCards(Section As Panel, Animate As Boolean)
        If Section Is Nothing Then Return
        '离开“我的”页面时，通用页面动画会把当时可见的 MyCard（包括 GTNH 动态任务树里的卡片）降到透明。
        '重新进入默认落在账号页，隐藏分类不会参加通用进场动画，所以切回来前必须自己把这些卡片还原。
        For Each Control As FrameworkElement In FrmMain.PageRight.GetAllAnimControls(Section, True)
            Control.IsHitTestVisible = True
            Control.Opacity = 1
            If TypeOf Control.RenderTransform Is TranslateTransform Then Control.RenderTransform = Nothing
        Next
        Dim AniList As New List(Of AniData)
        Dim Delay As Integer = 0
        For Each Child As UIElement In Section.Children
            Dim Card As FrameworkElement = TryCast(Child, FrameworkElement)
            If Card Is Nothing Then Continue For
            Card.IsHitTestVisible = True
            Card.RenderTransform = Nothing
            'GTNH 任务树是容器而不是卡片；整棵动态树套透明动画会在重进时留下半透明残影。
            If Animate AndAlso (TypeOf Card Is MyCard OrElse Card Is AchievementBoard) Then
                Card.Opacity = 0
                Card.RenderTransform = New TranslateTransform(0, -16)
                AniList.Add(AaOpacity(Card, 1, 100, Delay, New AniEaseOutFluent(AniEasePower.Weak)))
                AniList.Add(AaTranslateY(Card, 5, 250, Delay, New AniEaseOutFluent))
                AniList.Add(AaTranslateY(Card, 11, 350, Delay, New AniEaseOutBack))
                Delay += 25
            Else
                Card.Opacity = 1
            End If
        Next
        If AniList.Any() Then AniStart(AniList, "PageMy Section Change")
    End Sub

    Private Sub PageMy_Loaded(sender As Object, e As RoutedEventArgs) Handles Me.Loaded
        PanBack.ScrollToHome()
        If Not PageAnimGroups.Contains(AchievementBoard) Then
            PageAnimGroups.Add(AchievementBoard)
            AchievementBoard.AddHandler(Button.ClickEvent, New RoutedEventHandler(AddressOf AchievementTabClick))
        End If
        '头像不再用于更换皮肤，关掉误导性的悬浮提示
        ToolTipService.SetIsEnabled(SkinMs, False)
        '多选条用 PCL 自带的图标
        BtnSelectDelete.Logo = Logo.IconButtonDelete
        BtnGtnhClear.Logo = Logo.IconButtonDelete
        BtnGtnhBestFilter.Logo = Logo.IconButtonSetup
        BtnSelectAll.Logo = Logo.IconButtonCheck
        BtnSelectCancel.Logo = Logo.IconButtonCross
        '衣柜按钮
        BtnWardrobeImport.Logo = Logo.IconButtonOpen
        BtnWardrobeImportMs.Logo = Logo.IconButtonMojang
        BtnWardrobeApply.Logo = Logo.IconButtonSkin
        BtnWardrobeDelete.Logo = Logo.IconButtonDelete
        BtnWardrobeImportMs.ToolTip = "按正版用户名下载该玩家的皮肤并加入衣柜"
        BtnWardrobeApply.ToolTip = "把选中的皮肤上传到当前登录的正版账号"
        BtnWardrobeDelete.ToolTip = "从衣柜删除选中的皮肤"
        BtnActionIdle.ToolTip = "站立"
        BtnActionWalk.ToolTip = "走路"
        BtnActionRun.ToolTip = "跑步"
        BtnActionWave.ToolTip = "挥手"
        BtnCloudSyncUpload.Logo = Logo.IconButtonUpdate
        GtnhIcon.Source = New MyBitmap(GetGtnhIconPath())
        SetWardrobeAction(MySkin3D.PreviewAction.Idle)
        RefreshAccount()
        RefreshStatistics(Rebuild:=True)
        If Not GtnhStatisticsIsActivated() Then GtnhStatisticsActivateIfDetected()
        '统计信息实时刷新
        If PlayTimeTimer Is Nothing Then
            PlayTimeTimer = New DispatcherTimer With {.Interval = TimeSpan.FromSeconds(1)}
            AddHandler PlayTimeTimer.Tick, AddressOf PlayTimeTimer_Tick
        End If
        PlayTimeTimer.Start()
    End Sub

    Private Sub AchievementTabClick(sender As Object, e As RoutedEventArgs)
        Dim Tab = TryCast(e.OriginalSource, Button)
        If Tab Is Nothing Then Return
        e.Handled = True
        ShowAchievements(Tab.Tag?.ToString() = "GTNH")
    End Sub

    Private Sub PageMy_Unloaded(sender As Object, e As RoutedEventArgs) Handles Me.Unloaded
        If PlayTimeTimer IsNot Nothing Then PlayTimeTimer.Stop()
    End Sub

    Private Sub PlayTimeTimer_Tick(sender As Object, e As EventArgs)
        '安装完成后无需重启或重新进入“我的”，GTNH 导航项就应出现。
        If FrmMyLeft IsNot Nothing AndAlso FrmMyLeft.IsGtnhTabVisible <> GtnhStatisticsIsActivated() Then FrmMyLeft.RefreshGtnhTabVisibility()
        If PanStatistics.Visibility = Visibility.Visible Then RefreshStatistics(Rebuild:=False)
        If PanGtnh.Visibility = Visibility.Visible Then RefreshGtnhStatistics(Rebuild:=False)
    End Sub

#Region "账号"

    ''' <summary>
    ''' 刷新正版账号卡片。
    ''' </summary>
    Private Sub RefreshAccount()
        Dim Name As String = Settings.Get(Of String)("CacheMsV2Name")
        If String.IsNullOrWhiteSpace(Name) Then
            LabMsName.Text = "未登录"
            LabMsHint.Text = "在启动页使用正版登录后，这里会显示账号信息"
            SkinMs.Visibility = Visibility.Collapsed
            PanMsAvatarEmpty.Visibility = Visibility.Visible
            Return
        End If
        LabMsName.Text = Name
        LabMsHint.Text = "微软正版账号"
        SkinMs.Visibility = Visibility.Visible
        PanMsAvatarEmpty.Visibility = Visibility.Collapsed
        LoadMsAvatar()
    End Sub

    ''' <summary>
    ''' 复用启动页的正版皮肤加载器，把头像显示到账号卡片里。
    ''' </summary>
    Private Sub LoadMsAvatar()
        SkinMs.Loader = PageLaunchLeft.SkinMs
        If PageLaunchLeft.SkinMs.State = LoadState.Finished Then
            SkinMs.Load()
            Return
        End If
        If PageLaunchLeft.SkinMs.State = LoadState.Waiting Then PageLaunchLeft.SkinMs.Start()
        RunInNewThread(
        Sub()
            Try
                PageLaunchLeft.SkinMs.WaitForExit()
                If PageLaunchLeft.SkinMs.State = LoadState.Finished Then RunInUi(Sub() SkinMs.Load())
            Catch ex As Exception
                Logger.Warn(ex, "加载正版账号头像失败")
            End Try
        End Sub, "My Account Skin")
    End Sub

#End Region

#Region "统计"

    ''' <summary>
    ''' 刷新总游戏时长与各版本时长列表。Rebuild 为 False 时只更新文字，避免列表项被反复重建。
    ''' </summary>
    Private Sub RefreshStatistics(Rebuild As Boolean)
        If Rebuild Then
            '只在整个列表重建时碰磁盘；每秒 Tick 使用内存快照并只叠加运行中时长。
            PlayTimeImportAllLegacy()
            PlayTimeResolveLegacyGtnhTypes()
            PlayTimeRefreshEntryCacheNow()
        End If
        Dim Entries As List(Of ModPlayTime.PlayTimeEntry) = PlayTimeGetAllCached()
        Dim Total As TimeSpan = TimeSpan.Zero
        For Each Entry In Entries
            Total += Entry.TotalWithRunning
        Next
        LabTotalPlayTime.Text = PlayTimeFormat(Total)
        LabTotalPlayTimeHint.Text = $"已统计 {Entries.Count} 个版本"

        Dim StructureChanged As Boolean = PlayTimeRows.Count <> Entries.Count
        If Not StructureChanged Then
            For Each Entry In Entries
                If Not PlayTimeRows.ContainsKey(Entry.VersionKey) Then
                    StructureChanged = True
                    Exit For
                End If
            Next
        End If
        If Rebuild OrElse StructureChanged Then
            BuildStatisticsRows(Entries)
        Else
            For Each Entry In Entries
                Dim Item As MyListItem = Nothing
                If PlayTimeRows.TryGetValue(Entry.VersionKey, Item) Then Item.Info = PlayTimeEntryInfo(Entry)
            Next
        End If
        RefreshPlayTimeCloudStatus()
    End Sub

    Private Const CloudProtectedStatusText As String = "数据保护,点击查看详情"
    Private Const CloudProtectedDetail As String =
        "当前云端数据总时长高于本地数据，为避免错误数据覆盖，同步暂时停止，您可以手动点击刷新来强制上传，或前往设置->机器人处从云端拉取正确数据。"
    Private Const CloudCloseSyncTip As String = "可前往设置->机器人关闭同步"

    ''' <summary>刷新“总游戏时长”卡片右上角的云同步状态标签与上传按钮。</summary>
    Public Sub RefreshPlayTimeCloudStatus()
        If LabCloudSyncStatus Is Nothing OrElse PanCloudSync Is Nothing Then Return
        If DstBot.IsOffline Then
            PanCloudSync.Visibility = Visibility.Collapsed
            Return
        End If
        PanCloudSync.Visibility = Visibility.Visible
        Dim CloudEnabled As Boolean = ModPlayTime.PlayTimeCloudSyncEnabled
        Dim IsBound As Boolean = DstBot.IsQqBound
        If Not CloudEnabled Then
            LabCloudSyncStatus.Text = "不同步"
            LabCloudSyncStatus.ToolTip = "可前往设置->机器人开启同步"
            LabCloudSyncStatus.Cursor = Cursors.Arrow
            BtnCloudSyncUpload.Visibility = Visibility.Collapsed
            Return
        End If
        If Not IsBound Then
            LabCloudSyncStatus.Text = "未登入QQ"
            LabCloudSyncStatus.ToolTip = "如需将游戏时长同步至云服务器应当登入QQ"
            LabCloudSyncStatus.Cursor = Cursors.Arrow
            BtnCloudSyncUpload.Visibility = Visibility.Collapsed
            Return
        End If

        ModPlayTime.PlayTimeCloudSyncIfDue()
        Dim Status As ModPlayTime.PlayTimeCloudStatus = ModPlayTime.GetPlayTimeCloudStatus()
        BtnCloudSyncUpload.Visibility = Visibility.Visible
        BtnCloudSyncUpload.IsEnabled = Status.State <> ModPlayTime.PlayTimeCloudSyncState.Syncing
        LabCloudSyncStatus.ToolTip = CloudCloseSyncTip
        Select Case Status.State
            Case ModPlayTime.PlayTimeCloudSyncState.Syncing
                LabCloudSyncStatus.Text = "同步中…"
                LabCloudSyncStatus.Cursor = Cursors.Arrow
            Case ModPlayTime.PlayTimeCloudSyncState.DataProtected
                LabCloudSyncStatus.Text = CloudProtectedStatusText
                LabCloudSyncStatus.ToolTip = CloudProtectedDetail
                LabCloudSyncStatus.Cursor = Cursors.Hand
            Case ModPlayTime.PlayTimeCloudSyncState.Failed
                Dim Reason As String = If(String.IsNullOrWhiteSpace(Status.ErrorText), "未知错误", Status.ErrorText).
                    Replace(vbCrLf, " ").Replace(vbCr, " ").Replace(vbLf, " ")
                LabCloudSyncStatus.Text = "同步失败:" & Reason
                LabCloudSyncStatus.Cursor = Cursors.Arrow
            Case ModPlayTime.PlayTimeCloudSyncState.Success
                LabCloudSyncStatus.Text = "已同步:" & FormatCloudSyncTime(Status.LastSuccess)
                LabCloudSyncStatus.Cursor = Cursors.Arrow
            Case Else
                If Status.LastSuccess <> Date.MinValue Then
                    LabCloudSyncStatus.Text = "已同步:" & FormatCloudSyncTime(Status.LastSuccess)
                Else
                    LabCloudSyncStatus.Text = "等待同步"
                End If
                LabCloudSyncStatus.Cursor = Cursors.Arrow
        End Select
    End Sub

    Private Function FormatCloudSyncTime(Value As Date) As String
        If Value = Date.MinValue Then Return "未知时间"
        If Value.Date = Date.Today Then Return Value.ToString("HH:mm:ss")
        Return Value.ToString("MM-dd HH:mm")
    End Function

    ''' <summary>从设置页清空或拉取数据后，同步刷新已缓存的统计页面。</summary>
    Public Sub RefreshStatisticsAfterCloudChange()
        RefreshStatistics(Rebuild:=True)
        RefreshPlayTimeCloudStatus()
    End Sub

    Private Sub BtnCloudSyncUpload_Click(sender As Object, e As EventArgs) Handles BtnCloudSyncUpload.Click
        ModPlayTime.PlayTimeRequestCloudSync(Force:=True)
        BtnCloudSyncUpload.IsEnabled = False
        Hint("正在强制上传游戏时长统计……", HintType.Blue, False)
    End Sub

    Private Sub LabCloudSyncStatus_MouseLeftButtonUp(sender As Object, e As MouseButtonEventArgs) Handles LabCloudSyncStatus.MouseLeftButtonUp
        If DstBot.IsOffline OrElse Not ModPlayTime.PlayTimeCloudSyncEnabled OrElse Not DstBot.IsQqBound Then Return
        Dim Status As ModPlayTime.PlayTimeCloudStatus = ModPlayTime.GetPlayTimeCloudStatus()
        If Status.State <> ModPlayTime.PlayTimeCloudSyncState.DataProtected Then Return
        e.Handled = True
        MyMsgBox(CloudProtectedDetail & vbCrLf & vbCrLf &
                 $"云端：{ModPlayTime.PlayTimeFormat(TimeSpan.FromSeconds(Status.CloudTotalSeconds))}" & vbCrLf &
                 $"本地：{ModPlayTime.PlayTimeFormat(TimeSpan.FromSeconds(Status.LocalTotalSeconds))}",
                 "数据保护", "知道了")
    End Sub

    ''' <summary>进入 GTNH 页时只启动一次后台读取，不在每秒的时长刷新中重复扫描磁盘。</summary>
    Private Sub LoadGtnhQuestProgressOnce()
        If GtnhProgressLoading Then Return
        GtnhProgressLoading = True
        GtnhProgressGeneration += 1
        Dim Generation As Integer = GtnhProgressGeneration
        BtnGtnhBestFilter.IsEnabled = False
        PanGtnhBestData.Visibility = Visibility.Collapsed
        LabGtnhBestStatus.Text = "正在读取任务书进度…"
        LabGtnhBestStatus.Visibility = Visibility.Visible
        CardGtnhProgressStatus.Visibility = Visibility.Visible
        LabGtnhQuestStatus.Text = "正在读取任务书进度…"
        PanGtnhProgressTree.Children.Clear()
        RunInNewThread(
        Sub()
            Dim Scanned As GtnhProgressSnapshot
            Try
                Scanned = GtnhProgressScan()
            Catch ex As Exception
                Logger.Warn(ex, "读取 GTNH 任务书进度失败")
                Scanned = New GtnhProgressSnapshot
            End Try
            RunInUi(
            Sub()
                If Generation <> GtnhProgressGeneration Then Return
                GtnhProgressLoading = False
                GtnhProgressData = Scanned
                BtnGtnhBestFilter.IsEnabled = True
                RefreshGtnhQuestProgressUi()
            End Sub)
        End Sub, "GTNH Quest Progress")
    End Sub

    ''' <summary>GTNH 判定字段被手动改动后丢弃旧扫描结果，下次进入统计页会按新标记重新读取。</summary>
    Public Sub InvalidateGtnhProgressCache()
        GtnhProgressGeneration += 1
        GtnhProgressLoading = False
        GtnhProgressData = Nothing
    End Sub

    ''' <summary>更新最高任务进度卡片，并重建版本 → 存档 → 玩家树。展开集合只影响呈现。</summary>
    Private Sub RefreshGtnhQuestProgressUi()
        If GtnhProgressData Is Nothing Then Return
        Dim Filter As String = If(Settings.Get(Of String)("DstGtnhProgressPlayer"), "").Trim()
        CheckGtnhQuestAchievements(GtnhProgressData)
        Dim Best As GtnhQuestPlayerProgress = GtnhProgressTopPlayer(GtnhProgressData, Filter)
        If Best Is Nothing Then
            PanGtnhBestData.Visibility = Visibility.Collapsed
            LabGtnhBestStatus.Visibility = Visibility.Visible
            LabGtnhBestStatus.Text = If(Filter <> "", "未找到玩家「" & Filter & "」的任务进度", "暂无可统计的任务书进度")
        Else
            PanGtnhBestData.Visibility = Visibility.Visible
            LabGtnhBestStatus.Visibility = Visibility.Collapsed
            LabGtnhBestName.Text = Best.PlayerName
            LabGtnhBestStage.Text = If(Best.HighestVoltage <> "", "最高电压  " & Best.HighestVoltage, "当前阶段  " & Best.CurrentChapter)
            LabGtnhBestTotal.Text = $"任务完成  {Best.Completed} / {Best.Total}  ·  {GtnhQuestPercent(Best)}"
            If Best.CurrentChapter <> "" Then
                LabGtnhBestChapter.Text = $"当前章节  {Best.CurrentChapter}  {Best.CurrentChapterCompleted} / {Best.CurrentChapterTotal}"
                LabGtnhBestChapter.Visibility = Visibility.Visible
            Else
                LabGtnhBestChapter.Visibility = Visibility.Collapsed
            End If
            LabGtnhBestSource.Text = Best.VersionName & " · " & Best.SaveName
        End If
        BuildGtnhQuestProgressTree()
    End Sub

    Private Function GtnhQuestPercent(Player As GtnhQuestPlayerProgress) As String
        Return (Player.CompletionRate * 100).ToString("0.0", Globalization.CultureInfo.InvariantCulture) & "%"
    End Function

    Private Function GtnhPlayerProgressInfo(Player As GtnhQuestPlayerProgress) As String
        Dim Parts As New List(Of String)
        Parts.Add("最高电压 " & If(Player.HighestVoltage <> "", Player.HighestVoltage, "暂无"))
        If Player.CurrentChapter <> "" Then Parts.Add($"{Player.CurrentChapter} {Player.CurrentChapterCompleted}/{Player.CurrentChapterTotal}")
        Parts.Add($"总进度 {Player.Completed}/{Player.Total}（{GtnhQuestPercent(Player)}）")
        Return String.Join(" · ", Parts)
    End Function

    ''' <summary>
    ''' 使用 PCL 原生的可折叠 MyCard 建立“GTNH 版本 → 存档”分组，玩家作为组内原生 MyListItem 行。
    ''' 箭头、悬停、展开动画与高度处理全部由 MyCard 负责；本页不绘制自定义折叠符号。
    ''' </summary>
    Private Sub BuildGtnhQuestProgressTree()
        PanGtnhProgressTree.Children.Clear()
        If GtnhProgressData Is Nothing Then Return
        If GtnhProgressData.Versions.Count = 0 Then
            CardGtnhProgressStatus.Visibility = Visibility.Visible
            LabGtnhQuestStatus.Text = "未找到 GTNH 版本或存档"
            Return
        End If
        CardGtnhProgressStatus.Visibility = Visibility.Collapsed
        For Each Version As GtnhProgressVersion In GtnhProgressData.Versions
            PanGtnhProgressTree.Children.Add(BuildGtnhVersionCard(Version))
        Next
    End Sub

    Private Function GtnhCardContentPanel(Left As Double, Right As Double) As StackPanel
        Return New StackPanel With {
            .Margin = New Thickness(Left, MyCard.SwapedHeight, Right, 0),
            .VerticalAlignment = VerticalAlignment.Top,
            .RenderTransform = New TranslateTransform(0, 0)
        }
    End Function

    ''' <summary>一个 GTNH 版本就是一张原生分组卡片，展开时才建立该版本的全部存档卡片。</summary>
    Private Function BuildGtnhVersionCard(Version As GtnhProgressVersion) As MyCard
        Dim VersionKey As String = Version.VersionPath
        Dim Content As StackPanel = GtnhCardContentPanel(20, 18)
        Dim Card As New MyCard With {.Title = Version.VersionName, .Margin = New Thickness(0, 0, 0, 15)}
        Card.Children.Add(Content)
        Card.SwapControl = Content
        Card.SetContentBuilder(Sub(Stack As Panel)
                                   If Version.Saves.Count = 0 Then
                                       Stack.Children.Add(GtnhProgressHint("没有存档"))
                                       Return
                                   End If
                                   For Each Save As GtnhProgressSave In Version.Saves
                                       Stack.Children.Add(BuildGtnhSaveCard(VersionKey, Save))
                                   Next
                                   Stack.Children.Add(New FrameworkElement With {.Height = 8})
                               End Sub)
        'MyCard 默认展开；持久化的展开集合含它时立即构建内容，否则使用原生折叠态。
        If GtnhExpandedVersions.Contains(VersionKey) Then
            Card.BuildContent()
        Else
            Card.IsSwapped = True
        End If
        AddHandler Card.Swap, Sub(sender As Object, e As RouteEventArgs)
                                  If Card.IsSwapped Then
                                      GtnhExpandedVersions.Remove(VersionKey)
                                  Else
                                      GtnhExpandedVersions.Add(VersionKey)
                                  End If
                              End Sub
        Return Card
    End Function

    ''' <summary>版本内每个存档同样是原生 MyCard；展开后按玩家数据生成普通的 PCL 列表行。</summary>
    Private Function BuildGtnhSaveCard(VersionKey As String, Save As GtnhProgressSave) As MyCard
        Dim SaveKey As String = VersionKey & "|" & Save.SavePath
        Dim Content As StackPanel = GtnhCardContentPanel(16, 12)
        Dim Card As New MyCard With {.Title = Save.SaveName, .Margin = New Thickness(0, 0, 0, 12)}
        Card.Children.Add(Content)
        Card.SwapControl = Content
        Card.SetContentBuilder(Sub(Stack As Panel)
                                   If Not Save.Readable Then
                                       Stack.Children.Add(GtnhProgressHint(If(Save.ErrorText <> "", "读取这个存档的任务书失败", "这个存档没有任务书进度")))
                                       Return
                                   End If
                                   If Save.Players.Count = 0 Then
                                       Stack.Children.Add(GtnhProgressHint("没有可显示的任务进度"))
                                       Return
                                   End If
                                   For Each Player As GtnhQuestPlayerProgress In Save.Players
                                       Stack.Children.Add(New MyListItem With {
                                           .Type = MyListItem.CheckType.None,
                                           .Height = 42,
                                           .Title = Player.PlayerName,
                                           .Info = GtnhPlayerProgressInfo(Player),
                                           .IsMouseOverAnimationEnabled = False,
                                           .Margin = New Thickness(0, 0, 0, 2)
                                       })
                                   Next
                               End Sub)
        If GtnhExpandedSaves.Contains(SaveKey) Then
            Card.BuildContent()
        Else
            Card.IsSwapped = True
        End If
        AddHandler Card.Swap, Sub(sender As Object, e As RouteEventArgs)
                                  If Card.IsSwapped Then
                                      GtnhExpandedSaves.Remove(SaveKey)
                                  Else
                                      GtnhExpandedSaves.Add(SaveKey)
                                  End If
                              End Sub
        Return Card
    End Function

    Private Function GtnhProgressHint(Text As String) As TextBlock
        Return New TextBlock With {
            .Text = Text,
            .FontSize = 11.5,
            .Opacity = 0.5,
            .Margin = New Thickness(8, 5, 0, 10)
        }
    End Function

    ''' <summary>齿轮打开现有输入弹窗；不存在时由业务校验保留弹窗并触发红色边框与错误文案。留空确定清除指定，恢复搜索全部玩家。</summary>
    Private Sub BtnGtnhBestFilter_Click(sender As Object, e As RoutedEventArgs) Handles BtnGtnhBestFilter.Click
        If GtnhProgressData Is Nothing Then Return
        Dim CurrentFilter As String = If(Settings.Get(Of String)("DstGtnhProgressPlayer"), "").Trim()
        Dim Entered As String = MyMsgBoxInput("指定玩家", "输入要指定的玩家名，留空显示所有玩家。", CurrentFilter,
            CustomInputValidator:=Function(InputName)
                                      Dim Typed As String = If(InputName, "").Trim()
                                      If Typed = "" Then Return ""
                                      If GtnhProgressFindPlayerName(GtnhProgressData, Typed) = "" Then Return "玩家不存在"
                                      Return ""
                                  End Function)
        If Entered Is Nothing Then Return
        Entered = Entered.Trim()
        Dim CanonicalName As String = If(Entered = "", "", GtnhProgressFindPlayerName(GtnhProgressData, Entered))
        Settings.Set("DstGtnhProgressPlayer", CanonicalName)
        RefreshGtnhQuestProgressUi()
    End Sub

    ''' <summary>
    ''' 刷新独立的 GTNH 页。只有一次性激活后才允许显示；数据缺失时保留页面并显示零值。
    ''' </summary>
    Private Sub RefreshGtnhStatistics(Rebuild As Boolean)
        If Rebuild AndAlso Not GtnhStatisticsIsActivated() Then GtnhStatisticsActivateIfDetected()
        If FrmMyLeft IsNot Nothing Then FrmMyLeft.RefreshGtnhTabVisibility()
        If Not GtnhStatisticsIsActivated() Then Return
        If Rebuild Then
            PlayTimeResolveLegacyGtnhTypes()
            LoadGtnhQuestProgressOnce()
            PlayTimeRefreshEntryCacheNow()
        End If
        Dim Entries As List(Of ModPlayTime.PlayTimeEntry) = PlayTimeGetAllCached()
        Dim Gtnh As ModPlayTime.PlayTimeGtnhSummary = PlayTimeSummarizeGtnh(Entries)
        LabGtnhTotal.Text = PlayTimeFormat(Gtnh.Total)
        LabGtnhLaunchCount.Text = $"启动次数  {Gtnh.LaunchCount} 次"
        LabGtnhLastLaunch.Text = "最后一次启动  " & FormatGtnhLaunchTime(Gtnh.LastLaunch)
        LabGtnhFirstLaunch.Text = "第一次启动  " & FormatGtnhLaunchTime(Gtnh.FirstLaunch)
    End Sub

    ''' <summary>
    ''' 清空 GTNH 统计：仍有 GTNH 版本时保留独立页并刷新为零值，否则关闭一次性激活并返回账号页。
    ''' </summary>
    Private Sub BtnGtnhClear_Click(sender As Object, e As RoutedEventArgs) Handles BtnGtnhClear.Click
        If MyMsgBox("确定清空 GTNH 的游戏时长统计吗？清空后无法恢复。" & vbCrLf &
                    "其他版本的统计不受影响；正在游玩的这一局不会中断，退出后仍照常记录。",
                    "清空 GTNH 数据", "清空", "取消", IsWarn:=True) <> 1 Then Return
        ClearGtnhStatistics()
    End Sub

    ''' <summary>执行已确认的 GTNH 数据清理；对话框与清理结果分离，便于独立验证当前版本分支。</summary>
    Private Sub ClearGtnhStatistics()
        PlayTimeClearGtnh()
        If HasInstalledGtnhRuntime() Then
            '当前列表仍有 GTNH：页面与导航保留，清掉的是数据而不是入口。
            RefreshGtnhStatistics(Rebuild:=False)
            RefreshStatistics(Rebuild:=True)
        Else
            '没有任何 GTNH 版本时连同入口一起收起；集中配置写为未激活，下次启动不会再出现。
            GtnhStatisticsDeactivate()
            RefreshGtnhStatistics(Rebuild:=False)
            If FrmMyLeft IsNot Nothing Then
                FrmMyLeft.ResetSection()
            Else
                SetSection(0)
            End If
        End If
        Hint("已清空 GTNH 游戏时长", HintType.Green)
    End Sub

    ''' <summary>
    ''' 重建版本统计列表。
    ''' </summary>
    Private Sub BuildStatisticsRows(Entries As List(Of ModPlayTime.PlayTimeEntry))
        PanVersionPlayTime.Children.Clear()
        PlayTimeRows.Clear()
        If Entries.Count = 0 Then
            PanVersionPlayTime.Children.Add(New TextBlock With {
                .Text = "暂无游戏时长记录", .FontSize = 12, .Opacity = 0.55,
                .Margin = New Thickness(10, 2, 0, 10)
            })
            RefreshSelectBar()
            Return
        End If
        For Each Entry In Entries.OrderByDescending(Function(E) E.TotalWithRunning)
            Dim TargetKey As String = Entry.VersionKey
            Dim TargetPath As String = Entry.VersionPath
            Dim Item As New MyListItem With {
                .Type = MyListItem.CheckType.CheckBox,
                .Height = 42,
                .Logo = PlayTimeEntryLogo(Entry),
                .Title = Entry.Name,
                .Info = PlayTimeEntryInfo(Entry),
                .Checked = SelectedVersionKeys.Contains(TargetKey)
            }
            If Entry.Deleted Then Item.Badge = "已删除"
            Dim BtnDelete As New MyIconButton With {
                .Logo = Logo.IconButtonDelete, .LogoScale = 0.9,
                .ToolTip = "删除该版本的统计信息"
            }
            AddHandler BtnDelete.Click, Sub()
                                            PlayTimeDeleteByKey(TargetKey, TargetPath)
                                            RefreshStatistics(Rebuild:=True)
                                        End Sub
            AddHandler Item.Changed, Sub(Sender As Object, E As RouteEventArgs)
                                         If Item.Checked Then
                                             SelectedVersionKeys.Add(TargetKey)
                                         Else
                                             SelectedVersionKeys.Remove(TargetKey)
                                         End If
                                         RefreshSelectBar()
                                     End Sub
            Item.Buttons = {BtnDelete}
            PlayTimeRows(TargetKey) = Item
            PanVersionPlayTime.Children.Add(Item)
        Next
        RefreshSelectBar()
    End Sub

    ''' <summary>旧记录未保存启动时间时明确显示暂无记录，不用计时或最后结束时间代替。</summary>
    Private Function FormatGtnhLaunchTime(Value As Date) As String
        If Value = Date.MinValue Then Return "暂无记录"
        Return Value.ToString("yyyy-MM-dd HH:mm:ss", Globalization.CultureInfo.InvariantCulture)
    End Function

    Private Function PlayTimeEntryInfo(Entry As ModPlayTime.PlayTimeEntry) As String
        Dim Parts As New List(Of String)
        If Entry.HasRunning Then Parts.Add("正在游玩 " & PlayTimeFormat(Entry.Running))
        Parts.Add("累计 " & PlayTimeFormat(Entry.TotalWithRunning))
        If Entry.LaunchCount > 0 Then Parts.Add("启动 " & Entry.LaunchCount & " 次")
        Return String.Join(" · ", Parts)
    End Function

    ''' <summary>
    ''' 取版本图标：优先使用记录时保存的图标，其次读版本设置缓存，都没有时用圆石兜底。
    ''' </summary>
    Private Function PlayTimeEntryLogo(Entry As ModPlayTime.PlayTimeEntry) As String
        Try
            Dim Stored As String = Entry.Logo
            If Not String.IsNullOrEmpty(Stored) Then
                If Stored.EndsWithF("PCL\Logo.png") Then
                    If Not Entry.Deleted AndAlso Not String.IsNullOrEmpty(Entry.VersionPath) Then
                        Dim CustomLogo As String = PathUtils.AddSlashSuffix(Entry.VersionPath) & "PCL\Logo.png"
                        If FileUtils.Exists(CustomLogo) Then Return CustomLogo
                    End If
                Else
                    Return Stored
                End If
            End If
            If Not Entry.Deleted AndAlso Not String.IsNullOrEmpty(Entry.VersionPath) Then
                Dim VersionPath As String = PathUtils.AddSlashSuffix(Entry.VersionPath)
                Dim Logo As String = ReadIni(VersionPath & "PCL\Setup.ini", "Logo", "")
                If Logo.EndsWithF("PCL\Logo.png") Then
                    Dim CustomLogo As String = VersionPath & "PCL\Logo.png"
                    If FileUtils.Exists(CustomLogo) Then Return CustomLogo
                ElseIf Not String.IsNullOrEmpty(Logo) Then
                    Return Logo
                End If
            End If
        Catch ex As Exception
            Logger.Warn(ex, "读取版本图标失败")
        End Try
        Return PathImage & "Blocks/CobbleStone.png"
    End Function

#End Region

#Region "衣柜"

    ''' <summary>
    ''' 刷新衣柜：读取本地皮肤、同步选中项、更新卡片与预览。
    ''' </summary>
    Private Sub RefreshWardrobe(Rebuild As Boolean)
        If PanWardrobe Is Nothing Then Return
        WardrobeSkins = ModWardrobe.WardrobeGetAll()
        Dim Selected As String = ModWardrobe.WardrobeGetSelectedId()
        '空字符串表示选中的是正版皮肤本身
        If Selected <> "" AndAlso Not WardrobeSkins.Any(Function(S) S.Id = Selected) Then Selected = ""
        WardrobeSelectedId = Selected
        If Rebuild Then BuildWardrobeRows()
        RefreshWardrobeSelection()
    End Sub

    ''' <summary>
    ''' 重建衣柜卡片：第一张是正版皮肤，后面是导入的皮肤。
    ''' </summary>
    Private Sub BuildWardrobeRows()
        PanWardrobeList.Children.Clear()
        PanWardrobeList.Children.Add(BuildWardrobeCard(Nothing, True))
        For Each Skin As ModWardrobe.WardrobeSkin In WardrobeSkins
            PanWardrobeList.Children.Add(BuildWardrobeCard(Skin, False))
        Next
    End Sub

    ''' <summary>
    ''' 生成一张皮肤卡片：静态 3D 预览、名称、选择按钮。
    ''' </summary>
    Private Function BuildWardrobeCard(Skin As ModWardrobe.WardrobeSkin, IsOfficial As Boolean) As FrameworkElement
        Dim TargetId As String = If(IsOfficial, "", Skin.Id)
        Dim IsSelected As Boolean = WardrobeSelectedId = TargetId
        Dim Title As String = If(IsOfficial, "正版皮肤", Skin.Name)

        Dim Card As New Border With {
            .Width = 176,
            .Margin = New Thickness(0, 0, 12, 12),
            .CornerRadius = New CornerRadius(10),
            .BorderThickness = New Thickness(1)
        }
        Card.SetResourceReference(Border.BackgroundProperty, "ColorBrush7")
        Card.SetResourceReference(Border.BorderBrushProperty, If(IsSelected, "ColorBrush3", "ColorBrush6"))

        Dim Panel As New StackPanel
        Card.Child = Panel

        '静态 3D 预览图
        Dim PreviewBox As New Grid With {.Height = 155, .Background = Brushes.Transparent}
        Dim Picture As ImageSource = If(IsOfficial, GetOfficialCardImage(), GetWardrobeCardImage(Skin))
        If Picture IsNot Nothing Then
            Dim PictureBox As New Image With {.Margin = New Thickness(6), .Stretch = Stretch.Uniform, .Source = Picture}
            RenderOptions.SetBitmapScalingMode(PictureBox, BitmapScalingMode.HighQuality)
            PreviewBox.Children.Add(PictureBox)
        Else
            Dim Placeholder As String = "暂无预览"
            If IsOfficial Then
                Placeholder = If(String.IsNullOrWhiteSpace(Settings.Get(Of String)("CacheMsV2Name")), "未登录", "加载中…")
            End If
            PreviewBox.Children.Add(New TextBlock With {
                .Text = Placeholder, .FontSize = 11, .Opacity = 0.45,
                .HorizontalAlignment = HorizontalAlignment.Center,
                .VerticalAlignment = VerticalAlignment.Center
            })
        End If
        Panel.Children.Add(PreviewBox)

        '名称，导入的皮肤支持重命名
        Dim NameRow As New Grid With {.Margin = New Thickness(10, 0, 6, 0)}
        NameRow.ColumnDefinitions.Add(New ColumnDefinition With {.Width = New GridLength(1, GridUnitType.Star)})
        NameRow.ColumnDefinitions.Add(New ColumnDefinition With {.Width = GridLength.Auto})
        Dim NameText As New TextBlock With {
            .Text = Title, .FontSize = 13, .FontWeight = FontWeights.Bold,
            .TextTrimming = TextTrimming.CharacterEllipsis,
            .VerticalAlignment = VerticalAlignment.Center, .ToolTip = Title
        }
        NameText.SetResourceReference(TextBlock.ForegroundProperty, "ColorBrush1")
        NameRow.Children.Add(NameText)
        If Not IsOfficial Then
            Dim BtnRename As New MyIconButton With {
                .Logo = Logo.IconButtonEdit, .LogoScale = 0.55, .Width = 20, .Height = 20,
                .Theme = MyIconButton.Themes.Black, .ToolTip = "重命名", .Margin = New Thickness(4, 0, 0, 0)
            }
            Grid.SetColumn(BtnRename, 1)
            AddHandler BtnRename.Click, Sub() RenameWardrobeSkin(TargetId)
            NameRow.Children.Add(BtnRename)
            AddHandler NameText.MouseLeftButtonDown, Sub(sender As Object, e As MouseButtonEventArgs)
                                                         If e.ClickCount = 2 Then
                                                             RenameWardrobeSkin(TargetId)
                                                             e.Handled = True
                                                         End If
                                                     End Sub
        End If
        Panel.Children.Add(NameRow)

        '副信息
        Dim InfoText As New TextBlock With {
            .Text = If(IsOfficial, OfficialSkinCardInfo(), WardrobeCardInfo(Skin)),
            .FontSize = 10.5, .Opacity = 0.5, .Margin = New Thickness(10, 4, 10, 0),
            .TextTrimming = TextTrimming.CharacterEllipsis
        }
        Panel.Children.Add(InfoText)

        '选择与删除
        Dim ButtonRow As New Grid With {.Margin = New Thickness(8, 8, 8, 8)}
        ButtonRow.ColumnDefinitions.Add(New ColumnDefinition With {.Width = New GridLength(1, GridUnitType.Star)})
        ButtonRow.ColumnDefinitions.Add(New ColumnDefinition With {.Width = GridLength.Auto})
        Dim BtnSelect As New MyIconTextButton With {
            .Text = If(IsSelected, "选中", "选择"),
            .IsEnabled = Not IsSelected,
            .HorizontalAlignment = HorizontalAlignment.Left
        }
        BtnSelect.ToolTip = If(IsSelected, "当前正在预览这套皮肤", "在预览中查看这套皮肤")
        AddHandler BtnSelect.Click, Sub() SetWardrobeSelection(TargetId)
        ButtonRow.Children.Add(BtnSelect)
        If Not IsOfficial Then
            Dim BtnDelete As New MyIconButton With {
                .Logo = Logo.IconButtonDelete, .LogoScale = 0.75, .Width = 22, .Height = 22,
                .Theme = MyIconButton.Themes.Black, .ToolTip = "从衣柜删除",
                .HorizontalAlignment = HorizontalAlignment.Right
            }
            Grid.SetColumn(BtnDelete, 1)
            AddHandler BtnDelete.Click, Sub()
                                            If MyMsgBox($"确定从衣柜删除「{Skin.Name}」吗？", "删除皮肤", "删除", "取消", IsWarn:=True) <> 1 Then Return
                                            ModWardrobe.WardrobeDelete(TargetId)
                                            RefreshWardrobe(Rebuild:=True)
                                        End Sub
            ButtonRow.Children.Add(BtnDelete)
        End If
        Panel.Children.Add(ButtonRow)

        Return Card
    End Function

    ''' <summary>
    ''' 选中某套皮肤；空 Id 表示正版皮肤本身。
    ''' </summary>
    Private Sub SetWardrobeSelection(Id As String)
        If WardrobeSelectedId = Id Then Return
        WardrobeSelectedId = Id
        ModWardrobe.WardrobeSetSelected(Id)
        RefreshWardrobe(Rebuild:=True)
    End Sub

    Private Sub RenameWardrobeSkin(Id As String)
        Dim Skin As ModWardrobe.WardrobeSkin = WardrobeSkins.FirstOrDefault(Function(S) S.Id = Id)
        If Skin Is Nothing Then Return
        Dim NewName As String = MyMsgBoxInput("重命名皮肤", Text:="给这套皮肤起个新名字",
                                              DefaultInput:=Skin.Name, HintText:="留空则取消")
        If String.IsNullOrWhiteSpace(NewName) Then Return
        NewName = NewName.Trim()
        If NewName.Length > 32 Then NewName = NewName.Substring(0, 32)
        ModWardrobe.WardrobeRename(Id, NewName)
        RefreshWardrobe(Rebuild:=True)
    End Sub

    Private Function WardrobeCardInfo(Skin As ModWardrobe.WardrobeSkin) As String
        Return $"64×{Skin.Height} · " & If(Skin.Slim, "细手臂", "经典")
    End Function

    Private Function OfficialSkinCardInfo() As String
        Dim UserName As String = Settings.Get(Of String)("CacheMsV2Name")
        If String.IsNullOrWhiteSpace(UserName) Then Return "未登录正版账号"
        Return UserName & " · " & If(OfficialSkinIsSlim(), "细手臂", "经典")
    End Function

    ''' <summary>
    ''' 取导入皮肤的静态卡片预览，首次使用时生成并缓存。
    ''' </summary>
    Private Function GetWardrobeCardImage(Skin As ModWardrobe.WardrobeSkin) As ImageSource
        Dim CachePath As String = ModWardrobe.WardrobeCardPath(Skin.Id)
        If Not FileUtils.Exists(CachePath) Then
            Try
                MySkin3D.SaveThumbnail(Skin.FullPath, Skin.Slim, CachePath)
            Catch ex As Exception
                Logger.Warn(ex, $"生成皮肤卡片预览失败：{Skin.Name}")
            End Try
        End If
        If FileUtils.Exists(CachePath) Then
            Try
                Return New MyBitmap(CachePath)
            Catch ex As Exception
                Logger.Warn(ex, "读取皮肤卡片预览失败")
            End Try
        End If
        Return Nothing
    End Function

    ''' <summary>
    ''' 取正版皮肤的静态卡片预览，正版皮肤变化时重新生成。
    ''' </summary>
    Private Function GetOfficialCardImage() As ImageSource
        Dim Source As String = GetOfficialSkinPathIfReady()
        If Source = "" Then Return Nothing
        Dim CachePath As String = ModWardrobe.WardrobeCardPath("Official")
        If OfficialThumbnailSource <> Source OrElse Not FileUtils.Exists(CachePath) Then
            Try
                MySkin3D.SaveThumbnail(Source, OfficialSkinIsSlim(), CachePath)
                OfficialThumbnailSource = Source
            Catch ex As Exception
                Logger.Warn(ex, "生成正版皮肤卡片预览失败")
            End Try
        End If
        If FileUtils.Exists(CachePath) Then
            Try
                Return New MyBitmap(CachePath)
            Catch ex As Exception
                Logger.Warn(ex, "读取正版皮肤卡片预览失败")
            End Try
        End If
        Return Nothing
    End Function

    ''' <summary>
    ''' 正版皮肤加载完成时返回本地文件路径；未就绪时返回空串并开始后台加载。
    ''' </summary>
    Private Function GetOfficialSkinPathIfReady() As String
        If String.IsNullOrWhiteSpace(Settings.Get(Of String)("CacheMsV2Name")) Then Return ""
        Dim SkinLoader = PageLaunchLeft.SkinMs
        If SkinLoader.State = LoadState.Finished Then Return SkinLoader.Output
        If SkinLoader.State <> LoadState.Failed Then EnsureOfficialSkinLoading()
        Return ""
    End Function

    ''' <summary>
    ''' 后台等待正版皮肤加载，完成后刷新卡片与预览。
    ''' </summary>
    Private Sub EnsureOfficialSkinLoading()
        If String.IsNullOrWhiteSpace(Settings.Get(Of String)("CacheMsV2Name")) Then Return
        Dim SkinLoader = PageLaunchLeft.SkinMs
        If SkinLoader.State = LoadState.Finished OrElse SkinLoader.State = LoadState.Failed Then Return
        If SkinLoader.State = LoadState.Waiting Then SkinLoader.Start()
        If OfficialSkinLoading Then Return
        OfficialSkinLoading = True
        RunInNewThread(
        Sub()
            Try
                SkinLoader.WaitForExit()
            Catch ex As Exception
                Logger.Warn(ex, "获取正版皮肤失败")
            End Try
            RunInUi(
            Sub()
                OfficialSkinLoading = False
                If PanWardrobe IsNot Nothing AndAlso PanWardrobe.Visibility = Visibility.Visible Then RefreshWardrobe(Rebuild:=True)
            End Sub)
        End Sub, "Wardrobe Official Skin")
    End Sub

    ''' <summary>
    ''' 同步预览区右侧的皮肤信息与按钮状态。
    ''' </summary>
    Private Sub RefreshWardrobeSelection()
        Dim Skin As ModWardrobe.WardrobeSkin = WardrobeSkins.FirstOrDefault(Function(S) S.Id = WardrobeSelectedId)
        If WardrobeSelectedId = "" OrElse Skin Is Nothing Then
            ShowOfficialSkin()
            Return
        End If
        LabWardrobeName.Text = Skin.Name
        LabWardrobeInfo.Text = WardrobeSkinInfo(Skin)
        SkinPreview.SetSkin(Skin.FullPath, Skin.Slim)
        LabWardrobeEmpty.Visibility = Visibility.Collapsed
        BtnWardrobeApply.IsEnabled = Not WardrobeApplying
        BtnWardrobeDelete.IsEnabled = Not WardrobeApplying
    End Sub

    ''' <summary>
    ''' 预览当前正版账号正在使用的皮肤。
    ''' </summary>
    Private Sub ShowOfficialSkin()
        BtnWardrobeApply.IsEnabled = False
        BtnWardrobeDelete.IsEnabled = False
        Dim UserName As String = Settings.Get(Of String)("CacheMsV2Name")
        If String.IsNullOrWhiteSpace(UserName) Then
            LabWardrobeName.Text = "正版皮肤"
            LabWardrobeInfo.Text = "登录正版账号后，这里会显示账号当前使用的皮肤。"
            SkinPreview.ClearSkin()
            SetWardrobeEmptyHint("未登录正版账号")
            Return
        End If
        LabWardrobeName.Text = "正版皮肤"
        LabWardrobeInfo.Text = $"{UserName} 当前使用的正版皮肤。"
        Dim SkinLoader = PageLaunchLeft.SkinMs
        If SkinLoader.State = LoadState.Finished Then
            ApplyOfficialSkinPreview(SkinLoader.Output)
            Return
        End If
        If SkinLoader.State = LoadState.Failed Then
            SkinPreview.ClearSkin()
            SetWardrobeEmptyHint("暂时无法获取正版皮肤")
            Return
        End If
        SkinPreview.ClearSkin()
        SetWardrobeEmptyHint("正在获取正版皮肤……")
        EnsureOfficialSkinLoading()
    End Sub

    Private Sub ApplyOfficialSkinPreview(FilePath As String)
        If String.IsNullOrWhiteSpace(FilePath) Then
            SkinPreview.ClearSkin()
            SetWardrobeEmptyHint("暂时无法获取正版皮肤")
            Return
        End If
        SkinPreview.SetSkin(FilePath, OfficialSkinIsSlim())
        LabWardrobeEmpty.Visibility = Visibility.Collapsed
    End Sub

    Private Sub SetWardrobeEmptyHint(Text As String)
        LabWardrobeEmpty.Text = Text
        LabWardrobeEmpty.Visibility = Visibility.Visible
    End Sub

    ''' <summary>
    ''' 从正版账号档案中读取当前皮肤是经典还是细手臂模型。
    ''' </summary>
    Private Function OfficialSkinIsSlim() As Boolean
        Try
            Dim ProfileJson As String = Settings.Get(Of String)("CacheMsV2ProfileJson")
            If String.IsNullOrWhiteSpace(ProfileJson) Then Return False
            Dim Json As JObject = ProfileJson.DeserializeJson()
            Dim Skins As JArray = TryCast(Json("skins"), JArray)
            If Skins Is Nothing Then Return False
            For Each Item As JObject In Skins.OfType(Of JObject)()
                If Item("state")?.ToString = "ACTIVE" Then
                    Dim SkinVariant As String = If(Item("variant")?.ToString, "")
                    Return SkinVariant.Equals("SLIM", StringComparison.OrdinalIgnoreCase)
                End If
            Next
        Catch ex As Exception
            Logger.Warn(ex, "读取正版皮肤模型类型失败")
        End Try
        Return False
    End Function

    Private Function WardrobeSkinInfo(Skin As ModWardrobe.WardrobeSkin) As String
        Dim Parts As New List(Of String)
        Parts.Add($"64×{Skin.Height}")
        Parts.Add(If(Skin.Slim, "爱丽克丝（细手臂）", "史蒂夫（经典）"))
        Dim Added As Date
        If Date.TryParse(Skin.Added, Added) Then Parts.Add("导入于 " & Added.ToString("yyyy-MM-dd"))
        Return String.Join(" · ", Parts)
    End Function

    ''' <summary>
    ''' 切换 3D 预览动作，并高亮当前按钮。
    ''' </summary>
    Private Sub SetWardrobeAction(Value As MySkin3D.PreviewAction)
        SkinPreview.SetAction(Value)
        Dim Name As String = "站立"
        If Value = MySkin3D.PreviewAction.Walk Then
            Name = "走路"
        ElseIf Value = MySkin3D.PreviewAction.Run Then
            Name = "跑步"
        ElseIf Value = MySkin3D.PreviewAction.Wave Then
            Name = "挥手"
        End If
        LabWardrobeAction.Text = "动作：" & Name
        BtnActionIdle.ColorType = If(Value = MySkin3D.PreviewAction.Idle, MyIconTextButton.ColorState.Highlight, MyIconTextButton.ColorState.Black)
        BtnActionWalk.ColorType = If(Value = MySkin3D.PreviewAction.Walk, MyIconTextButton.ColorState.Highlight, MyIconTextButton.ColorState.Black)
        BtnActionRun.ColorType = If(Value = MySkin3D.PreviewAction.Run, MyIconTextButton.ColorState.Highlight, MyIconTextButton.ColorState.Black)
        BtnActionWave.ColorType = If(Value = MySkin3D.PreviewAction.Wave, MyIconTextButton.ColorState.Highlight, MyIconTextButton.ColorState.Black)
    End Sub

    Private Sub BtnWardrobeAction_Click(sender As Object, e As RouteEventArgs) Handles BtnActionIdle.Click, BtnActionWalk.Click, BtnActionRun.Click, BtnActionWave.Click
        Dim Value As MySkin3D.PreviewAction = MySkin3D.PreviewAction.Idle
        If sender Is BtnActionWalk Then
            Value = MySkin3D.PreviewAction.Walk
        ElseIf sender Is BtnActionRun Then
            Value = MySkin3D.PreviewAction.Run
        ElseIf sender Is BtnActionWave Then
            Value = MySkin3D.PreviewAction.Wave
        End If
        SetWardrobeAction(Value)
    End Sub

    ''' <summary>
    ''' 鼠标悬浮在「动作」标签上时展开动作面板。
    ''' </summary>
    Private Sub PanWardrobeActionLabel_MouseEnter(sender As Object, e As MouseEventArgs)
        AniStop("PageMy Wardrobe Action List")
        PanWardrobeActionList.Visibility = Visibility.Visible
        PanWardrobeActionList.IsHitTestVisible = True
        PanWardrobeActionList.Opacity = 0
        PanWardrobeActionList.RenderTransform = New TranslateTransform(-8, 0)
        AniStart({
            AaOpacity(PanWardrobeActionList, 1, 140),
            AaTranslateX(PanWardrobeActionList, 8, 180, Ease:=New AniEaseOutFluent(AniEasePower.Weak))
        }, "PageMy Wardrobe Action List")
    End Sub

    ''' <summary>
    ''' 鼠标离开整行动作控件后收起面板。
    ''' </summary>
    Private Sub PanWardrobeActionBar_MouseLeave(sender As Object, e As MouseEventArgs)
        If PanWardrobeActionList.Visibility <> Visibility.Visible Then Return
        AniStop("PageMy Wardrobe Action List")
        AniStart({
            AaOpacity(PanWardrobeActionList, -PanWardrobeActionList.Opacity, 100),
            AaTranslateX(PanWardrobeActionList, -6, 100),
            AaCode(Sub() PanWardrobeActionList.Visibility = Visibility.Collapsed,, True)
        }, "PageMy Wardrobe Action List")
    End Sub

    Private Sub BtnSkinLayers_Click(sender As Object, e As EventArgs) Handles BtnSkinLayers.Click
        If LayerMenuOpen Then
            '这次点击只负责收回菜单，不要重新打开
            If LayerMenu IsNot Nothing Then LayerMenu.IsOpen = False
            LayerMenuOpen = False
            Return
        End If
        ShowSkinLayerMenu(BtnSkinLayers, PlacementMode.Bottom)
    End Sub

    ''' <summary>整个预览区域（包括底部提示文字与悬浮按钮）都接收滚轮缩放，并阻止外层的垂直滚动抢先处理。</summary>
    Private Sub PanWardrobePreview_MouseWheel(sender As Object, e As MouseWheelEventArgs)
        If e.Handled Then Return
        SkinPreview.ZoomByWheel(e.Delta)
        e.Handled = True
    End Sub

    Private Sub PanWardrobePreview_MouseRightButtonUp(sender As Object, e As MouseButtonEventArgs) Handles PanWardrobePreview.MouseRightButtonUp
        ShowSkinLayerMenu(PanWardrobePreview, PlacementMode.MousePoint)
        e.Handled = True
    End Sub

    ''' <summary>
    ''' 皮肤层菜单：可分别开关帽子、外套、袖子、裤腿。点击选项后菜单保持打开。
    ''' </summary>
    Private Sub ShowSkinLayerMenu(Target As UIElement, Placement As PlacementMode)
        If LayerMenu IsNot Nothing AndAlso LayerMenu.IsOpen Then LayerMenu.IsOpen = False
        'StaysOpen：菜单不会因为点击按钮或选项自动关闭，只由这里和外部点击逻辑控制
        Dim Menu As New ContextMenu With {.StaysOpen = True}

        Dim Names As New Dictionary(Of MySkin3D.OverlayPart, String) From {
            {MySkin3D.OverlayPart.Head, "帽子（头部外层）"},
            {MySkin3D.OverlayPart.Body, "外套（身体外层）"},
            {MySkin3D.OverlayPart.RightArm, "右袖（右臂外层）"},
            {MySkin3D.OverlayPart.LeftArm, "左袖（左臂外层）"},
            {MySkin3D.OverlayPart.RightLeg, "右裤腿（右腿外层）"},
            {MySkin3D.OverlayPart.LeftLeg, "左裤腿（左腿外层）"}
        }
        Dim Items As New Dictionary(Of MySkin3D.OverlayPart, MyMenuItem)
        For Each Pair As KeyValuePair(Of MySkin3D.OverlayPart, String) In Names
            Dim Item As New MyMenuItem With {.Header = Pair.Value, .StaysOpenOnClick = True}
            Items(Pair.Key) = Item
            Menu.Items.Add(Item)
        Next
        Menu.Items.Add(New Separator())
        Dim ItemAll As New MyMenuItem With {.StaysOpenOnClick = True}
        Menu.Items.Add(ItemAll)

        '菜单保持打开，所以每次切换后都要就地刷新勾选状态
        Dim Refresh As Action =
            Sub()
                For Each Pair As KeyValuePair(Of MySkin3D.OverlayPart, MyMenuItem) In Items
                    Pair.Value.Header = If(SkinPreview.IsOverlayVisible(Pair.Key), "✓ ", "　 ") & Names(Pair.Key)
                Next
                Dim AllVisible As Boolean = Names.Keys.All(Function(Part) SkinPreview.IsOverlayVisible(Part))
                ItemAll.Header = If(AllVisible, "隐藏全部外层", "显示全部外层")
            End Sub
        Refresh()

        For Each Pair As KeyValuePair(Of MySkin3D.OverlayPart, MyMenuItem) In Items
            Dim Part As MySkin3D.OverlayPart = Pair.Key
            AddHandler Pair.Value.Click, Sub()
                                             SkinPreview.SetOverlayVisible(Part, Not SkinPreview.IsOverlayVisible(Part))
                                             Refresh()
                                         End Sub
        Next
        AddHandler ItemAll.Click, Sub()
                                      Dim AllVisible As Boolean = Names.Keys.All(Function(Part) SkinPreview.IsOverlayVisible(Part))
                                      SkinPreview.SetAllOverlayVisible(Not AllVisible)
                                      Refresh()
                                  End Sub

        '用菜单自身的事件维护开关状态；只认当前这个菜单实例，避免旧菜单的 Closed 覆盖新状态
        AddHandler Menu.Opened, Sub()
                                    If LayerMenu IsNot Menu Then Return
                                    LayerMenuOpen = True
                                    If FrmMain IsNot Nothing Then
                                        AddHandler FrmMain.PreviewMouseDown, AddressOf SkinLayerMenuWindowMouseDown
                                        AddHandler FrmMain.Deactivated, AddressOf SkinLayerMenuWindowDeactivated
                                    End If
                                End Sub
        AddHandler Menu.Closed, Sub()
                                    If FrmMain IsNot Nothing Then
                                        RemoveHandler FrmMain.PreviewMouseDown, AddressOf SkinLayerMenuWindowMouseDown
                                        RemoveHandler FrmMain.Deactivated, AddressOf SkinLayerMenuWindowDeactivated
                                    End If
                                    If LayerMenu Is Menu Then LayerMenuOpen = False
                                End Sub
        LayerMenu = Menu
        LayerMenuOpen = True
        Menu.PlacementTarget = Target
        Menu.Placement = Placement
        Menu.IsOpen = True
    End Sub

    ''' <summary>
    ''' 层叠菜单打开时，点击主窗体其他位置收起菜单。
    ''' </summary>
    Private Sub SkinLayerMenuWindowMouseDown(sender As Object, e As MouseButtonEventArgs)
        If Not LayerMenuOpen Then Return
        '点在层叠按钮上时交给按钮自己的开关逻辑处理
        If BtnSkinLayers.IsMouseOver Then Return
        If LayerMenu IsNot Nothing Then LayerMenu.IsOpen = False
    End Sub

    ''' <summary>
    ''' 主窗体失去焦点时收起层叠菜单。
    ''' </summary>
    Private Sub SkinLayerMenuWindowDeactivated(sender As Object, e As EventArgs)
        If LayerMenu IsNot Nothing AndAlso LayerMenu.IsOpen Then LayerMenu.IsOpen = False
    End Sub

    ''' <summary>
    ''' 选择文件并导入衣柜，支持一次选择多张。
    ''' </summary>
    Private Sub BtnWardrobeImport_Click(sender As Object, e As RouteEventArgs) Handles BtnWardrobeImport.Click
        Dim FilePaths As List(Of String) = Dialogs.SelectFile("选择皮肤文件（可多选）", True,
            filter:={({"png", "jpg", "jpeg", "webp"}, "皮肤文件")}).ToList()
        If FilePaths.Count = 0 Then Return
        Dim LastSkin As ModWardrobe.WardrobeSkin = Nothing
        For Each FilePath As String In FilePaths
            Dim ErrorText As String = ModWardrobe.WardrobeValidate(FilePath)
            If ErrorText <> "" Then
                Hint($"{IO.Path.GetFileName(FilePath)}：{ErrorText}", HintType.Red)
                Continue For
            End If
            Dim ModelChoice As Integer = MyMsgBox($"「{IO.Path.GetFileName(FilePath)}」是 Steve 模型（粗手臂）还是 Alex 模型（细手臂）？",
                "选择皮肤模型", "Steve 模型", "Alex 模型", "跳过这个文件", HighLight:=False)
            If ModelChoice = 0 OrElse ModelChoice = 3 Then Continue For
            Dim Skin As ModWardrobe.WardrobeSkin = ModWardrobe.WardrobeImport(FilePath, ModelChoice = 2)
            If Skin IsNot Nothing Then LastSkin = Skin
        Next
        If LastSkin IsNot Nothing Then
            WardrobeSelectedId = LastSkin.Id
            RefreshWardrobe(Rebuild:=True)
        End If
    End Sub

    ''' <summary>
    ''' 输入正版用户名，下载该玩家的皮肤并作为文件导入衣柜。
    ''' </summary>
    Private Sub BtnWardrobeImportMs_Click(sender As Object, e As RouteEventArgs) Handles BtnWardrobeImportMs.Click
        If WardrobeImportingMs Then
            Hint("正在从正版导入皮肤，请稍候……")
            Return
        End If
        Dim PlayerName As String = MyMsgBoxInput("从正版导入",
            "输入正版用户名，启动器会自动下载该玩家正在使用的皮肤并加入衣柜。",
            HintText:="正版用户名")
        If PlayerName Is Nothing Then Return
        PlayerName = PlayerName.Trim()
        If Not Regex.IsMatch(PlayerName, "^[A-Za-z0-9_]{3,16}$") Then
            Hint("正版用户名只能由 3~16 位字母、数字或下划线组成", HintType.Red)
            Return
        End If
        WardrobeImportingMs = True
        BtnWardrobeImportMs.IsEnabled = False
        Hint($"正在下载 {PlayerName} 的皮肤……")
        RunInNewThread(
        Sub()
            Dim Skin As ModWardrobe.WardrobeSkin = ModWardrobe.WardrobeImportFromMs(PlayerName)
            RunInUi(
            Sub()
                WardrobeImportingMs = False
                BtnWardrobeImportMs.IsEnabled = True
                If Skin Is Nothing Then Return
                WardrobeSelectedId = Skin.Id
                RefreshWardrobe(Rebuild:=True)
            End Sub)
        End Sub, "Wardrobe Import From Ms")
    End Sub

    ''' <summary>
    ''' 把选中的皮肤上传到当前登录的正版账号。
    ''' </summary>
    Private Sub BtnWardrobeApply_Click(sender As Object, e As RouteEventArgs) Handles BtnWardrobeApply.Click
        If WardrobeApplying Then
            Hint("正在应用皮肤，请稍候……")
            Return
        End If
        Dim Skin As ModWardrobe.WardrobeSkin = WardrobeSkins.FirstOrDefault(Function(S) S.Id = WardrobeSelectedId)
        If Skin Is Nothing Then Return
        If String.IsNullOrWhiteSpace(Settings.Get(Of String)("CacheMsV2Name")) Then
            Hint("请先在启动页完成正版登录", HintType.Red)
            Return
        End If
        WardrobeApplying = True
        BtnWardrobeApply.IsEnabled = False
        Hint("正在把皮肤应用到正版账号……")
        Dim Target As ModWardrobe.WardrobeSkin = Skin
        RunInNewThread(
        Sub()
            Dim ErrorText As String = ModWardrobe.WardrobeApplyToMs(Target)
            RunInUi(
            Sub()
                WardrobeApplying = False
                BtnWardrobeApply.IsEnabled = True
                If ErrorText = "" Then
                    Hint("皮肤已应用到正版账号！重新进入游戏或服务器后生效", HintType.Green)
                Else
                    Hint(ErrorText, HintType.Red)
                End If
            End Sub)
        End Sub, "Wardrobe Apply")
    End Sub

    ''' <summary>
    ''' 从衣柜删除选中的皮肤。
    ''' </summary>
    Private Sub BtnWardrobeDelete_Click(sender As Object, e As RouteEventArgs) Handles BtnWardrobeDelete.Click
        Dim Skin As ModWardrobe.WardrobeSkin = WardrobeSkins.FirstOrDefault(Function(S) S.Id = WardrobeSelectedId)
        If Skin Is Nothing Then Return
        If MyMsgBox($"确定从衣柜删除「{Skin.Name}」吗？", "删除皮肤", "删除", "取消", IsWarn:=True) <> 1 Then Return
        ModWardrobe.WardrobeDelete(Skin.Id)
        RefreshWardrobe(Rebuild:=True)
    End Sub

#End Region

#Region "多选"

    ''' <summary>
    ''' 刷新底部多选操作条。首次出现/消失时播放与 PCL 风格一致的补间动画。
    ''' </summary>
    Private Sub RefreshSelectBar()
        If CardSelect Is Nothing Then Return
        SelectedVersionKeys.RemoveWhere(Function(K) Not PlayTimeRows.ContainsKey(K))
        Dim Count As Integer = SelectedVersionKeys.Count
        If Count = 0 Then
            If CardSelect.Visibility = Visibility.Visible Then
                AniStart({
                    AaOpacity(CardSelect, -CardSelect.Opacity, 120),
                    AaTranslateY(CardSelect, 10, 120),
                    AaCode(Sub() CardSelect.Visibility = Visibility.Collapsed,, True)
                }, "PageMy SelectBar")
            End If
            Return
        End If
        LabSelect.Text = $"已选择 {Count} 个版本"
        '防止正在执行的隐藏动画把操作条收起来
        AniStop("PageMy SelectBar")
        If CardSelect.Visibility <> Visibility.Visible OrElse CardSelect.Opacity < 1 Then
            CardSelect.Visibility = Visibility.Visible
            CardSelect.IsHitTestVisible = True
            CardSelect.Opacity = 0
            CardSelect.RenderTransform = New TranslateTransform(0, 14)
            AniStart({
                AaOpacity(CardSelect, 1, 160),
                AaTranslateY(CardSelect, -14, 220,, New AniEaseOutFluent(AniEasePower.Weak))
            }, "PageMy SelectBar")
        End If
    End Sub

    Private Sub BtnSelectAll_Click(sender As Object, e As RouteEventArgs) Handles BtnSelectAll.Click
        Dim AllSelected As Boolean = PlayTimeRows.Count > 0 AndAlso PlayTimeRows.Keys.All(Function(K) SelectedVersionKeys.Contains(K))
        SelectedVersionKeys.Clear()
        If Not AllSelected Then
            For Each VersionKey As String In PlayTimeRows.Keys
                SelectedVersionKeys.Add(VersionKey)
            Next
        End If
        '同步勾选状态
        For Each Pair As KeyValuePair(Of String, MyListItem) In PlayTimeRows
            Pair.Value.Checked = SelectedVersionKeys.Contains(Pair.Key)
        Next
        RefreshSelectBar()
    End Sub

    Private Sub BtnSelectDelete_Click(sender As Object, e As RouteEventArgs) Handles BtnSelectDelete.Click
        Dim Targets As List(Of String) = SelectedVersionKeys.Where(Function(K) PlayTimeRows.ContainsKey(K)).ToList()
        If Targets.Count = 0 Then Return
        If MyMsgBox($"确定删除这 {Targets.Count} 个版本的统计信息吗？版本本身不会被删除。", "删除统计信息", "删除", "取消", IsWarn:=True) <> 1 Then Return
        For Each VersionKey As String In Targets
            PlayTimeDeleteByKey(VersionKey)
        Next
        SelectedVersionKeys.Clear()
        RefreshStatistics(Rebuild:=True)
    End Sub

    Private Sub BtnSelectCancel_Click(sender As Object, e As RouteEventArgs) Handles BtnSelectCancel.Click
        SelectedVersionKeys.Clear()
        For Each Pair As KeyValuePair(Of String, MyListItem) In PlayTimeRows
            Pair.Value.Checked = False
        Next
        RefreshSelectBar()
    End Sub

#End Region

End Class
