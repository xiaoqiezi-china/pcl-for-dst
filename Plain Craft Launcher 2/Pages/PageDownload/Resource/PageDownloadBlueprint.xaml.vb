Imports System.Windows.Media

''' <summary>
''' CMS 蓝图站下载页。数据来自公开 API v1，列表交互仿照社区资源下载页。
''' </summary>
Public Class PageDownloadBlueprint

    Private Const PageSize As Integer = 20
    Private Const NoIconSource As String = "pack://application:,,,/images/Icons/NoIcon.png"

    Private LoadedOnce As Boolean = False
    Private SearchGeneration As Integer = 0
    Private CurrentPage As Integer = 1
    Private TotalPages As Integer = 1
    Private CurrentResult As ModCmsBlueprint.BlueprintSearchResult = Nothing

    Private Sub PageDownloadBlueprint_Loaded(sender As Object, e As RoutedEventArgs) Handles Me.Loaded
        If LoadedOnce Then Return
        LoadedOnce = True
        InitFilters()
        SearchBlueprints(1, Force:=False)
    End Sub

    ''' <summary>从蓝图详情返回时同步已实例化卡片的收藏星，避免显示旧状态。</summary>
    Private Sub PageDownloadBlueprint_PageEnter() Handles Me.PageEnter
        For Each Item In PanProjects.Children.OfType(Of MyResourceItem)()
            Dim Post As ModCmsBlueprint.BlueprintSummary = TryCast(Item.Tag, ModCmsBlueprint.BlueprintSummary)
            If Post IsNot Nothing Then Item.IsFavorite = ModFavorite.IsBlueprintFavorite(Post)
        Next
    End Sub

    ''' <summary>供左侧刷新按钮调用：清空缓存并刷新当前列表。</summary>
    Public Sub RefreshPage()
        ModCmsBlueprint.ClearCache()
        SearchBlueprints(CurrentPage, Force:=True)
        Hint("正在刷新……", Log:=False)
    End Sub

    Private Sub InitFilters()
        ComboSort.Items.Clear()
        AddComboItem(ComboSort, "下载量优先", "download")
        AddComboItem(ComboSort, "最新发布", "time")
        AddComboItem(ComboSort, "产量优先", "speed")
        ComboSort.SelectedIndex = 0

        ComboMcVersion.Items.Clear()
        AddComboItem(ComboMcVersion, "全部", "")
        AddComboItem(ComboMcVersion, "1.21.1", "78")
        AddComboItem(ComboMcVersion, "1.20.1", "1")
        AddComboItem(ComboMcVersion, "1.19.2", "2")
        AddComboItem(ComboMcVersion, "1.18.2", "3")
        AddComboItem(ComboMcVersion, "1.18.1", "4")
        AddComboItem(ComboMcVersion, "1.18", "5")
        AddComboItem(ComboMcVersion, "1.16.5", "6")
        AddComboItem(ComboMcVersion, "1.16.4", "7")
        AddComboItem(ComboMcVersion, "1.16.3", "8")
        AddComboItem(ComboMcVersion, "1.15.2", "54")
        ComboMcVersion.SelectedIndex = 0

        ComboLoader.Items.Clear()
        AddComboItem(ComboLoader, "全部", "")
        AddComboItem(ComboLoader, "Forge", "9")
        AddComboItem(ComboLoader, "NeoForge", "81")
        AddComboItem(ComboLoader, "Fabric", "10")
        ComboLoader.SelectedIndex = 0

        ComboCategory.Items.Clear()
        Dim Categories As String(,) = {
            {"全部", ""},
            {"<蓝图站使用教程>", "76"},
            {"世界改造", "1"},
            {"世吞", "2"},
            {"盾构机", "45"},
            {"矿机", "46"},
            {"破基岩机", "61"},
            {"辅助机械", "47"},
            {"功能性固定机械", "108"},
            {"功能性移动结构", "109"},
            {"3D打印机", "110"},
            {"机床", "111"},
            {"步行机", "75"},
            {"穿墙机", "74"},
            {"娱乐向机器", "115"},
            {"应力生产", "23"},
            {"水车", "58"},
            {"蒸汽引擎", "56"},
            {"风车", "57"},
            {"建筑景观", "44"},
            {"村民资源", "77"},
            {"村民交易所", "86"},
            {"村民刷铁机", "84"},
            {"村民繁殖", "83"},
            {"虚空交易", "87"},
            {"袭击塔", "85"},
            {"物品加工", "22"},
            {"动力锯组", "55"},
            {"合成器组", "123"},
            {"工作站", "52"},
            {"炼药机", "69"},
            {"矿物处理机", "97"},
            {"粉碎轮组", "119"},
            {"鼓风机组", "53"},
            {"物品存储与分类", "27"},
            {"工具箱打包", "30"},
            {"工具箱拆包", "31"},
            {"潜影盒打包", "28"},
            {"潜影盒拆包", "29"},
            {"物品仓库", "32"},
            {"物品生产-基础产线", "3"},
            {"刷石机", "4"},
            {"刷铁机", "8"},
            {"刷金机", "9"},
            {"树场", "6"},
            {"农业收割", "11"},
            {"安山合金", "7"},
            {"坚固板", "15"},
            {"玻璃机", "13"},
            {"精密构件", "10"},
            {"骨粉机", "5"},
            {"物品生产-复合工厂", "67"},
            {"理论研究", "25"},
            {"生物资源", "24"},
            {"凋灵骷髅塔", "103"},
            {"守卫者刷怪塔", "104"},
            {"猪人塔", "63"},
            {"岩浆怪农场", "64"},
            {"恶魂塔", "105"},
            {"航空学专区", "126"},
            {"地面载具", "127"},
            {"飞行器", "128"},
            {"潜艇学", "129"},
            {"铁路系统", "78"},
            {"列车设计", "79"},
            {"车站设计", "80"},
            {"轨道设计", "81"},
            {"信号调度", "82"},
            {"需要修改", "65"},
            {"需要新建分类", "66"},
            {"非机动本体内容", "89"},
            {"整合包", "94"},
            {"联动模组", "93"},
            {"附属模组", "92"}
        }
        For i As Integer = 0 To Categories.GetLength(0) - 1
            AddComboItem(ComboCategory, Categories(i, 0), Categories(i, 1))
        Next
        ComboCategory.SelectedIndex = 0
    End Sub

    Private Sub AddComboItem(Combo As MyComboBox, Text As String, Value As String)
        Combo.Items.Add(New MyComboBoxItem With {.Content = Text, .Tag = Value})
    End Sub

    Private Function SelectedTag(Combo As MyComboBox) As String
        Dim Item As MyComboBoxItem = TryCast(Combo.SelectedItem, MyComboBoxItem)
        If Item Is Nothing OrElse Item.Tag Is Nothing Then Return ""
        Return Item.Tag.ToString().Trim()
    End Function

    Private Function BuildQuery(Page As Integer) As ModCmsBlueprint.BlueprintQuery
        Return New ModCmsBlueprint.BlueprintQuery With {
            .Keyword = TextSearchName.Text.Trim(),
            .McVersionId = SelectedTag(ComboMcVersion),
            .LoaderId = SelectedTag(ComboLoader),
            .FunctionId = SelectedTag(ComboCategory),
            .Sort = If(SelectedTag(ComboSort) = "", "download", SelectedTag(ComboSort)),
            .Order = "down",
            .Page = Math.Max(1, Page),
            .PageSize = PageSize
        }
    End Function

    Private Sub SearchBlueprints(Page As Integer, Optional Force As Boolean = False)
        CurrentPage = Math.Max(1, Page)
        SearchGeneration += 1
        Dim Generation As Integer = SearchGeneration
        Dim Query As ModCmsBlueprint.BlueprintQuery = BuildQuery(CurrentPage)
        ShowListLoading("正在获取蓝图列表……")
        RunInThread(
        Sub()
            Dim Result As ModCmsBlueprint.BlueprintSearchResult = Nothing
            Dim Err As String = ""
            Try
                Result = ModCmsBlueprint.SearchPosts(Query, Force)
            Catch ex As Exception
                Err = ModCmsBlueprint.FormatError(ex)
                Logger.Warn(ex, "获取蓝图列表失败")
            End Try
            RunInUi(
            Sub()
                If Generation <> SearchGeneration Then Return
                If Err <> "" Then
                    PanLoad.Visibility = Visibility.Collapsed
                    PanLoad.Opacity = 1
                    PanLoad.RenderTransform = Nothing
                    PanListView.Visibility = Visibility.Visible
                    HintError.Visibility = Visibility.Visible
                    HintError.Text = "获取蓝图列表失败：" & Err
                    If CurrentResult Is Nothing Then
                        PanResultStack.Visibility = Visibility.Collapsed
                        CardProjects.Visibility = Visibility.Collapsed
                        CardPages.Visibility = Visibility.Collapsed
                        LabResultInfo.Text = "暂时没有可显示的蓝图"
                    Else
                        PanResultStack.Visibility = Visibility.Visible
                        ResetResultVisual(CardProjects)
                        ResetResultVisual(CardPages)
                        CardProjects.Visibility = Visibility.Visible
                        CardPages.Visibility = If(TotalPages > 1, Visibility.Visible, Visibility.Collapsed)
                    End If
                    Return
                End If
                CurrentResult = Result
                TotalPages = Math.Max(1, Result.Pages)
                RenderList(Result)
            End Sub)
        End Sub)
    End Sub

    Private Sub RenderList(Result As ModCmsBlueprint.BlueprintSearchResult)
        HintError.Visibility = Visibility.Collapsed
        PanProjects.Children.Clear()
        LabResultInfo.Text = $"共 {Result.Count} 个蓝图 · 第 {Result.Page} / {Math.Max(1, Result.Pages)} 页"
        If Result.Results.Count = 0 Then
            PanProjects.Children.Add(New TextBlock With {
                .Text = "没有找到匹配的蓝图，试试更换关键词或放宽筛选条件。",
                .FontSize = 13, .Opacity = 0.6, .Margin = New Thickness(10, 18, 10, 18),
                .TextWrapping = TextWrapping.Wrap
            })
        Else
            For Each Post As ModCmsBlueprint.BlueprintSummary In Result.Results
                Dim TargetPost As ModCmsBlueprint.BlueprintSummary = Post
                PanProjects.Children.Add(New MyVirtualizingElement(Of MyResourceItem)(
                    Function() BuildBlueprintItem(TargetPost)))
            Next
        End If
        PanResultStack.Visibility = Visibility.Visible
        CardProjects.Visibility = Visibility.Visible
        CardPages.Visibility = If(Result.Pages > 1, Visibility.Visible, Visibility.Collapsed)
        LabPage.Text = $"{Result.Page} / {Math.Max(1, Result.Pages)}"
        BtnPageFirst.IsEnabled = Result.Page > 1
        BtnPageFirst.Opacity = If(Result.Page > 1, 1, 0.2)
        BtnPageLeft.IsEnabled = Result.Page > 1
        BtnPageLeft.Opacity = If(Result.Page > 1, 1, 0.2)
        BtnPageRight.IsEnabled = Result.Page < Math.Max(1, Result.Pages)
        BtnPageRight.Opacity = If(Result.Page < Math.Max(1, Result.Pages), 1, 0.2)
        PanListView.Visibility = Visibility.Visible
        PanBack.ScrollToHome()
        PlayLoaderToResultsAnimation()
    End Sub

    ''' <summary>
    ''' 结果返回时让 loading 卡与结果卡同时淡入淡出，避免 loading 结束后出现空档；
    ''' 结果卡复用社区资源页的淡入 + 上移回弹动画。
    ''' </summary>
    Private Sub PlayLoaderToResultsAnimation()
        AniStop("Blueprint Results Enter")
        AniStop("Blueprint Loader Transition")
        PanLoad.Visibility = Visibility.Visible
        PanLoad.Opacity = 1
        PanLoad.RenderTransform = New TranslateTransform(0, 0)
        Dim Cards As New List(Of FrameworkElement) From {CardProjects}
        If CardPages.Visibility = Visibility.Visible Then Cards.Add(CardPages)
        Dim AniList As New List(Of AniData)
        Dim Delay As Integer = 0
        For Each Card As FrameworkElement In Cards
            Card.IsHitTestVisible = True
            Card.Opacity = 0
            Card.RenderTransform = New TranslateTransform(0, -16)
            AniList.Add(AaOpacity(Card, 1, 100, Delay, New AniEaseOutFluent(AniEasePower.Weak)))
            AniList.Add(AaTranslateY(Card, 5, 250, Delay, New AniEaseOutFluent))
            AniList.Add(AaTranslateY(Card, 11, 350, Delay, New AniEaseOutBack))
            Delay += 25
        Next
        AniList.Add(AaOpacity(PanLoad, -1, 90, Ease:=New AniEaseOutFluent(AniEasePower.Weak)))
        AniList.Add(AaCode(
            Sub()
                PanLoad.Visibility = Visibility.Collapsed
                PanLoad.Opacity = 1
                PanLoad.RenderTransform = Nothing
            End Sub, 90))
        AniStart(AniList, "Blueprint Results Enter", True)
    End Sub

    Private Sub ResetResultVisual(Element As FrameworkElement)
        If Element Is Nothing Then Return
        Element.Opacity = 1
        Element.RenderTransform = Nothing
    End Sub

    Private Function BuildBlueprintItem(Post As ModCmsBlueprint.BlueprintSummary) As MyResourceItem
        Dim Item As New MyResourceItem With {
            .Tag = Post,
            .Height = 64,
            .CustomClick = Sub(Source) OpenBlueprintDetail(CType(Source.Tag, ModCmsBlueprint.BlueprintSummary))
        }
        Item.PanStar.Visibility = Visibility.Visible
        Item.IsFavorite = ModFavorite.IsBlueprintFavorite(Post)
        AddHandler Item.StarClick,
            Sub()
                Dim NowFavorite As Boolean = ModFavorite.ToggleBlueprint(Post)
                Item.IsFavorite = NowFavorite
                Hint(If(NowFavorite, $"已收藏 {Item.Title}", $"已取消收藏 {Item.Title}"),
                     If(NowFavorite, HintType.Green, HintType.Blue), False)
            End Sub
        Item.PathLogo.FallbackSource = NoIconSource
        Item.PathLogo.Source = If(Post.CoverUrl <> "", Post.CoverUrl, NoIconSource)
        Item.Title = If(Post.Title = "", "未命名蓝图", Post.Title)
        Item.Tags = BuildListTags(Post)
        TuneBlueprintTags(Item)
        Item.Description = BuildListDescription(Post)
        Item.LabVersion.Text = BuildListVersionText(Post)
        Item.LabDownload.Text = FormatCount(Post.Downloads)
        Item.LabTime.Text = FormatDate(Post.CreatedAt)
        Item.LabSource.Text = "CMS蓝图站"
        Return Item
    End Function

    ''' <summary>打开独立的蓝图详情页面，由 FormMain 负责顶部返回标题栏与页面栈。</summary>
    Private Sub OpenBlueprintDetail(Post As ModCmsBlueprint.BlueprintSummary)
        If Post Is Nothing OrElse Post.Id <= 0 Then Return
        FrmMain.PageChange(New FormMain.PageStackData With {
            .Page = FormMain.PageType.BlueprintDetail,
            .Additional = Post
        })
    End Sub

    ''' <summary>蓝图列表标签稍微下移并压缩上下内边距，避免与标题行像素重叠。</summary>
    Private Sub TuneBlueprintTags(Item As MyResourceItem)
        '蓝图卡片沿用单独调好的标题位置，不受通用资源卡片的上移影响
        Dim TitlePanel As StackPanel = TryCast(Item.LabTitle.Parent, StackPanel)
        If TitlePanel IsNot Nothing Then TitlePanel.RenderTransform = Nothing
        Item.PanTags.VerticalAlignment = VerticalAlignment.Top
        Item.PanTags.Margin = New Thickness(-1, 3, 6, 0)
        '标签 + 描述行与底部信息行保持原始垂直位置
        Item.PanTags.RenderTransform = Nothing
        Item.LabInfo.RenderTransform = Nothing
        Dim BottomGrid As Grid = TryCast(Item.LabVersion.Parent, Grid)
        If BottomGrid IsNot Nothing Then BottomGrid.RenderTransform = Nothing
        For Each Child As UIElement In Item.PanTags.Children
            Dim TagBorder As Border = TryCast(Child, Border)
            If TagBorder Is Nothing Then Continue For
            TagBorder.Padding = New Thickness(3, 0, 3, 0)
            TagBorder.Margin = New Thickness(0, 0, 4, 0)
        Next
    End Sub

    Private Function BuildListTags(Post As ModCmsBlueprint.BlueprintSummary) As List(Of String)
        Dim Tags As New List(Of String)
        If Post.FunctionName <> "" Then Tags.Add(Post.FunctionName)
        For Each Tag As String In Post.Tags
            If Tags.Count >= 2 Then Exit For
            If Not Tags.Contains(Tag) Then Tags.Add(Tag)
        Next
        Return Tags
    End Function

    Private Function BuildListDescription(Post As ModCmsBlueprint.BlueprintSummary) As String
        Dim Parts As New List(Of String)
        Dim SummaryText As String = If(Post.Description, "").ReplaceLineEndings(" ").Trim()
        If SummaryText <> "" Then Parts.Add(SummaryText)
        Parts.Add("作者：" & If(Post.Author = "", "未知", Post.Author))
        If Post.Dimensions.Count = 3 Then
            Parts.Add($"尺寸 {Post.Dimensions(0)}×{Post.Dimensions(1)}×{Post.Dimensions(2)}")
        End If
        Parts.Add($"{Post.BlueprintCount} 个蓝图")
        Return String.Join(" · ", Parts)
    End Function

    Private Function BuildListVersionText(Post As ModCmsBlueprint.BlueprintSummary) As String
        If Post.Versions Is Nothing OrElse Post.Versions.Count = 0 Then Return "兼容版本未标注"
        Dim Names As New List(Of String)
        For Each Version As ModCmsBlueprint.BlueprintVersion In Post.Versions
            Dim Part As String = Version.Minecraft
            If Version.Loader <> "" Then Part &= " " & Version.Loader
            If Part <> "" AndAlso Not Names.Contains(Part) Then Names.Add(Part)
        Next
        If Names.Count = 0 Then Return "兼容版本未标注"
        If Names.Count <= 2 Then Return String.Join(" / ", Names)
        Return String.Join(" / ", Names.GetRange(0, 2)) & $" 等 {Names.Count} 项"
    End Function

    Private Sub BtnSearchRun_Click(sender As Object, e As EventArgs) Handles BtnSearchRun.Click
        SearchBlueprints(1)
    End Sub

    Private Sub TextSearchName_KeyDown(sender As Object, e As KeyEventArgs) Handles TextSearchName.KeyDown
        If e.Key = Key.Enter Then SearchBlueprints(1)
    End Sub

    Private Sub BtnSearchReset_Click(sender As Object, e As EventArgs) Handles BtnSearchReset.Click
        TextSearchName.Text = ""
        ComboSort.SelectedIndex = 0
        ComboMcVersion.SelectedIndex = 0
        ComboLoader.SelectedIndex = 0
        ComboCategory.SelectedIndex = 0
        SearchBlueprints(1)
    End Sub

    Private Sub BtnOpenSite_Click(sender As Object, e As EventArgs) Handles BtnOpenSite.Click
        OpenWebsite(ModCmsBlueprint.SiteTreeUrl)
    End Sub

    Private Sub BtnPageFirst_Click(sender As Object, e As RoutedEventArgs) Handles BtnPageFirst.Click
        If CurrentPage > 1 Then SearchBlueprints(1)
    End Sub

    Private Sub BtnPageLeft_Click(sender As Object, e As RoutedEventArgs) Handles BtnPageLeft.Click
        If CurrentPage > 1 Then SearchBlueprints(CurrentPage - 1)
    End Sub

    Private Sub BtnPageRight_Click(sender As Object, e As RoutedEventArgs) Handles BtnPageRight.Click
        If CurrentPage < TotalPages Then SearchBlueprints(CurrentPage + 1)
    End Sub

    Private Sub ShowListLoading(Text As String)
        AniStop("Blueprint Loader Transition")
        AniStop("Blueprint Results Enter")
        LoadBlueprint.Text = Text
        PanListView.Visibility = Visibility.Visible
        HintError.Visibility = Visibility.Collapsed
        PanResultStack.Visibility = Visibility.Collapsed
        CardProjects.Visibility = Visibility.Collapsed
        CardPages.Visibility = Visibility.Collapsed
        PanLoad.Opacity = 1
        PanLoad.RenderTransform = Nothing
        PanLoad.Visibility = Visibility.Visible
        PanBack.ScrollToHome()
    End Sub

    Private Function FormatDimensions(Dims As IEnumerable(Of Integer)) As String
        If Dims Is Nothing Then Return "未知"
        Dim List_ As List(Of Integer) = Dims.ToList()
        If List_.Count <> 3 Then Return "未知"
        Return $"{List_(0)}×{List_(1)}×{List_(2)}"
    End Function

    Private Function FormatDate(Value As Date) As String
        If Value = Date.MinValue Then Return "日期未知"
        Return Value.ToString("yyyy-MM-dd")
    End Function

    Private Function FormatCount(Value As Long) As String
        If Value >= 100000000 Then Return (Value / 100000000.0).ToString("0.##") & " 亿"
        If Value >= 10000 Then Return Math.Floor(Value / 10000.0).ToString("0") & " 万"
        Return Value.ToString()
    End Function

End Class
