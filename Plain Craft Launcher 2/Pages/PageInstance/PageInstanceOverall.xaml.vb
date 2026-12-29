Imports System.Windows.Threading

Public Class PageInstanceOverall

    Private IsLoad As Boolean = False
    Private PlayTimeTimer As DispatcherTimer
    Private Sub PageSetupLaunch_Loaded(sender As Object, e As RoutedEventArgs) Handles Me.Loaded
        PageSetupUI.HiddenRefresh()

        '重复加载部分
        PanBack.ScrollToHome()

        '更新设置
        Reload()

        '游玩时长实时刷新
        If PlayTimeTimer Is Nothing Then
            PlayTimeTimer = New DispatcherTimer With {.Interval = TimeSpan.FromSeconds(1)}
            AddHandler PlayTimeTimer.Tick, AddressOf PlayTimeTimer_Tick
        End If
        PlayTimeTimer.Start()

        '非重复加载部分
        If IsLoad Then Return
        IsLoad = True
        PanDisplay.TriggerForceResize()

    End Sub

    Private Sub PageInstanceOverall_Unloaded(sender As Object, e As RoutedEventArgs) Handles Me.Unloaded
        If PlayTimeTimer IsNot Nothing Then PlayTimeTimer.Stop()
    End Sub

    Private Sub PlayTimeTimer_Tick(sender As Object, e As EventArgs)
        RefreshPlayTime()
    End Sub

    Public InstanceHeaderItem As MyListItem
    ''' <summary>
    ''' 确保当前页面上的信息已正确显示。
    ''' </summary>
    Private Sub Reload()
        AniControlEnabled += 1

        '刷新设置项目
        ComboDisplayType.SelectedIndex = ReadIni(PageInstanceLeft.Instance.PathVersion & "PCL\Setup.ini", "DisplayType", McInstanceCardType.Auto)
        BtnDisplayStar.Text = If(PageInstanceLeft.Instance.IsStar, "从收藏夹中移除", "加入收藏夹")
        BtnFolderMods.Visibility = If(PageInstanceLeft.Instance.Modable, Visibility.Visible, Visibility.Collapsed)
        '刷新版本显示
        PanDisplayItem.Children.Clear()
        InstanceHeaderItem = PageInstanceLeft.Instance.ToListItem().Init()
        InstanceHeaderItem.IsHitTestVisible = False
        PanDisplayItem.Children.Add(InstanceHeaderItem)
        RefreshHeaderContextMenu()
        FrmMain.PageNameRefresh()
        '刷新版本图标
        ComboDisplayLogo.SelectedIndex = 0
        Dim Logo As String = ReadIni(PageInstanceLeft.Instance.PathVersion & "PCL\Setup.ini", "Logo", "")
        Dim LogoCustom As Boolean = ReadIni(PageInstanceLeft.Instance.PathVersion & "PCL\Setup.ini", "LogoCustom", "False")
        If LogoCustom Then
            For Each Selection As MyComboBoxItem In ComboDisplayLogo.Items
                If Selection.Tag = Logo OrElse (Selection.Tag = "PCL\Logo.png" AndAlso Logo.EndsWithF("PCL\Logo.png")) Then
                    ComboDisplayLogo.SelectedItem = Selection
                    Exit For
                End If
            Next
        End If

        '刷新游玩时长
        RefreshPlayTime()

        AniControlEnabled -= 1
    End Sub

    ''' <summary>版本标题只提供右键菜单，不恢复整行的点击行为。</summary>
    Private Sub RefreshHeaderContextMenu()
        If InstanceHeaderContextTarget Is Nothing OrElse PageInstanceLeft.Instance Is Nothing Then Return
        Dim IsShown As Boolean = IsGtnhRuntime(PageInstanceLeft.Instance.JsonObject)
        Dim Menu As New ContextMenu With {.FontSize = 12}
        Dim Toggle As New MyMenuItem With {
            .Header = If(IsShown, "移除 GTNH 标识", "添加 GTNH 标识"),
            .ToolTip = "直接修改版本 JSON 中的 dpclGtnhProfile 判定字段。"
        }
        AddHandler Toggle.Click, AddressOf ToggleGtnhBadge
        Menu.Items.Add(Toggle)
        InstanceHeaderContextTarget.ContextMenu = Menu
    End Sub

    Private Sub InstanceHeaderContextTarget_PreviewMouseRightButtonUp(sender As Object, e As MouseButtonEventArgs)
        RefreshHeaderContextMenu()
        Dim Menu As ContextMenu = InstanceHeaderContextTarget.ContextMenu
        If Menu Is Nothing Then Return
        e.Handled = True
        Menu.PlacementTarget = InstanceHeaderContextTarget
        Menu.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint
        Menu.IsOpen = True
    End Sub

    ''' <summary>直接修改当前版本 JSON 的 GTNH 判定字段，并同步刷新页首与版本列表。</summary>
    Private Sub ToggleGtnhBadge(sender As Object, e As RoutedEventArgs)
        Try
            Dim Instance As McInstance = PageInstanceLeft.Instance
            If Instance Is Nothing Then Return
            Dim EnableMarker As Boolean = Not IsGtnhRuntime(Instance.JsonObject)
            Instance.SetGtnhRuntimeMarker(EnableMarker)
            PageInstanceLeft.Instance = New McInstance(Instance.Name).Load()
            PlayTimeResolveLegacyGtnhTypes()
            If FrmMy IsNot Nothing Then
                FrmMy.InvalidateGtnhProgressCache()
                FrmMy.RefreshStatisticsAfterCloudChange()
            End If
            Reload()
            LoaderFolderRun(McInstanceListLoader, McFolderSelected, LoaderFolderRunType.ForceRun, MaxDepth:=1, ExtraPath:="versions\")
            Hint(If(EnableMarker, "已添加 GTNH 标识", "已移除 GTNH 标识"), HintType.Green, False)
        Catch ex As Exception
            Logger.Error(ex, "切换 GTNH 标识失败", LogBehavior.Alert)
        End Try
    End Sub

#Region "卡片：游玩时长"

    ''' <summary>
    ''' 刷新右上角的游玩时长显示。
    ''' </summary>
    Private Sub RefreshPlayTime()
        If PageInstanceLeft.Instance Is Nothing Then Return
        Dim Summary As ModPlayTime.PlayTimeSummary = PlayTimeGetSummary(PageInstanceLeft.Instance.PathVersion)
        '累计时长把当前正在进行的一局也算进去
        Dim DisplayTotal As TimeSpan = Summary.Total + If(Summary.HasRunning, Summary.Running, TimeSpan.Zero)
        If Summary.HasRunning Then
            LabPlayTimeTotal.Text = "本次已玩 " & PlayTimeFormat(Summary.Running)
            LabPlayTimeDetail.Text = "累计 " & PlayTimeFormat(DisplayTotal)
        ElseIf Summary.LaunchCount > 0 Then
            LabPlayTimeTotal.Text = "上次 " & PlayTimeFormat(Summary.Last)
            LabPlayTimeDetail.Text = "累计 " & PlayTimeFormat(DisplayTotal) & " · 共 " & Summary.LaunchCount & " 次"
        Else
            LabPlayTimeTotal.Text = "暂无游玩记录"
            LabPlayTimeDetail.Text = ""
        End If
        Dim TipLines As New List(Of String) From {
            $"累计游玩：{PlayTimeFormat(DisplayTotal)}",
            $"启动次数：{Summary.LaunchCount} 次"
        }
        If Summary.LaunchCount > 0 Then TipLines.Add($"上次游玩：{PlayTimeFormat(Summary.Last)}")
        If Summary.HasRunning Then TipLines.Add($"本次已进行：{PlayTimeFormat(Summary.Running)}")
        Dim NewTip As String = String.Join(vbCrLf, TipLines)
        If CStr(PanPlayTime.ToolTip) <> NewTip Then PanPlayTime.ToolTip = NewTip
    End Sub

