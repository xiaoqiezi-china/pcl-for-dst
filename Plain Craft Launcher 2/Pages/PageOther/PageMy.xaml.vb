Imports System.Windows.Threading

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
    ''' 统计列表当前的行走项，键为版本路径。
    ''' </summary>
    Private ReadOnly PlayTimeRows As New Dictionary(Of String, MyListItem)
    ''' <summary>
    ''' 多选时保存被选中版本的路径。
    ''' </summary>
    Private ReadOnly SelectedPaths As New HashSet(Of String)

    ''' <summary>
    ''' 切换到指定分类：0 账号、1 统计。
    ''' </summary>
    Public Sub SetSection(Id As Integer)
        If PanAccount Is Nothing Then Return
        Dim Animate As Boolean = IsLoaded
        PanAccount.Visibility = If(Id = 0, Visibility.Visible, Visibility.Collapsed)
        PanStatistics.Visibility = If(Id = 1, Visibility.Visible, Visibility.Collapsed)
        '页面切换动画会把当时可见的卡片隐藏；这里还原显示状态，页面内切换时补上同样的进入动画
        ShowSectionCards(If(Id = 0, CType(PanAccount, Panel), CType(PanStatistics, Panel)), Animate)
        PanBack.ScrollToHome()
        If Id = 1 Then
            RefreshStatistics(Rebuild:=True)
        Else
            '离开统计页时结束多选
            SelectedPaths.Clear()
            RefreshSelectBar()
        End If
    End Sub

    ''' <summary>
    ''' 显示分类内的卡片。Animate 为 True 时使用与 PCL 页面切换一致的逐个进入动画。
    ''' </summary>
    Private Sub ShowSectionCards(Section As Panel, Animate As Boolean)
        If Section Is Nothing Then Return
        Dim AniList As New List(Of AniData)
        Dim Delay As Integer = 0
        For Each Child As UIElement In Section.Children
            Dim Card As FrameworkElement = TryCast(Child, FrameworkElement)
            If Card Is Nothing Then Continue For
            Card.IsHitTestVisible = True
            Card.RenderTransform = Nothing
            If Animate Then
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
        '头像不再用于更换皮肤，关掉误导性的悬浮提示
        ToolTipService.SetIsEnabled(SkinMs, False)
        '多选条用 PCL 自带的图标
        BtnSelectDelete.Logo = Logo.IconButtonDelete
        BtnSelectAll.Logo = Logo.IconButtonCheck
        BtnSelectCancel.Logo = Logo.IconButtonCross
        RefreshAccount()
        RefreshStatistics(Rebuild:=True)
        '统计信息实时刷新
        If PlayTimeTimer Is Nothing Then
            PlayTimeTimer = New DispatcherTimer With {.Interval = TimeSpan.FromSeconds(1)}
            AddHandler PlayTimeTimer.Tick, AddressOf PlayTimeTimer_Tick
        End If
        PlayTimeTimer.Start()
    End Sub

    Private Sub PageMy_Unloaded(sender As Object, e As RoutedEventArgs) Handles Me.Unloaded
        If PlayTimeTimer IsNot Nothing Then PlayTimeTimer.Stop()
    End Sub

    Private Sub PlayTimeTimer_Tick(sender As Object, e As EventArgs)
        '只在本分类可见时刷新，避免在账号页做无用功
        If PanStatistics.Visibility = Visibility.Visible Then RefreshStatistics(Rebuild:=False)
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
        '把还在旧格式里的记录迁移到总表
        PlayTimeImportAllLegacy()
        Dim Entries As List(Of ModPlayTime.PlayTimeEntry) = PlayTimeGetAll()
        Dim Total As TimeSpan = TimeSpan.Zero
        For Each Entry In Entries
            Total += Entry.TotalWithRunning
        Next
        LabTotalPlayTime.Text = PlayTimeFormat(Total)
        LabTotalPlayTimeHint.Text = $"已统计 {Entries.Count} 个版本"

        Dim StructureChanged As Boolean = PlayTimeRows.Count <> Entries.Count
        If Not StructureChanged Then
            For Each Entry In Entries
                If Not PlayTimeRows.ContainsKey(Entry.VersionPath) Then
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
                If PlayTimeRows.TryGetValue(Entry.VersionPath, Item) Then Item.Info = PlayTimeEntryInfo(Entry)
            Next
        End If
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
            Dim TargetPath As String = Entry.VersionPath
            Dim Item As New MyListItem With {
                .Type = MyListItem.CheckType.CheckBox,
                .Height = 42,
                .Logo = PlayTimeEntryLogo(Entry),
                .Title = Entry.Name,
                .Info = PlayTimeEntryInfo(Entry),
                .Checked = SelectedPaths.Contains(TargetPath)
            }
            If Entry.Deleted Then Item.Badge = "已删除"
            Dim BtnDelete As New MyIconButton With {
                .Logo = Logo.IconButtonDelete, .LogoScale = 0.9,
                .ToolTip = "删除该版本的统计信息"
            }
            AddHandler BtnDelete.Click, Sub()
                                            PlayTimeDelete(TargetPath)
                                            RefreshStatistics(Rebuild:=True)
                                        End Sub
            AddHandler Item.Changed, Sub(Sender As Object, E As RouteEventArgs)
                                         If Item.Checked Then
                                             SelectedPaths.Add(TargetPath)
                                         Else
                                             SelectedPaths.Remove(TargetPath)
                                         End If
                                         RefreshSelectBar()
                                     End Sub
            Item.Buttons = {BtnDelete}
            PlayTimeRows(TargetPath) = Item
            PanVersionPlayTime.Children.Add(Item)
        Next
        RefreshSelectBar()
    End Sub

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

#Region "多选"

    ''' <summary>
    ''' 刷新底部多选操作条。首次出现/消失时播放与 PCL 风格一致的补间动画。
    ''' </summary>
    Private Sub RefreshSelectBar()
        If CardSelect Is Nothing Then Return
        SelectedPaths.RemoveWhere(Function(P) Not PlayTimeRows.ContainsKey(P))
        Dim Count As Integer = SelectedPaths.Count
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
        Dim AllSelected As Boolean = PlayTimeRows.Count > 0 AndAlso PlayTimeRows.Keys.All(Function(P) SelectedPaths.Contains(P))
        SelectedPaths.Clear()
        If Not AllSelected Then
            For Each VersionPath As String In PlayTimeRows.Keys
                SelectedPaths.Add(VersionPath)
            Next
        End If
        '同步勾选状态
        For Each Pair As KeyValuePair(Of String, MyListItem) In PlayTimeRows
            Pair.Value.Checked = SelectedPaths.Contains(Pair.Key)
        Next
        RefreshSelectBar()
    End Sub

    Private Sub BtnSelectDelete_Click(sender As Object, e As RouteEventArgs) Handles BtnSelectDelete.Click
        Dim Targets As List(Of String) = SelectedPaths.Where(Function(P) PlayTimeRows.ContainsKey(P)).ToList()
        If Targets.Count = 0 Then Return
        If MyMsgBox($"确定删除这 {Targets.Count} 个版本的统计信息吗？版本本身不会被删除。", "删除统计信息", "删除", "取消", IsWarn:=True) <> 1 Then Return
        For Each VersionPath As String In Targets
            PlayTimeDelete(VersionPath)
        Next
        SelectedPaths.Clear()
        RefreshStatistics(Rebuild:=True)
    End Sub

    Private Sub BtnSelectCancel_Click(sender As Object, e As RouteEventArgs) Handles BtnSelectCancel.Click
        SelectedPaths.Clear()
        For Each Pair As KeyValuePair(Of String, MyListItem) In PlayTimeRows
            Pair.Value.Checked = False
        Next
        RefreshSelectBar()
    End Sub

#End Region

End Class
