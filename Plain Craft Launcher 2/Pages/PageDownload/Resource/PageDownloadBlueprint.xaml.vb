Public Class PageDownloadBlueprint

    Friend Shared Sub InitFilters(View As PageResource)
        View.TextSearchName.TextBox.MaxLength = 255
        View.FilterVersion.Options.Clear()
        For Each Version In {("1.21.1", "78"), ("1.20.1", "1"), ("1.19.2", "2"), ("1.18.2", "3"),
                             ("1.18.1", "4"), ("1.18", "5"), ("1.16.5", "6"), ("1.16.4", "7"),
                             ("1.16.3", "8"), ("1.15.2", "54")}
            View.FilterVersion.Options.Add(New MyMenuItem With {.Header = Version.Item1, .Tag = Version.Item2})
        Next
        View.FilterLoader.Options.Clear()
        For Each Loader In {("Forge", "9"), ("NeoForge", "81"), ("Fabric", "10")}
            View.FilterLoader.Options.Add(New MyMenuItem With {.Header = Loader.Item1, .Tag = Loader.Item2})
        Next
        View.FilterTag.Title = "分类"
        For Each Item In View.SearchTags.Concat(View.FilterSort.Options)
            Item.IsMultiSelect = False
        Next
        For Each Group In {View.FilterTarget, View.FilterVersion, View.FilterLoader, View.FilterTag}
            Group.LabText.TextTrimming = TextTrimming.CharacterEllipsis
            AddHandler Group.MouseEnter, Sub() Group.ToolTip = If(IsTextTrimmed(Group.LabText), Group.LabText.Text, Nothing)
        Next
        '窄窗口将筛选项整体换行，避免多选和长分类挤掉安装目标。
        AddHandler View.PanFilters.SizeChanged,
            Sub()
                Dim Width = View.PanFilters.ActualWidth
                Dim Compact = Width < 580
                Grid.SetColumnSpan(View.FilterTarget, If(Compact, 6, 1))
                View.FilterTarget.HorizontalAlignment = HorizontalAlignment.Left
                Grid.SetColumn(View.LabFilters, If(Compact, 0, 2))
                View.LabFilters.Margin = New Thickness(If(Compact, 3, 20), 0, 9, 10)
                For Each Control As FrameworkElement In New FrameworkElement() {View.LabFilters, View.FilterVersion, View.FilterLoader, View.FilterTag, View.FilterSort}
                    Grid.SetRow(Control, If(Compact, 1, 0))
                Next
                '给标签、排序、清除按钮、站点入口及（单行时的）目标留出位置。
                Dim Limit = Math.Max(42, (Width - If(Compact, 304, 457)) / 3)
                For Each Group In {View.FilterVersion, View.FilterLoader, View.FilterTag}
                    Group.LabText.MaxWidth = Limit
                Next
            End Sub
    End Sub

    Friend Shared Function GetQuery(View As PageResource, Page As Integer) As BlueprintQuery
        Return New BlueprintQuery With {
            .Keyword = View.TextSearchName.Text.Trim(),
            .McVersionIds = SelectedIds(View.FilterVersion),
            .LoaderIds = SelectedIds(View.FilterLoader),
            .FunctionId = SelectedIds(View.FilterTag).FirstOrDefault(),
            .Sort = If(SelectedIds(View.FilterSort).FirstOrDefault(), "download"),
            .Page = Page, .PageSize = ResourceSearcher.RESULT_PAGE_SIZE
        }
    End Function

    Private Shared Function SelectedIds(Group As ResourceFilter) As String()
        Return Group.Options.Where(Function(o) o.IsChecked).Select(Function(o) CStr(o.Tag)).ToArray()
    End Function

    Private Sub RefreshFavorites() Handles Me.PageEnter
        For Each Item In Content.PanProjects.Children.OfType(Of MyResourceItem)()
            Item.IsFavorite = ModFavorite.IsBlueprintFavorite(DirectCast(Item.Tag, BlueprintSummary))
        Next
    End Sub

    Friend Shared Function BuildItem(Post As BlueprintSummary, Optional View As PageResource = Nothing,
                                     Optional Query As BlueprintQuery = Nothing) As MyResourceItem
        Dim Item As New MyResourceItem With {
            .Tag = Post, .Title = If(Post.Title = "", "未命名蓝图", Post.Title),
            .CustomClick = Sub() FrmMain.PageChange(New FormMain.PageStackData With {
                .Page = FormMain.PageType.BlueprintDetail, .Additional = Post})
        }
        Item.IsFavorite = ModFavorite.IsBlueprintFavorite(Post)
        AddHandler Item.StarClick,
            Sub()
                Item.IsFavorite = ModFavorite.ToggleBlueprint(Post)
                Hint(If(Item.IsFavorite, $"已收藏 {Item.Title}", $"已取消收藏 {Item.Title}"),
                     If(Item.IsFavorite, HintType.Green, HintType.Blue), False)
            End Sub
        Item.PathLogo.Source = If(Post.CoverUrl <> "", Post.CoverUrl, PathImage & "Icons/NoIcon.png")
        Item.LabTags.Text = {Post.FunctionName}.Concat(Post.Tags).Where(Function(t) t <> "").Distinct().Join("  ")
        Dim Parts As New List(Of String) From {Post.Description.ReplaceLineEndings(" ").Trim(), "作者：" & If(Post.Author = "", "未知", Post.Author)}
        If Post.Dimensions.Count = 3 Then Parts.Add("尺寸 " & String.Join("×", Post.Dimensions))
        Parts.Add($"{Post.BlueprintCount} 个蓝图")
        Item.Description = Parts.Where(Function(t) t <> "").Join(" · ")
        Dim ShowVersion = Query Is Nothing OrElse Query.McVersionIds.Length <> 1
        Dim ShowLoader = Query Is Nothing OrElse Query.LoaderIds.Length <> 1
        If ShowVersion OrElse ShowLoader Then
            Dim Names = Post.Versions.Select(Function(v) (If(ShowVersion, v.Minecraft, "") & " " &
                If(ShowLoader, v.Loader, "")).Trim()).Where(Function(s) s <> "").Distinct()
            Item.LabVersion.Text = If(Names.Any(), Names.Join(" / "), "兼容版本未标注")
        Else
            Item.PathVersion.Visibility = Visibility.Collapsed
            Item.LabVersion.Visibility = Visibility.Collapsed
        End If
        Dim Updated = If(Post.UpdatedAt = Date.MinValue, Post.CreatedAt, Post.UpdatedAt)
        Item.LabTime.Text = If(Updated = Date.MinValue, "日期未知", StringUtils.FormatTimeSpan(Updated - Date.Now, True))
        Item.LabDownload.Text = If(Post.Downloads > 100000, Math.Floor(Post.Downloads / 10000) & " 万", Post.Downloads.ToString())
        Item.Setup(View)
        Return Item
    End Function
End Class