#End Region

#Region "卡片：个性化"

    '版本分类
    Private Sub ComboDisplayType_SelectionChanged(sender As Object, e As SelectionChangedEventArgs) Handles ComboDisplayType.SelectionChanged
        If Not (IsLoad AndAlso AniControlEnabled = 0) Then Return
        If ComboDisplayType.SelectedIndex <> 1 Then
            '改为不隐藏
            Try
                '若设置分类为可安装 Mod，则显示正常的 Mod 管理页面
                WriteIni(PageInstanceLeft.Instance.PathVersion & "PCL\Setup.ini", "DisplayType", ComboDisplayType.SelectedIndex)
                PageInstanceLeft.Instance.DisplayType = ReadIni(PageInstanceLeft.Instance.PathVersion & "PCL\Setup.ini", "DisplayType", McInstanceCardType.Auto)
                FrmInstanceLeft.RefreshModDisabled()

                WriteIni(McFolderSelected & "PCL.ini", "InstanceCache", "") '要求刷新缓存
                LoaderFolderRun(McInstanceListLoader, McFolderSelected, LoaderFolderRunType.ForceRun, MaxDepth:=1, ExtraPath:="versions\")
            Catch ex As Exception
                Logger.Error(ex, $"修改版本分类失败（{PageInstanceLeft.Instance.Name}）")
            End Try
            Reload() '更新 “打开 Mod 文件夹” 按钮
        Else
            '改为隐藏
            Try
                If Not Settings.Get(Of Boolean)("HintHide") Then
                    If MyMsgBox("确认要从版本列表中隐藏该版本吗？隐藏该版本后，它将不再出现于 DPCL 显示的版本列表中。" & vbCrLf & "此后，在版本列表页面按下 F11 才可以查看被隐藏的版本。", "隐藏版本提示",, "取消") <> 1 Then
                        ComboDisplayType.SelectedIndex = 0
                        Return
                    End If
                    Settings.Set("HintHide", True)
                End If
                WriteIni(PageInstanceLeft.Instance.PathVersion & "PCL\Setup.ini", "DisplayType", McInstanceCardType.Hidden)
                WriteIni(McFolderSelected & "PCL.ini", "InstanceCache", "") '要求刷新缓存
                LoaderFolderRun(McInstanceListLoader, McFolderSelected, LoaderFolderRunType.ForceRun, MaxDepth:=1, ExtraPath:="versions\")
            Catch ex As Exception
                Logger.Error(ex, $"隐藏版本 {PageInstanceLeft.Instance.Name} 失败")
            End Try
        End If
    End Sub

    '更改描述
    Private Sub BtnDisplayDesc_Click(sender As Object, e As EventArgs) Handles BtnDisplayDesc.Click
        Try
            Dim OldInfo As String = ReadIni(PageInstanceLeft.Instance.PathVersion & "PCL\Setup.ini", "CustomInfo")
            Dim NewInfo As String = MyMsgBoxInput("更改描述", "修改版本的描述文本，留空则使用 DPCL 的默认描述。", OldInfo, New ObjectModel.Collection(Of Validate), "默认描述")
            If NewInfo IsNot Nothing AndAlso OldInfo <> NewInfo Then WriteIni(PageInstanceLeft.Instance.PathVersion & "PCL\Setup.ini", "CustomInfo", NewInfo)
            PageInstanceLeft.Instance = New McInstance(PageInstanceLeft.Instance.Name).Load()
            Reload()
            LoaderFolderRun(McInstanceListLoader, McFolderSelected, LoaderFolderRunType.ForceRun, MaxDepth:=1, ExtraPath:="versions\")
        Catch ex As Exception
            Logger.Error(ex, $"版本 {PageInstanceLeft.Instance.Name} 描述更改失败", LogBehavior.Alert)
        End Try
    End Sub

    '重命名版本
    Private Sub BtnDisplayRename_Click(sender As Object, e As EventArgs) Handles BtnDisplayRename.Click
        Try
            If McInstanceLock.IsLocked(PageInstanceLeft.Instance) Then
                Hint("该版本正在被修改，请稍后再重命名！", HintType.Red)
                Return
            End If
            '确认输入的新名称
            Dim OldName As String = PageInstanceLeft.Instance.Name
            '修改此部分的同时修改快速安装的版本名检测*
            Dim NewName As String = MyMsgBoxInput("重命名版本", "", OldName, New ObjectModel.Collection(Of Validate) From {
                New ValidateFolderName(McFolderSelected & "versions", IgnoreList:=New List(Of String) From {OldName})
            })
            If String.IsNullOrWhiteSpace(NewName) Then Return
            Dim NewInstance = PageInstanceLeft.Instance.Rename(NewName)
            '刷新与提示
            Hint("重命名成功！", HintType.Green)
            PageInstanceLeft.Instance = NewInstance
            If Not IsNothing(McInstanceSelected) AndAlso McInstanceSelected.Equals(PageInstanceLeft.Instance) Then WriteIni(McFolderSelected & "PCL.ini", "Version", NewName)
            Reload()
            LoaderFolderRun(McInstanceListLoader, McFolderSelected, LoaderFolderRunType.ForceRun, MaxDepth:=1, ExtraPath:="versions\")
        Catch ex As Exception
            Logger.Error(ex, "重命名版本失败", LogBehavior.Alert)
        End Try
    End Sub

    '版本图标
    Private Sub ComboDisplayLogo_SelectionChanged() Handles ItemDisplayLogoCustom.PreviewMouseLeftButtonUp, ComboDisplayLogo.SelectionChanged
        If Not (IsLoad AndAlso AniControlEnabled = 0) Then Return
        '选择 自定义 时修改图片
        Try
            If ComboDisplayLogo.SelectedItem Is ItemDisplayLogoCustom Then
                Dim FileName As String = Dialogs.SelectFile("选择图片", False, filter:={({"png", "jpeg", "jpg", "gif", "webp"}, "常用图片文件")}).FirstOrDefault()
                If String.IsNullOrEmpty(FileName) Then
                    Reload() '还原选项
                    Return
                End If
                FileUtils.Copy(FileName, PageInstanceLeft.Instance.PathVersion & "PCL\Logo.png")
            Else
                FileUtils.Delete(PageInstanceLeft.Instance.PathVersion & "PCL\Logo.png")
            End If
        Catch ex As Exception
            Logger.Error(ex, $"更改自定义版本图标失败（{PageInstanceLeft.Instance.Name}）")
        End Try
        '进行更改
        Try
            Dim NewLogo As String = ComboDisplayLogo.SelectedItem.Tag
            WriteIni(PageInstanceLeft.Instance.PathVersion & "PCL\Setup.ini", "Logo", NewLogo)
            WriteIni(PageInstanceLeft.Instance.PathVersion & "PCL\Setup.ini", "LogoCustom", Not NewLogo = "")
            '刷新显示
            PageInstanceLeft.Instance = New McInstance(PageInstanceLeft.Instance.Name).Load()
            Reload()
            LoaderFolderRun(McInstanceListLoader, McFolderSelected, LoaderFolderRunType.ForceRun, MaxDepth:=1, ExtraPath:="versions\")
        Catch ex As Exception
            Logger.Error(ex, $"更改版本图标失败（{PageInstanceLeft.Instance.Name}）")
        End Try
    End Sub

    '收藏夹
    Private Sub BtnDisplayStar_Click(sender As Object, e As EventArgs) Handles BtnDisplayStar.Click
        Try
            WriteIni(PageInstanceLeft.Instance.PathVersion & "PCL\Setup.ini", "IsStar", Not PageInstanceLeft.Instance.IsStar)
            PageInstanceLeft.Instance = New McInstance(PageInstanceLeft.Instance.Name).Load()
            Reload()
            LoaderFolderRun(McInstanceListLoader, McFolderSelected, LoaderFolderRunType.ForceRun, MaxDepth:=1, ExtraPath:="versions\")
        Catch ex As Exception
            Logger.Error(ex, $"版本 {PageInstanceLeft.Instance.Name} 收藏状态更改失败", LogBehavior.Alert)
        End Try
    End Sub

#End Region

#Region "卡片：快捷方式"

    '版本文件夹
    Private Sub BtnFolderVersion_Click() Handles BtnFolderVersion.Click
        OpenInstanceFolder(PageInstanceLeft.Instance)
    End Sub
    Public Shared Sub OpenInstanceFolder(Instance As McInstance)
        OpenExplorer(Instance.PathVersion)
    End Sub

    '存档文件夹
    Private Sub BtnFolderSaves_Click() Handles BtnFolderSaves.Click
        Dim Folder As String = PageInstanceLeft.Instance.PathIndie & "saves\"
        DirectoryUtils.Create(Folder)
        OpenExplorer(Folder)
    End Sub

    'Mod 文件夹
    Private Sub BtnFolderMods_Click() Handles BtnFolderMods.Click
        Dim Folder As String = PageInstanceLeft.Instance.PathIndie & "mods\"
        DirectoryUtils.Create(Folder)
        OpenExplorer(Folder)
    End Sub

    '截图文件夹
    Private Sub BtnFolderScreen_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnFolderScreen.Click
        Dim Folder As String = PageInstanceLeft.Instance.PathIndie & "screenshots\"
        DirectoryUtils.Create(Folder)
        OpenExplorer(Folder)
    End Sub

    '创建汉化：没装副程序就引导去百宝箱下载，装了就直接带好工作目录启动
    Private Sub BtnCreateI18n_Click(sender As Object, e As EventArgs) Handles BtnCreateI18n.Click
        If PageInstanceLeft.Instance Is Nothing Then Return

        If Not DstI18nTool.IsInstalled Then
            '没装：跳到百宝箱那张卡片，并说清楚为什么要下载
            If MyMsgBox("创建汉化需要一个独立的小程序「汉化工具」（约 10 MB），" & vbCrLf &
                        "它没有随启动器一起分发，需要单独下载。" & vbCrLf & vbCrLf &
                        "要现在去「更多 → 百宝箱 → 汉化工具」下载吗？", "需要先下载汉化工具", "去下载", "取消") = 1 Then
                FrmMain.PageChange(New FormMain.PageStackData With {.Page = FormMain.PageType.Other},
                                   FormMain.PageSubType.OtherTest)
                RunInUi(Sub()
                            If FrmOtherTest IsNot Nothing Then FrmOtherTest.RefreshI18nState()
                        End Sub)
            End If
            Return
        End If

        '装了：工作目录按这个版本实际生效的目录来（开了版本隔离就是版本文件夹）
        Dim Folder As String = DstI18nTool.WorkFolderOf(PageInstanceLeft.Instance)
        If String.IsNullOrWhiteSpace(Folder) OrElse Not DirectoryUtils.Exists(Folder) Then
            Hint("找不到这个版本的工作目录", HintType.Red)
            Return
        End If

        Try
            Dim Url As String = DstI18nTool.StartTool(Folder, 0)
            Hint("汉化工具已启动，浏览器稍后会自动打开", HintType.Green)
            Logger.Info($"从版本设置启动汉化工具，工作目录：{Folder}")
        Catch ex As Exception
            '已经在跑的时候不算错误：把网页打开就行
            If ex.Message.Contains("已经在运行") Then
                Hint("汉化工具已经在运行了，请到浏览器里操作", HintType.Blue)
            Else
                Logger.Warn(ex, "从版本设置启动汉化工具失败")
                Hint("启动失败：" & ex.Message, HintType.Red)
                Return
            End If
        End Try

        '启动后一并跳到百宝箱那张卡片：关掉工具的按钮在那里，
        '否则用户从版本设置点完就找不到怎么停了，只能去任务管理器结束进程
        FrmMain.PageChange(New FormMain.PageStackData With {.Page = FormMain.PageType.Other},
                           FormMain.PageSubType.OtherTest)
        RunInUi(Sub()
                    If FrmOtherTest IsNot Nothing Then FrmOtherTest.RefreshI18nState()
                End Sub)
    End Sub

#End Region

#Region "卡片：管理"

    '导出启动脚本
    Private Sub BtnManageScript_Click() Handles BtnManageScript.Click
        Try
            '弹窗要求指定脚本的保存位置
            Dim SavePath As String = Dialogs.SaveFile("选择脚本保存位置", "启动 " & PageInstanceLeft.Instance.Name & ".bat", filter:={("bat", "批处理文件")})
            If SavePath Is Nothing Then Return
            '检查中断（等玩家选完弹窗指不定任务就结束了呢……）
            If McLaunchLoader.State = LoadState.Loading Then
                Hint("请在当前启动任务结束后再试！", HintType.Red)
                Return
            End If
            '生成脚本
            If McLaunchStart(New McLaunchOptions With {.SaveBatch = SavePath, .Instance = PageInstanceLeft.Instance}) Then
                If Settings.Get(Of McLoginType)("LoginType") = McLoginType.Legacy Then
                    Hint("正在导出启动脚本……")
                Else
                    Hint("正在导出启动脚本……（注意，使用脚本启动可能会导致登录失效！）")
                End If
            End If
        Catch ex As Exception
            Logger.Error(ex, $"导出启动脚本失败（{PageInstanceLeft.Instance.Name}）", LogBehavior.Alert)
        End Try
    End Sub

    '补全文件
    Private Sub BtnManageCheck_Click(sender As Object, e As EventArgs) Handles BtnManageCheck.Click
        Try
            If McInstanceLock.IsLocked(PageInstanceLeft.Instance) Then
                Hint("该版本正在被修改，请稍后再补全文件！", HintType.Red)
                Return
            End If
            '忽略文件检查提示
            If ShouldIgnoreFileCheck(PageInstanceLeft.Instance) Then
                Hint("请先关闭 [版本设置 → 设置 → 高级启动选项 → 关闭文件校验]，然后再尝试补全文件！", HintType.Blue)
                Return
            End If
            '重复任务检查
            For Each OngoingLoader In LoaderTaskbar
                If OngoingLoader.Name <> PageInstanceLeft.Instance.Name & " 文件补全" Then Continue For
                Hint("正在处理中，请稍候！", HintType.Red)
                Return
            Next
            '启动
            Dim Loader As New LoaderCombo(Of String)(PageInstanceLeft.Instance.Name & " 文件补全", DlClientFix(PageInstanceLeft.Instance, True, False))
            Loader.OnStateChanged =
            Sub()
                Select Case Loader.State
                    Case LoadState.Finished
                        Hint(Loader.Name & "成功！", HintType.Green)
                    Case LoadState.Failed
                        Hint(Loader.Name & "失败：" & Loader.Error.GetDisplay(False), HintType.Red)
                    Case LoadState.Canceled
                        Hint(Loader.Name & "已取消！", HintType.Blue)
                End Select
            End Sub
            Loader.Start(PageInstanceLeft.Instance.Name)
            LoaderTaskbarAdd(Loader)
            FrmMain.BtnExtraDownload.ShowRefresh()
            FrmMain.BtnExtraDownload.Ribble()
        Catch ex As Exception
            Logger.Error(ex, $"尝试补全文件失败（{PageInstanceLeft.Instance.Name}）", LogBehavior.Alert)
        End Try
    End Sub

    '删除版本
    '修改此代码时，同时修改 PageSelectRight 中的代码
    Private Sub BtnManageDelete_Click(sender As Object, e As EventArgs) Handles BtnManageDelete.Click
        Try
            If McInstanceLock.IsLocked(PageInstanceLeft.Instance) Then
                Hint("该版本正在被修改，请稍后再删除！", HintType.Red)
                Return
            End If
            Dim IsShiftPressed As Boolean = My.Computer.Keyboard.ShiftKeyDown
            Dim IsHintIndie As Boolean = PageInstanceLeft.Instance.State <> McInstance.McInstanceState.Error AndAlso PageInstanceLeft.Instance.PathIndie <> McFolderSelected
            Dim SavesFolder = DirectoryUtils.GetInfo(PageInstanceLeft.Instance.PathIndie & "saves\")
            Dim SaveEntries = If(IsHintIndie AndAlso SavesFolder.Exists, SavesFolder.EnumerateDirectories.OrderByDescending(Function(Save) Save.LastWriteTime).Select(Function(Save) $"{Save.Name}（上次修改：{StringUtils.FormatTimeSpan(Save.LastWriteTime - Date.Now, False)}）").ToList, New List(Of String))
            Select Case MyMsgBox($"你确定要{If(IsShiftPressed, "永久", "")}删除版本 {PageInstanceLeft.Instance.Name} 吗？" &
                        If(IsHintIndie, vbCrLf & "该版本对应的存档、资源包、Mod 等文件也将被一并删除！" &
                            If(SaveEntries.Any, vbCrLf & vbCrLf & "这会删除以下存档：" & vbCrLf & "· " & SaveEntries.Join(vbCrLf & "· "), ""), ""),
                        "版本删除确认", , "取消",, IsHintIndie OrElse IsShiftPressed)
                Case 1
                    PageInstanceLeft.Instance.ResetSettingsCache()
                    '版本目录可能有好几个 G，删除期间不能占着 UI 线程
                    DstDelete.DeleteAsync(PageInstanceLeft.Instance.PathVersion, ToRecycleBin:=Not IsShiftPressed, Caption:="版本",
                        OnDone:=Sub(Ok As Boolean)
                                    If Ok Then
                                        Hint("已删除版本 " & PageInstanceLeft.Instance.Name & "！", HintType.Green)
                                    Else
                                        Hint("删除版本 " & PageInstanceLeft.Instance.Name & " 失败，详情见日志", HintType.Red)
                                    End If
                                    LoaderFolderRun(McInstanceListLoader, McFolderSelected, LoaderFolderRunType.ForceRun, MaxDepth:=1, ExtraPath:="versions\")
                                    FrmMain.PageBack()
                                End Sub)
                Case 2
                    Return
            End Select
        Catch ex As OperationCanceledException
            Logger.Warn(ex, $"删除版本 {PageInstanceLeft.Instance.Name} 被主动取消")
        Catch ex As Exception
            Logger.Error(ex, $"删除版本 {PageInstanceLeft.Instance.Name} 失败", LogBehavior.Alert)
        End Try
    End Sub

#End Region

End Class
