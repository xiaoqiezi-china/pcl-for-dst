Imports System.Windows.Threading

''' <summary>
''' 百宝箱。播放器卡片是 PCL 背景音乐引擎（ModMusic / NAudio）外面包的一层界面。
''' 拖拽排序的事件挂在列表容器上而不是行上：行在重排时会被重建，
''' 挂在行上的话鼠标一动就丢事件，表现为“拖了一半就断”。
''' </summary>
Public Class PageOtherTest

    ''' <summary>
    ''' 功能隐藏面板中的 DPCL 工具开关。只切换可见性，F12 临时显示时同样全部恢复。
    ''' </summary>
    Public Sub ApplyFeatureVisibility()
        CardMusic.Visibility = If(PageSetupUI.FeatureHidden("UiHiddenToolMusic"), Visibility.Collapsed, Visibility.Visible)
        CardDl.Visibility = If(PageSetupUI.FeatureHidden("UiHiddenToolDownloader"), Visibility.Collapsed, Visibility.Visible)
        CardDsc.Visibility = If(PageSetupUI.FeatureHidden("UiHiddenToolDeepseek"), Visibility.Collapsed, Visibility.Visible)
        CardNk.Visibility = If(PageSetupUI.FeatureHidden("UiHiddenToolNokeys"), Visibility.Collapsed, Visibility.Visible)
        CardMem.Visibility = If(PageSetupUI.FeatureHidden("UiHiddenToolMemory"), Visibility.Collapsed, Visibility.Visible)
        CardI18n.Visibility = If(PageSetupUI.FeatureHidden("UiHiddenToolI18n"), Visibility.Collapsed, Visibility.Visible)
    End Sub

    '图标路径（自己画的，坐标基准 24×24）
    Private Const IconNote As String =
        "M9,2 L9,16.4 A4.2,4.2 0 1 0 11,20 L11,7.2 L20,5.2 L20,14.4 A4.2,4.2 0 1 0 22,18 L22,2 Z"
    Private Const IconPrev As String = "M20,3 L6,12 L20,21 Z M5,3 L2,3 L2,21 L5,21 Z"
    Private Const IconNext As String = "M4,3 L18,12 L4,21 Z M19,3 L22,3 L22,21 L19,21 Z"
    'F0 为 EvenOdd 填充：外三角减去内三角，播放键只保留镂空描边，内孔透出按钮底色
    Private Const IconPlay As String = "F0 M6,3 L20,12 L6,21 Z M8.1,7 L16,12 L8.1,17 Z"
    Private Const IconPause As String = "M6,3 L10,3 L10,21 L6,21 Z M14,3 L18,3 L18,21 L14,21 Z"

#Region "百宝箱遗留接口"

    Public Shared Sub StartCustomDownload(Url As String, FileName As String, Optional Folder As String = Nothing)
        Hint("为便于维护，开源内容中不包含百宝箱功能……")
    End Sub
    Public Shared Sub Jrrp()
        Hint("为便于维护，开源内容中不包含百宝箱功能……")
    End Sub
    Public Shared Sub RubbishClear()
        Hint("为便于维护，开源内容中不包含百宝箱功能……")
    End Sub
    ''' <summary>
    ''' 回收各进程的工作集，把物理内存占用降下来。
    ''' <para>
    ''' 设置里「启动游戏前进行内存优化」、自定义按钮的「内存优化」与百宝箱卡片
    ''' 最终都走到这里，真正干活的是 <see cref="DstMemoryCore.TrimWorkingSets"/>。
    ''' </para>
    ''' </summary>
    ''' <param name="ShowHint">
    ''' 是否弹出结果提示。启动流程里传 False，避免在启动过程中弹窗打断。
    ''' </param>
    Public Shared Sub MemoryOptimize(ShowHint As Boolean)
        Dim Result As DstTrimResult = DstMemoryCore.TrimWorkingSets()
        Logger.Info($"内存优化完成：回收 {Result.TrimmedCount} 个进程，跳过 {Result.SkippedCount} 个，" &
                    $"耗时 {Result.ElapsedMs}ms，可用内存增量 {FormatMemorySize(Result.FreedBytes)}")
        If Not ShowHint Then Return
        If Result.FreedBytes > 0 Then
            Hint($"内存优化完成，可用内存增加约 {FormatMemorySize(Result.FreedBytes)}", HintType.Green)
        Else
            '回收成功但可用内存没涨：多半是别的程序同时在吃内存，如实说明，不硬说成功了
            Hint($"已回收 {Result.TrimmedCount} 个进程的工作集，但可用内存没有明显增加", HintType.Blue)
        End If
    End Sub

    ''' <summary>
    ''' 静默版：供 <c>--memory</c> 命令行调用，结果由调用方自己测量。
    ''' </summary>
    Public Shared Sub MemoryOptimizeInternal(ShowHint As Boolean)
        MemoryOptimize(ShowHint)
    End Sub

    ''' <summary>把字节数写成好读的形式。</summary>
    Public Shared Function FormatMemorySize(Bytes As Long) As String
        If Bytes < 0 Then Return "0 B"
        If Bytes >= 1024L * 1024 * 1024 Then Return (Bytes / 1024.0 / 1024.0 / 1024.0).ToString("0.0") & " GB"
        If Bytes >= 1024L * 1024 Then Return (Bytes / 1024.0 / 1024.0).ToString("0") & " MB"
        If Bytes >= 1024 Then Return (Bytes / 1024.0).ToString("0") & " KB"
        Return Bytes.ToString() & " B"
    End Function
    Public Shared Function GetRandomCave() As String
        Return "为便于维护，开源内容中不包含百宝箱功能……"
    End Function
    ''' <summary>启动页「你知道吗」的提示语池。</summary>
    Private Shared ReadOnly LaunchHints As String() = {
        "Trop!!!!!!!",
        "DPCL 的原作者是龙腾跃猫",
        "1+1=3",
        "你好中国！",
        "迎接另一个晨曦",
        "遇到问题可以在「更多 → 关于」里找到反馈入口",
        "请勿二次分发 BugJump®️",
        "F2 截图会存进当前版本的 screenshots 文件夹",
        "启动器更新只替换程序本身，PCL 目录里的配置不会被覆盖",
        "整合包装好后，资源包和光影包也可以在版本设置里单独管理",
        "Java 版本不对是启动失败最常见的原因，换一个试试",
        "版本隔离打开后，每个实例都有独立的 mods 和存档",
        "下载太慢时可以在设置里换下载源，不必一直等",
        "游戏崩溃不一定是启动器的锅，先看看崩溃报告指向哪里",
        "把常用的资源收藏起来，换整合包时不用重新找",
        "导出整合包时勾上配置，分享给别人能直接还原",
        "本地存档可以直接拖进 saves 文件夹，启动器会认出来",
        "设置里改完记得重启启动器，有些项只在启动时读一次"
    }

    ''' <summary>随机取一条提示语，供启动页展示。</summary>
    Public Shared Function GetRandomHint() As String
        Return LaunchHints(RandomInteger(0, LaunchHints.Length - 1))
    End Function
    Public Shared Function GetRandomPresetHint() As String
        Return "为便于维护，开源内容中不包含百宝箱功能……"
    End Function

#End Region

#Region "游戏悬浮窗"

    '只保存界面状态，不在这里创建悬浮窗或监听游戏启动；具体功能由后续实现接手这些设置项。
    Private Const GameOverlayEntranceName As String = "GameOverlay Elements Enter"

    ''' <summary>回填悬浮窗开关和显示时机，设置图标复用 PCL 原生图标资源。</summary>
    Private Sub InitGameOverlayUi()
        BtnGameOverlaySetup.Logo = Logo.IconButtonSetup
        Dim Enabled As Boolean = Settings.Get(Of Boolean)("DstGameOverlayEnabled")
        Dim InGameOnly As Boolean = Settings.Get(Of String)("DstGameOverlayMode") = "game"
        Dim FollowMode As Boolean = Settings.Get(Of String)("DstGameOverlayMoveMode") = "follow"
        '回填不播交互动画，也不把回填当作一次用户选择。
        AniControlEnabled += 1
        Try
            SwitchGameOverlay.SetOn(Enabled, False)
            ComboGameOverlayMode.SelectedIndex = If(InGameOnly, 1, 0)
            ComboGameOverlayMoveMode.SelectedIndex = If(FollowMode, 1, 0)
        Finally
            AniControlEnabled -= 1
        End Try
        DstGameOverlay.SetEnabled(Enabled)
        PlayGameOverlayEntrance()
    End Sub

    ''' <summary>按页面进入顺序让新卡片的每个控件依次淡入并回弹到原位。</summary>
    Private Sub PlayGameOverlayEntrance()
        Dim Controls As FrameworkElement() = {LabGameOverlayStage, SwitchGameOverlay, ComboGameOverlayMode, ComboGameOverlayMoveMode, BtnGameOverlaySetup, BtnGameOverlayHelp}
        Dim Animations As New List(Of AniData)
        Dim Delay As Integer = 40
        For Each Control In Controls
            Control.Opacity = 0
            Control.RenderTransform = New TranslateTransform(0, -10)
            Animations.Add(AaOpacity(Control, 1, 120, Delay, New AniEaseOutFluent(AniEasePower.Weak)))
            Animations.Add(AaTranslateY(Control, 4, 220, Delay, New AniEaseOutFluent))
            Animations.Add(AaTranslateY(Control, 6, 300, Delay, New AniEaseOutBack(AniEasePower.Weak)))
            Delay += 24
        Next
        AniStart(Animations, GameOverlayEntranceName, True)
    End Sub

    Private Sub SwitchGameOverlay_Changed(sender As Object, user As Boolean) Handles SwitchGameOverlay.Changed
        If Not user Then Return
        Settings.Set("DstGameOverlayEnabled", SwitchGameOverlay.IsOn)
        DstGameOverlay.SetEnabled(SwitchGameOverlay.IsOn)
    End Sub

    Private Sub ComboGameOverlayMode_SelectionChanged(sender As Object, e As SelectionChangedEventArgs) Handles ComboGameOverlayMode.SelectionChanged
        If AniControlEnabled <> 0 OrElse Not IsLoaded Then Return
        Dim Item = TryCast(ComboGameOverlayMode.SelectedItem, MyComboBoxItem)
        If Item Is Nothing Then Return
        Dim Mode As String = TryCast(Item.Tag, String)
        If Mode <> "resident" AndAlso Mode <> "game" Then Return
        Settings.Set("DstGameOverlayMode", Mode)
    End Sub

    Private Sub ComboGameOverlayMoveMode_SelectionChanged(sender As Object, e As SelectionChangedEventArgs) Handles ComboGameOverlayMoveMode.SelectionChanged
        If AniControlEnabled <> 0 OrElse Not IsLoaded Then Return
        Dim Item = TryCast(ComboGameOverlayMoveMode.SelectedItem, MyComboBoxItem)
        If Item Is Nothing Then Return
        Dim Mode As String = TryCast(Item.Tag, String)
        If Mode <> "free" AndAlso Mode <> "follow" Then Return
        Settings.Set("DstGameOverlayMoveMode", Mode)
    End Sub

    Private Sub BtnGameOverlaySetup_Click(sender As Object, e As EventArgs) Handles BtnGameOverlaySetup.Click
        '图标悬停气泡在切页时不留在旧位置，回到本页后再由原生悬停恢复。
        PageMyLeft.DismissToolTipBeforeNavigation(BtnGameOverlaySetup)
        FrmMain.PageChange(New FormMain.PageStackData With {.Page = FormMain.PageType.GameOverlaySetup})
    End Sub

    Private Sub BtnGameOverlayHelp_Click(sender As Object, e As EventArgs) Handles BtnGameOverlayHelp.Click
        Dim HelpText As String =
            "始终显示: 悬浮窗将始终显示" & vbCrLf &
            "当游戏启动时:当游戏启动后悬浮窗才会显示" & vbCrLf &
            "自由移动:悬浮窗可以在全局坐标上随意移动" & vbCrLf &
            "跟随游戏:悬浮窗将跟随游戏窗口，拖动时改变相对位置(支持多窗口)"
        MyMsgBox(HelpText, "悬浮窗说明", "我知道了")
    End Sub

