Public Class PageSelectRight

    '窗口基础
    Private IsSearchWired As Boolean = False
    Private Sub PageSelectRight_Loaded(sender As Object, e As RoutedEventArgs) Handles Me.Loaded
        If Not IsSearchWired Then
            AddHandler SearchBox.TextChanged, AddressOf SearchBox_TextChanged
            IsSearchWired = True
        End If
        LoaderFolderRun(McInstanceListLoader, McFolderSelected, LoaderFolderRunType.RunOnUpdated, MaxDepth:=1, ExtraPath:="versions\")
        PanBack.ScrollToHome()
        RefreshFromSnapshot()
    End Sub
    Private Sub LoaderInit() Handles Me.Initialized
        '页面不阻塞在加载环上，快照每解析好一批就刷新一次。
        Load.State = McInstanceListLoader
        PanLoad.Visibility = Visibility.Collapsed
        PanEmpty.Visibility = Visibility.Collapsed
        AddHandler McInstanceListProgress, AddressOf McInstanceListProgressChanged
    End Sub
    Private Sub Load_Click(sender As Object, e As MouseButtonEventArgs) Handles Load.Click
        If McInstanceListLoader.State = LoadState.Failed Then
            LoaderFolderRun(McInstanceListLoader, McFolderSelected, LoaderFolderRunType.ForceRun, MaxDepth:=1, ExtraPath:="versions\")
        End If
    End Sub

    '窗口属性
    ''' <summary>是否由 F11 打开了隐藏版本查看模式。</summary>
    Public ShowHidden As Boolean = False

#Region "结果 UI 化"

    Private IsRenderQueued As Boolean = False
    '排序切换期间，用旧位置到新位置的位移给同一批行做过渡；其他刷新不播放此动画。
    Private IsSortAnimating As Boolean = False
    ''' <summary>后台快照更新合并到一次 UI 刷新，避免每个版本都排入一次重绘。</summary>
    Private Sub McInstanceListProgressChanged()
        Try
            If IsRenderQueued Then Return
            IsRenderQueued = True
            RunInUi(
            Sub()
                IsRenderQueued = False
                RefreshFromSnapshot()
            End Sub)
        Catch ex As Exception
            Logger.Warn(ex, "刷新版本列表界面失败")
        End Try
    End Sub

    ''' <summary>按最新快照刷新分组界面。输入搜索、调整分组或排序都只读内存快照，不重新扫描版本目录。</summary>
    Public Sub RefreshFromSnapshot()
        Try
            If Not IsLoaded Then
                IsSortAnimating = False
                Return
            End If
            Dim Snapshot = McInstanceListSnapshot
            If Snapshot Is Nothing OrElse Not IsSnapshotForCurrentFolder() Then
                IsSortAnimating = False
                PanToolbar.Visibility = Visibility.Collapsed
                LabNoMatch.Visibility = Visibility.Collapsed
                '文件夹尚未切换完成或快照仍属于另一个文件夹：显示加载态，而不是把旧文件夹的完成态误用于当前文件夹。
                UpdateEmptyState(False, Snapshot IsNot Nothing AndAlso IsSnapshotForCurrentFolder() AndAlso McInstanceListSnapshotIsFinal)
                Return
            End If
            RenderSnapshot(Snapshot, McInstanceListSnapshotIsFinal)
        Catch ex As Exception
            IsSortAnimating = False
            Logger.Error(ex, "将版本列表转换显示时失败")
        End Try
    End Sub

    ''' <summary>立即按当前快照重新显示，不重新加载。用于切换隐藏版本显示等纯显示操作。</summary>
    Public Sub RefreshView()
        If McInstanceListSnapshot Is Nothing OrElse Not IsSnapshotForCurrentFolder() Then
            LoaderFolderRun(McInstanceListLoader, McFolderSelected, LoaderFolderRunType.ForceRun, MaxDepth:=1, ExtraPath:="versions\")
            Return
        End If
        RefreshFromSnapshot()
    End Sub

    ''' <summary>切换游戏文件夹后，加载器发布首批新版本之前可能还留着上一文件夹的快照；不能把它当成本文件夹的内容。</summary>
    Private Shared Function IsSnapshotForCurrentFolder() As Boolean
        If McInstanceListSnapshotFolder Is Nothing Then Return False
        Dim SnapshotFolder As String = McInstanceListSnapshotFolder.TrimEnd(IO.Path.DirectorySeparatorChar)
        Dim SelectedFolder As String = McFolderSelected.TrimEnd(IO.Path.DirectorySeparatorChar)
        Return String.Equals(SnapshotFolder, SelectedFolder, StringComparison.OrdinalIgnoreCase)
    End Function
    Private Sub SearchBox_TextChanged(sender As Object, e As EventArgs)
        RefreshFromSnapshot()
    End Sub

    Private Class RenderedCard
        Public Card As MyCard
        Public Stack As StackPanel
        Public Keys As New List(Of String)
        '版本列表的移动动画由固定高度的行容器承载，不写入会被 MyVirtualizingElement 替换掉的包装器。
        Public RowHosts As New Dictionary(Of String, RowHostPanel)(StringComparer.OrdinalIgnoreCase)
        Public Spacer As FrameworkElement
        ''' <summary>当前行控件绑定的版本对象；重新加载后同一路径可能产生新的对象。</summary>
        Public Members As New Dictionary(Of String, McInstance)(StringComparer.OrdinalIgnoreCase)
        '只有自定义分组才有独立的删除按钮，由卡片右侧覆盖层承载。
        Public DeleteGroupButton As MyIconButton
        Public TitleLabel As TextBlock
        Public CountLabel As TextBlock
    End Class
    Private ReadOnly RenderedCards As New Dictionary(Of String, RenderedCard)(StringComparer.OrdinalIgnoreCase)
    ''' <summary>固定的行容器也是虚拟化包装所需的 Panel。行首次进入视口时，包装器在同一 Panel 中换成实际列表项。</summary>
    Private Class RowHostPanel
        Inherits Panel
        Public ReadOnly Id As Integer = GetUuid()
        '虚拟化包装会在首次可见时被替换成 MyListItem；每次布局都读取当前子控件，不能缓存被替换的包装器。
        Public ReadOnly Property CurrentRow As UIElement
            Get
                Return If(Children.Count = 0, Nothing, Children(0))
            End Get
        End Property
        Protected Overrides Function MeasureOverride(availableSize As Size) As Size
            Dim Content As UIElement = CurrentRow
            If Content IsNot Nothing Then
                Content.Measure(New Size(availableSize.Width, 42))
                Return New Size(Content.DesiredSize.Width, 42)
            End If
            Return MyBase.MeasureOverride(availableSize)
        End Function
        Protected Overrides Function ArrangeOverride(finalSize As Size) As Size
            Dim Content As UIElement = CurrentRow
            If Content IsNot Nothing Then Content.Arrange(New Rect(0, 0, finalSize.Width, 42))
            Return finalSize
        End Function
    End Class


    '自动分类卡片与默认分组同序。人工归属只覆盖呈现位置，不改写原始分类结果。
    Private Shared ReadOnly CardOrder As McInstanceCardType() = {
        McInstanceCardType.Star, McInstanceCardType.API, McInstanceCardType.OriginalLike,
        McInstanceCardType.Rubbish, McInstanceCardType.Fool, McInstanceCardType.Error, McInstanceCardType.Hidden}
    Private Shared ReadOnly DefaultKeyOrder As String() = {"Star", "API", "OriginalLike", "Rubbish", "Fool", "Error", "Hidden"}

    ''' <summary>收集所有版本进入人工分组前的自动桶，包括隐藏版和暂时锁定的版本；是否显示由分组呈现逻辑决定。</summary>
    Private Function GetAutoGroupKeys(Snapshot As Dictionary(Of McInstanceCardType, List(Of McInstance))) As Dictionary(Of String, String)
        Dim Result As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)
        For Each CardType As McInstanceCardType In CardOrder
            '保留每个版本的原始自动桶，包括 F11 模式之外不可见的隐藏桶；实际是否展示由人工归属后的键决定。
            Dim Instances As List(Of McInstance) = Nothing
            If Not Snapshot.TryGetValue(CardType, Instances) Then Continue For
            For Each Instance As McInstance In Instances
                If Result.ContainsKey(Instance.PathVersion) Then Continue For
                Result.Add(Instance.PathVersion, CardType.ToString())
            Next
        Next
        Return Result
    End Function

    ''' <summary>根据自动分类、人工归属和自定义空分组，派生本次实际要显示的组。</summary>
    Private Function GetDesiredGroups(State As InstanceGroupState, ApiTitle As String, Snapshot As Dictionary(Of McInstanceCardType, List(Of McInstance))) As Dictionary(Of String, List(Of McInstance))
        Dim Result As New Dictionary(Of String, List(Of McInstance))(StringComparer.OrdinalIgnoreCase)
        Dim AutoKeys As Dictionary(Of String, String) = GetAutoGroupKeys(Snapshot)
        For Each CardType As McInstanceCardType In CardOrder
            Dim Instances As List(Of McInstance) = Nothing
            If Not Snapshot.TryGetValue(CardType, Instances) Then Continue For
            For Each Instance As McInstance In Instances
                If McInstanceLock.IsLocked(Instance) Then Continue For
                Dim SourceKey As String = Nothing
                If Not AutoKeys.TryGetValue(Instance.PathVersion, SourceKey) Then Continue For
                Dim EffectiveKey As String = ModInstanceGroup.GetEffectiveGroupKey(State, Instance.Name, SourceKey)
                '默认隐藏版以及手动移到隐藏组的版本仅在 F11 模式出现；手动移出的隐藏版可在普通分组出现。
                If String.Equals(EffectiveKey, "Hidden", StringComparison.OrdinalIgnoreCase) <> ShowHidden Then Continue For
                Dim Members As List(Of McInstance) = Nothing
                If Not Result.TryGetValue(EffectiveKey, Members) Then
                    Members = New List(Of McInstance)
                    Result.Add(EffectiveKey, Members)
                End If
                Members.Add(Instance)
            Next
        Next
        'F11 是隐藏版本查看模式，只展示隐藏版本，不带入空的自定义组与默认别名。
        If ShowHidden Then Return Result
        For Each Group As InstanceGroupInfo In State.Groups
            If Not Result.ContainsKey(Group.Id) Then Result.Add(Group.Id, New List(Of McInstance))
        Next
        '改过名的默认组即使暂时没有成员也保留，用户才能看到自己起的名字并继续改名。
        For Each Pair As KeyValuePair(Of String, String) In ModInstanceGroup.GetDefaultGroupDisplayGroups(State, ApiTitle)
            If Pair.Key = "Hidden" Then Continue For
            If State.DefaultNames.ContainsKey(Pair.Key) AndAlso Not Result.ContainsKey(Pair.Key) Then Result.Add(Pair.Key, New List(Of McInstance))
        Next
        Return Result
    End Function

    Private Function GetOrderedGroupKeys(State As InstanceGroupState, Desired As Dictionary(Of String, List(Of McInstance))) As List(Of String)
        Dim Keys As New List(Of String)
        '自定义分组优先于全部默认分组；它们按创建顺序倒序排列，新建的分组始终出现在最上方。
        For i = State.Groups.Count - 1 To 0 Step -1
            Dim Group As InstanceGroupInfo = State.Groups(i)
            If Desired.ContainsKey(Group.Id) Then Keys.Add(Group.Id)
        Next
        For Each GroupKey As String In DefaultKeyOrder
            If Desired.ContainsKey(GroupKey) Then Keys.Add(GroupKey)
        Next
        Return Keys
    End Function

    ''' <summary>API 卡片在未设置自定义标题时沿用实际加载器的自动名称。</summary>
    Private Function GetApiAutomaticTitle(Instances As IEnumerable(Of McInstance)) As String
        Dim IsForgeExists As Boolean = False
        Dim IsNeoForgeExists As Boolean = False
        Dim IsFabricExists As Boolean = False
        Dim IsLiteExists As Boolean = False
        For Each Instance As McInstance In Instances
            Dim VersionInfo = Instance.Version
            If VersionInfo.ModLoaders.HasFlagF(ModLoaders.Fabric) Then IsFabricExists = True
            If VersionInfo.ModLoaders.HasFlagF(ModLoaders.LiteLoader) Then IsLiteExists = True
            If VersionInfo.ModLoaders.HasFlagF(ModLoaders.Forge) Then IsForgeExists = True
            If VersionInfo.ModLoaders.HasFlagF(ModLoaders.NeoForge) Then IsNeoForgeExists = True
        Next
        If If(IsLiteExists, 1, 0) + If(IsForgeExists, 1, 0) + If(IsFabricExists, 1, 0) + If(IsNeoForgeExists, 1, 0) > 1 Then Return "可安装 Mod"
        If IsForgeExists Then Return "Forge 版本"
        If IsNeoForgeExists Then Return "NeoForge 版本"
        If IsLiteExists Then Return "LiteLoader 版本"
        Return "Fabric 版本"
    End Function

    Private Function GetApiAutomaticTitleFromSnapshot(Snapshot As Dictionary(Of McInstanceCardType, List(Of McInstance))) As String
        Dim Instances As List(Of McInstance) = Nothing
        If Snapshot IsNot Nothing AndAlso Snapshot.TryGetValue(McInstanceCardType.API, Instances) AndAlso Instances IsNot Nothing Then
            Return GetApiAutomaticTitle(Instances.Where(Function(Instance) Not McInstanceLock.IsLocked(Instance)))
        End If
        Return "Fabric 版本"
    End Function

    Private Function GetDisplayedGroupTitle(State As InstanceGroupState, GroupKey As String, ApiTitle As String) As String
        If ModInstanceGroup.IsDefaultGroupKey(GroupKey) Then
            Dim GroupAlias As String = Nothing
            If State IsNot Nothing AndAlso State.DefaultNames.TryGetValue(GroupKey, GroupAlias) AndAlso Not String.IsNullOrWhiteSpace(GroupAlias) Then Return GroupAlias
            If String.Equals(GroupKey, "API", StringComparison.OrdinalIgnoreCase) Then Return ApiTitle
            Return ModInstanceGroup.GetDefaultGroupTitle(GroupKey)
        End If
        Dim Group As InstanceGroupInfo = Nothing
        If State IsNot Nothing Then Group = State.Groups.FirstOrDefault(Function(Item) String.Equals(Item.Id, GroupKey, StringComparison.OrdinalIgnoreCase))
        Return If(Group Is Nothing, GroupKey, Group.Name)
    End Function

    ''' <summary>以内存中的名称、描述、加载器和版本号匹配输入，不触发目录扫描或版本重载。</summary>
    Private Shared Function MatchesSearch(Instance As McInstance, Query As String) As Boolean
        Return GetSearchText(Instance).IndexOf(Query, StringComparison.OrdinalIgnoreCase) >= 0
    End Function

    Private Shared Function GetSearchText(Instance As McInstance) As String
        Dim Result As String = Instance.Name & vbCrLf & If(Instance.Info, "") & vbCrLf & Instance.PathVersion
        Try
            Result &= vbCrLf & Instance.VersionDisplayName() & vbCrLf & Instance.Version.VanillaName
        Catch
        End Try
        Return Result
    End Function

    Private Sub RenderSnapshot(Snapshot As Dictionary(Of McInstanceCardType, List(Of McInstance)), IsFinal As Boolean)
        Dim State As InstanceGroupState = ModInstanceGroup.CreateGroupStateSnapshot(McFolderSelected)
        Dim ApiTitle As String = GetApiAutomaticTitleFromSnapshot(Snapshot)
        Dim Desired As Dictionary(Of String, List(Of McInstance)) = GetDesiredGroups(State, ApiTitle, Snapshot)
        Dim Query As String = If(SearchBox.Text, "").Trim()
        Dim IsFiltering As Boolean = Query.Length > 0
        If IsFiltering Then
            Dim Filtered As New Dictionary(Of String, List(Of McInstance))(StringComparer.OrdinalIgnoreCase)
            For Each Pair As KeyValuePair(Of String, List(Of McInstance)) In Desired
                Dim Matching As List(Of McInstance) = Pair.Value.Where(Function(Instance) MatchesSearch(Instance, Query)).ToList()
                If Matching.Count > 0 Then Filtered.Add(Pair.Key, Matching)
            Next
            Desired = Filtered
        End If

        Dim AnimateEnter As Boolean = RenderedCards.Count > 0 OrElse Not IsFinal
        Dim PreviousPositions As Dictionary(Of String, Point) = Nothing
        If Not IsSortAnimating Then StopAllRowAnimations()
        If IsSortAnimating AndAlso AniControlEnabled = 0 AndAlso PanBack.Visibility = Visibility.Visible AndAlso PanBack.ViewportHeight > 0 Then
            '先读取所有旧位置，再改变行顺序；从旧位置反向平移到新位置，保持用户正在看的那批行连续。
            PreviousPositions = GetRowPositions(PanBack)
        End If
        IsSortAnimating = False
        For Each ExistingKey As String In RenderedCards.Keys.ToList()
            If Not Desired.ContainsKey(ExistingKey) Then RemoveCard(ExistingKey)
        Next

        Dim OrderedKeys As List(Of String) = GetOrderedGroupKeys(State, Desired)
        For Each GroupKey As String In OrderedKeys
            RenderCard(GroupKey, Desired(GroupKey), State, ApiTitle, AnimateEnter)
        Next
        EnsureCardOrder(OrderedKeys)
        If PreviousPositions IsNot Nothing Then
            '刚改动 StackPanel 的子项顺序时布局偏移尚未刷新，必须求值新坐标后才能计算位移。
            PanBack.UpdateLayout()
            AnimateRowReorder(PreviousPositions)
        End If

        '仅剩一个组时展开；搜索命中原本折叠的多个组时也直接展开，避免用户误以为没有结果。
        For Each GroupKey As String In OrderedKeys
            If Not IsFiltering AndAlso Not (IsFinal AndAlso OrderedKeys.Count = 1) Then Continue For
            Dim Info As RenderedCard = Nothing
            If RenderedCards.TryGetValue(GroupKey, Info) AndAlso Info.Card.IsSwapped Then
                Info.Card.IsSwapped = False
                UpdateTitleLayout(Info)
            End If
        Next

        PanToolbar.Visibility = Visibility.Visible
        BtnSort.ToolTip = "排序：" & ModInstanceGroup.GetSortModeName(State.SortMode)
        UpdateEmptyState(OrderedKeys.Count > 0, IsFinal)
        If IsFinal AndAlso OrderedKeys.Count = 0 AndAlso Not IsFiltering Then PanToolbar.Visibility = Visibility.Collapsed
    End Sub

    Private Sub RenderCard(GroupKey As String, Instances As List(Of McInstance), State As InstanceGroupState, ApiTitle As String, AnimateEnter As Boolean)
        Dim Info As RenderedCard = Nothing
        If Not RenderedCards.TryGetValue(GroupKey, Info) Then
            Dim NewCard As New MyCard With {.Margin = New Thickness(0, 0, 0, 15)}
            Dim NewStack As New StackPanel With {.Margin = New Thickness(20, MyCard.SwapedHeight, 18, 0), .VerticalAlignment = VerticalAlignment.Top, .RenderTransform = New TranslateTransform(0, 0)}
            NewCard.Children.Add(NewStack)
            NewCard.SwapControl = NewStack
            NewCard.Title = ""
            Info = New RenderedCard With {.Card = NewCard, .Stack = NewStack, .Spacer = New FrameworkElement With {.Height = 18}}
            BuildCardHeader(Info, GroupKey)
            If GroupKey = "Rubbish" OrElse GroupKey = "Error" OrElse GroupKey = "Fool" Then NewCard.IsSwapped = True
            RenderedCards.Add(GroupKey, Info)
            PanMain.Children.Add(NewCard)
            UpdateTitleLayout(Info)
        End If
        Info.TitleLabel.Text = GetDisplayedGroupTitle(State, GroupKey, ApiTitle)
        Info.CountLabel.Text = If(GroupKey = "Star", "", " (" & Instances.Count & ")")
        Dim SortedInstances As List(Of McInstance) = SortGroupInstances(Instances, State)
        SyncCardItems(Info, SortedInstances, AnimateEnter)
    End Sub

    ''' <summary>标题区域独立于折叠箭头，只覆盖文字和自定义删除按钮，避免标题点击误触折叠。</summary>
    Private Sub BuildCardHeader(Info As RenderedCard, GroupKey As String)
        Dim TitlePanel As New Grid With {.Background = Brushes.Transparent}
        TitlePanel.ColumnDefinitions.Add(New ColumnDefinition With {.Width = GridLength.Auto})
        TitlePanel.ColumnDefinitions.Add(New ColumnDefinition With {.Width = GridLength.Auto})
        TitlePanel.ColumnDefinitions.Add(New ColumnDefinition With {.Width = GridLength.Auto})
        Info.TitleLabel = New TextBlock With {.FontSize = 13, .FontWeight = FontWeights.Bold, .VerticalAlignment = VerticalAlignment.Top}
        Info.TitleLabel.SetResourceReference(TextBlock.ForegroundProperty, "ColorBrush1")
        Info.CountLabel = New TextBlock With {.FontSize = 13, .FontWeight = FontWeights.Bold, .VerticalAlignment = VerticalAlignment.Top}
        Info.CountLabel.SetResourceReference(TextBlock.ForegroundProperty, "ColorBrush1")
        Grid.SetColumn(Info.TitleLabel, 0)
        Grid.SetColumn(Info.CountLabel, 1)
        TitlePanel.Children.Add(Info.TitleLabel)
        TitlePanel.Children.Add(Info.CountLabel)
        Dim IsCustom As Boolean = Not ModInstanceGroup.IsDefaultGroupKey(GroupKey)
        '删除按钮与重命名热区分离，独立放在卡片右侧、折叠箭头的左边。
        If IsCustom Then
            Dim BtnDeleteGroup As New MyIconButton With {
                .Width = 22, .Height = 22, .Logo = Logo.IconButtonCross, .LogoScale = 0.58,
                .Theme = MyIconButton.Themes.Red, .ToolTip = "删除分组",
                .HorizontalAlignment = HorizontalAlignment.Right, .VerticalAlignment = VerticalAlignment.Top
            }
            AddHandler BtnDeleteGroup.Click, Sub() DeleteCustomGroup(GroupKey)
            Info.DeleteGroupButton = BtnDeleteGroup
            Info.Card.Children.Add(BtnDeleteGroup)
            Panel.SetZIndex(BtnDeleteGroup, 21)
        End If
        Dim Header As New Border With {.Background = Brushes.Transparent, .Height = MyCard.SwapedHeight, .HorizontalAlignment = HorizontalAlignment.Left, .VerticalAlignment = VerticalAlignment.Top, .Child = TitlePanel, .Cursor = Cursors.Hand}
        If IsCustom Then
            '长标题在右侧两个图标之前裁切，避免文字和重命名热区盖住删除按钮。
            Header.Margin = New Thickness(0, 0, 62, 0)
            Header.ClipToBounds = True
        End If
        AddHandler Header.MouseLeftButtonDown, Sub(sender, e) e.Handled = True
        AddHandler Header.MouseLeftButtonUp,
            Sub(sender, e)
                e.Handled = True
                PromptRenameGroup(GroupKey)
            End Sub
        AddHandler Info.Card.Swap, Sub(sender, e) UpdateTitleLayout(Info)
        Info.Card.Children.Add(Header)
        Panel.SetZIndex(Header, 20)
        UpdateTitleLayout(Info)
    End Sub

    Private Sub UpdateTitleLayout(Info As RenderedCard)
        If Info Is Nothing OrElse Info.TitleLabel Is Nothing Then Return
        Dim Compact As Boolean = Info.Card.IsSwapped
        Dim TitleAlignment As VerticalAlignment = If(Compact, VerticalAlignment.Center, VerticalAlignment.Top)
        '与原版 MyCard 标题保持一致：收起时垂直居中，展开时位于距顶部 12px 处，左缘固定为 15px。
        Dim TitleMargin As Thickness = If(Compact, New Thickness(15, 0, 0, 0), New Thickness(15, 12, 0, 0))
        Info.TitleLabel.VerticalAlignment = TitleAlignment
        Info.TitleLabel.Margin = TitleMargin
        Info.CountLabel.VerticalAlignment = TitleAlignment
        Info.CountLabel.Margin = New Thickness(0, TitleMargin.Top, 0, 0)
        If Info.DeleteGroupButton IsNot Nothing Then
            '22px 按钮的右缘距卡片右边 32px，位于右缘距 16px 的折叠箭头左侧并留有间隔。
            Info.DeleteGroupButton.VerticalAlignment = TitleAlignment
            Info.DeleteGroupButton.Margin = New Thickness(0, If(Compact, 0, 9), 32, 0)
        End If
    End Sub

    ''' <summary>生成排序摘要并按当前模式重排组内版本；未知版本信息只影响排序，不影响版本显示。</summary>
    Private Function SortGroupInstances(Instances As List(Of McInstance), State As InstanceGroupState) As List(Of McInstance)
        Dim Entries As New List(Of InstanceSortEntry)
        For Each Instance As McInstance In Instances
            Dim Entry As New InstanceSortEntry With {.Key = Instance.Name, .Name = Instance.Name, .Tag = Instance}
            Try
                Entry.InstalledAt = ModInstanceGroup.GetInstalledTimeForSort(State, Instance.Name, Instance.PathVersion)
                Dim VersionInfo = Instance.Version
                Entry.LoaderKey = ModInstanceGroup.GetLoaderSortKey(
                    VersionInfo.ModLoaders.HasFlagF(ModLoaders.Forge), VersionInfo.ModLoaders.HasFlagF(ModLoaders.NeoForge),
                    VersionInfo.ModLoaders.HasFlagF(ModLoaders.Fabric), VersionInfo.ModLoaders.HasFlagF(ModLoaders.LiteLoader),
                    VersionInfo.HasOptiFine, VersionInfo.IsCleanroom, VersionInfo.Valid)
                Dim GameInfo = ModInstanceGroup.GetGameVersionForSort(VersionInfo.VanillaName, VersionInfo.Drop, VersionInfo.Reliable, VersionInfo.Valid)
                Entry.GameDrop = GameInfo.Item1
                Entry.GameVersion = GameInfo.Item2
                Entry.GameVersionName = GameInfo.Item3
            Catch ex As Exception
                Logger.Warn(ex, $"读取版本 {Instance.Name} 的排序信息失败")
                Entry.LoaderKey = ModInstanceGroup.GetLoaderSortKey(False, False, False, False, False, False, False)
            End Try
            Entries.Add(Entry)
        Next
        Return ModInstanceGroup.SortInstanceEntries(Entries, State.SortMode).Select(Function(Entry) DirectCast(Entry.Tag, McInstance)).ToList()
    End Function

    ''' <summary>同步组内版本项：已有项目复用并移动，新出现且尚未实现的虚拟化项在滚动到可见时才创建。</summary>
    Private Sub SyncCardItems(Info As RenderedCard, Instances As List(Of McInstance), AnimateEnter As Boolean)
        Dim DesiredKeys As New List(Of String)
        For Each Instance As McInstance In Instances
            DesiredKeys.Add(Instance.PathVersion)
        Next
        For i = Info.Keys.Count - 1 To 0 Step -1
            If DesiredKeys.Contains(Info.Keys(i)) Then Continue For
            If i < Info.Stack.Children.Count Then Info.Stack.Children.RemoveAt(i)
            Dim RemovedHost As FrameworkElement = Nothing
            If Info.RowHosts.TryGetValue(Info.Keys(i), RemovedHost) Then
                StopRowAnimation(RemovedHost)
                Info.RowHosts.Remove(Info.Keys(i))
            End If
            Info.Members.Remove(Info.Keys(i))
            Info.Keys.RemoveAt(i)
        Next

        For i = 0 To Instances.Count - 1
            Dim Key As String = Instances(i).PathVersion
            '快照重新解析后即使路径不变，行里的版本对象也已经换了；必须换绑，否则收藏状态和右键目标仍是旧对象。
            Dim BoundInstance As McInstance = Nothing
            If Info.Members.TryGetValue(Key, BoundInstance) AndAlso Not Object.ReferenceEquals(BoundInstance, Instances(i)) Then
                Dim BoundIndex As Integer = Info.Keys.IndexOf(Key)
                If BoundIndex >= 0 Then
                    If BoundIndex < Info.Stack.Children.Count Then Info.Stack.Children.RemoveAt(BoundIndex)
                    Dim ReplacedHost As FrameworkElement = Nothing
                    If Info.RowHosts.TryGetValue(Key, ReplacedHost) Then
                        StopRowAnimation(ReplacedHost)
                        Info.RowHosts.Remove(Key)
                    End If
                    Info.Keys.RemoveAt(BoundIndex)
                End If
                Info.Members.Remove(Key)
            End If
            If i < Info.Keys.Count AndAlso Info.Keys(i) = Key Then Continue For
            Dim OldIndex As Integer = Info.Keys.IndexOf(Key)
            If OldIndex >= 0 Then
                Dim Item As UIElement = Info.Stack.Children(OldIndex)
                Info.Stack.Children.RemoveAt(OldIndex)
                Info.Stack.Children.Insert(i, Item)
                Info.Keys.RemoveAt(OldIndex)
                Info.Keys.Insert(i, Key)
            Else
                Dim NewHost As FrameworkElement = Nothing
                Info.Stack.Children.Insert(i, CreateItemElement(Instances(i), AnimateEnter, NewHost))
                Info.RowHosts(Key) = NewHost
                Info.Keys.Insert(i, Key)
                Info.Members(Key) = Instances(i)
            End If
        Next

        If Info.Stack.Children.Count = 0 OrElse Not Object.ReferenceEquals(Info.Stack.Children(Info.Stack.Children.Count - 1), Info.Spacer) Then
            Info.Stack.Children.Remove(Info.Spacer)
            Info.Stack.Children.Add(Info.Spacer)
        End If
    End Sub

    ''' <summary>建立版本项控件，虚拟化包装只在滚动到可见区域时生成行。</summary>
    Private Function CreateItemElement(Instance As McInstance, AnimateEnter As Boolean, ByRef RowHost As RowHostPanel) As FrameworkElement
        '包装器会被 MyVirtualizingElement 从视觉树中替换，所以移动动画要挂在始终留在树中的行容器上。
        Dim Element As New MyVirtualizingElement(Of MyListItem)(
            Function()
                Dim Item As MyListItem = Instance.CreateListItem(AddressOf McInstanceListContent)
                If AnimateEnter Then AnimateItemEnter(Item)
                Return Item
            End Function)
        Element.Height = 42
        RowHost = New RowHostPanel With {.Height = 42, .RenderTransform = New TranslateTransform(0, 0)}
        RowHost.Children.Add(Element)
        Return RowHost
    End Function

    ''' <summary>记录当前已落到视觉树的版本容器坐标，跨分组也使用同一坐标系。</summary>
    Private Function GetRowPositions(RelativeTo As UIElement) As Dictionary(Of String, Point)
        Dim Result As New Dictionary(Of String, Point)(StringComparer.OrdinalIgnoreCase)
        For Each Info As RenderedCard In RenderedCards.Values
            For i = 0 To Math.Min(Info.Keys.Count, Info.Stack.Children.Count) - 1
                Dim Host As RowHostPanel = Nothing
                If Not Info.RowHosts.TryGetValue(Info.Keys(i), Host) Then Continue For
                If TypeOf Host.CurrentRow IsNot MyListItem OrElse Host.Parent IsNot Info.Stack Then Continue For
                'TranslatePoint 已计入渲染位移，先用这个视觉坐标判断该行此刻是否可见。
                Dim Position As Point = Host.TranslatePoint(New Point(0, 0), RelativeTo)
                If Position.Y + Host.ActualHeight < 0 OrElse Position.Y > RelativeTo.RenderSize.Height Then Continue For
                '记录尚未播放的布局位置；正在进行的位移已包含在上面的可见性判断中。
                Dim Move As TranslateTransform = TryCast(Host.RenderTransform, TranslateTransform)
                Dim LayoutY As Double = Position.Y - If(Move Is Nothing, 0, Move.Y)
                Result(Info.Keys(i)) = New Point(Position.X, LayoutY)
            Next
        Next
        Return Result
    End Function

    ''' <summary>按前后位置差把仍在屏幕中的同一行平顺移入新位置；连续点排序时从当前视觉位置接续。</summary>
    Private Sub AnimateRowReorder(PreviousPositions As Dictionary(Of String, Point))
        If AniControlEnabled <> 0 Then Return
        For Each Info As RenderedCard In RenderedCards.Values
            For i = 0 To Math.Min(Info.Keys.Count, Info.Stack.Children.Count) - 1
                Dim Host As RowHostPanel = Nothing
                If Not Info.RowHosts.TryGetValue(Info.Keys(i), Host) Then Continue For
                If TypeOf Host.CurrentRow IsNot MyListItem OrElse Host.Parent IsNot Info.Stack Then Continue For
                Dim CurrentMove As TranslateTransform = TryCast(Host.RenderTransform, TranslateTransform)
                Dim CurrentOffset As Double = If(CurrentMove Is Nothing, 0, CurrentMove.Y)
                Dim Previous As Point
                If Not PreviousPositions.TryGetValue(Info.Keys(i), Previous) Then
                    '新行出现在旧位置时它可能是被展开或随卡片重新布局的；不凭空反向补间，仅用现有位移接续归零。
                    If Math.Abs(CurrentOffset) < 0.5 Then StopRowAnimation(Host) Else AnimateRowToRest(Host, CurrentOffset)
                    Continue For
                End If
                Dim Current As Point = Host.TranslatePoint(New Point(0, 0), PanBack)
                'Previous 是上一帧的待播放布局位置，Current 是新布局下的实际位置；位移的起点必须等于旧视觉位置。
                Dim StartingOffset As Double = Previous.Y - Current.Y + CurrentOffset
                If Math.Abs(StartingOffset) < 0.5 Then
                    StopRowAnimation(Host)
                    Continue For
                End If
                If CurrentMove Is Nothing Then
                    CurrentMove = New TranslateTransform(0, 0)
                    Host.RenderTransform = CurrentMove
                End If
                '先设回旧视觉位置，再把这个差值作为动画增量缓动回零。当前动画由同名新组替换。
                CurrentMove.Y = StartingOffset
                AnimateRowToRest(Host, StartingOffset)
            Next
        Next
    End Sub

    ''' <summary>从不含补间的指定行位移缓动回零；截断额外长度使移出视口的行也会归位。</summary>
    Private Sub AnimateRowToRest(Host As FrameworkElement, Offset As Double)
        If AniControlEnabled <> 0 OrElse Math.Abs(Offset) < 0.5 Then
            StopRowAnimation(Host)
            Return
        End If
        Dim Ease As New AniEaseOutFluent(AniEasePower.Middle)
        '短距离也保留可辨识的缓动，长距离稍延长，但不随距离无限变慢。
        Dim Duration As Integer = CInt(Math.Min(620, 340 + Math.Sqrt(Math.Abs(Offset)) * 8))
        AniStart({AaTranslateY(Host, -Offset, Duration, 0, Ease), AaCode(Sub() StopRowAnimation(Host), Duration + 50)}, "Instance Sort Move " & CType(Host, RowHostPanel).Id, True)
    End Sub

    Private Sub StopRowAnimation(Host As FrameworkElement)
        If Host Is Nothing Then Return
        Dim HostPanel As RowHostPanel = TryCast(Host, RowHostPanel)
        If HostPanel Is Nothing Then Return
        AniStop("Instance Sort Move " & HostPanel.Id)
        Dim Move As TranslateTransform = TryCast(Host.RenderTransform, TranslateTransform)
        If Move IsNot Nothing Then Move.Y = 0
    End Sub
    Private Sub AnimateItemEnter(Item As FrameworkElement)
        Try
            If Item Is Nothing OrElse AniControlEnabled <> 0 Then Return
            Item.Opacity = 0
            AniStart({AaOpacity(Item, 1, 160, 0, New AniEaseOutFluent(AniEasePower.Weak))}, "Instance Item Enter " & GetUuid(), True)
        Catch ex As Exception
            Item.Opacity = 1
            Logger.Warn(ex, "版本项进入动画失败")
        End Try
    End Sub

    Private Sub RemoveCard(GroupKey As String)
        Dim Info As RenderedCard = RenderedCards(GroupKey)
        For Each Host As RowHostPanel In Info.RowHosts.Values
            StopRowAnimation(Host)
        Next
        RenderedCards.Remove(GroupKey)
        PanMain.Children.Remove(Info.Card)
    End Sub

    Private Sub StopAllRowAnimations()
        For Each Info As RenderedCard In RenderedCards.Values
            For Each Host As RowHostPanel In Info.RowHosts.Values
                If AniIsRun("Instance Sort Move " & Host.Id) Then StopRowAnimation(Host)
            Next
        Next
    End Sub

    ''' <summary>自定义组（新建的在前）排在顶部，其后是固定顺序的默认组。</summary>
    Private Sub EnsureCardOrder(OrderedKeys As List(Of String))
        For i = 0 To OrderedKeys.Count - 1
            Dim Info As RenderedCard = Nothing
            If Not RenderedCards.TryGetValue(OrderedKeys(i), Info) Then Continue For
            Dim Target As MyCard = Info.Card
            If PanMain.Children.IndexOf(Target) = i Then Continue For
            PanMain.Children.Remove(Target)
            PanMain.Children.Insert(Math.Min(i, PanMain.Children.Count), Target)
        Next
    End Sub

    Private Sub UpdateEmptyState(HasCard As Boolean, IsFinal As Boolean)
        Dim IsFiltering As Boolean = Not String.IsNullOrWhiteSpace(SearchBox.Text)
        Dim ShowLoading As Boolean = Not HasCard AndAlso Not IsFinal
        Dim ShowNoMatch As Boolean = Not HasCard AndAlso IsFinal AndAlso IsFiltering
        Dim ShowEmpty As Boolean = Not HasCard AndAlso IsFinal AndAlso Not IsFiltering
        PanLoad.Visibility = If(ShowLoading, Visibility.Visible, Visibility.Collapsed)
        PanEmpty.Visibility = If(ShowEmpty, Visibility.Visible, Visibility.Collapsed)
        PanBack.Visibility = If(HasCard, Visibility.Visible, Visibility.Collapsed)
        LabNoMatch.Visibility = If(ShowNoMatch, Visibility.Visible, Visibility.Collapsed)
        If Not ShowEmpty Then Return
        If ShowHidden Then
            LabEmptyTitle.Text = "无隐藏版本"
            LabEmptyContent.Text = "没有版本被隐藏，你可以在版本设置的版本分类选项中隐藏版本。" & vbCrLf & "再次按下 F11 即可退出隐藏版本查看模式。"
            BtnEmptyDownload.Visibility = Visibility.Collapsed
        Else
            LabEmptyTitle.Text = "无可用版本"
            LabEmptyContent.Text = "未找到任何版本的游戏，请先下载任意版本的游戏。" & vbCrLf & "若有已存在的游戏，请在左边的列表中选择添加文件夹，选择 .minecraft 文件夹将其导入。"
            BtnEmptyDownload.Visibility = If(Settings.Get(Of Boolean)("UiHiddenPageDownload") AndAlso Not PageSetupUI.HiddenForceShow, Visibility.Collapsed, Visibility.Visible)
        End If
    End Sub

#End Region

#Region "分组操作"

    '仅通过 Handles 订阅；XAML 中的 Click 属性会造成同一次点击触发两次。
    Private Sub BtnAddGroup_Click(sender As Object, e As EventArgs) Handles BtnAddGroup.Click
        Try
            Dim State As InstanceGroupState = ModInstanceGroup.CreateGroupStateSnapshot(McFolderSelected)
            Dim Validator As New ValidateFunc(Function(Input As String) ModInstanceGroup.ValidateGroupName(Input, ModInstanceGroup.GetExistingGroupNames(State)))
            Dim NewName As String = MyMsgBoxInput("新建分组", "", "", New ObjectModel.Collection(Of Validate) From {Validator})
            If String.IsNullOrWhiteSpace(NewName) OrElse Not IsLoaded Then Return
            ModInstanceGroup.AddCustomGroup(McFolderSelected, NewName.Trim())
            RefreshFromSnapshot()
        Catch ex As Exception
            Logger.Warn(ex, "新建版本分组失败")
            Hint(ex.Message, HintType.Red)
        End Try
    End Sub

    '此方法只通过 Handles 绑定一次；不要再写 Click="BtnSort_Click"，否则单击会连续切换两次。
    Private Sub BtnSort_Click(sender As Object, e As EventArgs) Handles BtnSort.Click
        Try
            '每次点击都读取最新落盘模式；自定义分组与排序共用状态，不能另存一份容易过期的副本。
            Dim State As InstanceGroupState = ModInstanceGroup.CreateGroupStateSnapshot(McFolderSelected)
            Dim NextMode As GroupSortModes = ModInstanceGroup.GetNextSortMode(State.SortMode)
            '动画仅用于真实改变排序的这份快照；下一次其他刷新不会继续沿用此标记。
            If NextMode <> State.SortMode Then
                IsSortAnimating = True
                Try
                    ModInstanceGroup.SetSortMode(McFolderSelected, NextMode)
                    RefreshFromSnapshot()
                Finally
                    '写盘或布局失败也不给下一次无关刷新留下播放标记。
                    IsSortAnimating = False
                End Try
            End If
        Catch ex As Exception
            Logger.Warn(ex, "切换版本排序方式失败")
            Hint(ex.Message, HintType.Red)
        End Try
    End Sub

    Private Sub PromptRenameGroup(GroupKey As String)
        Try
            Dim State As InstanceGroupState = ModInstanceGroup.CreateGroupStateSnapshot(McFolderSelected)
            Dim ApiTitle As String = GetApiAutomaticTitleFromSnapshot(McInstanceListSnapshot)
            Dim CurrentTitle As String = GetDisplayedGroupTitle(State, GroupKey, ApiTitle)
            Dim Validator As New ValidateFunc(Function(Input As String) ModInstanceGroup.ValidateGroupRename(State, GroupKey, Input, ApiTitle))
            Dim NewName As String = MyMsgBoxInput("重命名分组", "", CurrentTitle, New ObjectModel.Collection(Of Validate) From {Validator})
            If String.IsNullOrWhiteSpace(NewName) OrElse Not IsLoaded Then Return
            NewName = NewName.Trim()
            '没有改动输入框内容就不产生别名或写盘，动态 API 标题也能保持随加载器变化。
            If String.Equals(NewName, CurrentTitle, StringComparison.Ordinal) Then Return
            If ModInstanceGroup.IsDefaultGroupKey(GroupKey) Then
                ModInstanceGroup.SetDefaultGroupAlias(McFolderSelected, GroupKey, NewName)
            Else
                ModInstanceGroup.RenameCustomGroup(McFolderSelected, GroupKey, NewName)
            End If
            RefreshFromSnapshot()
        Catch ex As Exception
            Logger.Warn(ex, "重命名版本分组失败")
            Hint(ex.Message, HintType.Red)
        End Try
    End Sub

    Private Sub DeleteCustomGroup(GroupId As String)
        Try
            If ModInstanceGroup.DeleteCustomGroup(McFolderSelected, GroupId) Then RefreshFromSnapshot()
        Catch ex As Exception
            Logger.Warn(ex, "删除版本分组失败")
            Hint(ex.Message, HintType.Red)
        End Try
    End Sub

    ''' <summary>版本当前未经人工归属时的自动分类键，用于将已移动的版本归回原来的自动分组。</summary>
    Private Function GetCurrentAutoGroupKey(Instance As McInstance) As String
        Dim Snapshot = McInstanceListSnapshot
        If Snapshot Is Nothing Then Return "OriginalLike"
        Dim AutoKey As String = Nothing
        If GetAutoGroupKeys(Snapshot).TryGetValue(Instance.PathVersion, AutoKey) Then Return AutoKey
        Return "OriginalLike"
    End Function

    ''' <summary>点击行内的分组图标时按最新状态弹出移动菜单；菜单不受实时搜索过滤影响。</summary>
    Private Sub ShowMoveMenu(Target As MyIconButton, Instance As McInstance)
        Try
            Dim Snapshot = McInstanceListSnapshot
            If Snapshot Is Nothing Then Return
            Dim State As InstanceGroupState = ModInstanceGroup.CreateGroupStateSnapshot(McFolderSelected)
            '移动菜单不受搜索与折叠影响：只有统一的“默认”和全部自定义分组，含暂时没有成员的组。
            '收藏、加载器、隐藏等默认桶由 PCL 分类器判定，不在菜单里逐一列出，也不由本页直接写入。
            Dim MenuGroups As List(Of KeyValuePair(Of String, String)) = ModInstanceGroup.GetMoveTargetGroups(State)
            Dim Menu As New ContextMenu
            Menu.Items.Add(New MyMenuItem With {.Header = "将此版本移动到:", .IsHitTestVisible = False, .Focusable = False})
            For Each Group As KeyValuePair(Of String, String) In MenuGroups
                Dim TargetGroupKey As String = Group.Key
                Dim Item As New MyMenuItem With {.Header = Group.Value}
                AddHandler Item.Click, Sub() MoveInstanceToGroup(Instance, TargetGroupKey)
                Menu.Items.Add(Item)
            Next
            Menu.PlacementTarget = Target
            Menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom
            Menu.IsOpen = True
        Catch ex As Exception
            Logger.Warn(ex, "打开移动分组菜单失败")
            Hint(ex.Message, HintType.Red)
        End Try
    End Sub

    Private Sub MoveInstanceToGroup(Instance As McInstance, TargetGroupKey As String)
        Try
            If String.IsNullOrEmpty(Instance.Name) Then Throw New ArgumentException("版本标识不能为空。", NameOf(Instance))
            If String.IsNullOrEmpty(TargetGroupKey) Then
                '“默认”只解除本页的人工归属，不写 IsStar、DisplayType、State 或其他默认分组键；PCL 原有分类决定最终落点。
                ModInstanceGroup.ClearGroupAssignment(McFolderSelected, Instance.Name)
            ElseIf ModInstanceGroup.IsDefaultGroupKey(TargetGroupKey) Then
                '旧赋值入口允许写默认键；页面只允许移动到自定义组，默认桶仅由 PCL 自动分类给出。
                Throw New ArgumentException("只能移动到默认规则或自定义分组。", NameOf(TargetGroupKey))
            Else
                ModInstanceGroup.AssignVersion(McFolderSelected, Instance.Name, TargetGroupKey, GetCurrentAutoGroupKey(Instance))
            End If
            RefreshFromSnapshot()
        Catch ex As Exception
            Logger.Warn(ex, $"移动版本 {Instance.Name} 的分组失败")
            Hint(ex.Message, HintType.Red)
        End Try
    End Sub

#End Region

#Region "版本项与页面事件"

    ''' <summary>创建版本行的星标、删除、移动和原有设置操作。使用实例方法读取当前页面状态。</summary>
    Private Sub McInstanceListContent(sender As MyListItem, e As EventArgs)
        Dim Instance As McInstance = sender.Tag
        AddHandler sender.Click, AddressOf Item_Click
        '收藏星标固定用主题强调色，浅色主题下保持实心图标可见。
        Dim BtnStar As New MyIconButton With {
            .LogoScale = 1.1,
            .Theme = MyIconButton.Themes.Custom,
            .Foreground = New SolidColorBrush(Color2)
        }
        If Instance.IsStar Then
            BtnStar.ToolTip = "取消收藏"
            BtnStar.Logo = Logo.IconButtonLikeFill
        Else
            BtnStar.ToolTip = "收藏"
            BtnStar.Logo = Logo.IconButtonLikeLine
        End If
        AddHandler BtnStar.Click,
        Sub()
            Try
                '收藏只属于星标按钮：PCL 的 IsStar 决定是否进入收藏夹，分组页不写人工的 Star/隐藏桶归属。
                WriteIni(Instance.PathVersion & "PCL\Setup.ini", "IsStar", (Not Instance.IsStar).ToString())
                '人工归属优先于 PCL 的分类；从任何自定义组收藏或取消收藏时均先交回默认分类。
                '此操作不修改原始 State、DisplayType、其他版本的归属或安装时间。
                ModInstanceGroup.ClearGroupAssignment(McFolderSelected, Instance.Name)
                '收藏只改变自动分类，不清空已记录的版本缓存。
                LoaderFolderRun(McInstanceListLoader, McFolderSelected, LoaderFolderRunType.ForceRun, MaxDepth:=1, ExtraPath:="versions\")
            Catch ex As Exception
                Logger.Warn(ex, $"切换版本 {Instance.Name} 的收藏状态失败")
                Hint(ex.Message, HintType.Red)
            End Try
        End Sub
        Dim BtnDel As New MyIconButton With {.LogoScale = 1.1, .Logo = Logo.IconButtonDelete}
        BtnDel.ToolTip = "删除"
        AddHandler BtnDel.Click, Sub() DeleteInstance(sender, Instance)
        Dim BtnMove As New MyIconButton With {.LogoScale = 0.95, .Logo = Logo.IconButtonOpen}
        BtnMove.ToolTip = "移动到分组"
        AddHandler BtnMove.Click, Sub() ShowMoveMenu(BtnMove, Instance)
        If Instance.State <> McInstance.McInstanceState.Error Then
            Dim BtnCont As New MyIconButton With {.LogoScale = 1.1, .Logo = Logo.IconButtonSetup}
            BtnCont.ToolTip = "设置"
            AddHandler BtnCont.Click,
            Sub()
                PageInstanceLeft.Instance = Instance
                FrmMain.PageChange(FormMain.PageType.InstanceSetup, 0)
            End Sub
            AddHandler sender.MouseRightButtonUp,
            Sub()
                PageInstanceLeft.Instance = Instance
                FrmMain.PageChange(FormMain.PageType.InstanceSetup, 0)
            End Sub
            sender.Buttons = {BtnStar, BtnDel, BtnMove, BtnCont}
        Else
            Dim BtnCont As New MyIconButton With {.LogoScale = 1.15, .Logo = Logo.IconButtonOpen}
            BtnCont.ToolTip = "打开文件夹"
            AddHandler BtnCont.Click, Sub() PageInstanceOverall.OpenInstanceFolder(Instance)
            AddHandler sender.MouseRightButtonUp, Sub() PageInstanceOverall.OpenInstanceFolder(Instance)
            sender.Buttons = {BtnStar, BtnDel, BtnMove, BtnCont}
        End If
    End Sub

    '点击选项
    Public Shared Sub Item_Click(sender As MyListItem, e As EventArgs)
        Dim Instance As McInstance = sender.Tag
        If McInstanceLock.IsLocked(Instance) Then
            Hint("该版本正在被修改，请稍后再选择！", HintType.Red)
            Return
        End If
        If New McInstance(Instance.PathVersion).Check Then
            McInstanceSelected = Instance
            FrmMain.PageBack()
        Else
            PageInstanceOverall.OpenInstanceFolder(Instance)
        End If
    End Sub

    Private Sub BtnDownload_Click(sender As Object, e As EventArgs) Handles BtnEmptyDownload.Click
        FrmMain.PageChange(FormMain.PageType.Download, FormMain.PageSubType.DownloadInstall)
    End Sub

    '修改此代码时，同时修改 PageInstanceOverall 中的代码
    Public Shared Sub DeleteInstance(Item As MyListItem, Instance As McInstance)
        Try
            If McInstanceLock.IsLocked(Instance) Then
                Hint("该版本正在被修改，请稍后再删除！", HintType.Red)
                Return
            End If
            Dim IsShiftPressed As Boolean = My.Computer.Keyboard.ShiftKeyDown
            Dim IsHintIndie As Boolean = Instance.State <> McInstance.McInstanceState.Error AndAlso Instance.PathIndie <> McFolderSelected
            Dim SavesFolder = DirectoryUtils.GetInfo(Instance.PathIndie & "saves\")
            Dim SaveEntries = If(IsHintIndie AndAlso SavesFolder.Exists, SavesFolder.EnumerateDirectories.OrderByDescending(Function(Save) Save.LastWriteTime).Select(Function(Save) $"{Save.Name}（上次修改：{StringUtils.FormatTimeSpan(Save.LastWriteTime - Date.Now, False)}）").ToList, New List(Of String))
            Select Case MyMsgBox($"你确定要{If(IsShiftPressed, "永久", "")}删除版本 {Instance.Name} 吗？" &
                        If(IsHintIndie, vbCrLf & "该版本对应的存档、资源包、Mod 等文件也将被一并删除！", "") &
                        If(SaveEntries.Any, vbCrLf & vbCrLf & "这会删除以下存档：" & vbCrLf & "· " & SaveEntries.Join(vbCrLf & "· "), ""),
                        "版本删除确认", , "取消",, True)
                Case 1
                    Instance.ResetSettingsCache()
                    '版本目录可能有好几个 G，删除期间不能占着 UI 线程
                    DstDelete.DeleteAsync(Instance.PathVersion, ToRecycleBin:=Not IsShiftPressed, Caption:="版本",
                        OnDone:=Sub(Ok As Boolean)
                                    If Ok Then
                                        Hint("版本 " & Instance.Name & " 已删除！", HintType.Green)
                                    Else
                                        Hint("删除版本 " & Instance.Name & " 失败，详情见日志", HintType.Red)
                                    End If
                                    '删除后重新加载版本列表，被删掉的版本会随之从界面上消失
                                    LoaderFolderRun(McInstanceListLoader, McFolderSelected, LoaderFolderRunType.ForceRun, MaxDepth:=1, ExtraPath:="versions\")
                                End Sub)
                Case 2
                    Return
            End Select
        Catch ex As OperationCanceledException
            Logger.Warn(ex, $"删除版本 {Instance.Name} 被主动取消")
        Catch ex As Exception
            Logger.Error(ex, $"删除版本 {Instance.Name} 失败", LogBehavior.Alert)
        End Try
    End Sub

    Public Sub BtnEmptyDownload_Loaded() Handles BtnEmptyDownload.Loaded
        Dim NewVisibility = If((Settings.Get(Of Boolean)("UiHiddenPageDownload") AndAlso Not PageSetupUI.HiddenForceShow) OrElse ShowHidden, Visibility.Collapsed, Visibility.Visible)
        If BtnEmptyDownload.Visibility <> NewVisibility Then
            BtnEmptyDownload.Visibility = NewVisibility
            PanLoad.TriggerForceResize()
        End If
    End Sub

#End Region

End Class
