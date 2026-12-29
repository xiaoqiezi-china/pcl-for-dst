Imports System.Windows.Media.Imaging
Imports System.Windows.Threading

''' <summary>
''' 群聊 → 查看消息。渲染最近消息，按 10 秒轮询增量同步，历史只在内存里累加。
''' </summary>
Public Class PageGroupInfo

    '已经收到的消息（跨多次刷新累加，不丢历史）
    Private ReadOnly AllMessages As New ObjectModel.ObservableCollection(Of DstBot.DstMessage)
    '真正绑定到界面的窗口：只保留最近几十条，渲染量与总条数无关
    Private ReadOnly Visible As New ObjectModel.ObservableCollection(Of DstBot.DstMessage)
    Private Const VisibleMax As Integer = 60
    '窗口起点在 AllMessages 里的下标
    Private ViewStart As Integer
    Private ReadOnly SeenKeys As New HashSet(Of String)
    Private SyncTimer As DispatcherTimer
    Private LastError As String = ""

    Private Sub PageGroupInfo_Loaded(sender As Object, e As RoutedEventArgs) Handles Me.Loaded
        '交给虚拟化面板：只有滚到可见范围的行才会真正渲染
        BtnSelectCancelChat.Logo = Logo.IconButtonCross
        PanChat.ItemsSource = Visible
        '先把本地缓存铺出来，再联网增量同步
        LoadCache()
        Refresh(False)
        '每 10 秒同步一次
        If SyncTimer Is Nothing Then
            SyncTimer = New DispatcherTimer With {.Interval = TimeSpan.FromSeconds(10)}
            AddHandler SyncTimer.Tick, Sub() Refresh(True)
        End If
        If Not SyncTimer.IsEnabled Then SyncTimer.Start()
    End Sub

    ''' <summary>从本地缓存恢复历史（跨启动保留）。</summary>
    Private Sub LoadCache()
        Dim G As DstGroup = DstBot.SelectedGroup
        If G Is Nothing Then Return
        If AllMessages.Count > 0 Then Return
        Dim CacheGroupId As String = G.GroupId
        '读文件 + 解析 JSON 都不该占 UI 线程
        RunInThread(
        Sub()
            Dim Cached As List(Of DstBot.DstMessage) = DstBot.LoadChatCache(CacheGroupId)
            RunInUi(
            Sub()
                '读盘期间可能已经切群了，这份缓存直接作废
                If DstBot.GroupNo <> CacheGroupId Then Return
                If AllMessages.Count > 0 Then Return
                For Each Item In Cached
                    If SeenKeys.Add(Item.Key) Then AllMessages.Add(Item)
                Next
                If AllMessages.Count > 0 Then
                    TrimHistory()
                    AppendMessages(True)
                End If
            End Sub)
        End Sub)
    End Sub

    Private Sub PageGroupInfo_Unloaded(sender As Object, e As RoutedEventArgs) Handles Me.Unloaded
        If SyncTimer IsNot Nothing Then SyncTimer.Stop()
        ExitSelectMode(False)
    End Sub

    ''' <summary>离线模式：整页只留一个上线按钮，其它内容全部隐藏。</summary>
    Public Sub ApplyOfflineUi()
        If PanOffline Is Nothing Then Return
        Dim Offline As Boolean = DstBot.IsOffline
        If Offline Then ExitSelectMode(False)
        PanOffline.Visibility = If(Offline, Visibility.Visible, Visibility.Collapsed)
        CardChat.Visibility = If(Offline, Visibility.Collapsed, Visibility.Visible)
    End Sub

    Private Sub BtnGoOnlineChat_Click(sender As Object, e As EventArgs) Handles BtnGoOnlineChat.Click
        If BtnGoOnlineChat.IsEnabled = False Then Return
        BtnGoOnlineChat.IsEnabled = False
        BtnGoOnlineChat.Text = "正在连接"
        RunInThread(
        Sub()
            Dim Ok As Boolean = DstBot.GoOnline()
            RunInUi(
            Sub()
                BtnGoOnlineChat.IsEnabled = True
                BtnGoOnlineChat.Text = "上线"
                If Ok Then
                    Hint("已回到在线模式", HintType.Green, False)
                    ApplyOfflineUi()
                    If FrmLaunchLeft IsNot Nothing Then FrmLaunchLeft.RefreshDependentViewsAfterModeChange()
                    Refresh(Silent:=False)
                Else
                    Hint("远程服务不可用", HintType.Red)
                End If
            End Sub)
        End Sub)
    End Sub
    ''' <summary>换群后清掉当前对话内容，重新按新群拉取。</summary>
    Public Sub ReloadForGroupChange()
        Try
            ExitSelectMode(False)
            '把上一个群留下的所有状态清空：消息、可见窗口、去重集合、渲染计数、请求令牌
            IsFetching = False
            AllMessages.Clear()
            Visible.Clear()
            SeenKeys.Clear()
            ViewStart = 0
            RestoringOlderPage = False
            LastError = ""
            '绑定 ItemsSource 后只清空 Visible，不能再直接操作 PanChat.Items。
            UpdateHeader()
            LoadCache()
            Refresh(Silent:=False)
        Catch ex As Exception
            Logger.Warn(ex, "换群后重载聊天失败")
        End Try
    End Sub
    Private Sub BtnChatRefresh_Click(sender As Object, e As EventArgs) Handles BtnChatRefresh.Click
        Refresh(False)
    End Sub

    '聊天记录同时最多保留这么多条（内存与控件都算），超出的从最旧的开始丢
    Private Const MaxMessages As Integer = 300
    '是否有一个请求在路上，避免定时器和手动刷新叠在一起
    Private IsFetching As Boolean

    ''' <summary>拉一次消息。Silent 为 True 时用于自动轮询，不打断界面。</summary>
    Private Sub Refresh(Silent As Boolean)
        '注意：这里不能因为上一个请求还没回来就 return。
        '否则切群时旧请求占着 IsFetching，新群的第一次请求会被直接吞掉，
        '然后旧请求带着上一个群的消息回填——正是“串群残留”的来源。
        Dim G As DstGroup = DstBot.SelectedGroup
        If G Is Nothing Then
            LabChatTitle.Text = "还没有选择群，去 设置 → 机器人 里选一个"
            Return
        End If
        If Not DstBot.IsQqBound Then
            LabChatTitle.Text = "绑定 QQ 后才能查看群消息"
            Return
        End If
        If Not Silent Then LabChatTitle.Text = "正在获取群消息……"
        IsFetching = True
        '群号必须跟着这次请求一起传下去。用共享字段的话，
        '切群后新一轮请求会把字段改成新群号，旧请求回来照样能通过校验，于是串群。
        Dim ReqGroup As String = G.GroupId
        DstBot.FetchMessages(ReqGroup,
            Sub(List_, Err) OnMessages(ReqGroup, List_, Err))
    End Sub

    ''' <summary>
    ''' 一批消息回来了。GroupId 是发起请求时的群号；与当前群不一致就整包丢弃。
    ''' </summary>
    Private Sub OnMessages(GroupId As String, List_ As List(Of DstBot.DstMessage), Err As String)
        If GroupId <> DstBot.GroupNo Then Return
        IsFetching = False
        If Err <> "" Then
            LastError = Err
            LabChatTitle.Text = "获取失败：" & Err
            Return
        End If
        LastError = ""
        Dim Added As Integer = 0
        If List_ IsNot Nothing Then
            For Each Item In List_
                If SeenKeys.Add(Item.Key) Then
                    AllMessages.Add(Item)
                    Added += 1
                End If
            Next
        End If
        If Added > 0 Then
            TrimHistory()
            '多选时保持当前快照，后台仍照常收消息和写缓存。
            If IsSelecting Then
                UpdateHeader()
            Else
                AppendMessages()
            End If
            '有新消息才落盘；写文件放后台线程，别卡 UI。
            '用请求时的群号，防止把 A 群的消息写进 B 群的缓存文件
            Dim Snapshot As New List(Of DstBot.DstMessage)(AllMessages)
            RunInThread(Sub() DstBot.SaveChatCache(GroupId, Snapshot))
        Else
            UpdateHeader()
        End If
    End Sub

    ''' <summary>超出上限时从最旧的开始丢；虚拟化面板会自动回收对应控件。</summary>
    Private Sub TrimHistory()
        If AllMessages.Count <= MaxMessages Then Return
        Dim RemoveCount As Integer = AllMessages.Count - MaxMessages
        For i = 1 To RemoveCount
            AllMessages.RemoveAt(0)
        Next
        '去重集合也跟着瘦身，避免长期运行越来越大
        If SeenKeys.Count > MaxMessages * 2 Then
            SeenKeys.Clear()
            For Each M In AllMessages
                SeenKeys.Add(M.Key)
            Next
        End If
    End Sub

    ''' <summary>把 AllMessages 末尾同步进可见窗口，界面只渲染最近的 VisibleMax 条。</summary>
    Private Sub AppendMessages(Optional Force As Boolean = False)
        Dim Follow As Boolean = Force OrElse IsNearBottom()
        '以消息本身对齐，避免历史满 300 条后总数不变却继续显示旧窗口。
        Dim First = If(Visible.Count = 0, -1, AllMessages.IndexOf(Visible(0)))
        If Force OrElse First < 0 Then
            Visible.Clear()
            ViewStart = If(Follow, Math.Max(0, AllMessages.Count - VisibleMax), 0)
        Else
            ViewStart = First
            If Follow Then
                While Visible.Count > 0 AndAlso AllMessages.Count - ViewStart > VisibleMax
                    Visible.RemoveAt(0)
                    ViewStart += 1
                End While
                ViewStart = Math.Max(ViewStart, AllMessages.Count - VisibleMax)
            End If
        End If
        For i = ViewStart + Visible.Count To AllMessages.Count - 1
            Visible.Add(AllMessages(i))
        Next
        UpdateHeader()
        If Follow Then
            Dispatcher.BeginInvoke(Sub()
                                       If Not IsSelecting Then PanChatScroll.ScrollToEnd()
                                   End Sub, DispatcherPriority.Loaded)
        End If
    End Sub

    ''' <summary>往上翻到头时再多加载一页更早的消息。</summary>
    Private Sub LoadOlderPage()
        If ViewStart <= 0 Then
            Hint("没有更早的消息了", HintType.Blue)
            Return
        End If
        Dim History As IList(Of DstBot.DstMessage) = If(IsSelecting, SelectionSnapshot, DirectCast(AllMessages, IList(Of DstBot.DstMessage)))
        Dim NewStart As Integer = Math.Max(0, ViewStart - VisibleMax)
        Dim Prepended As Integer = ViewStart - NewStart
        ViewStart = NewStart
        RestoringOlderPage = True
        For i = 1 To Prepended
            Visible.Insert(0, History(NewStart + Prepended - i))
        Next
    End Sub

    Private RestoringOlderPage As Boolean
    ''' <summary>滚到最顶部时自动往前补一页，历史仍旧可翻。</summary>
    Private Sub PanChatScroll_ScrollChanged(sender As Object, e As ScrollChangedEventArgs)
        If RestoringOlderPage AndAlso e.ExtentHeightChange <> 0 Then
            RestoringOlderPage = False
            If e.ExtentHeightChange > 0 AndAlso e.VerticalOffset <= 2 Then PanChatScroll.ScrollToVerticalOffset(e.VerticalOffset + e.ExtentHeightChange)
        ElseIf e.VerticalChange < 0 AndAlso e.VerticalOffset <= 2 AndAlso ViewStart > 0 Then
            LoadOlderPage()
        End If
    End Sub
    Private Function IsNearBottom() As Boolean
        Return PanChatScroll.VerticalOffset + PanChatScroll.ViewportHeight >= PanChatScroll.ExtentHeight - 60
    End Function

    Private Sub UpdateHeader()
        Dim G As DstGroup = DstBot.SelectedGroup
        Dim Name As String = If(G Is Nothing, "群", G.GroupName)
        LabChatTitle.Text = Name
        LabChatQuota.Text = $"已加载 {AllMessages.Count} 条   ·   配额 {DstBot.ChatQuotaLeft}/16"
        BtnChatSelect.IsEnabled = AllMessages.Count > 0
    End Sub


    '头像缓存：内存 + 磁盘（磁盘里是压好的 96px JPEG，几 KB 而已）
    Private Shared ReadOnly AvatarCache As New Dictionary(Of String, BitmapImage)
    Private Shared ReadOnly AvatarLoading As New HashSet(Of String)

    ''' <summary>把头像挂到指定 Border 上。缓存命中立即显示，否则后台下载后回填。</summary>
    Private Sub ApplyAvatar(Target As Border, Qq As String)
        If Target Is Nothing OrElse Qq = "" Then Return
        Target.Tag = Qq '标记当前属于谁，虚拟化回收后防止错位
        '1. 内存缓存
        SyncLock AvatarCache
            Dim Cached As BitmapImage = Nothing
            If AvatarCache.TryGetValue(Qq, Cached) Then
                Target.Background = New ImageBrush(Cached) With {.Stretch = Stretch.UniformToFill}
                Return
            End If
        End SyncLock
        '2. 磁盘缓存：本地小文件，解码很快，可以直接在 UI 线程做
        Dim FilePath As String = DstBot.AvatarCacheFile(Qq)
        If FilePath <> "" AndAlso FileUtils.Exists(FilePath) Then
            Dim Bmp As BitmapImage = LoadAvatarFile(FilePath)
            If Bmp IsNot Nothing Then
                CacheAvatar(Qq, Bmp)
                Target.Background = New ImageBrush(Bmp) With {.Stretch = Stretch.UniformToFill}
                Return
            End If
        End If
        '3. 都没有：后台抓取，避免卡住界面
        SyncLock AvatarLoading
            If Not AvatarLoading.Add(Qq) Then Return '已经在下了
        End SyncLock
        RunInThread(
        Sub()
            Try
                Dim Saved As String = DstBot.EnsureAvatarFile(Qq)
                If Saved = "" Then Return
                Dim Bmp As BitmapImage = LoadAvatarFile(Saved)
                If Bmp Is Nothing Then Return
                CacheAvatar(Qq, Bmp)
                RunInUi(
                Sub()
                    '控件可能已被虚拟化回收给别人了，比对一下
                    If Target.Tag IsNot Nothing AndAlso Target.Tag.ToString() = Qq Then
                        Target.Background = New ImageBrush(Bmp) With {.Stretch = Stretch.UniformToFill}
                    End If
                End Sub)
            Catch ex As Exception
                Logger.Info($"加载头像失败：{Qq}，{ex.Message}")
            Finally
                SyncLock AvatarLoading
                    AvatarLoading.Remove(Qq)
                End SyncLock
            End Try
        End Sub)
    End Sub

    Private Function LoadAvatarFile(FilePath As String) As BitmapImage
        Try
            Dim Bmp As New BitmapImage()
            Bmp.BeginInit()
            Bmp.UriSource = New Uri(FilePath, UriKind.Absolute)
            Bmp.CacheOption = BitmapCacheOption.OnLoad
            Bmp.DecodePixelWidth = 68 '34px 显示，2 倍屏按 68 解码足够
            Bmp.EndInit()
            Bmp.Freeze()
            Return Bmp
        Catch ex As Exception
            Return Nothing
        End Try
    End Function

    ''' <summary>头像缓存上限，超过后按最早写入的顺序淘汰，避免整体清空导致整屏重载。</summary>
    Private Const AvatarCacheMax As Integer = 200
    Private Shared ReadOnly AvatarCacheOrder As New Queue(Of String)

    Private Sub CacheAvatar(Qq As String, Bmp As BitmapImage)
        SyncLock AvatarCache
            If Not AvatarCache.ContainsKey(Qq) Then
                '已满：从最早的开始淘汰，一次腾出 1/4 的量，减少淘汰频率
                If AvatarCacheOrder.Count >= AvatarCacheMax Then
                    Dim DropCount As Integer = Math.Max(1, AvatarCacheMax \ 4)
                    For i = 1 To DropCount
                        If AvatarCacheOrder.Count = 0 Then Exit For
                        AvatarCache.Remove(AvatarCacheOrder.Dequeue())
                    Next
                End If
                AvatarCacheOrder.Enqueue(Qq)
            End If
            AvatarCache(Qq) = Bmp
        End SyncLock
    End Sub
    Friend Function BuildMessageRow(Item As DstBot.DstMessage, IsMine As Boolean) As FrameworkElement
        Dim Row As New Grid
        Row.ColumnDefinitions.Add(New ColumnDefinition With {.Width = GridLength.Auto})
        Row.ColumnDefinitions.Add(New ColumnDefinition With {.Width = New GridLength(1, GridUnitType.Star)})
        Row.ColumnDefinitions.Add(New ColumnDefinition With {.Width = GridLength.Auto})

        '头像
        Dim Avatar As New Border With {
            .Width = 34, .Height = 34, .CornerRadius = New CornerRadius(17),
            .VerticalAlignment = VerticalAlignment.Top, .Margin = New Thickness(0, 2, 8, 0),
            .Background = New SolidColorBrush(BackColorSub)
        }
        ApplyAvatar(Avatar, Item.UserQq)

        '气泡
        Dim Bubble As New Border With {
            .CornerRadius = New CornerRadius(8),
            .Padding = New Thickness(11, 8, 11, 9),
            .MaxWidth = 430,
            .HorizontalAlignment = If(IsMine, HorizontalAlignment.Right, HorizontalAlignment.Left),
            .Background = New SolidColorBrush(If(IsMine, BubbleMineBack, BubbleOtherBack))
        }
        Dim Inner As New StackPanel
        Inner.Children.Add(New TextBlock With {
            .Text = Item.UserName & If(Item.TimeText = "", "", "　" & Item.TimeText),
            .FontSize = 11, .Opacity = 0.85, .Margin = New Thickness(0, 0, 0, 4),
            .Foreground = New SolidColorBrush(If(IsMine, BubbleMineText, BubbleMetaText)),
            .HorizontalAlignment = If(IsMine, HorizontalAlignment.Right, HorizontalAlignment.Left)
        })
        Inner.Children.Add(BuildContent(Item.Content, IsMine))
        Bubble.Child = Inner

        If IsMine Then
            Grid.SetColumn(Bubble, 1)
            Row.Children.Add(Bubble)
            Grid.SetColumn(Avatar, 2)
            Avatar.Margin = New Thickness(8, 2, 0, 0)
            Row.Children.Add(Avatar)
        Else
            Row.Children.Add(Avatar)
            Grid.SetColumn(Bubble, 1)
            Row.Children.Add(Bubble)
        End If
        Return Row
    End Function

    ''' <summary>把一条消息的 CQ 内容渲染成 文本 / 图片 / 视频 / 文件。</summary>
    Private Function BuildContent(Content As String, IsMine As Boolean) As FrameworkElement
        '整条是卡片 JSON（有的后端不加 CQ 包裹，甚至前面还带一段残片）
        Dim Card As FrameworkElement = TryBuildCard(Content)
        If Card IsNot Nothing Then Return Card
        Dim Segments = DstBot.ParseCq(Content)
        Dim Panel As New WrapPanel With {.MaxWidth = 400}
        Dim TextBrush As New SolidColorBrush(If(IsMine, BubbleMineText, BubbleOtherText))
        If Segments.Count = 0 Then
            Panel.Children.Add(New TextBlock With {.Text = "", .FontSize = 13})
            Return Panel
        End If
        For Each Seg In Segments
            Select Case Seg.Kind
                Case "text"
                    If Seg.Text.Trim() <> "" Then
                        Panel.Children.Add(New TextBlock With {
                            .Text = Seg.Text, .FontSize = 13, .LineHeight = 20, .Foreground = TextBrush,
                            .TextWrapping = TextWrapping.Wrap, .Margin = New Thickness(0, 0, 2, 2)
                        })
                    End If
                Case "at"
                    Panel.Children.Add(New TextBlock With {
                        .Text = Seg.Text, .FontSize = 13, .Margin = New Thickness(0, 0, 3, 2),
                        .Foreground = If(IsMine, TextBrush, New SolidColorBrush(Color3))
                    })
                Case "face"
                    Panel.Children.Add(New TextBlock With {.Text = "[表情]", .FontSize = 13, .Foreground = TextBrush, .Opacity = 0.75, .Margin = New Thickness(0, 0, 3, 2)})
                Case "image"
                    Panel.Children.Add(BuildImageBlock(Seg.Url))
                Case "json"
                    Panel.Children.Add(BuildJsonCard(Seg.Text))
                Case "xml"
                    Panel.Children.Add(BuildXmlCard(Seg.Text))
                Case "video"
                    Panel.Children.Add(BuildPlaceholder("▶ 视频", BackColorSub))
                Case "file"
                    If DstBot.IsVideoFile(Seg.FileName) AndAlso Seg.Url.StartsWithF("http") Then
                        Panel.Children.Add(BuildVideoBlock(Seg.FileName, Seg.Url, Seg.FileSize))
                    ElseIf DstBot.IsImageFile(Seg.FileName) AndAlso Seg.Url.StartsWithF("http") Then
                        Panel.Children.Add(BuildImageBlock(Seg.Url))
                    Else
                        Panel.Children.Add(BuildPlaceholder("📄 " & If(Seg.FileName = "", "文件", Seg.FileName), BackColorSub))
                    End If
                Case "record"
                    Panel.Children.Add(BuildPlaceholder("🎤 语音", BackColorSub))
                Case Else
                    Panel.Children.Add(New TextBlock With {.Text = Seg.Text, .FontSize = 13, .Foreground = TextBrush, .Opacity = 0.7, .Margin = New Thickness(0, 0, 3, 2)})
            End Select
        Next
        Return Panel
    End Function

    Private Function BuildImageBlock(Url As String) As FrameworkElement
        If String.IsNullOrWhiteSpace(Url) Then Return BuildPlaceholder("[图片]", BackColorSub)
        Dim Img As New Image With {
            .MaxWidth = 220, .MaxHeight = 240, .Stretch = Stretch.Uniform,
            .Margin = New Thickness(0, 2, 3, 3), .Cursor = Cursors.Hand,
            .ToolTip = "点击放大预览"
        }
        Try
            Dim Bmp As New BitmapImage()
            Bmp.BeginInit()
            Bmp.UriSource = New Uri(Url, UriKind.Absolute)
            Bmp.CacheOption = BitmapCacheOption.OnLoad
            Bmp.DecodePixelWidth = 440
            Bmp.EndInit()
            Img.Source = Bmp
        Catch ex As Exception
            Return BuildPlaceholder("[图片]", BackColorSub)
        End Try
        Dim Wrap As New Border With {
            .CornerRadius = New CornerRadius(6), .ClipToBounds = True,
            .Margin = New Thickness(0, 2, 3, 3), .Child = Img
        }
        '点击放大
        AddHandler Img.MouseLeftButtonUp, Sub(s As Object, e As MouseButtonEventArgs)
                                              e.Handled = True
                                              OpenPreview(Url)
                                          End Sub
        AttachImageMenu(Wrap, Url)
        Return Wrap
    End Function

    ''' <summary>给消息里的图片挂右键菜单：另存为 / 设置为背景 / 发送给 AI。</summary>
    Private Sub AttachImageMenu(Target As FrameworkElement, Url As String)
        Dim Menu As New ContextMenu()
        Dim ItemSave As New MenuItem With {.Header = "另存为"}
        AddHandler ItemSave.Click, Sub() SaveImageAs(Url)
        Dim ItemBack As New MenuItem With {.Header = "设置为背景"}
        AddHandler ItemBack.Click, Sub() SetImageAsBackground(Url)
        Dim ItemAi As New MenuItem With {.Header = "发送给AI"}
        AddHandler ItemAi.Click, Sub() SendChatImageToAi(Url)
        Menu.Items.Add(ItemSave)
        Menu.Items.Add(ItemBack)
        Menu.Items.Add(ItemAi)
        Target.ContextMenu = Menu
    End Sub

    ''' <summary>
    ''' 把一张群图片交给 Deepseek CE。
    ''' <para>
    ''' QQ 的图片地址不是本地文件，得先落到临时目录才能作为附件；
    ''' 只发这张图，不带文字也不改客户端的搜索/思考开关。
    ''' </para>
    ''' </summary>
    Private Sub SendChatImageToAi(Url As String)
        RunInThread(
        Sub()
            Try
                Dim Folder As String = PathTemp & "ChatImages\"
                DirectoryUtils.Create(Folder)
                Dim Target As String = Folder & "群图片-" & Date.Now.ToString("yyyyMMdd-HHmmss-fff") & "." & GuessImageExtension(Url)
                NetDownloadByClient(Url, Target, SimulateBrowserHeaders:=True)
                RunInUi(
                Sub()
                    If Not DstAi.AskFilesOnly({Target}) Then Return
                End Sub)
            Catch ex As Exception
                Logger.Warn(ex, "把群图片交给 AI 失败")
                RunInUi(Sub() Hint("发送给 AI 失败：" & ex.Message, HintType.Red))
            End Try
        End Sub)
    End Sub

    ''' <summary>从地址里猜扩展名；猜不到按 jpg 处理（WPF 解码不看扩展名）。</summary>
    Private Function GuessImageExtension(Url As String) As String
        Try
            Dim PathOnly As String = Url.Split("?"c)(0)
            Dim Dot As Integer = PathOnly.LastIndexOf("."c)
            If Dot >= 0 AndAlso PathOnly.Length - Dot <= 6 Then
                Dim Ext As String = PathOnly.Substring(Dot + 1).ToLowerInvariant()
                If Ext.Length >= 2 AndAlso Ext.All(Function(C) Char.IsLetterOrDigit(C)) Then Return Ext
            End If
        Catch
        End Try
        Return "jpg"
    End Function

    ''' <summary>另存为：直接走 HTTPS 取文件。</summary>
    Private Sub SaveImageAs(Url As String)
        Try
            Dim Dialog As New Microsoft.Win32.SaveFileDialog With {
                .Title = "保存图片",
                .FileName = "群图片-" & Date.Now.ToString("yyyyMMdd-HHmmss") & "." & GuessImageExtension(Url),
                .Filter = "图片文件|*.png;*.jpg;*.jpeg;*.gif;*.webp;*.bmp|所有文件|*.*"}
            If Dialog.ShowDialog() <> True Then Return
            Dim Target As String = Dialog.FileName
            RunInThread(
            Sub()
                Try
                    '不用多线程下载引擎：QQ 图片地址不一定支持分段请求，
                    '走分片反而会失败，这里直接一次性取回整个文件
                    NetDownloadByClient(Url, Target, SimulateBrowserHeaders:=True)
                    RunInUi(Sub() Hint("已保存：" & PathUtils.GetLastPart(Target), HintType.Green))
                Catch ex As Exception
                    Logger.Warn(ex, "保存群图片失败")
                    RunInUi(Sub() Hint("保存失败：" & ex.Message, HintType.Red))
                End Try
            End Sub)
        Catch ex As Exception
            Logger.Warn(ex, "打开保存对话框失败")
        End Try
    End Sub

    ''' <summary>
    ''' 设置为背景：把图片存进 PCL\Pictures\，再调一次「刷新背景图片」那套逻辑。
    ''' <para>
    ''' 不另做一套背景机制：存进去之后完全交给设置页那个按钮的流程，
    ''' 以后那块的逻辑怎么改，这里都跟着走。
    ''' </para>
    ''' </summary>
    Private Sub SetImageAsBackground(Url As String)
        RunInThread(
        Sub()
            Try
                Dim Folder As String = Paths.Base & "PCL\Pictures\"
                DirectoryUtils.Create(Folder)
                '同名文件不覆盖：同一秒点两次也不至于互相踩
                Dim Target As String = Folder & "群图片-" & Date.Now.ToString("yyyyMMdd-HHmmss") & "." & GuessImageExtension(Url)
                '同上：单次 HTTPS 直接取回，避免分片下载在 CDN 上失败
                NetDownloadByClient(Url, Target, SimulateBrowserHeaders:=True)
                '存完就执行「刷新背景图片」按钮那套逻辑
                RunInUi(Sub() PageSetupUI.BackgroundRefresh(True, True))
            Catch ex As Exception
                Logger.Warn(ex, "下载背景图片失败")
                RunInUi(Sub() Hint("设置为背景失败：" & ex.Message, HintType.Red))
            End Try
        End Sub)
    End Sub

    Private Sub OpenPreview(Url As String)
        Try
            Dim Win As New WindowImagePreview(Url)
            Win.ShowDialog()
        Catch ex As Exception
            Logger.Warn(ex, "打开图片预览失败")
            Hint("图片预览失败：" & ex.Message, HintType.Red)
        End Try
    End Sub


    Private Function BuildPlaceholder(Text As String, Back As MyColor) As FrameworkElement
        Return New Border With {
            .CornerRadius = New CornerRadius(4),
            .Background = New SolidColorBrush(Back),
            .Padding = New Thickness(8, 5, 8, 5),
            .Margin = New Thickness(0, 2, 3, 3),
            .Child = New TextBlock With {.Text = Text, .FontSize = 12.5, .Opacity = 0.85}
        }
    End Function

    ''' <summary>视频文件：显示可点击的播放块，点开独立窗口播放。</summary>
    Private Function BuildVideoBlock(FileName As String, Url As String, Optional ExpectedSize As Long = 0) As FrameworkElement
        Dim Shell As New Border With {
            .CornerRadius = New CornerRadius(6),
            .Background = New SolidColorBrush(BackColorSub),
            .BorderBrush = New SolidColorBrush(Color3),
            .BorderThickness = New Thickness(1),
            .Margin = New Thickness(0, 3, 3, 3),
            .Padding = New Thickness(10, 8, 12, 8),
            .Cursor = Cursors.Hand,
            .ToolTip = "点击播放"
        }
        Dim Row As New StackPanel With {.Orientation = Orientation.Horizontal}
        Row.Children.Add(New TextBlock With {
            .Text = "▶", .FontSize = 18, .Margin = New Thickness(2, 0, 10, 0),
            .VerticalAlignment = VerticalAlignment.Center,
            .Foreground = New SolidColorBrush(Color3)
        })
        Dim Texts As New StackPanel With {.VerticalAlignment = VerticalAlignment.Center}
        Texts.Children.Add(New TextBlock With {
            .Text = If(FileName = "", "视频", FileName), .FontSize = 13,
            .MaxWidth = 240, .TextTrimming = TextTrimming.CharacterEllipsis
        })
        Texts.Children.Add(New TextBlock With {
            .Text = "视频 · 点击在启动器内播放", .FontSize = 11, .Opacity = 0.55, .Margin = New Thickness(0, 2, 0, 0)
        })
        Row.Children.Add(Texts)
        Shell.Child = Row
        AddHandler Shell.MouseLeftButtonUp, Sub(s As Object, e As MouseButtonEventArgs)
                                                e.Handled = True
                                                OpenVideo(FileName, Url, ExpectedSize)
                                            End Sub
        Return Shell
    End Function

    Private Sub OpenVideo(FileName As String, Url As String, Optional ExpectedSize As Long = 0)
        Try
            WindowVideoPreview.ShowVideo(Url, If(FileName = "", "视频", FileName), ExpectedSize)
        Catch ex As Exception
            Logger.Warn(ex, "打开视频窗口失败")
            Hint("视频播放失败：" & ex.Message, HintType.Red)
        End Try
    End Sub

#Region "JSON / XML 卡片"

    ''' <summary>判断这条内容是不是卡片 JSON，是就返回渲染好的卡片，否则返回 Nothing。</summary>
    Private Function TryBuildCard(Content As String) As FrameworkElement
        Dim Text As String = If(Content, "").Trim()
        If Text = "" Then Return Nothing
        Dim LooksLikeCard As Boolean =
            (Text.StartsWithF("{") AndAlso (Text.Contains("""meta""") OrElse Text.Contains("""app""") OrElse Text.Contains("""config"""))) OrElse
            Text.Contains("""config""") OrElse Text.Contains("""meta""")
        If Not LooksLikeCard Then Return Nothing
        Dim Card As FrameworkElement = BuildJsonCard(Text)
        Return Card
    End Function

    ''' <summary>尽最大努力把五花八门的卡片 JSON 解析出来。</summary>
    Private Function ParseCardJson(Text As String) As JObject
        '1. 原样
        Try
            Return JObject.Parse(Text)
        Catch ex As Exception
        End Try
        '2. 前面有残片（比如只有 "标题","config":{...} 而缺了开头的 {"prompt":），补个外壳
        Dim FirstBrace As Integer = Text.IndexOf("{"c)
        If FirstBrace > 0 Then
            Try
                Return JObject.Parse(Text.Substring(FirstBrace))
            Catch ex As Exception
            End Try
        End If
        '3. 补个 {"prompt":"... 的外壳（有的后端把开头截掉了）
        Dim Q As String = """"
        If Text.Contains(Q & "config" & Q) OrElse Text.Contains(Q & "meta" & Q) Then
            Try
                Return JObject.Parse("{" & Q & "prompt" & Q & ":" & Q & Text.TrimStart(","c))
            Catch ex As Exception
            End Try
        End If
        Return Nothing
    End Function

    ''' <summary>JSON 被截断时，用正则从原文里抠标题、描述、图标拼一张卡。</summary>
    Private Function BuildCardFromRaw(Text As String) As FrameworkElement
        Dim Title As String = RegexPick(Text, "title")
        Dim Desc As String = RegexPick(Text, "desc")
        Dim Icon As String = RegexPick(Text, "icon")
        If Icon = "" Then Icon = RegexPick(Text, "preview")
        If Title = "" AndAlso Desc = "" AndAlso Icon = "" Then Return Nothing
        If Title = "" Then Title = "卡片消息"
        If Icon <> "" AndAlso Not Icon.StartsWithF("http") Then Icon = "https://" & Icon
        Dim App As String = RegexPick(Text, "app")
        Return BuildCardShell(CardAppName(App), Title, Desc, Icon)
    End Function

    Private Function RegexPick(Text As String, Key As String) As String
        Dim M As System.Text.RegularExpressions.Match =
            System.Text.RegularExpressions.Regex.Match(Text, """" & Key & """\s*:\s*""([^""]*)""")
        If Not M.Success Then Return ""
        Return WebUtility.HtmlDecode(M.Groups(1).Value).Replace("\/", "/").Trim()
    End Function

    Private Function BuildJsonCard(RawData As String) As FrameworkElement
        Try
            Dim Text As String = RawData
            'data= 里常是 URL 编码过的 JSON
            If Text.StartsWithF("%7B") OrElse Text.Contains("%22") Then Text = Uri.UnescapeDataString(Text)
            Dim Json As JObject = ParseCardJson(Text)
            If Json Is Nothing Then
                'JSON 可能被截断了，退一步用正则从原文里抠字段
                Dim Raw As FrameworkElement = BuildCardFromRaw(Text)
                If Raw IsNot Nothing Then Return Raw
                Logger.Info("卡片 JSON 无法解析，退化为占位：" & Text.Substring(0, Math.Min(120, Text.Length)))
                Return BuildPlaceholder("[卡片消息]", BackColorSub)
            End If
            Dim App As String = If(Json("app"), "").ToString()
            Dim Prompt As String = If(Json("prompt"), "").ToString()
            Dim Meta As JObject = TryCast(Json("meta"), JObject)

            '挑第一个对象型的 meta 子项（news / detail_1 / contact / music …）
            Dim Detail As JObject = Nothing
            If Meta IsNot Nothing Then
                For Each Prop In Meta.Properties()
                    If Prop.Value.Type = JTokenType.Object Then
                        Detail = CType(Prop.Value, JObject)
                        Exit For
                    End If
                Next
            End If
            If Detail Is Nothing Then Detail = Meta

            Dim Title As String = CardPick(Detail, "title", "desc", "name")
            Dim Desc As String = CardPick(Detail, "desc", "summary", "tag")
            Dim Preview As String = CardPick(Detail, "preview", "icon", "avatar", "image", "thumb")
            If Title = "" Then Title = Prompt
            If Title = "" Then Title = "卡片消息"
            If Preview <> "" AndAlso Not Preview.StartsWithF("http") Then Preview = "https://" & Preview

            Return BuildCardShell(CardAppName(App), Title, Desc, Preview)
        Catch ex As Exception
            Logger.Info(ex, "解析 JSON 卡片失败")
            Return BuildPlaceholder("[卡片消息]", BackColorSub)
        End Try
    End Function

    Private Function BuildXmlCard(RawData As String) As FrameworkElement
        Try
            Dim Text As String = RawData
            If Text.StartsWithF("%3C") Then Text = Uri.UnescapeDataString(Text)
            '优先取 brief 属性作为摘要
            Dim M As System.Text.RegularExpressions.Match = System.Text.RegularExpressions.Regex.Match(Text, "brief\s*=\s*""([^""]*)""")
            Dim Title As String = If(M.Success, M.Groups(1).Value, "")
            Dim TitleM As System.Text.RegularExpressions.Match = System.Text.RegularExpressions.Regex.Match(Text, "<title[^>]*>([^<]+)</title>")
            If Title = "" AndAlso TitleM.Success Then Title = TitleM.Groups(1).Value
            If Title = "" Then Title = "卡片消息"
            Return BuildCardShell("卡片", Title, "", "")
        Catch ex As Exception
            Return BuildPlaceholder("[卡片消息]", BackColorSub)
        End Try
    End Function

    Private Function CardPick(Obj As JObject, ParamArray Keys As String()) As String
        If Obj Is Nothing Then Return ""
        For Each Key In Keys
            Dim V As JToken = Obj(Key)
            If V IsNot Nothing AndAlso V.Type = JTokenType.String Then
                Dim S As String = WebUtility.HtmlDecode(V.ToString()).Trim()
                If S <> "" Then Return S
            End If
        Next
        Return ""
    End Function

    Private Function CardAppName(App As String) As String
        If App = "" Then Return "卡片"
        If App.Contains("contact") Then Return "群名片"
        If App.Contains("structmsg") Then Return "分享"
        If App.Contains("miniapp") Then Return "小程序"
        If App.Contains("music") Then Return "音乐"
        If App.Contains("news") Then Return "图文"
        Return "卡片"
    End Function

    ''' <summary>统一的卡片外观：左缩略图 + 右标题/描述 + 左上角类型角标。</summary>
    Private Function BuildCardShell(AppName As String, Title As String, Desc As String, Preview As String) As FrameworkElement
        Dim Shell As New Border With {
            .CornerRadius = New CornerRadius(6),
            .Background = New SolidColorBrush(BackColorMain),
            .BorderBrush = New SolidColorBrush(BackColorSub),
            .BorderThickness = New Thickness(1),
            .Margin = New Thickness(0, 3, 3, 3),
            .Width = 280,
            .Cursor = Cursors.Hand
        }
        Dim Grid As New Grid With {.Margin = New Thickness(10, 9, 10, 9)}
        Grid.ColumnDefinitions.Add(New ColumnDefinition With {.Width = GridLength.Auto})
        Grid.ColumnDefinitions.Add(New ColumnDefinition With {.Width = New GridLength(1, GridUnitType.Star)})
        Grid.RowDefinitions.Add(New RowDefinition With {.Height = GridLength.Auto})
        Grid.RowDefinitions.Add(New RowDefinition With {.Height = GridLength.Auto})

        '缩略图或文字块
        Dim Thumb As New Border With {
            .Width = 48, .Height = 48, .CornerRadius = New CornerRadius(6),
            .Margin = New Thickness(0, 0, 10, 0), .ClipToBounds = True,
            .Background = New SolidColorBrush(Color2)
        }
        If Preview <> "" Then
            Try
                Dim Bmp As New BitmapImage()
                Bmp.BeginInit()
                Bmp.UriSource = New Uri(Preview, UriKind.Absolute)
                Bmp.CacheOption = BitmapCacheOption.OnLoad
                Bmp.DecodePixelWidth = 96
                Bmp.EndInit()
                Thumb.Background = New ImageBrush(Bmp) With {.Stretch = Stretch.UniformToFill}
            Catch ex As Exception
                Thumb.Child = New TextBlock With {
                    .Text = If(AppName = "", "卡", AppName.Substring(0, 1)), .FontSize = 20, .Foreground = Brushes.White,
                    .HorizontalAlignment = HorizontalAlignment.Center, .VerticalAlignment = VerticalAlignment.Center
                }
            End Try
        Else
            Thumb.Child = New TextBlock With {
                .Text = If(AppName = "", "卡", AppName.Substring(0, 1)), .FontSize = 20, .Foreground = Brushes.White,
                .HorizontalAlignment = HorizontalAlignment.Center, .VerticalAlignment = VerticalAlignment.Center
            }
        End If
        Grid.Children.Add(Thumb)

        '标题 + 描述
        Dim Texts As New StackPanel With {.VerticalAlignment = VerticalAlignment.Center}
        Texts.Children.Add(New TextBlock With {
            .Text = Title, .FontSize = 13, .FontWeight = FontWeights.Bold,
            .TextTrimming = TextTrimming.CharacterEllipsis, .MaxWidth = 190
        })
        If Desc <> "" Then
            Texts.Children.Add(New TextBlock With {
                .Text = Desc, .FontSize = 11.5, .Opacity = 0.6, .Margin = New Thickness(0, 3, 0, 0),
                .TextWrapping = TextWrapping.Wrap, .MaxWidth = 190, .MaxHeight = 32,
                .TextTrimming = TextTrimming.CharacterEllipsis
            })
        End If
        Grid.SetColumn(Texts, 1)
        Grid.Children.Add(Texts)

        '角标
        Dim Badge As New TextBlock With {
            .Text = AppName, .FontSize = 10.5, .Opacity = 0.45, .Margin = New Thickness(0, 6, 0, 0)
        }
        Grid.SetRow(Badge, 1)
        Grid.SetColumnSpan(Badge, 2)
        Grid.Children.Add(Badge)

        '点一下把标题和描述弹出来（卡片里的链接不跟着走）
        AddHandler Shell.MouseLeftButtonUp, Sub(s As Object, e As MouseEventArgs)
                                                 MyMsgBox(Title & If(Desc = "", "", vbCrLf & Desc), AppName)
                                             End Sub
        Shell.Child = Grid
        Return Shell
    End Function

#End Region



#Region "消息多选"

    Private ReadOnly ChatRows As New HashSet(Of DstChatRow)
    Private SelectionSnapshot As List(Of DstBot.DstMessage)
    Friend ReadOnly Selection As New ChatSelection
    Friend ReadOnly Property IsSelecting As Boolean
        Get
            Return SelectionSnapshot IsNot Nothing
        End Get
    End Property

    Private Sub ChatRow_Loaded(sender As Object, e As RoutedEventArgs)
        Dim Row = DirectCast(sender, DstChatRow)
        If ChatRows.Add(Row) Then Row.Attach(Me)
    End Sub

    Private Sub ChatRow_Unloaded(sender As Object, e As RoutedEventArgs)
        Dim Row = DirectCast(sender, DstChatRow)
        ChatRows.Remove(Row)
        Row.Attach(Nothing)
    End Sub

    Friend Function BuildRowMenu(Item As DstBot.DstMessage) As ContextMenu
        Dim Menu As New ContextMenu()
        If Not IsSelecting Then
            Dim Multi As New MenuItem With {.Header = "多选"}
            AddHandler Multi.Click, Sub() EnterSelectMode(Item)
            Menu.Items.Add(Multi)
        Else
            Dim Range As New MenuItem With {.Header = "选中至此", .InputGestureText = "Shift + 单击"}
            AddHandler Menu.Opened, Sub()
                                        Dim Count = Selection.RangeLength(Item.Key)
                                        Range.Header = If(Count > 0, $"选中至此（{Count} 条）", "设为起点")
                                    End Sub
            AddHandler Range.Click, Sub() PickMessage(Item, True)
            Menu.Items.Add(Range)
            Dim Cancel As New MenuItem With {.Header = "退出多选", .InputGestureText = "Esc"}
            AddHandler Cancel.Click, Sub() ExitSelectMode()
            Menu.Items.Add(Cancel)
        End If
        Return Menu
    End Function

    Private Sub BtnChatSelect_Click() Handles BtnChatSelect.Click
        EnterSelectMode(Nothing)
    End Sub

    Private Sub EnterSelectMode(Item As DstBot.DstMessage)
        If IsSelecting OrElse AllMessages.Count = 0 Then Return
        If Item IsNot Nothing AndAlso Not AllMessages.Contains(Item) Then Return
        SelectionSnapshot = AllMessages.ToList()
        Selection.Reset(SelectionSnapshot.Select(Function(M) M.Key))
        If Item IsNot Nothing Then Selection.Pick(Item.Key, False)
        Focus()
        ShowSelectionBar(True)
        RefreshSelections()
    End Sub

    Private Sub ExitSelectMode(Optional Animate As Boolean = True)
        If Not IsSelecting Then Return
        Dim Changed = Not SelectionSnapshot.SequenceEqual(AllMessages)
        SelectionSnapshot = Nothing
        Selection.Reset(Enumerable.Empty(Of String)())
        ShowSelectionBar(Animate)
        RefreshSelections(Animate)
        If Changed Then AppendMessages()
    End Sub

    Private Sub ShowSelectionBar(Animate As Boolean)
        For Each Bar As FrameworkElement In {DirectCast(PanChatHeader, FrameworkElement), PanSelectBar}
            Dim Active = (Bar Is PanSelectBar) = IsSelecting
            Bar.IsHitTestVisible = Active
            Bar.IsEnabled = Active
            Bar.Visibility = Visibility.Visible
            DstChatRow.Tween(Bar, OpacityProperty, If(Active, 1.0, 0.0), Animate)
            DstChatRow.Tween(Bar.RenderTransform, TranslateTransform.YProperty,
                             If(Active, 0.0, If(IsSelecting, -6.0, 6.0)), Animate)
        Next
    End Sub

    Private Sub PageGroupInfo_PreviewKeyDown(sender As Object, e As KeyEventArgs) Handles Me.PreviewKeyDown
        If Not IsSelecting OrElse e.Key <> Key.Escape Then Return
        e.Handled = True
        ExitSelectMode()
    End Sub

    Friend Sub PickMessage(Item As DstBot.DstMessage, Extend As Boolean)
        If Not IsSelecting OrElse Not SelectionSnapshot.Contains(Item) Then Return
        Selection.Pick(Item.Key, Extend)
        RefreshSelections()
    End Sub

    Private Sub BtnSelectClear_Click() Handles BtnSelectClear.Click
        If Not IsSelecting Then Return
        Selection.Clear()
        RefreshSelections()
    End Sub

    Private Sub RefreshSelections(Optional Animate As Boolean = True)
        If IsSelecting Then
            Dim Count = Selection.Keys.Count
            LabSelectCount.Text = $"已选 {Count} 条消息"
            BtnSelectClear.IsEnabled = Count > 0
            BtnSelectSendAi.IsEnabled = Count > 0
            If Count = 0 Then
                LabSelectHelp.Text = "单击消息设置起点，再选中至此"
            Else
                Dim Start = SelectionSnapshot(Selection.AnchorIndex)
                LabSelectHelp.Text = $"起点：{Start.UserName} {Start.TimeText}  ·  Shift + 单击连续选择"
            End If
        End If
        For Each Row In ChatRows
            Row.RefreshSelection(Animate)
        Next
    End Sub

    ''' <summary>
    ''' AI 总结：问用户要「最近多少条」，打包成 dialogue.txt 直接交给 AI。
    ''' <para>
    ''' 和手动多选是两条路：这条只按条数截取，一步到位；
    ''' 想精确挑某几条仍然走消息右键的「多选」。
    ''' </para>
    ''' </summary>
    Private Sub BtnChatSummarize_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnChatSummarize.Click
        If AllMessages.Count = 0 Then
            Hint("还没有可以总结的消息", HintType.Red)
            Return
        End If
        Dim Input As String = MyMsgBoxInput("AI 总结", "要总结最近多少条消息？",
                                            "50", HintText:="输入条数，最多 " & AllMessages.Count & " 条")
        If String.IsNullOrWhiteSpace(Input) Then Return

        Dim Count As Integer
        If Not Integer.TryParse(Input.Trim(), Count) OrElse Count <= 0 Then
            Hint("请输入一个大于 0 的整数", HintType.Red)
            Return
        End If
        '用户可能填得比现有消息还多，按实际能拿到的来
        If Count > AllMessages.Count Then Count = AllMessages.Count

        '取最后 Count 条
        Dim Picked As New HashSet(Of String)
        For i = AllMessages.Count - Count To AllMessages.Count - 1
            Picked.Add(AllMessages(i).Key)
        Next

        Dim Text As String = BuildDialogueText(Picked)
        If Text.Trim() = "" Then
            Hint("这些消息没有可发送的文字内容", HintType.Red)
            Return
        End If
        Try
            Dim Path_ As String = WriteDialogue(Picked)
            If Path_ = "" Then Return
            DstAi.Ask($"请帮我总结以下群聊记录的主要内容，共 {Count} 条。", {Path_}, Search:=False, Thinking:=True)
        Catch ex As Exception
            Logger.Error(ex, "AI 总结失败", LogBehavior.Alert)
        End Try
    End Sub

    ''' <summary>把选中的消息写到临时 dialogue.txt，返回路径；失败返回空串。</summary>
    Private Function WriteDialogue(Keys As HashSet(Of String)) As String
        Dim Folder As String = PathTemp & "DeepseekCE\"
        DirectoryUtils.Create(Folder)
        Dim Target As String = Folder & "dialogue.txt"
        FileUtils.Write(Target, BuildDialogueText(Keys), Encoding.UTF8)
        Return Target
    End Function

    Private Sub BtnSelectCancelChat_Click() Handles BtnSelectCancelChat.Click
        ExitSelectMode()
    End Sub

    ''' <summary>
    ''' 把选中的消息按时间顺序拼成 dialogue.txt 交给 AI。
    ''' <para>
    ''' 只发这一个文件：这些消息本身就是上下文，再塞别的文字反而干扰。
    ''' </para>
    ''' </summary>
    Private Sub BtnSelectSendAi_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnSelectSendAi.Click
        If Not IsSelecting Then Return
        Dim SelectedKeys = Selection.Keys
        If SelectedKeys.Count = 0 Then
            Hint("请先选择要发送的消息", HintType.Red)
            Return
        End If
        If BuildDialogueText(SelectedKeys).Trim() = "" Then
            Hint("选中的消息没有可发送的文字内容", HintType.Red)
            Return
        End If
        Try
            Dim Target As String = WriteDialogue(SelectedKeys)
            If Target = "" Then Return
            If DstAi.AskFilesOnly({Target}) Then ExitSelectMode()
        Catch ex As Exception
            Logger.Error(ex, "把聊天记录交给 AI 失败", LogBehavior.Alert)
        End Try
    End Sub

    ''' <summary>按时间顺序把指定消息写成「[时间] 昵称: 内容」。</summary>
    Private Function BuildDialogueText(Keys As HashSet(Of String)) As String
        Dim Sb As New Text.StringBuilder()
        Dim History As IEnumerable(Of DstBot.DstMessage) = If(IsSelecting, SelectionSnapshot, DirectCast(AllMessages, IEnumerable(Of DstBot.DstMessage)))
        For Each Item In History
            If Not Keys.Contains(Item.Key) Then Continue For
            Sb.Append("[").Append(If(Item.TimeText, "")).Append("] ")
            Sb.Append(If(Item.UserName, "")).Append(": ")
            Sb.Append(MessagePlainText(Item.Content)).AppendLine()
        Next
        Return Sb.ToString()
    End Function

    ''' <summary>
    ''' 把 CQ 码还原成能读的一行字：图片等非文字内容用方括号占位，
    ''' 免得交出去的记录里全是 [CQ:image,...] 这种机器码。
    ''' </summary>
    Private Function MessagePlainText(Content As String) As String
        Try
            Dim Segments As List(Of DstBot.CqSegment) = DstBot.ParseCq(Content)
            If Segments Is Nothing OrElse Segments.Count = 0 Then Return Content
            Dim Sb As New Text.StringBuilder()
            For Each Segment In Segments
                Select Case Segment.Kind
                    Case "text" : Sb.Append(Segment.Text)
                    Case "image" : Sb.Append("[图片]")
                    Case "face" : Sb.Append("[表情]")
                    Case "at" : Sb.Append("[@" & If(Segment.Text, "") & "]")
                    Case "video" : Sb.Append("[视频]")
                    Case "file" : Sb.Append("[文件 " & If(Segment.FileName, "") & "]")
                    Case "record" : Sb.Append("[语音]")
                    Case Else : Sb.Append("[消息]")
                End Select
            Next
            Return Sb.ToString()
        Catch ex As Exception
            Logger.Warn(ex, "转换聊天记录文本失败")
            Return Content
        End Try
    End Function