#End Region

#Region "播放器"

    Private Timer As DispatcherTimer
    Private IsLoad As Boolean = False
    Private Seeking As Boolean = False

    '拖拽状态
    Private DragIndex As Integer = -1
    Private DragId As Long = -1
    Private DragStartY As Double = 0
    Private DragActive As Boolean = False
    '每行高度（含间距），拖拽换算用
    Private Const RowHeight As Double = 34

    Private Sub PageOtherTest_Loaded(sender As Object, e As RoutedEventArgs) Handles Me.Loaded
        ApplyFeatureVisibility()
        InitGameOverlayUi()
        BtnMusicSetup.Logo = Logo.IconButtonSetup
        BtnDlTaskClose.Logo = Logo.IconButtonCross
        InitVolume()
        PathMusicNote.Data = Geometry.Parse(IconNote)
        PathPrev.Data = Geometry.Parse(IconPrev)
        PathNext.Data = Geometry.Parse(IconNext)
        '拖拽事件挂在容器上，行被重建也不会中断
        AddHandler PanMusicList.PreviewMouseMove, AddressOf ListMouseMove
        AddHandler PanMusicList.PreviewMouseLeftButtonUp, AddressOf ListMouseUp
        If Timer Is Nothing Then
            Timer = New DispatcherTimer With {.Interval = New TimeSpan(0, 0, 0, 0, 250)}
            AddHandler Timer.Tick, AddressOf TickUpdate
        End If
        Timer.Start()
        If Not IsLoad Then
            IsLoad = True
            RefreshMusicList()
        End If
        '被功能隐藏禁用的卡片不再后台探测版本或刷新内容；
        '状态会在重新显示（取消勾选或按 F12）后由 ThemeRefresh 的 HiddenRefresh 和下次 Loaded 恢复。
        If CardI18n.Visibility = Visibility.Visible Then RefreshI18nUi()
        If CardMem.Visibility = Visibility.Visible Then RefreshMemoryUi()
        '卡片里的下拉框绑定的是设置项，切回来时要把它拨到当前值上
        SettingService.RefreshSettings(Me)
        If CardDsc.Visibility = Visibility.Visible Then
            RefreshDscUi()
            CheckDscLatestVersion()
        End If
        If CardNk.Visibility = Visibility.Visible Then
            RefreshNkUi()
            CheckNkLatestVersion()
        End If
        TickUpdate(Nothing, Nothing)
    End Sub

    Private Sub PageOtherTest_Unloaded(sender As Object, e As RoutedEventArgs) Handles Me.Unloaded
        If Timer IsNot Nothing Then Timer.Stop()
    End Sub

    ''' <summary>从别的页面切回来时刷新一次汉化工具的状态（可能刚在版本设置里启动过）。</summary>
    Public Sub RefreshI18nState()
        Try
            RefreshI18nUi()
        Catch ex As Exception
            Logger.Warn(ex, "刷新汉化工具状态失败")
        End Try
    End Sub

    ''' <summary>每 250ms 刷一次标题、进度、时间和播放按钮图标。</summary>
    Private Sub TickUpdate(sender As Object, e As EventArgs)
        Try
            Dim Cur As String = ModMusic.MusicCurrentAddress
            If Cur = "" Then
                LabTrack.Text = "未在播放"
            Else
                '网易云的缓存文件叫「1394165835.m4a」，要显示成歌名
                Dim CloudId As Long = DstNetease.NeIdFromCachePath(Cur)
                LabTrack.Text = If(CloudId > 0, DstNetease.NeSongTitle(CloudId),
                                   PathUtils.GetFileNameWithoutExtension(Cur))
            End If
            Dim Total As Double = ModMusic.MusicDuration.TotalSeconds
            Dim Pos As Double = ModMusic.MusicPosition.TotalSeconds
            If SeekHoldTicks > 0 Then
                SeekHoldTicks -= 1
            ElseIf Not Seeking Then
                SliderSeek.Value = If(Total <= 0, 0, Math.Min(1000, Pos / Total * 1000))
            End If
            LabTime.Text = FormatTime(Pos) & " / " & FormatTime(Total)
            Dim Playing As Boolean = ModMusic.MusicState = ModMusic.MusicStates.Play
            PathPlay.Data = Geometry.Parse(If(Playing, IconPause, IconPlay))
            BtnPlay.ToolTip = If(Playing, "暂停", "播放")
        Catch ex As Exception
            Logger.Warn(ex, "刷新播放器界面失败")
        End Try
    End Sub

    Private Shared Function FormatTime(Seconds As Double) As String
        If Seconds < 0 Then Seconds = 0
        Dim S As Integer = CInt(Seconds)
        Return $"{S \ 60}:{(S Mod 60).ToString("00")}"
    End Function

    ''' <summary>重画播放列表。</summary>
    Public Sub RefreshMusicList()
        If PanMusicList Is Nothing Then Return
        PanMusicList.Children.Clear()
        Dim All As List(Of String) = ModMusic.MusicAllList
        Dim Cloud As List(Of Long) = DstNetease.NeQueueSnapshot()
        Dim HasLocal As Boolean = All IsNot Nothing AndAlso All.Count > 0
        If Not HasLocal AndAlso Cloud.Count = 0 Then
            PanMusicList.Children.Add(New TextBlock With {
                .Text = "还没有歌曲。可以在播放器设置里搜索网易云添加，或把音频文件放进 PCL\Musics 文件夹。",
                .Opacity = 0.55, .FontSize = 12, .TextWrapping = TextWrapping.Wrap,
                .Margin = New Thickness(6, 6, 0, 0)
            })
            Return
        End If
        If HasLocal Then
            For Each File In All.ToList()
                PanMusicList.Children.Add(BuildMusicRow(File))
            Next
        End If
        If Cloud.Count > 0 Then
            PanMusicList.Children.Add(BuildCloudHeader(Cloud.Count))
            For i = 0 To Cloud.Count - 1
                PanMusicList.Children.Add(BuildCloudRow(Cloud(i), i))
            Next
        End If
    End Sub

    ''' <summary>「网易云音乐（N 首）」标题行 + 一键清空。</summary>
    Private Function BuildCloudHeader(Count As Integer) As FrameworkElement
        '右边留出滚动条的宽度，否则“清空”按钮会压在滚动条上
        Dim G As New Grid With {.Margin = New Thickness(4, 8, 14, 4)}
        G.ColumnDefinitions.Add(New ColumnDefinition With {.Width = New GridLength(1, GridUnitType.Star)})
        G.ColumnDefinitions.Add(New ColumnDefinition With {.Width = GridLength.Auto})
        G.Children.Add(New TextBlock With {
            .Text = $"网易云音乐（{Count} 首，按住拖动可排序）", .FontSize = 11, .Opacity = 0.45,
            .VerticalAlignment = VerticalAlignment.Center
        })
        Dim BtnProbe As New MyButton With {
            .Text = "检测", .Height = 24, .MinWidth = 56, .ToolTip = "逐首请求播放地址，能拿到才算可播"
        }
        Grid.SetColumn(BtnProbe, 1)
        G.Children.Add(BtnProbe)
        Dim BtnClear As New MyButton With {
            .Text = "清空", .Height = 24, .MinWidth = 60, .ColorType = MyButton.ColorState.Red,
            .Margin = New Thickness(6, 0, 0, 0)
        }
        Grid.SetColumn(BtnClear, 1)
        G.Children.Add(BtnClear)
        '两个按钮并排
        G.ColumnDefinitions.Clear()
        G.ColumnDefinitions.Add(New ColumnDefinition With {.Width = New GridLength(1, GridUnitType.Star)})
        G.ColumnDefinitions.Add(New ColumnDefinition With {.Width = GridLength.Auto})
        G.ColumnDefinitions.Add(New ColumnDefinition With {.Width = GridLength.Auto})
        Grid.SetColumn(BtnProbe, 1)
        Grid.SetColumn(BtnClear, 2)

        AddHandler BtnProbe.Click,
            Sub()
                If BtnProbe.IsEnabled = False Then Return
                If DstNetease.NeQueueSnapshot().Count = 0 Then Return
                BtnProbe.IsEnabled = False
                BtnProbe.Text = "检测中"
                Hint("正在逐首检测（4 并发）……", HintType.Blue, False)
                RunInThread(
                Sub()
                    DstNetease.NeProbeQueueStatus(4,
                        Sub(Done As Integer, All As Integer)
                            RunInUi(Sub() BtnProbe.Text = $"{Done}/{All}")
                        End Sub)
                    RunInUi(
                    Sub()
                        BtnProbe.IsEnabled = True
                        BtnProbe.Text = "检测"
                        Hint("检测完成", HintType.Green, False)
                        RefreshMusicList()
                    End Sub)
                End Sub)
            End Sub
        AddHandler BtnClear.Click,
            Sub()
                If DstNetease.NeQueueSnapshot().Count = 0 Then Return
                If MyMsgBox("要从播放列表里移除全部网易云歌曲吗？" & vbCrLf &
                            "（只清列表，不影响你的网易云歌单和本地缓存）",
                            "清空播放列表", "清空", "取消", IsWarn:=True) <> 1 Then Return
                DstNetease.NeQueueClear()
                RefreshMusicList()
                Hint("播放列表已清空", HintType.Blue, False)
            End Sub
        Return G
    End Function

    Private Function BuildMusicRow(File As String) As FrameworkElement
        Dim Row As New Border With {
            .Height = 32, .CornerRadius = New CornerRadius(4),
            .Margin = New Thickness(0, 0, 0, 2), .Padding = New Thickness(8, 0, 8, 0),
            .Background = Brushes.Transparent, .Cursor = Cursors.Hand, .ToolTip = File
        }
        Dim G As New Grid
        G.ColumnDefinitions.Add(New ColumnDefinition With {.Width = New GridLength(1, GridUnitType.Star)})
        G.ColumnDefinitions.Add(New ColumnDefinition With {.Width = GridLength.Auto})
        Dim Title As New TextBlock With {
            .Text = PathUtils.GetFileNameWithoutExtension(File), .FontSize = 12.5,
            .VerticalAlignment = VerticalAlignment.Center, .TextTrimming = TextTrimming.CharacterEllipsis
        }
        If File = ModMusic.MusicCurrentAddress Then
            Title.Foreground = New SolidColorBrush(BackColorMain)
            Title.FontWeight = FontWeights.Bold
        End If
        G.Children.Add(Title)
        Dim Info As New TextBlock With {
            .Text = PathUtils.GetExtension(File).ToUpper(), .FontSize = 10.5, .Opacity = 0.45,
            .VerticalAlignment = VerticalAlignment.Center
        }
        Grid.SetColumn(Info, 1)
        G.Children.Add(Info)
        Row.Child = G
        AddHandler Row.MouseEnter, Sub() Row.Background = New SolidColorBrush(BackColorSub)
        AddHandler Row.MouseLeave, Sub() Row.Background = Brushes.Transparent
        AddHandler Row.MouseLeftButtonUp,
            Sub()
                ModMusic.MusicPlayFile(File)
                RefreshMusicList()
                TickUpdate(Nothing, Nothing)
            End Sub
        Return Row
    End Function

    ''' <summary>网易云队列行：拖拽排序、右侧 × 删除、点击播放。</summary>
    Private Function BuildCloudRow(Id As Long, Index As Integer) As FrameworkElement
        Dim Row As New Border With {
            .Height = 32, .CornerRadius = New CornerRadius(4),
            .Margin = New Thickness(0, 0, 0, 2), .Padding = New Thickness(8, 0, 6, 0),
            .Cursor = Cursors.Hand, .ToolTip = "拖动可排序，点一下播放"
        }
        '正在拖的那一行：半透明 + 高亮，让人看得出拿起来了
        If DragActive AndAlso Id = DragId Then
            Row.Background = New SolidColorBrush(BackColorSub)
            Row.Opacity = 0.55
            Row.BorderThickness = New Thickness(2, 0, 0, 0)
            Row.BorderBrush = New SolidColorBrush(BackColorMain)
        Else
            Row.Background = Brushes.Transparent
            Row.BorderThickness = New Thickness(0)
        End If

        Dim G As New Grid
        G.ColumnDefinitions.Add(New ColumnDefinition With {.Width = GridLength.Auto})
        G.ColumnDefinitions.Add(New ColumnDefinition With {.Width = New GridLength(1, GridUnitType.Star)})
        G.ColumnDefinitions.Add(New ColumnDefinition With {.Width = GridLength.Auto})

        '序号，拖拽时给个参照
        Dim Num As New TextBlock With {
            .Text = (Index + 1).ToString(), .FontSize = 10.5, .Opacity = 0.35, .Width = 22,
            .VerticalAlignment = VerticalAlignment.Center
        }
        G.Children.Add(Num)

        '不可播的曲目：整行置灰，播放时会自动跳过
        Dim Skippable As Boolean = DstNetease.NeSongSkippable(Id)
        Dim Title As New TextBlock With {
            .Text = DstNetease.NeSongTitle(Id), .FontSize = 12.5,
            .VerticalAlignment = VerticalAlignment.Center, .TextTrimming = TextTrimming.CharacterEllipsis
        }
        If Skippable Then Title.Opacity = 0.4
        Grid.SetColumn(Title, 1)
        G.Children.Add(Title)

        '标签：跳过 / VIP / 无版权
        Dim TagText As String = ""
        If DstNetease.NeSongStatus(Id) = "vip" Then
            TagText = "跳过"
        ElseIf DstNetease.NeSongStatus(Id) = "dead" Then
            TagText = "无版权"
        ElseIf DstNetease.NeSongIsPaid(Id) Then
            TagText = "VIP"
        End If
        If TagText <> "" Then
            Dim TagBox As New Border With {
                .CornerRadius = New CornerRadius(3), .Padding = New Thickness(5, 1, 5, 1),
                .Margin = New Thickness(0, 0, 6, 0), .VerticalAlignment = VerticalAlignment.Center,
                .Background = New SolidColorBrush(If(Skippable, New MyColor(90, 90, 90), New MyColor(200, 60, 60)))
            }
            TagBox.Child = New TextBlock With {
                .Text = TagText, .FontSize = 10, .Foreground = Brushes.White,
                .VerticalAlignment = VerticalAlignment.Center
            }
            Grid.SetColumn(TagBox, 2)
            G.Children.Add(TagBox)
            '把删除按钮挤到第 3 列
            G.ColumnDefinitions.Clear()
            G.ColumnDefinitions.Add(New ColumnDefinition With {.Width = GridLength.Auto})
            G.ColumnDefinitions.Add(New ColumnDefinition With {.Width = New GridLength(1, GridUnitType.Star)})
            G.ColumnDefinitions.Add(New ColumnDefinition With {.Width = GridLength.Auto})
            G.ColumnDefinitions.Add(New ColumnDefinition With {.Width = GridLength.Auto})
            Grid.SetColumn(Title, 1)
            Grid.SetColumn(TagBox, 2)
        End If

        Dim BtnDel As New MyIconButton With {
            .Logo = PCL.Logo.IconButtonCross, .Width = 22, .Height = 22, .LogoScale = 0.55,
            .VerticalAlignment = VerticalAlignment.Center, .ToolTip = "从播放列表移除"
        }
        Grid.SetColumn(BtnDel, G.ColumnDefinitions.Count - 1)
        G.Children.Add(BtnDel)
        Row.Child = G
        Row.Tag = Index

        AddHandler BtnDel.Click,
            Sub()
                DstNetease.NeQueueRemove(Id)
                RefreshMusicList()
            End Sub
        AddHandler Row.MouseEnter,
            Sub()
                If Not (DragActive AndAlso Id = DragId) Then Row.Background = New SolidColorBrush(BackColorSub)
            End Sub
        AddHandler Row.MouseLeave,
            Sub()
                If Not (DragActive AndAlso Id = DragId) Then Row.Background = Brushes.Transparent
            End Sub
        '只记录按下，移动与松开都在列表容器上处理
        AddHandler Row.PreviewMouseLeftButtonDown,
            Sub(sender As Object, e As MouseButtonEventArgs)
                If BtnDel.IsMouseOver Then Return
                DragIndex = Index
                DragId = Id
                DragStartY = e.GetPosition(PanMusicList).Y
                DragActive = False
            End Sub
        Return Row
    End Function

    ''' <summary>列表上的拖动：按住上下移动就实时重排。</summary>
    Private Sub ListMouseMove(sender As Object, e As MouseEventArgs)
        If DragIndex < 0 OrElse e.LeftButton <> MouseButtonState.Pressed Then Return
        Dim Pos As Point = e.GetPosition(PanMusicList)
        Dim Delta As Double = Pos.Y - DragStartY
        If Not DragActive Then
            If Math.Abs(Delta) < 6 Then Return
            DragActive = True
            RefreshMusicList()   ' 把当前行标成“被拿起”的样子
            Return
        End If
        Dim Total As Integer = DstNetease.NeQueueSnapshot().Count
        If Total <= 1 Then Return
        Dim Target As Integer = Math.Max(0, Math.Min(Total - 1, DragIndex + CInt(Math.Round(Delta / RowHeight))))
        If Target = DragIndex Then Return
        DstNetease.NeQueueMove(DragIndex, Target)
        DragIndex = Target
        DragStartY = Pos.Y
        RefreshMusicList()
    End Sub

    ''' <summary>松手：拖动结束就只收尾，没拖动就当成点击播放。</summary>
    Private Sub ListMouseUp(sender As Object, e As MouseButtonEventArgs)
        If DragIndex < 0 Then Return
        Dim WasDrag As Boolean = DragActive
        Dim ClickedId As Long = DragId
        DragIndex = -1
        DragId = -1
        DragActive = False
        If WasDrag Then
            RefreshMusicList()
            Return
        End If
        If ClickedId <= 0 Then Return
        If DstNetease.NeSongSkippable(ClickedId) Then
            Hint("这首歌已确认无法播放（VIP 专享或已失效），播放时会自动跳过", HintType.Blue)
            Return
        End If
        PlayCloudSong(ClickedId)
    End Sub

    '每次播放请求发一个序号，只有最新一次的提示才有效。
    '否则连点两下时，先失败的那次会把“拿不到地址”的提示盖在已经播起来的画面上。
    Private PlayToken As Integer = 0

    Private Sub PlayCloudSong(Id As Long)
        DstNetease.NePlayingId = Id
        If Not DstNetease.NeIsLoggedIn Then
            Hint("先到播放器设置里登录网易云，否则拿不到播放地址", HintType.Red)
            Return
        End If
        PlayToken += 1
        Dim MyToken As Integer = PlayToken
        '同一首已经在播就不要再发一次请求
        Dim PlayingId As Long = DstNetease.NeIdFromCachePath(ModMusic.MusicCurrentAddress)
        If PlayingId = Id AndAlso ModMusic.MusicState <> ModMusic.MusicStates.Stop Then
            ModMusic.MusicResume()
            TickUpdate(Nothing, Nothing)
            Return
        End If
        Hint("正在获取播放地址……", HintType.Blue, False)
        RunInThread(
        Sub()
            Dim File As String = DstNetease.NeEnsureSongFile(Id)
            RunInUi(
            Sub()
                If MyToken <> PlayToken Then Return   '已经有更新的请求了，这次结果作废
                If File = "" Then
                    If DstNetease.NeSongStatus(Id) = "dead" Then
                        Hint("这首歌已下架或没有版权，已标记为跳过", HintType.Red)
                    Else
                        Hint("这首歌拿不到播放地址（可能是 VIP 专享且无试听）", HintType.Red)
                    End If
                    RefreshMusicList()
                Else
                    If DstNetease.NeLastUrlWasTrial Then
                        Hint("这首歌只能试听片段", HintType.Blue, False)
                    End If
                    ModMusic.MusicPlayFile(File)
                    RefreshMusicList()
                    TickUpdate(Nothing, Nothing)
                End If
            End Sub)
        End Sub)
    End Sub

    Private Sub BtnPlay_MouseUp(sender As Object, e As MouseButtonEventArgs) Handles BtnPlay.MouseLeftButtonUp
        '点这个按钮后不要再触发列表的行点击逻辑
        e.Handled = True
        Select Case ModMusic.MusicState
            Case ModMusic.MusicStates.Play
                '正在播 → 暂停，绝不重新加载
                ModMusic.MusicPause()
            Case ModMusic.MusicStates.Pause
                '暂停中 → 继续播当前这首
                ModMusic.MusicResume()
            Case Else
                '完全停了才去找一首来播
                Dim Playing As Long = DstNetease.NeIdFromCachePath(ModMusic.MusicCurrentAddress)
                If Playing > 0 Then
                    PlayCloudSong(Playing)
                    Return
                End If
                Dim NextIndex As Integer = DstNetease.NeNextPlayableIndex(0)
                If NextIndex >= 0 Then
                    PlayCloudSong(DstNetease.NeQueueSnapshot()(NextIndex))
                ElseIf DstNetease.NeQueueSnapshot().Count > 0 Then
                    Hint("播放列表里没有可播放的歌曲（都是 VIP 专享或已失效）", HintType.Red)
                Else
                    Hint("播放列表是空的，先去设置里添加歌曲", HintType.Red)
                End If
        End Select
        TickUpdate(Nothing, Nothing)
    End Sub

    Private Sub BtnNext_MouseUp(sender As Object, e As MouseButtonEventArgs) Handles BtnNext.MouseLeftButtonUp
        '先把网易云队列的下一首找出来；本地有歌时才走 PCL 自己的下一曲
        Dim CloudNext As Long = DstNetease.NePlayOffset(1)
        If CloudNext > 0 Then
            PlayCloudSong(CloudNext)
            Return
        End If
        If ModMusic.MusicAllList IsNot Nothing AndAlso ModMusic.MusicAllList.Any() Then
            ModMusic.MusicControlNext()
            RefreshMusicList()
            TickUpdate(Nothing, Nothing)
            Return
        End If
        Hint("没有下一首了", HintType.Blue, False)
    End Sub

    Private Sub BtnPrev_MouseUp(sender As Object, e As MouseButtonEventArgs) Handles BtnPrev.MouseLeftButtonUp
        If ModMusic.MusicAllList Is Nothing OrElse Not ModMusic.MusicAllList.Any() Then
            Hint("还没有可播放的音乐", HintType.Red)
            Return
        End If
        If ModMusic.MusicPosition.TotalSeconds > 3 Then
            ModMusic.MusicSeekRatio(0)
            TickUpdate(Nothing, Nothing)
            Return
        End If
        Dim CloudPrev As Long = DstNetease.NePlayOffset(-1)
        If CloudPrev > 0 Then
            PlayCloudSong(CloudPrev)
            Return
        End If
        ModMusic.MusicPlayFile(ModMusic.MusicCurrentAddress)
        TickUpdate(Nothing, Nothing)
    End Sub

    '松手后要等播放器把 CurrentTime 真正更新上来，否则定时器会用旧位置把滑块拽回去
    Private SeekHoldTicks As Integer = 0

    Private Sub SliderSeek_Down(sender As Object, e As MouseButtonEventArgs) Handles SliderSeek.PreviewMouseLeftButtonDown
        '按下就进入定位状态，这样点轨道（不只是拖滑块）也能跳
        Seeking = True
        SeekHoldTicks = 0
    End Sub

    Private Sub SliderSeek_Change(sender As Object, e As RoutedPropertyChangedEventArgs(Of Double)) Handles SliderSeek.ValueChanged
        If Not Seeking Then Return
        ModMusic.MusicSeekRatio(SliderSeek.Value / 1000)
    End Sub

    Private Sub SliderSeek_MouseUp(sender As Object, e As MouseButtonEventArgs) Handles SliderSeek.PreviewMouseLeftButtonUp
        ModMusic.MusicSeekRatio(SliderSeek.Value / 1000)
        '再挡两拍，避免播放器位置还没刷新时被定时器覆盖
        SeekHoldTicks = 2
        Seeking = False
    End Sub

    '==== 音量 ====

    Private Sub InitVolume()
        If SliderVolume Is Nothing Then Return
        AniControlEnabled += 1
        Try
            SliderVolume.Value = Settings.Get(Of Integer)("UiMusicVolume") / 10
            LabVolume.Text = CInt(SliderVolume.Value) & "%"
        Finally
            AniControlEnabled -= 1
        End Try
    End Sub

    Private Sub BtnVolume_MouseUp(sender As Object, e As MouseButtonEventArgs) Handles BtnVolume.MouseLeftButtonUp
        PopupVolume.IsOpen = Not PopupVolume.IsOpen
    End Sub

    Private Sub SliderVolume_Change(sender As Object, e As RoutedPropertyChangedEventArgs(Of Double)) Handles SliderVolume.ValueChanged
        'XAML 载入阶段就会触发 ValueChanged，这时页面还没初始化完，整段都要兜住
        Try
            If SliderVolume Is Nothing OrElse LabVolume Is Nothing Then Return
            If Not IsLoad Then Return
            'PCL 的音量取值是 0..1000，滑块用 0..100
            Settings.Set("UiMusicVolume", CInt(SliderVolume.Value * 10))
            LabVolume.Text = CInt(SliderVolume.Value) & "%"
        Catch ex As Exception
            Logger.Warn(ex, "设置音量失败")
        End Try
    End Sub
    '==== 下载器 ====
    '按下「创建下载任务」后在本页覆盖层里填写配置，不经过全局弹窗队列。
    '创建后的任务仍交给 LoaderTaskbar 管理进度与取消。

    '==== 汉化工具 ====
    '副程序装在 PCL\I18nTool\，这里只负责填参数、启动、以及引导下载。
    '真正的进程管理在 DstI18nTool 里，界面这边不碰 Process。

    Private Sub BtnI18nPick_Click(sender As Object, e As EventArgs) Handles BtnI18nPick.Click
        Dim Folder As String = Dialogs.SelectFolder("选择要汉化的版本目录（含 mods、kubejs 的那个文件夹）", False).FirstOrDefault
        If String.IsNullOrWhiteSpace(Folder) Then Return
        '用户可能选到 .minecraft 根目录，也可能选到某个版本文件夹，两个都算合法；
        '这里只做「看起来不像」的提醒，不硬拦，免得把非标准布局的用户挡在外面。
        If Not DirectoryUtils.Exists(Folder & "\mods") AndAlso Not DirectoryUtils.Exists(Folder & "\kubejs") Then
            Hint("这个目录下没有 mods 或 kubejs 文件夹，可能不是整合包目录。仍然可以用，但大概率扫不到东西。", HintType.Blue)
        End If
        TextI18nFolder.Text = PathUtils.AddSlashSuffix(Folder)
        RefreshI18nUi()
    End Sub

    Private Sub BtnI18nDownload_Click(sender As Object, e As EventArgs) Handles BtnI18nDownload.Click
        If DstI18nTool.IsInstalled Then
            If MyMsgBox("汉化工具已经装好了。要重新下载覆盖吗？", "重新下载", "重新下载", "取消") <> 1 Then Return
        End If
        BtnI18nDownload.IsEnabled = False
        BtnI18nStart.IsEnabled = False
        LabI18nState.Text = "正在下载汉化工具……"

        '交给加载器组合：它会把任务注册进右下角的任务列表，进度、取消都在那里。
        '这里只在状态变化时更新卡片文案，不在 UI 线程上阻塞等待。
        Dim Combo As LoaderCombo(Of Integer)
        Try
            Combo = DstI18nTool.DownloadAndInstall()
        Catch ex As Exception
            Logger.Warn(ex, "下载汉化工具失败")
            LabI18nState.Text = "下载失败：" & FriendlyError(ex.Message)
            Hint("下载汉化工具失败：" & FriendlyError(ex.Message), HintType.Red)
            RefreshI18nUi()
            Return
        End Try

        Combo.OnStateChanged =
        Sub()
            Select Case Combo.State
                Case LoadState.Finished
                    RunInUi(
                    Sub()
                        LabI18nState.Text = "汉化工具已就绪。"
                        Hint("汉化工具下载完成", HintType.Green)
                        RefreshI18nUi()
                        CheckI18nLatestVersion(IsForce:=True)
                    End Sub)
                Case LoadState.Failed
                    RunInUi(
                    Sub()
                        Dim Message As String = FriendlyError(Combo.Error.GetDisplay(False))
                        LabI18nState.Text = "下载失败：" & Message
                        Hint("下载汉化工具失败：" & Message, HintType.Red)
                        RefreshI18nUi()
                    End Sub)
                Case LoadState.Canceled
                    RunInUi(
                    Sub()
                        LabI18nState.Text = "已取消下载。"
                        RefreshI18nUi()
                    End Sub)
            End Select
        End Sub
    End Sub

    Private Sub BtnI18nStart_Click(sender As Object, e As EventArgs) Handles BtnI18nStart.Click
        If Not DstI18nTool.IsInstalled Then
            Hint("还没有安装汉化工具，请先点右边的「下载此程序」", HintType.Red)
            Return
        End If

        '端口留空就交给程序自己随机挑；填了就必须是合法端口
        Dim Port As Integer = 0
        Dim PortText As String = If(TextI18nPort.Text, "").Trim()
        If PortText <> "" Then
            If Not Integer.TryParse(PortText, Port) OrElse Port < 1 OrElse Port > 65535 Then
                Hint("端口需要是 1 到 65535 之间的数字，留空则自动分配", HintType.Red)
                Return
            End If
        End If

        Dim Folder As String = If(TextI18nFolder.Text, "").Trim()
        If Folder = "" Then
            Hint("请先选择工作目录", HintType.Red)
            Return
        End If

        Try
            Dim Url As String = DstI18nTool.StartTool(Folder, Port)
            LabI18nState.Text = "已启动，地址：" & Url
            Hint("汉化工具已启动，浏览器稍后会自动打开", HintType.Green)
            RefreshI18nUi()
        Catch ex As Exception
            Logger.Warn(ex, "启动汉化工具失败")
            LabI18nState.Text = "启动失败：" & ex.Message
            Hint("启动失败：" & ex.Message, HintType.Red)
        End Try
    End Sub

    Private Sub BtnI18nStop_Click(sender As Object, e As EventArgs) Handles BtnI18nStop.Click
        DstI18nTool.StopTool()
        LabI18nState.Text = "已关闭。"
        RefreshI18nUi()
    End Sub

    Private Sub BtnI18nOpen_Click(sender As Object, e As EventArgs) Handles BtnI18nOpen.Click
        '端口是随机的话地址不固定，让用户从程序自己的控制台看；
        '这里只在填了固定端口时打开对应地址。
        Dim PortText As String = If(TextI18nPort.Text, "").Trim()
        Dim Port As Integer
        If Integer.TryParse(PortText, Port) AndAlso Port >= 1 AndAlso Port <= 65535 Then
            OpenWebsite($"http://127.0.0.1:{Port}/")
        Else
            Hint("没有填固定端口时地址是随机的，请看汉化工具自己打开的页面或控制台输出", HintType.Blue)
        End If
    End Sub

    '==== 汉化工具版本标记 ====
    '右下角显示已安装的版本号：与远端最新版一致标绿，不一致标红。
    '刻意不做自动更新——下载会替换整个安装目录，得让用户自己点「重新下载」。

    Private I18nLatestVersion As String = ""
    Private I18nLatestCheckedTick As Long = 0
    Private I18nLatestChecking As Boolean = False

    ''' <summary>按当前的本地/远端版本号刷新右下角标记。</summary>
    Private Sub UpdateI18nVersionUi()
        If LabI18nVersion Is Nothing Then Return
        If Not DstI18nTool.IsInstalled Then
            LabI18nVersion.Visibility = Visibility.Collapsed
            Return
        End If
        LabI18nVersion.Visibility = Visibility.Visible
        Dim Installed As String = DstI18nTool.InstalledVersion
        Dim Latest As String = I18nLatestVersion
        If Installed = "" OrElse Latest = "" Then
            '缺一头就判断不了新旧：没有安装记录就显示未知，没查到远端就只显示版本号
            LabI18nVersion.Text = If(Installed = "", "版本未知", "版本 " & Installed)
            LabI18nVersion.ClearValue(TextBlock.ForegroundProperty)
            LabI18nVersion.Opacity = 0.55
            Return
        End If
        LabI18nVersion.Opacity = 1
        If String.Equals(Installed, Latest, StringComparison.OrdinalIgnoreCase) Then
            LabI18nVersion.Text = "版本 " & Installed & "（已是最新）"
            LabI18nVersion.Foreground = New MyColor(33, 177, 33)
        Else
            LabI18nVersion.Text = "版本 " & Installed & "（可更新至 " & Latest & "）"
            LabI18nVersion.Foreground = New MyColor(226, 45, 31)
        End If
    End Sub

    ''' <summary>查一次远端版本号，10 分钟内不重复查，避免每次进页面都去打 GitHub 接口。</summary>
    Private Sub CheckI18nLatestVersion(Optional IsForce As Boolean = False)
        If I18nLatestChecking Then Return
        If Not IsForce AndAlso I18nLatestCheckedTick > 0 AndAlso GetTimeMs() - I18nLatestCheckedTick < 600000 Then Return
        I18nLatestChecking = True
        RunInThread(
        Sub()
            Dim Latest As String = ""
            Try
                Latest = DstI18nTool.FetchLatestVersion()
            Catch ex As Exception
                Logger.Warn(ex, "检查汉化工具最新版本失败")
            End Try
            RunInUi(
            Sub()
                I18nLatestChecking = False
                I18nLatestCheckedTick = GetTimeMs()
                If Latest <> "" Then I18nLatestVersion = Latest
                UpdateI18nVersionUi()
            End Sub)
        End Sub)
    End Sub

    ''' <summary>按「装没装」「开没开」重排按钮与状态文案。</summary>
    Private Sub RefreshI18nUi()
        If LabI18nState Is Nothing Then Return
        Dim Installed As Boolean = DstI18nTool.IsInstalled
        Dim Running As Boolean = DstI18nTool.IsRunning
        BtnI18nDownload.Text = If(Installed, "重新下载", "下载此程序")
        BtnI18nDownload.IsEnabled = Not Running
        BtnI18nStart.IsEnabled = Installed AndAlso Not Running
        BtnI18nStart.Visibility = If(Running, Visibility.Collapsed, Visibility.Visible)
        BtnI18nStop.Visibility = If(Running, Visibility.Visible, Visibility.Collapsed)
        BtnI18nOpen.Visibility = If(Running, Visibility.Visible, Visibility.Collapsed)
        If Not Installed Then
            LabI18nState.Text = "还没有安装汉化工具，点「下载此程序」获取（约 10 MB）。"
        ElseIf Running Then
            If LabI18nState.Text = "" OrElse LabI18nState.Text.StartsWithF("还没有安装") Then
                LabI18nState.Text = "汉化工具正在运行。"
            End If
        End If
        UpdateI18nVersionUi()
        If Installed Then CheckI18nLatestVersion()
    End Sub

