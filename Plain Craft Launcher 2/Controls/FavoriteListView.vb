''' <summary>
''' 收藏夹的列表视图。由调用方提供一个 <see cref="StackPanel"/>，这里负责生成与模组管理一致的列表行、
''' 维护多选状态，并把交互回传给页面。收藏夹页与版本设置里的收藏夹页共用这一份逻辑。
''' </summary>
Public Class FavoriteListView

    ''' <summary>列表行被放置到的容器。</summary>
    Public ReadOnly Panel As StackPanel
    ''' <summary>当前选中的条目 Key。</summary>
    Public ReadOnly SelectedKeys As New HashSet(Of String)
    ''' <summary>当前显示出来的条目（已过滤）。</summary>
    Public ReadOnly Property Shown As List(Of FavoriteEntry)
        Get
            Return _Shown
        End Get
    End Property
    Private _Shown As New List(Of FavoriteEntry)
    Private AllEntries As New List(Of FavoriteEntry)
    Private CurrentType As ResourceTypes = ResourceTypes.Mod
    Private ReadOnly RowsByKey As New Dictionary(Of String, MyFavoriteItem)(StringComparer.Ordinal)
    ''' <summary>用户折叠过的分组 id，只在当前运行期间记住，重进页面仍保持。</summary>
    Private ReadOnly CollapsedGroups As New HashSet(Of String)(StringComparer.Ordinal)

    ''' <summary>选中项变化时触发。</summary>
    Public Event SelectionChanged As EventHandler
    ''' <summary>双击或点击条目时触发，用于打开详情。</summary>
    Public Event EntryActivated As Action(Of FavoriteEntry)
    ''' <summary>点条目的取消收藏按钮时触发。</summary>
    Public Event EntryRemoved As Action(Of FavoriteEntry)
    ''' <summary>分组被创建、重命名、删除或成员变化后触发，需要整表刷新。</summary>
    Public Event GroupsChanged As EventHandler
    ''' <summary>批量移动完成后触发，用于清空多选状态。</summary>
    Public Event EntriesMoved As EventHandler
    ''' <summary>点击分组的一键安装按钮时触发。</summary>
    Public Event GroupInstallRequested As Action(Of FavoriteGroupInfo)

    Public Sub New(Panel As StackPanel)
        Me.Panel = Panel
    End Sub

    ''' <summary>重新从收藏夹读取某一分类的条目并重画。</summary>
    Public Sub Reload(Type As ResourceTypes)
        CurrentType = Type
        AllEntries = ModFavorite.GetByType(Type)
        '丢掉已经不存在的选中项
        Dim ValidKeys = New HashSet(Of String)(AllEntries.Select(Function(e) e.Key))
        SelectedKeys.RemoveWhere(Function(k) Not ValidKeys.Contains(k))
        ApplyFilter(Nothing, Nothing)
    End Sub

    ''' <summary>按关键字与额外条件过滤后重画。</summary>
    Public Sub ApplyFilter(Keyword As String, ExtraPredicate As Func(Of FavoriteEntry, Boolean))
        If Panel Is Nothing Then Return
        Panel.Children.Clear()
        RowsByKey.Clear()
        Dim Key As String = If(Keyword, "").Trim
        Dim IsFiltering As Boolean = Key <> "" OrElse ExtraPredicate IsNot Nothing
        _Shown = AllEntries.Where(
            Function(e)
                If Key <> "" AndAlso
                   e.Title.IndexOf(Key, StringComparison.OrdinalIgnoreCase) < 0 AndAlso
                   e.Description.IndexOf(Key, StringComparison.OrdinalIgnoreCase) < 0 AndAlso
                   e.SubTitle.IndexOf(Key, StringComparison.OrdinalIgnoreCase) < 0 Then Return False
                If ExtraPredicate IsNot Nothing AndAlso Not ExtraPredicate(e) Then Return False
                Return True
            End Function).ToList()

        Dim Groups As List(Of FavoriteGroupInfo) = ModFavorite.GetGroups(CurrentType)
        Dim ActiveGroupIds As New HashSet(Of String)(Groups.Select(Function(G) G.Id), StringComparer.Ordinal)
        CollapsedGroups.RemoveWhere(Function(GroupId) Not ActiveGroupIds.Contains(GroupId))

        Dim Assignments As Dictionary(Of String, String) = ModFavorite.GetGroupAssignmentsForType(CurrentType)
        Dim EntriesByGroup As New Dictionary(Of String, List(Of FavoriteEntry))(StringComparer.Ordinal)
        Dim TotalCountsByGroup As New Dictionary(Of String, Integer)(StringComparer.Ordinal)
        For Each Group As FavoriteGroupInfo In Groups
            EntriesByGroup(Group.Id) = New List(Of FavoriteEntry)
            TotalCountsByGroup(Group.Id) = 0
        Next
        '分组总数按完整收藏集合计算，搜索只隐藏不匹配的行，不改变标题上的分组容量。
        For Each Entry As FavoriteEntry In AllEntries
            Dim GroupId As String = ""
            If Assignments.TryGetValue(Entry.Key, GroupId) AndAlso TotalCountsByGroup.ContainsKey(GroupId) Then
                TotalCountsByGroup(GroupId) += 1
            End If
        Next
        Dim Ungrouped As New List(Of FavoriteEntry)
        For Each Entry As FavoriteEntry In _Shown
            Dim GroupId As String = ""
            If Assignments.TryGetValue(Entry.Key, GroupId) AndAlso EntriesByGroup.ContainsKey(GroupId) Then
                EntriesByGroup(GroupId).Add(Entry)
            Else
                Ungrouped.Add(Entry)
            End If
        Next

        Dim VisibleGroupCount As Integer = 0
        For Each Group As FavoriteGroupInfo In Groups
            Dim GroupEntries As List(Of FavoriteEntry) = EntriesByGroup(Group.Id)
            '搜索时隐藏没有任何命中的分组，避免整页都是空盒子。
            If IsFiltering AndAlso GroupEntries.Count = 0 Then Continue For
            Panel.Children.Add(BuildGroupSection(Group, GroupEntries, TotalCountsByGroup(Group.Id), IsFiltering))
            VisibleGroupCount += 1
        Next
        For Each Entry As FavoriteEntry In Ungrouped
            Panel.Children.Add(BuildRow(Entry))
        Next

        If VisibleGroupCount = 0 AndAlso Ungrouped.Count = 0 Then
            Dim Tip As String = If(AllEntries.Any(),
                "没有符合条件的收藏。",
                "这个分类还没有收藏。在下载页点资源卡片右上角的星星就能收藏。")
            Panel.Children.Add(New TextBlock With {
                .Text = Tip, .FontSize = 12.5, .Margin = New Thickness(2, 10, 0, 0),
                .TextWrapping = TextWrapping.Wrap, .Foreground = New SolidColorBrush(TextColorSub)})
        End If
        RaiseEvent SelectionChanged(Me, EventArgs.Empty)
    End Sub

    ''' <summary>全选 / 取消全选当前显示出来的条目。</summary>
    Public Sub ChangeAllSelected(ShouldSelect As Boolean)
        If ShouldSelect Then
            For Each Entry In _Shown
                SelectedKeys.Add(Entry.Key)
            Next
        Else
            SelectedKeys.Clear()
        End If
        RefreshCheckedState()
    End Sub

    ''' <summary>清空选择。</summary>
    Public Sub ClearSelection()
        SelectedKeys.Clear()
        RefreshCheckedState()
    End Sub

    ''' <summary>把选中状态同步到已有行，不重建控件。</summary>
    Private Sub RefreshCheckedState()
        For Each Row As MyFavoriteItem In RowsByKey.Values
            Dim Entry As FavoriteEntry = TryCast(Row.Tag, FavoriteEntry)
            If Entry Is Nothing Then Continue For
            Row.Checked = SelectedKeys.Contains(Entry.Key)
        Next
        RaiseEvent SelectionChanged(Me, EventArgs.Empty)
    End Sub

    ''' <summary>创建一个嵌在收藏列表里的折叠分组框。</summary>
    Private Function BuildGroupSection(Group As FavoriteGroupInfo,
                                       Entries As List(Of FavoriteEntry),
                                       TotalCount As Integer,
                                       ForceExpand As Boolean) As MyCard
        Dim Card As New MyCard With {
            .Title = "",
            .Margin = New Thickness(0, 0, 0, 10)
        }
        Dim Body As New StackPanel With {
            .Margin = New Thickness(12, MyCard.SwapedHeight, 12, 6),
            .VerticalAlignment = VerticalAlignment.Top
        }
        If Entries.Count = 0 Then
            Dim EmptyText As New TextBlock With {
                .Text = "这个分组还没有收藏",
                .FontSize = 12,
                .Margin = New Thickness(4, 10, 4, 12)
            }
            EmptyText.SetResourceReference(TextBlock.ForegroundProperty, "ColorBrushGray3")
            Body.Children.Add(EmptyText)
        Else
            For Each Entry As FavoriteEntry In Entries
                Body.Children.Add(BuildRow(Entry))
            Next
        End If
        Card.Children.Add(Body)
        Card.SwapControl = Body
        BuildGroupHeader(Card, Group, TotalCount)
        AddHandler Card.Swap,
            Sub(sender, e)
                If Card.IsSwapped Then
                    CollapsedGroups.Add(Group.Id)
                Else
                    CollapsedGroups.Remove(Group.Id)
                End If
            End Sub
        If Not ForceExpand AndAlso CollapsedGroups.Contains(Group.Id) Then Card.IsSwapped = True
        Return Card
    End Function

    ''' <summary>分组标题栏：点击空白处折叠，右侧按钮仅在悬停时浮现。</summary>
    Private Sub BuildGroupHeader(Card As MyCard, Group As FavoriteGroupInfo, Count As Integer)
        Dim Header As New Grid With {
            .Height = MyCard.SwapedHeight,
            .Background = Brushes.Transparent,
            .VerticalAlignment = VerticalAlignment.Top,
            .Cursor = Cursors.Hand
        }
        Header.ColumnDefinitions.Add(New ColumnDefinition With {.Width = New GridLength(1, GridUnitType.Star)})
        Header.ColumnDefinitions.Add(New ColumnDefinition With {.Width = GridLength.Auto})

        Dim Title As New TextBlock With {
            .Text = $"{Group.Name} ({Count})",
            .FontSize = 13,
            .FontWeight = FontWeights.Bold,
            .VerticalAlignment = VerticalAlignment.Center,
            .Margin = New Thickness(15, 0, 8, 0),
            .TextTrimming = TextTrimming.CharacterEllipsis,
            .IsHitTestVisible = False
        }
        Title.SetResourceReference(TextBlock.ForegroundProperty, "ColorBrush1")
        Grid.SetColumn(Title, 0)
        Header.Children.Add(Title)

        Dim ButtonStrip As New StackPanel With {
            .Orientation = Orientation.Horizontal,
            .VerticalAlignment = VerticalAlignment.Center,
            .HorizontalAlignment = HorizontalAlignment.Right,
            .Margin = New Thickness(0, 0, 36, 0),
            .Opacity = 0,
            .IsHitTestVisible = False
        }
        Dim BtnInstall As New MyIconButton With {
            .Width = 25,
            .Height = 25,
            .LogoScale = 0.88,
            .Logo = Logo.IconButtonSave,
            .IsEnabled = Count > 0 AndAlso ModFavoriteResourceInstall.IsSupportedType(CurrentType),
            .ToolTip = If(Count = 0, "分组内没有可安装的收藏", "一键安装分组内的收藏")
        }
        AddHandler BtnInstall.Click, Sub(sender, e) RaiseEvent GroupInstallRequested(Group)
        Dim BtnRename As New MyIconButton With {
            .Width = 25,
            .Height = 25,
            .LogoScale = 0.82,
            .Logo = Logo.IconButtonEdit,
            .ToolTip = "重命名分组"
        }
        AddHandler BtnRename.Click, Sub(sender, e) PromptRenameGroup(Group)
        Dim BtnDelete As New MyIconButton With {
            .Width = 25,
            .Height = 25,
            .LogoScale = 0.78,
            .Logo = Logo.IconButtonDelete,
            .ToolTip = "删除分组"
        }
        AddHandler BtnDelete.Click, Sub(sender, e) PromptDeleteGroup(Group)
        ButtonStrip.Children.Add(BtnInstall)
        ButtonStrip.Children.Add(BtnRename)
        ButtonStrip.Children.Add(BtnDelete)
        Grid.SetColumn(ButtonStrip, 1)
        Header.Children.Add(ButtonStrip)

        AddHandler Header.MouseEnter,
            Sub(sender, e)
                ButtonStrip.IsHitTestVisible = True
                AniStart(AaOpacity(ButtonStrip, 1 - ButtonStrip.Opacity, 120),
                         "FavGroupButtons " & Card.Uuid)
            End Sub
        AddHandler Header.MouseLeave,
            Sub(sender, e)
                ButtonStrip.IsHitTestVisible = False
                AniStart(AaOpacity(ButtonStrip, -ButtonStrip.Opacity, 150),
                         "FavGroupButtons " & Card.Uuid)
            End Sub

        Card.Children.Add(Header)
        System.Windows.Controls.Panel.SetZIndex(Header, 20)
    End Sub

    ''' <summary>弹出输入框创建当前收藏分类的分组。</summary>
    Public Sub PromptCreateGroup()
        If Panel Is Nothing OrElse Not Panel.IsLoaded Then Return
        Dim Validator As New ValidateFunc(
            Function(Input As String) ModFavorite.ValidateGroupName(Input, CurrentType))
        Dim NewName As String = MyMsgBoxInput(
            "创建分组", "输入分组名称。分组仅用于当前收藏分类。", "",
            New ObjectModel.Collection(Of Validate) From {Validator}, "最多 24 个字符")
        If String.IsNullOrWhiteSpace(NewName) OrElse Not Panel.IsLoaded Then Return
        Try
            Dim Group As FavoriteGroupInfo = ModFavorite.AddGroup(NewName.Trim(), CurrentType)
            Hint($"已创建分组「{Group.Name}」", HintType.Green, False)
            RaiseEvent GroupsChanged(Me, EventArgs.Empty)
        Catch ex As Exception
            Logger.Warn(ex, "创建收藏分组失败")
            Hint(ex.Message, HintType.Red)
        End Try
    End Sub

    Private Sub PromptRenameGroup(Group As FavoriteGroupInfo)
        If Panel Is Nothing OrElse Not Panel.IsLoaded Then Return
        Dim Validator As New ValidateFunc(
            Function(Input As String) ModFavorite.ValidateGroupName(Input, CurrentType, Group.Id))
        Dim NewName As String = MyMsgBoxInput(
            "重命名分组", "", Group.Name,
            New ObjectModel.Collection(Of Validate) From {Validator}, "最多 24 个字符")
        If String.IsNullOrWhiteSpace(NewName) OrElse Not Panel.IsLoaded Then Return
        NewName = NewName.Trim()
        If String.Equals(NewName, Group.Name, StringComparison.Ordinal) Then Return
        Try
            If ModFavorite.RenameGroup(Group.Id, NewName) Then
                Hint("已重命名分组", HintType.Blue, False)
                RaiseEvent GroupsChanged(Me, EventArgs.Empty)
            End If
        Catch ex As Exception
            Logger.Warn(ex, "重命名收藏分组失败")
            Hint(ex.Message, HintType.Red)
        End Try
    End Sub

    Private Sub PromptDeleteGroup(Group As FavoriteGroupInfo)
        If Panel Is Nothing OrElse Not Panel.IsLoaded Then Return
        Dim Count As Integer = ModFavorite.CountInGroup(Group.Id, CurrentType)
        Dim Text As String = $"确定删除分组「{Group.Name}」吗？"
        If Count > 0 Then Text &= vbCrLf & $"分组内的 {Count} 项收藏不会被删除，只会变为未分组。"
        If MyMsgBox(Text, "删除分组", "删除分组", "取消", IsWarn:=True) <> 1 Then Return
        If Not Panel.IsLoaded Then Return
        Try
            If ModFavorite.DeleteGroup(Group.Id) Then
                CollapsedGroups.Remove(Group.Id)
                Hint($"已删除分组「{Group.Name}」", HintType.Blue, False)
                RaiseEvent GroupsChanged(Me, EventArgs.Empty)
            End If
        Catch ex As Exception
            Logger.Warn(ex, "删除收藏分组失败")
            Hint(ex.Message, HintType.Red)
        End Try
    End Sub

    ''' <summary>在多选条“移动到”按钮上显示与右键菜单一致的分组列表。</summary>
    Public Sub ShowMoveMenu(Target As FrameworkElement, Keys As IEnumerable(Of String))
        If Target Is Nothing OrElse Keys Is Nothing Then Return
        Dim KeyList As List(Of String) = Keys.
            Where(Function(K) Not String.IsNullOrWhiteSpace(K)).
            Distinct(StringComparer.Ordinal).ToList()
        If KeyList.Count = 0 Then Return
        Dim Groups As List(Of FavoriteGroupInfo) = ModFavorite.GetGroups(CurrentType)
        Dim CommonGroupId As String = Nothing
        Dim First As Boolean = True
        For Each Key As String In KeyList
            Dim GroupId As String = ModFavorite.GetGroupIdOf(Key)
            If First Then
                CommonGroupId = GroupId
                First = False
            ElseIf Not String.Equals(CommonGroupId, GroupId, StringComparison.Ordinal) Then
                CommonGroupId = Nothing
                Exit For
            End If
        Next

        Dim Menu As New ContextMenu
        Menu.Items.Add(New MyMenuItem With {
            .Header = "移动到分组", .IsHitTestVisible = False, .Focusable = False
        })
        If Groups.Count = 0 Then
            Menu.Items.Add(New MyMenuItem With {
                .Header = "还没有分组，请先点击「创建分组」", .IsEnabled = False
            })
        Else
            For Each Group As FavoriteGroupInfo In Groups
                Dim TargetGroup As FavoriteGroupInfo = Group
                Dim Item As New MyMenuItem With {
                    .Header = TargetGroup.Name,
                    .IsCheckable = True,
                    .IsChecked = String.Equals(CommonGroupId, TargetGroup.Id, StringComparison.Ordinal)
                }
                AddHandler Item.Click,
                    Sub()
                        MoveSelectedKeys(KeyList, TargetGroup.Id, TargetGroup.Name)
                    End Sub
                Menu.Items.Add(Item)
            Next
            Dim UngroupItem As New MyMenuItem With {
                .Header = "未分组",
                .IsCheckable = True,
                .IsChecked = String.Equals(CommonGroupId, "", StringComparison.Ordinal)
            }
            AddHandler UngroupItem.Click, Sub() MoveSelectedKeys(KeyList, "", "未分组")
            Menu.Items.Add(UngroupItem)
        End If
        Menu.PlacementTarget = Target
        Menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Top
        Menu.IsOpen = True
    End Sub

    Private Sub MoveSelectedKeys(Keys As List(Of String), GroupId As String, GroupName As String)
        Try
            Dim Moved As Integer = ModFavorite.MoveEntriesToGroup(Keys, GroupId)
            If Moved = 0 Then
                Hint("所选收藏已经在这个分组里", HintType.Blue, False)
                Return
            End If
            If GroupId = "" Then
                Hint($"已将 {Moved} 项收藏移出分组", HintType.Green, False)
            Else
                Hint($"已将 {Moved} 项收藏移动到「{GroupName}」", HintType.Green, False)
                CollapsedGroups.Remove(GroupId)
            End If
            RaiseEvent EntriesMoved(Me, EventArgs.Empty)
            RaiseEvent GroupsChanged(Me, EventArgs.Empty)
        Catch ex As Exception
            Logger.Warn(ex, "移动收藏分组失败")
            Hint(ex.Message, HintType.Red)
        End Try
    End Sub

    ''' <summary>
    ''' 构造一行。信息层级对齐下载页：标题 / 标签 / 描述，外加一行「版本 · 下载量 · 最近更新 · 来源」。
    ''' <para>
    ''' 这四项全部来自 <see cref="ResourceProject"/>，措辞也由它统一给出，
    ''' 不在本类里另写一套格式化，免得和下载页出现两套说法。
    ''' </para>
    ''' </summary>
    Private Function BuildRow(Entry As FavoriteEntry) As MyFavoriteItem
        Dim Item As New MyFavoriteItem With {
            .SnapsToDevicePixels = True,
            .Tag = Entry,
            .Title = If(Entry.Title = "", Entry.SubTitle, Entry.Title),
            .Description = If(Entry.Description = "", Entry.SubTitle, Entry.Description),
            .Checked = SelectedKeys.Contains(Entry.Key)
        }
        '图标：优先用项目对象自己的 LogoUrl（与详情页同一条路径，含镜像兜底）
        If Entry.ResourceType = CInt(ResourceTypes.Blueprint) Then
            '蓝图没有 ResourceProject，把收藏时保存的摘要快照还原出来填进下边栏
            Dim Post As ModCmsBlueprint.BlueprintSummary = ModFavorite.ToBlueprint(Entry)
            Item.ShowMeta = Post IsNot Nothing
            If Post IsNot Nothing Then FillBlueprintMeta(Item, Post)
            If Entry.Logo <> "" Then
                Item.PathLogo.FallbackSource = PathImage & "Icons/Blueprint.png"
                Item.LogoSource = Entry.Logo
            Else
                Item.LogoSource = PathImage & "Icons/Blueprint.png"
            End If
        Else
            Dim Project As ResourceProject = ModFavorite.ToProject(Entry)
            If Project IsNot Nothing Then
                Project.ApplyLogoToMyImage(Item.PathLogo)
                '老版本存下的收藏可能没有项目 JSON，那种情况只显示标题与描述，不硬凑一行空的下边栏
                FillMeta(Item, Project)
            Else
                Item.ShowMeta = False
                If Entry.Logo <> "" Then Item.LogoSource = Entry.Logo
            End If
        End If
        '左键只负责勾选，与模组管理完全一致：这样点一下就能选，不会被详情页抢走
        AddHandler Item.Click, Sub() ToggleSelect(Entry)
        '右键进详情，同样是模组管理的习惯
        AddHandler Item.MouseRightButtonUp, Sub() RaiseEvent EntryActivated(Entry)

        '悬停按钮：详情、取消收藏
        Dim BtnInfoRes As New MyIconButton With {
            .LogoScale = 1, .Logo = Logo.IconButtonInfo, .ToolTip = "查看详情"}
        AddHandler BtnInfoRes.Click, Sub() RaiseEvent EntryActivated(Entry)
        Dim BtnRemove As New MyIconButton With {
            .LogoScale = 0.8, .Logo = Logo.IconButtonDelete, .ToolTip = "取消收藏"}
        AddHandler BtnRemove.Click, Sub() RaiseEvent EntryRemoved(Entry)
        Item.Buttons = {BtnInfoRes, BtnRemove}
        RowsByKey(Entry.Key) = Item
        Return Item
    End Function

    ''' <summary>把项目信息填进下边栏。任何一项取不到就留空，由控件自己把图标一起隐藏。</summary>
    Private Sub FillMeta(Item As MyFavoriteItem, Project As ResourceProject)
        Try
            Dim LoaderFull As String = Nothing, LoaderPart As String = Nothing
            Project.GetModLoaderDescription(LoaderFull, LoaderPart)
            Dim Version As String = Project.GetGameVersionDescription()
            '版本与加载器都有时，显示成「Fabric 1.16+」，和下载页的「全部显示」一致
            Item.VersionText = If(LoaderPart = "", Version, LoaderPart & " " & Version)
            Item.DownloadText = Project.GetDownloadText()
            Item.UpdateText = Project.GetUpdateText()
            Item.SourceText = Project.Platform.ToString
            Item.Tags = Project.Tags
        Catch ex As Exception
            '单行信息填失败不该让整个列表崩掉，退回到只显示标题
            Logger.Warn(ex, $"填充收藏夹条目信息失败：{Item.Title}")
            Item.ShowMeta = False
        End Try
    End Sub

    ''' <summary>把蓝图摘要填进收藏夹行，版式与社区资源条目保持一致。</summary>
    Private Sub FillBlueprintMeta(Item As MyFavoriteItem, Post As ModCmsBlueprint.BlueprintSummary)
        Try
            Item.VersionText = BuildBlueprintVersionText(Post)
            Item.DownloadText = FormatBlueprintCount(Post.Downloads)
            Dim Time As Date = If(Post.UpdatedAt <> Date.MinValue, Post.UpdatedAt, Post.CreatedAt)
            Item.UpdateText = If(Time = Date.MinValue, "未知", Time.ToString("yyyy-MM-dd"))
            Item.SourceText = "CMS蓝图站"
            Item.Tags = BuildBlueprintTags(Post)
        Catch ex As Exception
            Logger.Warn(ex, $"填充收藏夹蓝图信息失败：{Item.Title}")
            Item.ShowMeta = False
        End Try
    End Sub

    Private Function BuildBlueprintVersionText(Post As ModCmsBlueprint.BlueprintSummary) As String
        Dim Names As New List(Of String)
        If Post.Versions IsNot Nothing Then
            For Each Version As ModCmsBlueprint.BlueprintVersion In Post.Versions
                If Version Is Nothing Then Continue For
                Dim Part As String = Version.Minecraft
                If Version.Loader <> "" Then Part &= " " & Version.Loader
                If Part <> "" AndAlso Not Names.Contains(Part) Then Names.Add(Part)
            Next
        End If
        If Names.Count = 0 Then Return "兼容版本未标注"
        If Names.Count <= 2 Then Return String.Join(" / ", Names)
        Return String.Join(" / ", Names.GetRange(0, 2)) & $" 等 {Names.Count} 项"
    End Function

    Private Function BuildBlueprintTags(Post As ModCmsBlueprint.BlueprintSummary) As List(Of String)
        Dim Tags As New List(Of String)
        If Post.FunctionName <> "" Then Tags.Add(Post.FunctionName)
        If Post.Tags IsNot Nothing Then
            For Each Tag As String In Post.Tags
                If Tags.Count >= 2 Then Exit For
                If Tag <> "" AndAlso Not Tags.Contains(Tag) Then Tags.Add(Tag)
            Next
        End If
        Return Tags
    End Function

    Private Function FormatBlueprintCount(Value As Long) As String
        If Value >= 100000000 Then Return (Value / 100000000.0).ToString("0.##") & " 亿"
        If Value >= 10000 Then Return Math.Floor(Value / 10000.0).ToString("0") & " 万"
        Return Value.ToString()
    End Function

    ''' <summary>切换某条目的选中状态。</summary>
    Public Sub ToggleSelect(Entry As FavoriteEntry)
        If Not SelectedKeys.Remove(Entry.Key) Then SelectedKeys.Add(Entry.Key)
        RefreshCheckedState()
    End Sub

End Class