#End Region

End Class

''' <summary>一次多选使用固定的消息顺序。明确点选的集合与当前可伸缩的范围分开保存。</summary>
Friend Class ChatSelection
    Private ReadOnly Ordered As New List(Of String)
    Private ReadOnly Positions As New Dictionary(Of String, Integer)
    Private ReadOnly Manual As New List(Of String)
    Friend ReadOnly Keys As New HashSet(Of String)

    Friend Sub Reset(Source As IEnumerable(Of String))
        Clear()
        Ordered.Clear()
        Positions.Clear()
        For Each Id In Source
            Positions.Add(Id, Ordered.Count)
            Ordered.Add(Id)
        Next
    End Sub

    Friend Sub Clear()
        Keys.Clear()
        Manual.Clear()
    End Sub

    Friend ReadOnly Property AnchorKey As String
        Get
            Return Manual.LastOrDefault()
        End Get
    End Property

    Friend ReadOnly Property AnchorIndex As Integer
        Get
            Return If(Manual.Count = 0, -1, Positions(AnchorKey))
        End Get
    End Property

    Friend Function RangeLength(Id As String) As Integer
        Dim Target As Integer
        If Manual.Count = 0 OrElse Not Positions.TryGetValue(Id, Target) Then Return 0
        Return Math.Abs(Target - AnchorIndex) + 1
    End Function

    Friend Sub Pick(Id As String, Extend As Boolean)
        Dim Target As Integer
        If Not Positions.TryGetValue(Id, Target) Then Return
        If Extend AndAlso Manual.Count > 0 Then
            Dim Start = AnchorIndex
            Keys.Clear()
            Keys.UnionWith(Manual)
            For i = Math.Min(Start, Target) To Math.Max(Start, Target)
                Keys.Add(Ordered(i))
            Next
            Return
        End If

        '普通单击结束上次范围调整。保留此前点选顺序，取消起点后回退到仍选中的上一条。
        If Keys.Count > Manual.Count Then
            Manual.InsertRange(0, Ordered.Where(Function(K) Keys.Contains(K) AndAlso Not Manual.Contains(K)).ToList())
        End If
        If Keys.Remove(Id) Then
            Manual.Remove(Id)
        Else
            Keys.Add(Id)
            Manual.Add(Id)
        End If
    End Sub
End Class