#Region "nokeys"

    '远端最新版本号；空串表示还没查到
    Private NkLatestVersion As String = ""
    Private NkLatestCheckedTick As Long = 0
    Private NkLatestChecking As Boolean = False

    ''' <summary>
    ''' 按本机实际状态刷新卡片：装没装决定按钮，版本对比决定版本号颜色。
    ''' </summary>
    Private Sub RefreshNkUi()
        If BtnNkInstall Is Nothing OrElse LabNkVersion Is Nothing Then Return

        Dim Installed As Boolean = DstNoKeys.IsInstalled
        Dim Version As String = If(Installed, DstNoKeys.InstalledVersion, "")
        '没查到远端版本时不能断言「最新」，只如实显示本地版本
        Dim Outdated As Boolean = Installed AndAlso NkLatestVersion <> "" AndAlso
                                  DstNoKeys.IsNewerVersion(NkLatestVersion, Version)

        BtnNkInstall.Visibility = If(Installed, Visibility.Collapsed, Visibility.Visible)
        BtnNkUpdate.Visibility = If(Outdated, Visibility.Visible, Visibility.Collapsed)
        BtnNkUninstall.Visibility = If(Installed, Visibility.Visible, Visibility.Collapsed)
        BtnNkOpen.Visibility = If(Installed, Visibility.Visible, Visibility.Collapsed)

        LabNkVersion.Visibility = Visibility.Visible
        If Not Installed Then
            '没装时右下角显示能装到的最新版，让用户知道会装成哪一版
            LabNkState.Text = "尚未安装。"
            LabNkVersion.Text = If(NkLatestVersion = "", "最新版本未知", "最新版本 " & NkLatestVersion)
            LabNkVersion.ClearValue(TextBlock.ForegroundProperty)
            LabNkVersion.Opacity = 0.55
            Return
        End If

        If Version = "" Then
            LabNkState.Text = "已安装，但读不到版本号。"
            LabNkVersion.Text = "版本未知"
            LabNkVersion.ClearValue(TextBlock.ForegroundProperty)
            LabNkVersion.Opacity = 0.55
        ElseIf Outdated Then
            LabNkState.Text = "检测到新版本，可以更新。"
            LabNkVersion.Text = "版本 " & Version & "（可更新至 " & NkLatestVersion & "）"
            LabNkVersion.Opacity = 1
            LabNkVersion.Foreground = New MyColor(226, 45, 31)
        ElseIf NkLatestVersion = "" Then
            LabNkState.Text = "已安装。暂时查询不到最新版本，可稍后重试。"
            LabNkVersion.Text = "版本 " & Version
            LabNkVersion.ClearValue(TextBlock.ForegroundProperty)
            LabNkVersion.Opacity = 0.55
        Else
            LabNkState.Text = "已安装，且已是最新版本。"
            LabNkVersion.Text = "版本 " & Version & "（已是最新）"
            LabNkVersion.Opacity = 1
            LabNkVersion.Foreground = New MyColor(33, 177, 33)
        End If
    End Sub

    ''' <summary>
    ''' 后台查一次远端最新版本号，查完回到界面刷新。
    ''' <para>
    ''' 十分钟内不重复查：卡片每次切换回本页都会触发一次，
    ''' 每次都打 GitHub 的话匿名配额很快就没了。
    ''' </para>
    ''' </summary>
    Private Sub CheckNkLatestVersion(Optional IsForce As Boolean = False)
        If NkLatestChecking Then Return
        If Not IsForce AndAlso NkLatestCheckedTick > 0 AndAlso GetTimeMs() - NkLatestCheckedTick < 600000 Then Return
        NkLatestChecking = True
        RunInThread(
        Sub()
            Dim Latest As String = ""
            Try
                Latest = DstNoKeys.FetchLatestVersion()
            Catch ex As Exception
                Logger.Warn(ex, "查询 NoKeys 最新版本失败")
            End Try
            RunInUi(
            Sub()
                NkLatestChecking = False
                '查询失败不清掉上一次的结果，避免网络抖一下就把「有新版本」抹了
                If Latest <> "" Then
                    NkLatestVersion = Latest
                    NkLatestCheckedTick = GetTimeMs()
                End If
                RefreshNkUi()
            End Sub)
        End Sub)
    End Sub

    Private Sub BtnNkInstall_Click(sender As Object, e As EventArgs) Handles BtnNkInstall.Click
        StartNkInstall("安装 NoKeys")
    End Sub

    Private Sub BtnNkUpdate_Click(sender As Object, e As EventArgs) Handles BtnNkUpdate.Click
        StartNkInstall("更新 NoKeys")
    End Sub

    ''' <summary>
    ''' 下载并安装，进度交给任务列表；装完（或失败）回到本页刷新卡片。
    ''' </summary>
    Private Sub StartNkInstall(Desc As String)
        If Not (BtnNkInstall.IsEnabled AndAlso BtnNkUpdate.IsEnabled) Then Return
        '安装器会覆盖 %LOCALAPPDATA%\Programs\NoKeys 里的程序，正在跑的话必须先关
        If DstNoKeys.IsRunning Then
            If MyMsgBox("NoKeys 正在运行，安装会覆盖它的程序文件。" & vbCrLf &
                        "请先右键托盘图标退出 NoKeys，然后再继续。", "NoKeys 正在运行", "知道了", IsWarn:=True) <> 1 Then Return
        End If
        BtnNkInstall.IsEnabled = False
        BtnNkUpdate.IsEnabled = False
        LabNkState.Text = Desc & "中，请在安装窗口中确认，进度见右下角任务列表……"
        Try
            Dim Combo As LoaderCombo(Of Integer) = DstNoKeys.DownloadAndInstall()
            AddHandler Combo.OnStateChangedUi,
                Sub(Loader As LoaderBase, NewState As LoadState, OldState As LoadState)
                    If NewState <> LoadState.Finished AndAlso NewState <> LoadState.Failed AndAlso NewState <> LoadState.Canceled Then Return
                    BtnNkInstall.IsEnabled = True
                    BtnNkUpdate.IsEnabled = True
                    If NewState = LoadState.Finished Then
                        RefreshNkUi()
                        CheckNkLatestVersion(IsForce:=True)
                    ElseIf NewState = LoadState.Failed Then
                        Dim Reason As String = If(Loader.Error Is Nothing, "未知原因", Loader.Error.Message)
                        RefreshNkUiVersionOnly("安装失败：" & Reason)
                    Else
                        RefreshNkUiVersionOnly("已取消安装。")
                    End If
                End Sub
        Catch ex As Exception
            BtnNkInstall.IsEnabled = True
            BtnNkUpdate.IsEnabled = True
            LabNkState.Text = "安装失败：" & ex.Message
            Logger.Warn(ex, "启动 NoKeys 安装失败")
        End Try
    End Sub

    ''' <summary>失败时先按真实状态刷新，再把结果文字覆盖上去。</summary>
    Private Sub RefreshNkUiVersionOnly(Message As String)
        RefreshNkUi()
        LabNkState.Text = Message
    End Sub

    Private Sub BtnNkUninstall_Click(sender As Object, e As EventArgs) Handles BtnNkUninstall.Click
        If MyMsgBox("确定要卸载 NoKeys 吗？" & vbCrLf & "卸载时会弹出它自带的确认窗口。",
                    "卸载 NoKeys", "卸载", "取消", IsWarn:=True) <> 1 Then Return

        BtnNkUninstall.IsEnabled = False
        LabNkState.Text = "正在卸载，请在卸载窗口中确认……"
        RunInThread(
        Sub()
            Dim ErrText As String = ""
            Try
                DstNoKeys.Uninstall().WaitForExit()
            Catch ex As Exception
                ErrText = ex.Message
                Logger.Warn(ex, "卸载 NoKeys 失败")
            End Try
            RunInUi(
            Sub()
                BtnNkUninstall.IsEnabled = True
                RefreshNkUi()
                If ErrText <> "" Then LabNkState.Text = "卸载失败：" & ErrText
            End Sub)
        End Sub)
    End Sub

    Private Sub BtnNkOpen_Click(sender As Object, e As EventArgs) Handles BtnNkOpen.Click
        Try
            DstNoKeys.Launch()
        Catch ex As Exception
            Logger.Error(ex, "打开 NoKeys 失败", LogBehavior.Alert)
        End Try
    End Sub

    Private Sub BtnNkGuide_Click(sender As Object, e As EventArgs) Handles BtnNkGuide.Click
        Hint("NoKeys 的教程尚未发布", HintType.Blue)
    End Sub

