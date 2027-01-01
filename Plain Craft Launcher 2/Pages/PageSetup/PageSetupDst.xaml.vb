''' <summary>
''' 设置 - 服务器与机器人。
''' <para>
''' 页面按「源状态」「云信息」「服务器设置」「本地数据」四块组织：
''' 预设与自定义二选一，选中预设后先看清它的地址与群号再使用。
''' </para>
''' </summary>
Public Class PageSetupDst

    Private Sub PageSetupDst_Loaded(sender As Object, e As RoutedEventArgs) Handles Me.Loaded
        PanBack.ScrollToHome()
        Static Reloaded As Boolean = False
        If Reloaded Then
            RefreshAll()
            Return
        End If
        Reloaded = True
        RefreshAll()
        RefreshPresetList()
        '配置好了预设服务器、但应用ID还是空的，说明上次切换预设之后没同步成功
        '（老版本压根不会同步）。进这一页就补一次，省得用户被正版登录的弹窗拦下来。
        If ModSecret.MsClientIdResolve() = "" AndAlso DstBot.ApiBase <> "" Then SyncPresetServiceAsync()
    End Sub

    Private Sub RefreshAll()
        '模式单选：预设 / 自定义，由 DstBot.UseCustom 决定
        AniControlEnabled += 1
        Try
            RadioDstCustom.Checked = DstBot.UseCustom
            RadioDstPreset.Checked = Not DstBot.UseCustom
            SwitchPlayTimeCloud.SetOn(ModPlayTime.PlayTimeCloudSyncEnabled, False)
        Finally
            AniControlEnabled -= 1
        End Try
        PanDstPreset.Visibility = If(DstBot.UseCustom, Visibility.Collapsed, Visibility.Visible)
        PanDstCustomInput.Visibility = If(DstBot.UseCustom, Visibility.Visible, Visibility.Collapsed)
        TextDstApi.Text = Settings.Get(Of String)("DstBotApiUrl")
        TextDstToken.Text = Settings.Get(Of String)("DstBotToken")
        RefreshSourceState()
        RefreshState()
        RefreshGroupList()
        RefreshCacheInfo()
        RefreshCloudDataState()
        '群列表拉完要顺带刷一次状态：StatusLast 是异步更新的，
        '只在页面加载时读一次的话，界面会一直停在加载那一刻的「未配置」
        DstBot.FetchGroups(OnDone:=AddressOf OnGroupsFetched)
    End Sub

    ''' <summary>群列表拉取结束后刷新状态与群号显示。</summary>
    Private Sub OnGroupsFetched()
        RefreshGroupList()
        RefreshState()
    End Sub

    '==== 源状态 ====

    ''' <summary>
    ''' 更新与预设分别走哪个源。
    ''' GitHub 是主源；Gitee 作为国内备用，地址配置后才会亮起。
    ''' </summary>
    Private Sub RefreshSourceState()
        If LabGithub Is Nothing Then Return
        'GitHub 恒为主源
        DotGithub.Fill = New SolidColorBrush(New MyColor(76, 175, 80))
        LabGithub.Text = "GitHub　已就绪，用于检查更新与拉取预设"
        'Gitee 目前没有配置地址，显示为未启用
        Dim GiteeReady As Boolean = ModPresetSource.GiteeUrl <> ""
        DotGitee.Fill = New SolidColorBrush(If(GiteeReady, New MyColor(76, 175, 80), New MyColor(158, 158, 158)))
        LabGitee.Text = If(GiteeReady, "Gitee　已就绪", "Gitee　未配置")
    End Sub

    '==== 云信息 ====

    Private Sub RefreshState()
        If LabDstStatus Is Nothing Then Return
        '常规模式只影响首页展示，不影响这里看服务状态：
        '用户要在这里配置服务器，隐藏掉这些反而没法判断连没连上
        Dim Offline As Boolean = DstBot.IsOffline
        LabCloudOffline.Visibility = If(Offline, Visibility.Visible, Visibility.Collapsed)
        '这句提示要写清楚「离线只是首页行为」，否则和下面的连接信息读起来自相矛盾
        LabCloudOffline.Text = "启动器处于常规模式，首页只显示本地内容；下面的连接状态仍然有效，配置好服务后取消勾选即可使用。"
        PanCloudOnline.Visibility = Visibility.Visible
        BtnDstTest.Visibility = Visibility.Visible
        BtnDstJoinGroup.Visibility = Visibility.Visible
        BtnDstQq.Visibility = Visibility.Visible
        LabDstGroup.Text = DstBot.GroupDisplay
        LabDstStatus.Text = DstBot.StatusText & If(DstBot.ErrLast = "", "", "（" & DstBot.ErrLast & "）")
        If DstBot.IsQqBound Then
            LabDstQq.Text = $"已绑定 QQ {DstBot.QqNumber}（key {DstBot.UserKeyMasked}）"
        Else
            LabDstQq.Text = "未绑定 QQ"
        End If
        BtnDstQq.Text = If(DstBot.IsQqBound, "解除绑定", "绑定 QQ")
        RefreshCloudDataState()
    End Sub

    '==== 服务器设置：预设 ====

    Private Const PresetTagPrefix As String = "preset:"

    ''' <param name="ForceRefresh">True 表示无视缓存重新拉取（「刷新」按钮）。</param>
    Private Sub RefreshPresetList(Optional ForceRefresh As Boolean = False)
        If CmbDstPreset Is Nothing Then Return
        LabDstPresetState.Text = "正在获取预设列表……"
        RunInThread(
        Sub()
            Dim Ok As Boolean = ModPresetSource.Fetch(ForceRefresh)
            If Not Ok Then ModPresetSource.LoadFromBackup()
            RunInUi(Sub() ApplyPresetList())
        End Sub)
    End Sub

    Private Sub ApplyPresetList()
        If CmbDstPreset Is Nothing Then Return
        AniControlEnabled += 1
        Try
            CmbDstPreset.Items.Clear()
            '编译期内置的预设排第一：发行版带了自己的服务器，用户开箱就该用它。
            '它的 id 固定为 BuiltinPresetId，地址来自 config.ini 里已释放的那份。
            If BuiltinPresetId <> "" Then
                CmbDstPreset.Items.Add(New MyComboBoxItem With {
                    .Content = "本地预设",
                    .Tag = PresetTagPrefix & BuiltinPresetId})
            End If
            '再放「不使用」：用户可能只想用自己的服务器，
            '不该被逼着从列表里选一个。它的 Tag 就是空 id。
            CmbDstPreset.Items.Add(New MyComboBoxItem With {.Content = "不使用预设", .Tag = PresetTagPrefix})
            For Each Item In ModPresetSource.Items
                '和内置预设同一个 id 的远程项跳过，否则下拉框里会出现两条一样的
                If BuiltinPresetId <> "" AndAlso Item.Id = BuiltinPresetId Then Continue For
                CmbDstPreset.Items.Add(New MyComboBoxItem With {
                    .Content = Item.Name,
                    .Tag = PresetTagPrefix & Item.Id})
            Next
            Dim CurrentId As String = ModConfigFile.Read(ModConfigFile.SectionCloud, "PresetId")
            If CurrentId = "" Then CurrentId = BuiltinPresetId
            Dim Target As MyComboBoxItem = Nothing
            For Each One As MyComboBoxItem In CmbDstPreset.Items
                If CStr(One.Tag) = PresetTagPrefix & CurrentId Then Target = One : Exit For
            Next
            '找不到就落到「不使用预设」那一项，不要默认替用户挑一个服务器
            If Target Is Nothing Then Target = CType(CmbDstPreset.Items(0), MyComboBoxItem)
            If Target IsNot Nothing Then CmbDstPreset.SelectedItem = Target
        Finally
            AniControlEnabled -= 1
        End Try
        LabDstPresetState.Text = ModPresetSource.LastStatus
        RefreshPresetInfo()
    End Sub

    ''' <summary>把当前选中预设的地址、群号、说明铺开，让用户点之前先看清。</summary>
    Private Sub RefreshPresetInfo()
        If LabDstPresetUrl Is Nothing Then Return
        Dim Picked As ModPresetSource.Preset = PickedPreset()
        If Picked Is Nothing Then
            '「不使用预设」是一种正常选择，不是出错。
            '列表明明拉到了还说「不可用」，会和上面那行「已获取 N 个预设」直接打架。
            LabDstPresetUrl.Text = "—"
            LabDstPresetQq.Text = "—"
            If ModPresetSource.Items.Count > 0 Then
                LabDstPresetNote.Text = "当前未使用预设。可在上方选一个，或切到「自定义」手动填写地址。"
            Else
                LabDstPresetNote.Text = "预设列表不可用，可切到「自定义」手动填写地址。"
            End If
            Return
        End If
        LabDstPresetUrl.Text = If(Picked.Api = "", "—", Picked.Api)
        LabDstPresetQq.Text = If(Picked.QqGroup = "", "—", Picked.QqGroup)
        LabDstPresetNote.Text = Picked.Note
    End Sub

    Private Function PickedPreset() As ModPresetSource.Preset
        If CmbDstPreset Is Nothing Then Return Nothing
        Dim Item = TryCast(CmbDstPreset.SelectedItem, MyComboBoxItem)
        If Item Is Nothing Then Return Nothing
        Dim Id As String = CStr(Item.Tag).Substring(PresetTagPrefix.Length)
        '「本地预设」不在远程列表里，它的地址来自编译期内置（已释放到 config.ini）
        If BuiltinPresetId <> "" AndAlso Id = BuiltinPresetId Then
            Return New ModPresetSource.Preset With {
                .Id = Id,
                .Name = "本地预设",
                .Api = DstBotPresetApi,
                .ApiKey = DstBotPresetToken,
                .QqGroup = BuiltinGroupId}
        End If
        Return ModPresetSource.FindById(Id)
    End Function

    Private Sub CmbDstPreset_SelectionChanged(sender As Object, e As SelectionChangedEventArgs) Handles CmbDstPreset.SelectionChanged
        If AniControlEnabled > 0 Then Return
        RefreshPresetInfo()
        Dim Picked As ModPresetSource.Preset = PickedPreset()
        '选了「不使用预设」：清掉预设带来的地址，转成自定义，让用户自己填
        If Picked Is Nothing Then
            ModConfigFile.Write(ModConfigFile.SectionCloud, "PresetId", "")
            ModConfigFile.Write(ModConfigFile.SectionCloud, "ApiBase", "")
            ModConfigFile.Write(ModConfigFile.SectionCloud, "ApiKey", "")
            ModConfigFile.Write(ModConfigFile.SectionCloud, "GroupId", "")
            DstBot.ApplyPreset("")
            AniControlEnabled += 1
            Try
                RadioDstCustom.Checked = True
                RadioDstPreset.Checked = False
                PanDstPreset.Visibility = Visibility.Collapsed
                PanDstCustomInput.Visibility = Visibility.Visible
            Finally
                AniControlEnabled -= 1
            End Try
            Settings.Set("DstBotUseCustom", True)
            DstBot.NotifyServiceChanged()
            RefreshState()
            RefreshGroupList()
            Hint("已停用预设，请自行填写服务器地址", HintType.Blue)
            Return
        End If
        ModConfigFile.Write(ModConfigFile.SectionCloud, "PresetId", Picked.Id)
        ModConfigFile.Write(ModConfigFile.SectionCloud, "ApiBase", Picked.Api)
        Dim WasOffline As Boolean = DstBot.IsOffline
        DstBot.ApplyPreset(Picked.Api, Picked.ApiKey)
        RefreshState()
        Hint($"已切换到「{Picked.Name}」", HintType.Blue)
        '换完预设立刻连一次并同步凭据，不等下次启动
        SyncPresetServiceAsync()
        '选了预设说明用户想用云服务：若当前处于常规模式，自动关闭并尝试上线
        If WasOffline Then GoOnlineAfterPreset()
    End Sub

    ''' <summary>选择预设后自动关闭常规模式并尝试上线。</summary>
    Private Sub GoOnlineAfterPreset()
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
                RefreshState()
                If FrmLaunchLeft IsNot Nothing Then FrmLaunchLeft.RefreshDependentViewsAfterModeChange()
            End Sub)
        End Sub)
    End Sub

    ''' <summary>
    ''' 切换预设之后要做的事：连一次预设服务器，把应用ID同步下来，再把连接状态刷出来。
    ''' <para>
    ''' 以前这几件事都只在启动时做一次。用户启动之后才换预设的话，
    ''' 既拿不到 ClientId（正版登录会提示缺少应用ID），状态也一直停在「未配置」。
    ''' 常规模式只决定首页显不显示云端内容，不影响这里真的去连。
    ''' </para>
    ''' </summary>
    Private Sub SyncPresetServiceAsync()
        '1) 与应用ID一起下发的还有 CurseForge Key，两者都写进 config.ini
        RunInThread(
        Sub()
            If DstUpdate.SyncCredentials() Then
                RunInUi(Sub() Hint("已同步应用ID与 API Key", HintType.Green))
            End If
        End Sub)
        '2) 真正连一次：FetchGroups 成功会把状态置成「已连接」，失败是「连接失败」，
        '   两种都比停在「未配置」更能说明问题
        DstBot.FetchGroups(Force:=True, OnDone:=AddressOf OnGroupsFetched)
    End Sub

    Private Sub BtnDstPresetRefresh_Click(sender As Object, e As EventArgs) Handles BtnDstPresetRefresh.Click
        '手动刷新必须无视缓存，否则用户点了「刷新」还是看到旧列表，会以为按钮没反应
        RefreshPresetList(ForceRefresh:=True)
    End Sub

    '==== 服务器设置：模式切换 ====

    Private Sub RadioDstPreset_Change(sender As Object, e As RouteEventArgs) Handles RadioDstPreset.Changed
        If AniControlEnabled > 0 OrElse Not RadioDstPreset.Checked Then Return
        PanDstPreset.Visibility = Visibility.Visible
        PanDstCustomInput.Visibility = Visibility.Collapsed
        Settings.Set("DstBotUseCustom", False)
        '切回预设时把地址恢复成当前选中的那个
        Dim Picked As ModPresetSource.Preset = PickedPreset()
        If Picked IsNot Nothing Then
            ModConfigFile.Write(ModConfigFile.SectionCloud, "ApiBase", Picked.Api)
            DstBot.ApplyPreset(Picked.Api, Picked.ApiKey)
        Else
            DstBot.NotifyServiceChanged()
        End If
        RefreshState()
    End Sub

    Private Sub RadioDstCustom_Change(sender As Object, e As RouteEventArgs) Handles RadioDstCustom.Changed
        If AniControlEnabled > 0 OrElse Not RadioDstCustom.Checked Then Return
        PanDstPreset.Visibility = Visibility.Collapsed
        PanDstCustomInput.Visibility = Visibility.Visible
        Settings.Set("DstBotUseCustom", True)
        DstBot.NotifyServiceChanged()
        RefreshGroupList()
        RefreshState()
    End Sub

    Private Sub BtnDstSave_Click(sender As Object, e As EventArgs) Handles BtnDstSave.Click
        Dim Api As String = TextDstApi.Text.Trim()
        Dim ApiToken As String = TextDstToken.Text.Trim()
        If Api = "" OrElse ApiToken = "" Then
            Hint("自定义服务需要填写 API 地址与令牌", HintType.Red)
            Return
        End If
        If Not Api.StartsWithF("http") Then
            Hint("API 地址要以 http:// 或 https:// 开头", HintType.Red)
            Return
        End If
        DstBot.ApplyCustomService(Api, ApiToken)
        LabDstSaveTip.Text = "已保存，正在重新连接……"
        RefreshState()
        DstBot.FetchGroups(Force:=True, OnDone:=AddressOf RefreshGroupList)
    End Sub

    Private Sub BtnDstTest_Click(sender As Object, e As EventArgs) Handles BtnDstTest.Click
        DstBot.TestConnect()
        RefreshState()
    End Sub

    Private Sub BtnDstJoinGroup_Click(sender As Object, e As EventArgs) Handles BtnDstJoinGroup.Click
        DstBot.JoinGroup()
    End Sub

    Private Sub BtnDstQq_Click(sender As Object, e As EventArgs) Handles BtnDstQq.Click
        If DstBot.IsQqBound Then
            BtnDstQq.Text = "正在解绑……"
            DstBot.UnbindQq(Sub() RefreshState())
        Else
            BtnDstQq.Text = "等待确认……"
            DstBot.ShowBindDialog(AddressOf RefreshState)
        End If
    End Sub

    ''==== 群列表 ====

    Private Sub BtnDstGroupRefresh_Click(sender As Object, e As EventArgs) Handles BtnDstGroupRefresh.Click
        DstBot.FetchGroups(Force:=True, OnDone:=AddressOf RefreshGroupList)
    End Sub

    Private Sub RefreshGroupList()
        If PanDstGroups Is Nothing Then Return
        Dim List As List(Of DstGroup)
        SyncLock DstBot.Groups
            List = DstBot.Groups.ToList()
        End SyncLock
        '离线模式也照样显示群列：只要配了服务就有意义
        PanDstGroupsArea.Visibility = If(DstBot.HasService, Visibility.Visible, Visibility.Collapsed)
        If List.Count = 0 Then
            LabDstGroupTip.Text = If(DstBot.ErrLast = "", "还没有获取到群列表，点右侧刷新", "获取失败：" & DstBot.ErrLast)
        Else
            LabDstGroupTip.Text = $"机器人共在 {List.Count} 个群，选一个作为启动器使用的群"
        End If
        PanDstGroups.Children.Clear()
        For Each Item In List
            PanDstGroups.Children.Add(BuildGroupRow(Item, Item.GroupId = DstBot.GroupNo))
        Next
        Dim Sel As DstGroup = DstBot.SelectedGroup
        If Sel Is Nothing Then
            LabDstGroupInfo.Text = ""
            LabDstGroupReport.Text = ""
        Else
            LabDstGroupInfo.Text = If(Sel.GroupInfo = "", "暂无简介", "简介：" & Sel.GroupInfo)
            Dim Latest As DstReport = Sel.LatestReport
            If Latest Is Nothing OrElse String.IsNullOrWhiteSpace(Latest.Content) Then
                LabDstGroupReport.Text = "暂无公告"
            Else
                Dim Text As String = Latest.Content
                If Text.Length > 120 Then Text = Text.Substring(0, 120) & "……"
                LabDstGroupReport.Text = $"最新公告（共 {Sel.ReportCount} 条）：{Text}"
            End If
        End If
    End Sub

    Private Function BuildGroupRow(Item As DstGroup, IsSelected As Boolean) As FrameworkElement
        Dim Row As New Border With {
            .Margin = New Thickness(0, 0, 0, 6),
            .Padding = New Thickness(12, 8, 12, 8),
            .CornerRadius = New CornerRadius(6),
            .Cursor = Cursors.Hand,
            .Tag = Item.GroupId,
            .Background = New SolidColorBrush(If(IsSelected, Color2, BackColorSub))
        }
        Dim G As New Grid
        G.ColumnDefinitions.Add(New ColumnDefinition With {.Width = New GridLength(1, GridUnitType.Star)})
        G.ColumnDefinitions.Add(New ColumnDefinition With {.Width = GridLength.Auto})
        '选中行底色变深，标题也必须跟着换成浅色，否则深底深字看不清
        Dim Title As New TextBlock With {
            .Text = Item.GroupName, .FontSize = 13.5, .FontWeight = FontWeights.Bold,
            .VerticalAlignment = VerticalAlignment.Center, .TextTrimming = TextTrimming.CharacterEllipsis,
            .Foreground = New SolidColorBrush(If(IsSelected, New MyColor(255, 255, 255), TextColorMain))
        }
        G.Children.Add(Title)
        Dim Id As New TextBlock With {
            .Text = If(IsSelected, "使用中 · ", "") & Item.GroupId, .FontSize = 12,
            .VerticalAlignment = VerticalAlignment.Center,
            .Foreground = New SolidColorBrush(If(IsSelected, New MyColor(255, 255, 255), TextColorSub))
        }
        Grid.SetColumn(Id, 1)
        G.Children.Add(Id)
        Row.Child = G
        AddHandler Row.MouseLeftButtonUp,
            Sub(sender As Object, e As MouseButtonEventArgs)
                Dim Id2 As String = CType(sender, Border).Tag.ToString()
                If Id2 = DstBot.GroupNo Then Return
                Dim PickedName As String = ""
                SyncLock DstBot.Groups
                    Dim Hit = DstBot.Groups.FirstOrDefault(Function(Grp) Grp.GroupId = Id2)
                    If Hit IsNot Nothing Then PickedName = Hit.GroupName
                End SyncLock
                DstBot.SetGroup(Id2, PickedName)
                SyncLock DstBot.ServerList
                    DstBot.ServerList.Clear()
                End SyncLock
                DstBot.UpdatedAt = Date.MinValue
                Hint("已切换群：" & DstBot.GroupDisplay, HintType.Green)
                RefreshGroupList()
                RefreshState()
                If FrmLaunchLeft IsNot Nothing Then FrmLaunchLeft.RefreshGroupDependentViews()
            End Sub
        Return Row
    End Function

    '==== 本地数据 ====

    Private Sub RefreshCacheInfo()
        If LabCacheInfo Is Nothing Then Return
        Dim Size As Long = DstBot.ChatCacheSize()
        Dim Groups As Integer = DstBot.ChatCacheGroupCount()
        Dim AvatarSize As Long = DstBot.AvatarCacheSize()
        Dim PlayTimeSize As Long = ModPlayTime.PlayTimeDataSize()
        LabCacheInfo.Text = $"聊天记录：{Groups} 个群，{FormatSize(Size)}　·　头像缓存：{FormatSize(AvatarSize)}　·　游戏时长统计：{FormatSize(PlayTimeSize)}"
    End Sub

    Private Function FormatSize(Bytes As Long) As String
        If Bytes < 1024 Then Return Bytes & " B"
        If Bytes < 1024 * 1024 Then Return (Bytes / 1024).ToString("F1") & " KB"
        Return (Bytes / 1024 / 1024).ToString("F2") & " MB"
    End Function

    Private Sub BtnCacheClear_Click(sender As Object, e As EventArgs) Handles BtnCacheClear.Click
        If DstBot.ChatCacheGroupCount() = 0 AndAlso DstBot.AvatarCacheSize() = 0 Then
            Hint("没有可清理的缓存", HintType.Blue)
            Return
        End If
        If MyMsgBox("确定清空聊天记录与头像缓存吗？清理后需要重新从服务器拉取。", "清理缓存", "清理", "取消", IsWarn:=True) <> 1 Then Return
        '删除在后台进行，两处都清完之后再刷新占用大小
        DstBot.ClearChatCache(ShowHint:=False,
            OnDone:=Sub()
                        DstBot.ClearAvatarCache(OnDone:=Sub() RefreshCacheInfo())
                    End Sub)
    End Sub

    '==== 云端数据 ====

    Private Sub RefreshCloudDataState()
        If LabCloudDataTip Is Nothing OrElse SwitchPlayTimeCloud Is Nothing OrElse BtnPlayTimePull Is Nothing Then Return
        Dim Enabled As Boolean = ModPlayTime.PlayTimeCloudSyncEnabled
        If Not Enabled Then
            LabCloudDataTip.Text = "自动同步已关闭：游戏时长只会保存在本地。"
        ElseIf DstBot.IsOffline Then
            LabCloudDataTip.Text = "当前处于常规模式，自动同步已暂停；退出常规模式后会继续。"
        ElseIf Not DstBot.IsQqBound Then
            LabCloudDataTip.Text = "已开启自动同步，绑定 QQ 后才会把游戏时长上传到个人云端。"
        Else
            LabCloudDataTip.Text = "自动同步已开启；上传状态可在「我的 → 统计」查看，最近同步情况会自动刷新。"
        End If
        Dim CanPull As Boolean = Not DstBot.IsOffline AndAlso DstBot.HasService AndAlso DstBot.IsQqBound
        BtnPlayTimePull.IsEnabled = CanPull
        BtnPlayTimePull.ToolTip = If(CanPull, "从云端 mcPlayTime 拉取并覆盖本地游戏时长统计",
                                              "需要在线、配置服务器并绑定 QQ 后才能拉取")
    End Sub

    Private Sub SwitchPlayTimeCloud_Changed(sender As Object, user As Boolean) Handles SwitchPlayTimeCloud.Changed
        If Not user Then Return
        ModPlayTime.PlayTimeCloudSyncEnabled = SwitchPlayTimeCloud.IsOn
        If SwitchPlayTimeCloud.IsOn Then
            ModPlayTime.PlayTimeRequestCloudSync()
            Hint("已开启游戏时长云同步", HintType.Green, False)
        Else
            Hint("已关闭游戏时长云同步，仅保存在本地", HintType.Blue, False)
        End If
        RefreshCloudDataState()
        If FrmMy IsNot Nothing Then FrmMy.RefreshPlayTimeCloudStatus()
    End Sub

    Private Sub BtnPlayTimeClear_Click(sender As Object, e As EventArgs) Handles BtnPlayTimeClear.Click
        Dim CanClearCloud As Boolean = ModPlayTime.PlayTimeCloudSyncEnabled AndAlso
                                       Not DstBot.IsOffline AndAlso DstBot.HasService AndAlso DstBot.IsQqBound
        If ModPlayTime.PlayTimeDataSize() = 0 AndAlso Not CanClearCloud Then
            Hint("没有可清空的游戏时长统计", HintType.Blue)
            Return
        End If
        Dim CloudHint As String = If(CanClearCloud,
                                     vbCrLf & "同步已开启：云端 mcPlayTime 也会被强制清空。",
                                     vbCrLf & "当前不会改动云端数据。")
        If MyMsgBox("确定清空全部游戏时长统计吗？清空后无法恢复。" & CloudHint & vbCrLf &
                    "正在游玩的这一局不会中断，退出后仍会照常记录。",
                    "清空游戏时长", "清空", "取消", IsWarn:=True) <> 1 Then Return
        ModPlayTime.PlayTimeClearAll(ClearCloud:=CanClearCloud)
        RefreshCacheInfo()
        RefreshCloudDataState()
        If FrmMy IsNot Nothing Then FrmMy.RefreshStatisticsAfterCloudChange()
        Hint("已清空游戏时长统计", HintType.Green)
    End Sub

    Private Sub BtnFavoriteClear_Click(sender As Object, e As EventArgs) Handles BtnFavoriteClear.Click
        Dim Count As Integer = ModFavorite.TotalCount()
        Dim GroupCount As Integer = ModFavorite.TotalGroupCount()
        If ModFavorite.LoadErrorMessage <> "" Then
            Hint("读取本地收藏失败：" & ModFavorite.LoadErrorMessage, HintType.Red)
            Return
        End If
        Dim ClearCloud As Boolean = ModFavorite.SyncToCloud AndAlso Not DstBot.IsOffline AndAlso
                                    DstBot.HasService AndAlso DstBot.IsQqBound
        If Count = 0 AndAlso GroupCount = 0 AndAlso Not ClearCloud Then
            Hint("没有可清空的收藏夹数据", HintType.Blue)
            Return
        End If
        Dim CloudHint As String = If(ClearCloud,
                                     vbCrLf & "收藏夹云同步已开启：云端收藏夹也会被清空。",
                                     vbCrLf & "当前只清空本地收藏夹。")
        Dim GroupHint As String = If(GroupCount > 0, $"（含 {GroupCount} 个收藏分组）", "")
        If MyMsgBox($"确定清空全部 {Count} 条收藏夹数据{GroupHint}吗？清空后无法恢复。{CloudHint}",
                    "清空收藏夹", "清空", "取消", IsWarn:=True) <> 1 Then Return
        If Not ModFavorite.TryClearAll(PushCloud:=ClearCloud) Then
            Hint("清空收藏夹失败，本地原有数据已保留", HintType.Red)
            Return
        End If
        Hint(If(ClearCloud, "已清空本地收藏夹，正在同步清空云端", "已清空本地收藏夹"), HintType.Green)
    End Sub

    Private Sub BtnPlayTimePull_Click(sender As Object, e As EventArgs) Handles BtnPlayTimePull.Click
        If Not BtnPlayTimePull.IsEnabled Then Return
        If MyMsgBox("确定从云端同步游戏时长数据吗？" & vbCrLf & vbCrLf &
                    "将用云端 mcPlayTime 覆盖本地各版本的时长统计；若云端尚无数据则不会修改本地。",
                    "从云端同步", "拉取", "取消", IsWarn:=True) <> 1 Then Return
        BtnPlayTimePull.IsEnabled = False
        LabCloudDataTip.Text = "正在从云端读取游戏时长数据……"
        RunInThread(
        Sub()
            Dim Err As String = ModPlayTime.PlayTimePullFromCloud()
            RunInUi(
            Sub()
                RefreshCacheInfo()
                RefreshCloudDataState()
                If FrmMy IsNot Nothing Then FrmMy.RefreshStatisticsAfterCloudChange()
                If Err Is Nothing Then
                    Hint("已从云端恢复累计时长；每日历史保留本地可确认的部分", HintType.Green)
                Else
                    Hint("同步失败：" & Err, HintType.Red)
                End If
            End Sub)
        End Sub)
    End Sub

    Private Sub BtnCacheFolder_Click(sender As Object, e As EventArgs) Handles BtnCacheFolder.Click
        Try
            DirectoryUtils.Create(DstBot.ChatCacheFolder)
            OpenExplorer(DstBot.ChatCacheFolder)
        Catch ex As Exception
            Hint("打开目录失败：" & ex.Message, HintType.Red)
        End Try
    End Sub

    Private Sub BtnAppDataFolder_Click(sender As Object, e As EventArgs) Handles BtnAppDataFolder.Click
        Try
            DirectoryUtils.Create(ModPlayTime.PlayTimeDataFolderPath())
            OpenExplorer(ModPlayTime.PlayTimeDataFolderPath())
        Catch ex As Exception
            Hint("打开目录失败：" & ex.Message, HintType.Red)
        End Try
    End Sub

    '==== 启动器更新 ====

    Private Sub BtnCheckUpdate_Click(sender As Object, e As EventArgs) Handles BtnCheckUpdate.Click
        If BtnCheckUpdate.IsEnabled = False Then Return
        BtnCheckUpdate.IsEnabled = False
        LabUpdateState.Text = "检查中……"
        DstUpdate.CheckLauncherUpdate(
        Sub(Info)
            BtnCheckUpdate.IsEnabled = True
            If Info.Err <> "" Then
                LabUpdateState.Text = "检查失败：" & Info.Err
                Return
            End If
            If Not Info.HasNew Then
                LabUpdateState.Text = $"已是最新（{VersionReleaseName}）"
                Return
            End If
            LabUpdateState.Text = $"发现新版本 {Info.RemoteVersion}"
            If MyMsgBox($"当前版本：{VersionDisplay}" & vbCrLf &
                        $"服务器版本：{Info.RemoteVersion}" & vbCrLf & vbCrLf &
                        If(Info.Announce = "", "（服务器未提供更新说明）", Info.Announce),
                        "发现新版本", "下载并安装", "稍后再说") = 1 Then
                DstUpdate.DownloadLauncherUpdate(Info.RemoteVersion)
            End If
        End Sub)
    End Sub

End Class