#End Region

#Region "DeepseekCE"

    ''' <summary>把 DeepseekCE 卡片滚进视野，供外部引导跳转后调用。</summary>
    Public Sub ScrollToDsc()
        CardDsc?.BringIntoView()
    End Sub

    '远端最新版本号；空串表示还没查到
    Private DscLatestVersion As String = ""
    Private DscLatestCheckedTick As Long = 0
    Private DscLatestChecking As Boolean = False

    ''' <summary>
    ''' 按本机实际状态刷新卡片：装没装决定按钮，版本对比决定版本号颜色。
    ''' </summary>
    Private Sub RefreshDscUi()
        If BtnDscInstall Is Nothing OrElse LabDscVersion Is Nothing Then Return

        Dim Installed As Boolean = DstDeepseekCe.IsInstalled
        Dim Version As String = If(Installed, DstDeepseekCe.InstalledVersion, "")
        '没查到远端版本时不能断言「最新」，只如实显示本地版本
        Dim Outdated As Boolean = Installed AndAlso DscLatestVersion <> "" AndAlso
                                  DstDeepseekCe.IsNewerVersion(DscLatestVersion, Version)

        BtnDscInstall.Visibility = If(Installed, Visibility.Collapsed, Visibility.Visible)
        BtnDscUninstall.Visibility = If(Installed, Visibility.Visible, Visibility.Collapsed)
        BtnDscOpen.Visibility = If(Installed, Visibility.Visible, Visibility.Collapsed)
        BtnDscUpdate.Visibility = If(Outdated, Visibility.Visible, Visibility.Collapsed)

        If Not Installed Then
            LabDscState.Text = "尚未安装。点击「安装」获取最新版本。"
            LabDscVersion.Visibility = Visibility.Collapsed
            Return
        End If

        LabDscVersion.Visibility = Visibility.Visible
        If Version = "" Then
            LabDscState.Text = "已安装，但读不到版本号。"
            LabDscVersion.Text = "版本未知"
            LabDscVersion.ClearValue(TextBlock.ForegroundProperty)
            LabDscVersion.Opacity = 0.55
        ElseIf Outdated Then
            LabDscState.Text = "检测到新版本，可以更新。"
            LabDscVersion.Text = "版本 " & Version & "（可更新至 " & DscLatestVersion & "）"
            LabDscVersion.Opacity = 1
            LabDscVersion.Foreground = New MyColor(226, 45, 31)
        ElseIf DscLatestVersion = "" Then
            LabDscState.Text = "已安装。暂时查询不到最新版本，可稍后重试。"
            LabDscVersion.Text = "版本 " & Version
            LabDscVersion.ClearValue(TextBlock.ForegroundProperty)
            LabDscVersion.Opacity = 0.55
        Else
            LabDscState.Text = "已安装，且已是最新版本。"
            LabDscVersion.Text = "版本 " & Version & "（已是最新）"
            LabDscVersion.Opacity = 1
            LabDscVersion.Foreground = New MyColor(33, 177, 33)
        End If
    End Sub

    ''' <summary>
    ''' 后台查一次远端最新版本号，查完回到界面刷新。
    ''' <para>
    ''' 十分钟内不重复查：卡片每次切换回本页都会触发一次，
    ''' 每次都打 GitHub 的话匿名配额很快就没了。
    ''' </para>
    ''' </summary>
    Private Sub CheckDscLatestVersion(Optional IsForce As Boolean = False)
        If DscLatestChecking Then Return
        If Not IsForce AndAlso DscLatestCheckedTick > 0 AndAlso GetTimeMs() - DscLatestCheckedTick < 600000 Then Return
        DscLatestChecking = True
        RunInThread(
        Sub()
            Dim Latest As String = ""
            Try
                Latest = DstDeepseekCe.FetchLatestVersion()
            Catch ex As Exception
                Logger.Warn(ex, "查询 Deepseek CE 最新版本失败")
            End Try
            RunInUi(
            Sub()
                DscLatestChecking = False
                '查询失败不清掉上一次的结果，避免网络抖一下就把「有新版本」抹了
                If Latest <> "" Then
                    DscLatestVersion = Latest
                    DscLatestCheckedTick = GetTimeMs()
                End If
                RefreshDscUi()
            End Sub)
        End Sub)
    End Sub

    Private Sub BtnDscInstall_Click(sender As Object, e As EventArgs) Handles BtnDscInstall.Click
        StartDscInstall("安装 Deepseek CE")
    End Sub

    Private Sub BtnDscUpdate_Click(sender As Object, e As EventArgs) Handles BtnDscUpdate.Click
        StartDscInstall("更新 Deepseek CE")
    End Sub

    ''' <summary>
    ''' 下载并安装，进度交给任务列表；装完（或失败）回到本页刷新卡片。
    ''' </summary>
    Private Sub StartDscInstall(Desc As String)
        If Not (BtnDscInstall.IsEnabled AndAlso BtnDscUpdate.IsEnabled) Then Return
        BtnDscInstall.IsEnabled = False
        BtnDscUpdate.IsEnabled = False
        LabDscState.Text = Desc & "中，进度见右下角任务列表……"
        Try
            Dim Combo As LoaderCombo(Of Integer) = DstDeepseekCe.DownloadAndInstall()
            AddHandler Combo.OnStateChangedUi,
                Sub(Loader As LoaderBase, NewState As LoadState, OldState As LoadState)
                    If NewState <> LoadState.Finished AndAlso NewState <> LoadState.Failed AndAlso NewState <> LoadState.Canceled Then Return
                    BtnDscInstall.IsEnabled = True
                    BtnDscUpdate.IsEnabled = True
                    If NewState = LoadState.Finished Then
                        RefreshDscUi()
                        CheckDscLatestVersion(IsForce:=True)
                    ElseIf NewState = LoadState.Failed Then
                        Dim Reason As String = If(Loader.Error Is Nothing, "未知原因", Loader.Error.Message)
                        RefreshDscUiVersionOnly("安装失败：" & Reason)
                    Else
                        RefreshDscUiVersionOnly("已取消安装。")
                    End If
                End Sub
        Catch ex As Exception
            BtnDscInstall.IsEnabled = True
            BtnDscUpdate.IsEnabled = True
            LabDscState.Text = "安装失败：" & ex.Message
            Logger.Warn(ex, "启动 Deepseek CE 安装失败")
        End Try
    End Sub

    ''' <summary>失败时先按真实状态刷新，再把结果文字覆盖上去。</summary>
    Private Sub RefreshDscUiVersionOnly(Message As String)
        RefreshDscUi()
        LabDscState.Text = Message
    End Sub

    Private Sub BtnDscUninstall_Click(sender As Object, e As EventArgs) Handles BtnDscUninstall.Click
        If MyMsgBox("确定要卸载 Deepseek CE 吗？" & vbCrLf & "卸载后「询问 AI」等按钮将无法使用。",
                    "卸载 Deepseek CE", "卸载", "取消", IsWarn:=True) <> 1 Then Return

        BtnDscUninstall.IsEnabled = False
        LabDscState.Text = "正在卸载……"
        RunInThread(
        Sub()
            Dim ErrText As String = ""
            Try
                DstDeepseekCe.Uninstall()
            Catch ex As Exception
                ErrText = ex.Message
                Logger.Warn(ex, "卸载 Deepseek CE 失败")
            End Try
            RunInUi(
            Sub()
                BtnDscUninstall.IsEnabled = True
                RefreshDscUi()
                If ErrText <> "" Then LabDscState.Text = "卸载失败：" & ErrText
            End Sub)
        End Sub)
    End Sub

    Private Sub BtnDscOpen_Click(sender As Object, e As EventArgs) Handles BtnDscOpen.Click
        Try
            DstDeepseekCe.Launch("")
        Catch ex As Exception
            Logger.Error(ex, "打开 Deepseek CE 失败", LogBehavior.Alert)
        End Try
    End Sub

#End Region

    Private Const DlTaskDialogAnimation As String = "PageOtherTest DlTaskDialog"
    Private DlTaskFormReady As Boolean = False
    Private DlTaskFileNameAuto As Boolean = True
    Private DlTaskUpdatingFileName As Boolean = False
    Private DlTaskPingTimer As DispatcherTimer
    Private DlTaskPingCts As CancellationTokenSource
    Private DlTaskPingVersion As Integer = 0
    Private DlActiveTaskCount As Integer = 0

    Private Sub PageOtherTest_PageExit() Handles Me.PageExit
        If PanDlTaskDialog.Visibility = Visibility.Visible Then CloseDlTaskDialog(True)
    End Sub

    Private Shared Function GetDefaultDlFolder() As String
        Return Paths.Base & "PCL\Downloads\"
    End Function

    Private Sub BtnDlStart_Click(sender As Object, e As EventArgs) Handles BtnDlStart.Click
        OpenDlTaskDialog()
    End Sub

    ''' <summary>打开本页内的下载任务配置面板，不进入全局弹窗队列。</summary>
    Private Sub OpenDlTaskDialog()
        AniStop(DlTaskDialogAnimation)
        DlTaskFormReady = False
        DlTaskUpdatingFileName = True
        TextDlTaskUrl.Text = ""
        TextDlTaskFolder.Text = GetDefaultDlFolder()
        TextDlTaskFileName.Text = ""
        TextDlTaskHeaders.Text = ""
        TextDlTaskSpeed.Text = ""
        TextDlTaskThreads.Text = ""
        TextDlTaskThreads.HintText = $"跟随全局（{NetTaskThreadLimit}）"
        DlTaskUpdatingFileName = False
        DlTaskFileNameAuto = True
        LabDlTaskError.Text = ""
        LabDlTaskHeaderError.Text = ""
        LabDlTaskHeaderError.Visibility = Visibility.Collapsed
        SetDlTaskAdvanced(False, False)
        SetDlTaskPingState(0, "输入链接后自动检测连通性")
        DlTaskFormReady = True

        PanDlTaskDialog.Visibility = Visibility.Visible
        PanDlTaskDialog.UpdateLayout()
        DlTaskDialogBorder.MaxHeight = Math.Max(240, PanDlTaskDialog.ActualHeight - 26)
        DlTaskDialogBorder.Opacity = 0
        DlTaskDialogTransform.Y = 18
        AniStart({
            AaOpacity(DlTaskDialogBorder, 1, 140),
            AaTranslateY(DlTaskDialogBorder, -DlTaskDialogTransform.Y, 230, 0, New AniEaseOutFluent)
        }, DlTaskDialogAnimation)
        TextDlTaskUrl.Focus()
    End Sub

    Private Sub CloseDlTaskDialog(Immediate As Boolean)
        If PanDlTaskDialog.Visibility <> Visibility.Visible Then Return
        DlTaskFormReady = False
        CancelDlTaskPing()
        AniStop(DlTaskDialogAnimation)
        If Immediate Then
            PanDlTaskDialog.Visibility = Visibility.Collapsed
            DlTaskDialogBorder.Opacity = 1
            DlTaskDialogTransform.Y = 18
            Return
        End If
        AniStart({
            AaOpacity(DlTaskDialogBorder, -DlTaskDialogBorder.Opacity, 90),
            AaTranslateY(DlTaskDialogBorder, 12, 90),
            AaCode(
                Sub()
                    PanDlTaskDialog.Visibility = Visibility.Collapsed
                    DlTaskDialogBorder.Opacity = 1
                    DlTaskDialogTransform.Y = 18
                End Sub,, True)
        }, DlTaskDialogAnimation)
    End Sub

    Private Sub BtnDlTaskClose_Click(sender As Object, e As EventArgs) Handles BtnDlTaskClose.Click
        CloseDlTaskDialog(False)
    End Sub

    Private Sub BtnDlTaskCancel_Click(sender As Object, e As EventArgs) Handles BtnDlTaskCancel.Click
        CloseDlTaskDialog(False)
    End Sub

    Private Sub PanDlTaskDialog_MouseLeftButtonDown(sender As Object, e As MouseButtonEventArgs) Handles PanDlTaskDialog.MouseLeftButtonDown
        If e.OriginalSource Is PanDlTaskDialog Then CloseDlTaskDialog(False)
    End Sub

    Private Sub PanDlTaskDialog_PreviewKeyDown(sender As Object, e As KeyEventArgs) Handles PanDlTaskDialog.PreviewKeyDown
        If e.Key = Key.Escape Then
            CloseDlTaskDialog(False)
            e.Handled = True
        End If
    End Sub

    Private Sub BtnDlTaskFolderPick_Click(sender As Object, e As EventArgs) Handles BtnDlTaskFolderPick.Click
        Dim Picked As String = Dialogs.SelectFolder("选择文件保存位置", False).FirstOrDefault
        If Not String.IsNullOrWhiteSpace(Picked) Then TextDlTaskFolder.Text = PathUtils.AddSlashSuffix(Picked)
    End Sub

    Private Sub BtnDlTaskAdvanced_MouseLeftButtonDown(sender As Object, e As MouseButtonEventArgs) Handles BtnDlTaskAdvanced.MouseLeftButtonDown
        SetDlTaskAdvanced(PanDlTaskAdvanced.Visibility <> Visibility.Visible, True)
        e.Handled = True
    End Sub

    Private Sub SetDlTaskAdvanced(Expand As Boolean, Animate As Boolean)
        AniStop("PageOtherTest DlTaskAdvancedPanel")
        AniStop("PageOtherTest DlTaskAdvancedChevron")
        PanDlTaskAdvanced.Visibility = If(Expand, Visibility.Visible, Visibility.Collapsed)
        PanDlTaskAdvanced.Opacity = 1
        PanDlTaskAdvanced.RenderTransform = Nothing
        If Animate AndAlso Expand Then
            PanDlTaskAdvanced.Opacity = 0
            PanDlTaskAdvanced.RenderTransform = New TranslateTransform(0, -6)
            AniStart({
                AaOpacity(PanDlTaskAdvanced, 1, 150),
                AaTranslateY(PanDlTaskAdvanced, 6, 180, 0, New AniEaseOutFluent)
            }, "PageOtherTest DlTaskAdvancedPanel")
        End If
        Dim Chevron As RotateTransform = TryCast(PathDlTaskAdvanced.RenderTransform, RotateTransform)
        If Chevron Is Nothing Then
            Chevron = New RotateTransform(0)
            PathDlTaskAdvanced.RenderTransform = Chevron
        End If
        Dim TargetAngle As Double = If(Expand, 180, 0)
        If Animate Then
            AniStart(AaRotateTransform(PathDlTaskAdvanced, TargetAngle - Chevron.Angle, 180, 0, New AniEaseOutFluent),
                     "PageOtherTest DlTaskAdvancedChevron")
        Else
            Chevron.Angle = TargetAngle
        End If
    End Sub

    Private Sub TextDlTaskUrl_TextChanged(sender As Object, e As TextChangedEventArgs) Handles TextDlTaskUrl.TextChanged
        If Not DlTaskFormReady Then Return
        LabDlTaskError.Text = ""
        If DlTaskFileNameAuto Then
            DlTaskUpdatingFileName = True
            Dim Url As String = If(TextDlTaskUrl.Text, "").Trim()
            TextDlTaskFileName.Text = If(Url = "", "", DstDownloadTask.GuessFileName(Url))
            DlTaskUpdatingFileName = False
        End If
        ScheduleDlTaskPing()
    End Sub

    Private Sub TextDlTaskFileName_TextChanged(sender As Object, e As TextChangedEventArgs) Handles TextDlTaskFileName.TextChanged
        If DlTaskUpdatingFileName OrElse Not DlTaskFormReady Then Return
        DlTaskFileNameAuto = False
        LabDlTaskError.Text = ""
    End Sub

    Private Sub TextDlTaskFolder_TextChanged(sender As Object, e As TextChangedEventArgs) Handles TextDlTaskFolder.TextChanged
        If DlTaskFormReady Then LabDlTaskError.Text = ""
    End Sub

    Private Sub TextDlTaskHeaders_TextChanged(sender As Object, e As TextChangedEventArgs) Handles TextDlTaskHeaders.TextChanged
        If Not DlTaskFormReady Then Return
        LabDlTaskHeaderError.Visibility = Visibility.Collapsed
        LabDlTaskError.Text = ""
        ScheduleDlTaskPing()
    End Sub

    Private Sub TextDlTaskSpeed_TextChanged(sender As Object, e As TextChangedEventArgs) Handles TextDlTaskSpeed.TextChanged
        If DlTaskFormReady Then LabDlTaskError.Text = ""
    End Sub

    Private Sub TextDlTaskThreads_TextChanged(sender As Object, e As TextChangedEventArgs) Handles TextDlTaskThreads.TextChanged
        If DlTaskFormReady Then LabDlTaskError.Text = ""
    End Sub

    Private Sub BtnDlTaskPing_Click(sender As Object, e As EventArgs) Handles BtnDlTaskPing.Click
        If DlTaskPingTimer IsNot Nothing Then DlTaskPingTimer.Stop()
        StartDlTaskPing()
    End Sub

    Private Sub ScheduleDlTaskPing()
        If Not DlTaskFormReady OrElse PanDlTaskDialog.Visibility <> Visibility.Visible Then Return
        If DlTaskPingTimer Is Nothing Then
            DlTaskPingTimer = New DispatcherTimer With {.Interval = TimeSpan.FromMilliseconds(550)}
            AddHandler DlTaskPingTimer.Tick, AddressOf DlTaskPingTimer_Tick
        End If
        DlTaskPingTimer.Stop()
        DlTaskPingTimer.Start()
    End Sub

    Private Sub DlTaskPingTimer_Tick(sender As Object, e As EventArgs)
        DlTaskPingTimer.Stop()
        StartDlTaskPing()
    End Sub

    Private Sub CancelDlTaskPing()
        Interlocked.Increment(DlTaskPingVersion)
        If DlTaskPingTimer IsNot Nothing Then DlTaskPingTimer.Stop()
        If DlTaskPingCts IsNot Nothing Then
            Try
                DlTaskPingCts.Cancel()
            Catch
            End Try
            DlTaskPingCts = Nothing
        End If
    End Sub

    ''' <summary>后台探测链接是否可访问；结果回来时若链接/请求头已变，旧结果会被丢弃。</summary>
    Private Sub StartDlTaskPing()
        If DlTaskPingTimer IsNot Nothing Then DlTaskPingTimer.Stop()
        If DlTaskPingCts IsNot Nothing Then
            Try
                DlTaskPingCts.Cancel()
            Catch
            End Try
            DlTaskPingCts = Nothing
        End If
        Dim Version As Integer = Interlocked.Increment(DlTaskPingVersion)
        Dim Url As String = If(TextDlTaskUrl.Text, "").Trim()
        If Not IsDlTaskHttpUrl(Url) Then
            SetDlTaskPingState(0, "输入链接后自动检测连通性")
            Return
        End If
        Dim Headers As Dictionary(Of String, String) = Nothing
        Dim HeaderError As String = ""
        If Not DstDownloadTask.ParseHeaders(TextDlTaskHeaders.Text, Headers, HeaderError) Then
            ShowDlTaskHeaderError(HeaderError)
            If PanDlTaskAdvanced.Visibility <> Visibility.Visible Then SetDlTaskAdvanced(True, True)
            SetDlTaskPingState(0, "请先修正请求头格式")
            Return
        End If
        LabDlTaskHeaderError.Visibility = Visibility.Collapsed
        SetDlTaskPingState(0, "正在检测连接…")
        Dim Cts As New CancellationTokenSource
        DlTaskPingCts = Cts
        RunInThread(
        Sub()
            Dim Reachable As Boolean = False
            Try
                Reachable = NetProbeDownloadUrl(Url, Headers, 8000, Cts.Token)
            Finally
                Cts.Dispose()
            End Try
            RunInUi(
            Sub()
                If Version <> DlTaskPingVersion OrElse PanDlTaskDialog.Visibility <> Visibility.Visible Then Return
                SetDlTaskPingState(If(Reachable, 1, -1), If(Reachable, "可连接", "无法ping通"))
            End Sub)
        End Sub)
    End Sub

    Private Sub SetDlTaskPingState(State As Integer, Text As String)
        LabDlTaskPing.Text = Text
        Select Case State
            Case 1
                LabDlTaskPing.SetResourceReference(TextBlock.ForegroundProperty, "ColorBrush3")
                LabDlTaskPing.Opacity = 1
            Case -1
                LabDlTaskPing.SetResourceReference(TextBlock.ForegroundProperty, "ColorBrushRedLight")
                LabDlTaskPing.Opacity = 1
            Case Else
                LabDlTaskPing.SetResourceReference(TextBlock.ForegroundProperty, "ColorBrushGray2")
                LabDlTaskPing.Opacity = 0.7
        End Select
    End Sub

    Private Shared Function IsDlTaskHttpUrl(Url As String) As Boolean
        Dim Parsed As Uri = Nothing
        If Not Uri.TryCreate(Url, UriKind.Absolute, Parsed) Then Return False
        If String.IsNullOrWhiteSpace(Parsed.Host) Then Return False
        Return Parsed.Scheme.Equals("http", StringComparison.OrdinalIgnoreCase) OrElse
               Parsed.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase)
    End Function

    Private Sub ShowDlTaskHeaderError(Text As String)
        LabDlTaskHeaderError.Text = Text
        LabDlTaskHeaderError.Visibility = Visibility.Visible
    End Sub

    Private Sub SetDlTaskError(Text As String, Optional FocusTarget As Control = Nothing)
        LabDlTaskError.Text = Text
        FocusTarget?.Focus()
    End Sub

    Private Sub BtnDlTaskCreate_Click(sender As Object, e As EventArgs) Handles BtnDlTaskCreate.Click
        LabDlTaskError.Text = ""
        LabDlTaskHeaderError.Visibility = Visibility.Collapsed

        Dim Url As String = If(TextDlTaskUrl.Text, "").Trim()
        If Url = "" Then
            SetDlTaskError("请先输入下载链接。", TextDlTaskUrl)
            Return
        End If
        If Not IsDlTaskHttpUrl(Url) Then
            SetDlTaskError("请输入以 http:// 或 https:// 开头的有效下载链接。", TextDlTaskUrl)
            Return
        End If

        Dim FolderText As String = If(TextDlTaskFolder.Text, "").Trim()
        If FolderText = "" Then
            SetDlTaskError("请选择文件保存位置。", TextDlTaskFolder)
            Return
        End If
        If Not IO.Path.IsPathRooted(FolderText) Then
            SetDlTaskError("文件保存位置需要填写完整路径。", TextDlTaskFolder)
            Return
        End If
        Dim FullFolder As String
        Try
            FullFolder = IO.Path.GetFullPath(FolderText)
        Catch ex As Exception
            SetDlTaskError("文件保存位置无效：" & ex.Message, TextDlTaskFolder)
            Return
        End Try
        If IO.File.Exists(FullFolder) Then
            SetDlTaskError("文件保存位置指向了一个文件，请选择文件夹。", TextDlTaskFolder)
            Return
        End If

        Dim FileName As String = If(TextDlTaskFileName.Text, "").Trim()
        Dim NameError As String = DstDownloadTask.ValidateFileName(FileName)
        If NameError <> "" Then
            SetDlTaskError(NameError, TextDlTaskFileName)
            Return
        End If

        Dim Headers As Dictionary(Of String, String) = Nothing
        Dim HeaderError As String = ""
        If Not DstDownloadTask.ParseHeaders(TextDlTaskHeaders.Text, Headers, HeaderError) Then
            SetDlTaskAdvanced(True, False)
            ShowDlTaskHeaderError(HeaderError)
            SetDlTaskError("请求头格式有误，请检查高级设置。", TextDlTaskHeaders)
            Return
        End If

        Dim SpeedBytes As Long = 0
        Dim SpeedError As String = ""
        If Not DstDownloadTask.ParseSpeedLimitKb(TextDlTaskSpeed.Text, SpeedBytes, SpeedError) Then
            SetDlTaskAdvanced(True, False)
            SetDlTaskError(SpeedError, TextDlTaskSpeed)
            Return
        End If

        Dim ThreadCount As Integer = 0
        Dim ThreadError As String = ""
        If Not DstDownloadTask.ParseThreadCount(TextDlTaskThreads.Text, ThreadCount, ThreadError) Then
            SetDlTaskAdvanced(True, False)
            SetDlTaskError(ThreadError, TextDlTaskThreads)
            Return
        End If

        Dim AvailableName As String
        Dim Target As String
        Try
            AvailableName = DstDownloadTask.GetAvailableFileName(FullFolder, FileName)
            Target = IO.Path.Combine(FullFolder, AvailableName)
        Catch ex As Exception
            SetDlTaskError("无法生成保存路径：" & ex.Message, TextDlTaskFolder)
            Return
        End Try

        CloseDlTaskDialog(False)
        DlActiveTaskCount += 1
        LabDlState.Text = $"已创建下载任务：{AvailableName}，正在准备…"
        RunInThread(Sub() RunDlDownloadTask(Url, FullFolder, Target, AvailableName, Headers, SpeedBytes, ThreadCount))
    End Sub

    Private Sub RunDlDownloadTask(Url As String, TargetFolder As String, Target As String, DisplayName As String,
                                  Headers As Dictionary(Of String, String), SpeedBytes As Long, ThreadCount As Integer)
        Dim Succeeded As Boolean = False
        Dim Canceled As Boolean = False
        Dim ErrorText As String = ""
        Dim Combo As LoaderCombo(Of Object) = Nothing
        Try
            DirectoryUtils.Create(TargetFolder)
            Dim DownloadFile As New NetFile({Url}, Target) With {
                .RequestHeaders = Headers,
                .SpeedLimitBytes = SpeedBytes,
                .MaxThreadCount = ThreadCount
            }
            Dim Fetch As New LoaderDownload("下载 " & DisplayName, New List(Of NetFile) From {DownloadFile}) With {.ProgressWeight = 1}
            '必须包进 LoaderCombo 再挂到 LoaderTaskbar，任务管理器里才能看到进度与取消按钮。
            Combo = New LoaderCombo(Of Object)("下载 " & DisplayName, New List(Of LoaderBase) From {Fetch})
            Combo.Start()
            LoaderTaskbarAdd(Combo)
            RunInUi(
            Sub()
                If FrmMain?.BtnExtraDownload IsNot Nothing Then
                    FrmMain.BtnExtraDownload.ShowRefresh()
                    FrmMain.BtnExtraDownload.Ribble()
                End If
                If DlActiveTaskCount > 0 Then LabDlState.Text = $"正在下载：{DisplayName}，可在右下角任务管理查看进度。"
            End Sub)
            '不能用 Combo.WaitForExit：它内部会再调一次 Start，对已结束的组合加载器等于重新跑一遍。
            Do While Combo.State = LoadState.Loading
                Thread.Sleep(20)
            Loop
            If Combo.State = LoadState.Canceled Then
                Canceled = True
            ElseIf Combo.State = LoadState.Finished Then
                Succeeded = True
            Else
                ErrorText = If(Combo.Error Is Nothing, "下载失败", Combo.Error.Message)
            End If
        Catch ex As OperationCanceledException
            Canceled = True
        Catch ex As Exception
            ErrorText = ex.Message
        Finally
            RunInUi(Sub() FinishDlDownloadTaskUi(Target, DisplayName, Succeeded, Canceled, ErrorText))
        End Try
    End Sub

    Private Sub FinishDlDownloadTaskUi(Target As String, DisplayName As String, Succeeded As Boolean, Canceled As Boolean, ErrorText As String)
        DlActiveTaskCount = Math.Max(0, DlActiveTaskCount - 1)
        If Succeeded Then
            Logger.Info($"下载完成：{Target}")
            LabDlState.Text = If(DlActiveTaskCount > 0,
                                 $"「{DisplayName}」下载完成，仍有 {DlActiveTaskCount} 个下载任务进行中。",
                                 "已保存到：" & Target)
            Hint("下载完成：" & DisplayName, HintType.Green)
        ElseIf Canceled Then
            Logger.Info($"下载已取消：{Target}")
            LabDlState.Text = If(DlActiveTaskCount > 0,
                                 $"「{DisplayName}」已取消，仍有 {DlActiveTaskCount} 个下载任务进行中。",
                                 "已取消下载：" & DisplayName)
        Else
            If ErrorText = "" Then ErrorText = "未知错误"
            Logger.Warn($"下载器下载失败（{Target}）：{ErrorText}")
            LabDlState.Text = If(DlActiveTaskCount > 0,
                                 $"「{DisplayName}」下载失败，仍有 {DlActiveTaskCount} 个下载任务进行中。",
                                 "下载失败：" & ErrorText)
            Hint("下载失败：" & ErrorText, HintType.Red)
        End If
    End Sub

    ''' <summary>打开下载文件所在的文件夹。目录不存在就先建出来，避免点了没反应。</summary>
    Private Sub BtnDlFolder_Click(sender As Object, e As EventArgs) Handles BtnDlFolder.Click
        Try
            Dim Folder As String = GetDefaultDlFolder()
            DirectoryUtils.Create(Folder)
            OpenExplorer(Folder)
        Catch ex As Exception
            Logger.Warn(ex, "打开下载文件夹失败")
            Hint("打开下载文件夹失败：" & ex.Message, HintType.Red)
        End Try
    End Sub

    Private Sub BtnMusicSetup_Click(sender As Object, e As EventArgs) Handles BtnMusicSetup.Click
        FrmMain.PageChange(New FormMain.PageStackData With {.Page = FormMain.PageType.MusicSetup})
    End Sub

#End Region

#Region "内存优化"

    '底层全在 DstMemoryCore 里，这里只负责把结果显示出来与收集用户操作。
    '每次进入页面刷新一次列表；正在回收时禁用按钮，避免连点。

    ''' <summary>是否正在回收工作集。</summary>
    Private MemTrimming As Boolean = False
    '百宝箱里是紧凑卡片，只列最值得处理的几项，不再把十几行进程撑成一整条长列表。
    Private Const MemListRows As Integer = 5

    Private Sub BtnMemTrim_Click(sender As Object, e As EventArgs) Handles BtnMemTrim.Click
        If MemTrimming Then Return
        MemTrimming = True
        BtnMemTrim.IsEnabled = False
        BtnMemRefresh.IsEnabled = False
        LabMemHint.Text = "正在回收各进程的工作集……"
        RunInThread(
        Sub()
            Try
                Dim Result As DstTrimResult = DstMemoryCore.TrimWorkingSets()
                Logger.Info($"内存优化完成：回收 {Result.TrimmedCount} 个进程，跳过 {Result.SkippedCount} 个，" &
                            $"耗时 {Result.ElapsedMs}ms，可用内存增量 {FormatMemorySize(Result.FreedBytes)}")
                RunInUi(
                Sub()
                    MemTrimming = False
                    BtnMemTrim.IsEnabled = True
                    BtnMemRefresh.IsEnabled = True
                    If Result.FreedBytes > 0 Then
                        LabMemHint.Text = $"已回收 {Result.TrimmedCount} 个进程的工作集，可用内存增加约 {FormatMemorySize(Result.FreedBytes)}。"
                        Hint("内存优化完成，可用内存增加约 " & FormatMemorySize(Result.FreedBytes), HintType.Green)
                    Else
                        LabMemHint.Text = $"已回收 {Result.TrimmedCount} 个进程的工作集，但可用内存没有明显增加。"
                        Hint("已回收工作集，但可用内存没有明显增加", HintType.Blue)
                    End If
                    RefreshMemoryUi()
                End Sub)
            Catch ex As Exception
                Logger.Warn(ex, "内存优化失败")
                RunInUi(
                Sub()
                    MemTrimming = False
                    BtnMemTrim.IsEnabled = True
                    BtnMemRefresh.IsEnabled = True
                    LabMemHint.Text = "内存优化失败：" & ex.Message
                    Hint("内存优化失败：" & ex.Message, HintType.Red)
                End Sub)
            End Try
        End Sub)
    End Sub

    Private Sub BtnMemRefresh_Click(sender As Object, e As EventArgs) Handles BtnMemRefresh.Click
        RefreshMemoryUi()
    End Sub

    ''' <summary>重新读取物理内存与高占用进程，重画列表。</summary>
    Private Sub RefreshMemoryUi()
        If PanMemList Is Nothing Then Return
        Dim Snapshot As DstMemorySnapshot = DstMemoryCore.GetSnapshot()
        If Snapshot Is Nothing Then
            LabMemUsage.Text = "读取内存占用失败"
            LabMemDetail.Text = ""
            Return
        End If
        LabMemUsage.Text = $"已用 {FormatMemorySize(Snapshot.UsedBytes)} / {FormatMemorySize(Snapshot.TotalBytes)}（{Snapshot.LoadPercent}%）"
        LabMemDetail.Text = $"可用 {FormatMemorySize(Snapshot.AvailableBytes)}。仅列出当前登录会话中的程序，结束前请确认已保存工作。"

        PanMemList.Children.Clear()
        Dim Items As List(Of DstProcessMemory) = DstMemoryCore.GetTopProcesses(MemListRows)
        If Items.Count = 0 Then
            PanMemList.Children.Add(New TextBlock With {
                .Text = "当前没有占用超过 64 MB 的程序。",
                .FontSize = 12, .Opacity = 0.55, .Margin = New Thickness(8, 6, 0, 6)
            })
            Return
        End If
        For Each Item In Items
            PanMemList.Children.Add(BuildMemRow(Item))
        Next
    End Sub

    ''' <summary>一行：进程名 / 占用 / 结束按钮。受保护的进程只显示原因，不给按钮。</summary>
    Private Function BuildMemRow(Item As DstProcessMemory) As FrameworkElement
        Dim Row As New Border With {
            .Height = 32, .CornerRadius = New CornerRadius(4),
            .Margin = New Thickness(0, 0, 0, 2), .Padding = New Thickness(8, 0, 4, 0),
            .Background = Brushes.Transparent
        }
        Dim Grid As New Grid
        Grid.ColumnDefinitions.Add(New ColumnDefinition With {.Width = New GridLength(1, GridUnitType.Star)})
        Grid.ColumnDefinitions.Add(New ColumnDefinition With {.Width = GridLength.Auto})
        Grid.ColumnDefinitions.Add(New ColumnDefinition With {.Width = GridLength.Auto})

        Dim Name As New TextBlock With {
            .Text = Item.Name, .FontSize = 12.5,
            .VerticalAlignment = VerticalAlignment.Center,
            .TextTrimming = TextTrimming.CharacterEllipsis
        }
        If Item.IsProtected Then Name.Opacity = 0.5
        Grid.Children.Add(Name)

        Dim Usage As New TextBlock With {
            .Text = FormatMemorySize(Item.WorkingSetBytes), .FontSize = 11.5, .Opacity = 0.55,
            .VerticalAlignment = VerticalAlignment.Center, .Margin = New Thickness(10, 0, 10, 0)
        }
        Grid.SetColumn(Usage, 1)
        Grid.Children.Add(Usage)

        If Item.IsProtected Then
            '不能结束的进程：把原因写出来，比摆一个点不动的按钮诚实
            Dim Why As New TextBlock With {
                .Text = "受保护", .FontSize = 11, .Opacity = 0.4,
                .VerticalAlignment = VerticalAlignment.Center, .Width = 64,
                .TextAlignment = TextAlignment.Right, .ToolTip = Item.Reason
            }
            Grid.SetColumn(Why, 2)
            Grid.Children.Add(Why)
        Else
            Dim BtnKill As New MyButton With {
                .Text = "结束", .Height = 24, .MinWidth = 60,
                .ColorType = MyButton.ColorState.Red,
                .VerticalAlignment = VerticalAlignment.Center,
                .ToolTip = $"结束 {Item.Name}（PID {Item.Pid}），它当前占用 {FormatMemorySize(Item.WorkingSetBytes)}"
            }
            Dim Target As DstProcessMemory = Item
            AddHandler BtnKill.Click, Sub()
                                          KillMemoryProcess(Target)
                                      End Sub
            Grid.SetColumn(BtnKill, 2)
            Grid.Children.Add(BtnKill)
        End If

        Row.Child = Grid
        If Not Item.IsProtected Then
            AddHandler Row.MouseEnter, Sub() Row.Background = New SolidColorBrush(BackColorSub)
            AddHandler Row.MouseLeave, Sub() Row.Background = Brushes.Transparent
        End If
        Return Row
    End Function

    ''' <summary>确认后结束进程。失败时如实说明原因，不静默吞掉。</summary>
    Private Sub KillMemoryProcess(Item As DstProcessMemory)
        If Item Is Nothing Then Return
        If MyMsgBox($"确定要结束「{Item.Name}」吗？（PID {Item.Pid}，占用 {FormatMemorySize(Item.WorkingSetBytes)}）" & vbCrLf &
                    vbCrLf & "未保存的内容会丢失，请确认没有正在进行的工作。" & vbCrLf &
                    "如果这是系统或安全软件，结束它可能导致异常。",
                    "结束进程", "结束进程", "取消", IsWarn:=True) <> 1 Then Return

        Dim ErrorMessage As String = DstMemoryCore.KillProcess(Item.Pid)
        If ErrorMessage = "" Then
            Logger.Info($"已结束进程：{Item.Name}（PID {Item.Pid}），占用 {FormatMemorySize(Item.WorkingSetBytes)}")
            Hint($"已结束 {Item.Name}", HintType.Green)
        Else
            Logger.Warn($"结束进程失败：{Item.Name}（PID {Item.Pid}）：{ErrorMessage}")
            Hint($"结束 {Item.Name} 失败：{ErrorMessage}", HintType.Red)
        End If
        '给系统一点时间回收资源，立刻读到的数字才接近真实
        Thread.Sleep(200)
        RefreshMemoryUi()
    End Sub

#End Region

End Class
