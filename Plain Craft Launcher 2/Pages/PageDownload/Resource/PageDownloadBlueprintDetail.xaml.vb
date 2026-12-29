Imports System.Windows.Media

''' <summary>
''' CMS 蓝图详情独立页面，从蓝图列表页通过 FormMain 页面栈进入。
''' </summary>
Public Class PageDownloadBlueprintDetail

    Private Const NoIconSource As String = "pack://application:,,,/images/Icons/NoIcon.png"
    Private Const PreviewLogo As String =
        "M12 4.5C7 4.5 2.73 7.61 1 12c1.73 4.39 6 7.5 11 7.5s9.27-3.11 11-7.5c-1.73-4.39-6-7.5-11-7.5zM12 17c-2.76 0-5-2.24-5-5s2.24-5 5-5 5 2.24 5 5-2.24 5-5 5zm0-8c-1.66 0-3 1.34-3 3s1.34 3 3 3 3-1.34 3-3-1.34-3-3-3z"

    Private CurrentSummary As ModCmsBlueprint.BlueprintSummary = Nothing
    Private CurrentLoadedId As Integer = 0
    Private HasLoadedDetail As Boolean = False
    Private LoadGeneration As Integer = 0
    Private FavoriteButton As MyButton = Nothing
    Private FavoriteButtonPost As ModCmsBlueprint.BlueprintSummary = Nothing

    Private Sub PageDownloadBlueprintDetail_Loaded(sender As Object, e As RoutedEventArgs) Handles Me.Loaded
        Dim Summary As ModCmsBlueprint.BlueprintSummary = TryCast(FrmMain.PageCurrent.Additional, ModCmsBlueprint.BlueprintSummary)
        If Summary Is Nothing OrElse Summary.Id <= 0 Then Return
        If CurrentLoadedId = Summary.Id AndAlso HasLoadedDetail Then
            '复用缓存页面时同步收藏按钮，避免在别处切换收藏后按钮文字过期
            RefreshFavoriteButton()
            Return
        End If
        CurrentSummary = Summary
        CurrentLoadedId = Summary.Id
        HasLoadedDetail = False
        RenderHeader(Summary)
        LoadDetail(Summary.Id, Force:=False)
    End Sub

    Private Sub LoadDetail(PostId As Integer, Optional Force As Boolean = False)
        If PostId <= 0 Then Return
        LoadGeneration += 1
        Dim Generation As Integer = LoadGeneration
        HasLoadedDetail = False
        HintError.Visibility = Visibility.Collapsed
        HintError.Opacity = 1
        HintError.RenderTransform = Nothing
        CardInfo.Visibility = Visibility.Collapsed
        CardFiles.Visibility = Visibility.Collapsed
        CardInfo.Opacity = 1
        CardInfo.RenderTransform = Nothing
        CardFiles.Opacity = 1
        CardFiles.RenderTransform = Nothing
        PanLoad.Opacity = 1
        PanLoad.RenderTransform = Nothing
        PanLoad.Visibility = Visibility.Visible
        PanMain.Visibility = Visibility.Visible
        RunInThread(
        Sub()
            Dim Detail As ModCmsBlueprint.BlueprintDetail = Nothing
            Dim Err As String = ""
            Try
                Detail = ModCmsBlueprint.FetchDetail(PostId, Force)
            Catch ex As Exception
                Err = ModCmsBlueprint.FormatError(ex)
                Logger.Warn(ex, $"获取蓝图详情失败（ID {PostId}）")
            End Try
            RunInUi(
            Sub()
                If Generation <> LoadGeneration Then Return
                PanLoad.Visibility = Visibility.Collapsed
                If Err <> "" Then
                    HintError.Visibility = Visibility.Visible
                    HintError.Opacity = 1
                    HintError.RenderTransform = Nothing
                    HintError.Text = "获取蓝图详情失败：" & Err
                    Return
                End If
                If Detail Is Nothing OrElse Detail.Summary Is Nothing Then
                    HintError.Visibility = Visibility.Visible
                    HintError.Opacity = 1
                    HintError.RenderTransform = Nothing
                    HintError.Text = "蓝图详情数据为空"
                    Return
                End If
                CurrentSummary = Detail.Summary
                CurrentLoadedId = Detail.Summary.Id
                HasLoadedDetail = True
                RenderInfo(Detail)
                RenderFiles(Detail)
                If PageState = PageStates.ContentEnter OrElse PageState = PageStates.ContentStay Then
                    PlayDetailContentAnimation()
                End If
                PanBack.ScrollToHome()
            End Sub)
        End Sub)
    End Sub

    ''' <summary>详情数据填入后单独给内容卡片播放入场动画，避免缓存页面复用后直接出现或保持透明。</summary>
    Private Sub PlayDetailContentAnimation()
        AniStop("Blueprint Detail Content Enter")
        Dim Cards As New List(Of FrameworkElement) From {CardInfo, CardFiles}
        Dim AniList As New List(Of AniData)
        Dim Delay As Integer = 0
        For Each Card As FrameworkElement In Cards
            If Card.Visibility <> Visibility.Visible Then Continue For
            Card.IsHitTestVisible = True
            Card.Opacity = 0
            Card.RenderTransform = New TranslateTransform(0, -16)
            AniList.Add(AaOpacity(Card, 1, 100, Delay, New AniEaseOutFluent(AniEasePower.Weak)))
            AniList.Add(AaTranslateY(Card, 5, 250, Delay, New AniEaseOutFluent))
            AniList.Add(AaTranslateY(Card, 11, 350, Delay, New AniEaseOutBack))
            Delay += 25
        Next
        If AniList.Count > 0 Then AniStart(AniList, "Blueprint Detail Content Enter", True)
    End Sub

    Private Sub RenderHeader(Post As ModCmsBlueprint.BlueprintSummary)
        If Post Is Nothing Then Return
        PanIntro.Children.Clear()
        Dim Root As New StackPanel

        Dim Top As New Grid
        Top.ColumnDefinitions.Add(New ColumnDefinition With {.Width = GridLength.Auto})
        Top.ColumnDefinitions.Add(New ColumnDefinition With {.Width = New GridLength(1, GridUnitType.Star)})

        Dim CoverBorder As New Border With {
            .Width = 92, .Height = 92, .CornerRadius = New CornerRadius(8),
            .ClipToBounds = True, .HorizontalAlignment = HorizontalAlignment.Left,
            .VerticalAlignment = VerticalAlignment.Top
        }
        CoverBorder.SetResourceReference(Border.BackgroundProperty, "ColorBrush6")
        Dim Cover As New MyImage With {
            .Source = If(Post.CoverUrl <> "", Post.CoverUrl, NoIconSource),
            .FallbackSource = NoIconSource,
            .Stretch = Stretch.UniformToFill, .Width = 92, .Height = 92
        }
        RenderOptions.SetBitmapScalingMode(Cover, BitmapScalingMode.HighQuality)
        CoverBorder.Child = Cover
        If Not String.IsNullOrWhiteSpace(Post.CoverUrl) Then
            CoverBorder.Cursor = System.Windows.Input.Cursors.Hand
            CoverBorder.ToolTip = "点击查看大图"
            AddHandler CoverBorder.MouseLeftButtonUp,
                Sub(sender, e)
                    e.Handled = True
                    OpenCoverPreview(Post.CoverUrl)
                End Sub
        End If
        Top.Children.Add(CoverBorder)

        Dim Info As New StackPanel With {.Margin = New Thickness(16, 0, 0, 0), .VerticalAlignment = VerticalAlignment.Center}
        Dim Title As New TextBlock With {
            .Text = If(Post.Title = "", "未命名蓝图", Post.Title),
            .FontSize = 20, .FontWeight = FontWeights.Bold, .TextWrapping = TextWrapping.Wrap
        }
        Title.SetResourceReference(TextBlock.ForegroundProperty, "ColorBrush1")
        Info.Children.Add(Title)

        Dim MetaParts As New List(Of String)
        MetaParts.Add("作者：" & If(Post.Author = "", "未知", Post.Author))
        If Post.CreatedAt <> Date.MinValue Then MetaParts.Add("发布于 " & Post.CreatedAt.ToString("yyyy-MM-dd HH:mm"))
        MetaParts.Add("下载 " & FormatCount(Post.Downloads))
        MetaParts.Add($"{If(Post.BlueprintCount = 0, 1, Post.BlueprintCount)} 个蓝图")
        Dim Meta As New TextBlock With {
            .Text = String.Join(" · ", MetaParts), .FontSize = 12, .Opacity = 0.6,
            .TextWrapping = TextWrapping.Wrap, .Margin = New Thickness(0, 5, 0, 0)
        }
        Meta.SetResourceReference(TextBlock.ForegroundProperty, "ColorBrushGray3")
        Info.Children.Add(Meta)

        Dim Tags As New WrapPanel With {.Margin = New Thickness(0, 7, 0, 0)}
        If Post.FunctionName <> "" Then Tags.Children.Add(CreateChip(Post.FunctionName, Accent:=True))
        If Post.Tags IsNot Nothing Then
            For Each Tag As String In Post.Tags
                If Tag <> "" AndAlso Tag <> Post.FunctionName Then Tags.Children.Add(CreateChip(Tag))
            Next
        End If
        If Tags.Children.Count > 0 Then Info.Children.Add(Tags)
        Grid.SetColumn(Info, 1)
        Top.Children.Add(Info)
        Root.Children.Add(Top)

        Dim Buttons As New StackPanel With {.Orientation = Orientation.Horizontal, .Margin = New Thickness(0, 15, 0, 0)}
        Dim IsFavorite As Boolean = ModFavorite.IsBlueprintFavorite(Post)
        Dim BtnFavorite As New MyButton With {
            .Text = If(IsFavorite, "已收藏", "收藏蓝图"), .MinWidth = 126, .Height = 32,
            .Padding = New Thickness(13, 0, 13, 0), .Margin = New Thickness(0, 0, 14, 0),
            .ColorType = If(IsFavorite, MyButton.ColorState.Highlight, MyButton.ColorState.Normal)
        }
        FavoriteButton = BtnFavorite
        FavoriteButtonPost = Post
        AddHandler BtnFavorite.Click,
            Sub(sender, e)
                Dim NowFavorite As Boolean = ModFavorite.ToggleBlueprint(Post)
                RefreshFavoriteButton()
                Hint(If(NowFavorite, "已收藏蓝图：" & If(Post.Title = "", "未命名蓝图", Post.Title),
                         "已取消收藏蓝图：" & If(Post.Title = "", "未命名蓝图", Post.Title)),
                     If(NowFavorite, HintType.Green, HintType.Blue), False)
            End Sub
        Buttons.Children.Add(BtnFavorite)
        If Post.Url <> "" Then
            Dim BtnWeb As New MyButton With {
                .Text = "打开网页", .MinWidth = 126, .Height = 32, .Padding = New Thickness(13, 0, 13, 0),
                .Margin = New Thickness(0, 0, 14, 0), .ColorType = MyButton.ColorState.Highlight
            }
            AddHandler BtnWeb.Click, Sub(sender, e) OpenWebsite(Post.Url)
            Buttons.Children.Add(BtnWeb)
        End If
        Dim BtnCopy As New MyButton With {
            .Text = "复制名称", .MinWidth = 126, .Height = 32, .Padding = New Thickness(13, 0, 13, 0),
            .Margin = New Thickness(0, 0, 14, 0)
        }
        AddHandler BtnCopy.Click, Sub(sender, e) CopyName(Post.Title)
        Buttons.Children.Add(BtnCopy)
        Dim BtnRefresh As New MyButton With {
            .Text = "刷新", .MinWidth = 126, .Height = 32, .Padding = New Thickness(13, 0, 13, 0)
        }
        AddHandler BtnRefresh.Click, Sub(sender, e) LoadDetail(CurrentLoadedId, Force:=True)
        Buttons.Children.Add(BtnRefresh)
        Root.Children.Add(Buttons)

        PanIntro.Children.Add(Root)
    End Sub

    Private Sub RefreshFavoriteButton()
        If FavoriteButton Is Nothing OrElse FavoriteButtonPost Is Nothing Then Return
        Dim IsFavorite As Boolean = ModFavorite.IsBlueprintFavorite(FavoriteButtonPost)
        FavoriteButton.Text = If(IsFavorite, "已收藏", "收藏蓝图")
        FavoriteButton.ColorType = If(IsFavorite, MyButton.ColorState.Highlight, MyButton.ColorState.Normal)
    End Sub

    Private Sub OpenCoverPreview(Url As String)
        If String.IsNullOrWhiteSpace(Url) Then Return
        Try
            Dim Win As New WindowImagePreview(Url)
            Win.ShowDialog()
        Catch ex As Exception
            Logger.Warn(ex, "打开蓝图封面预览失败")
            Hint("图片预览失败：" & ex.Message, HintType.Red)
        End Try
    End Sub

    Private Sub CopyName(Name As String)
        Try
            Clipboard.SetText(If(Name = "", "未命名蓝图", Name))
            Hint("已复制蓝图名称", HintType.Green, False)
        Catch ex As Exception
            Logger.Warn(ex, "复制蓝图名称失败")
        End Try
    End Sub

    Private Sub RenderInfo(Detail As ModCmsBlueprint.BlueprintDetail)
        PanInfo.Children.Clear()
        Dim Post As ModCmsBlueprint.BlueprintSummary = Detail.Summary

        Dim InfoPanel As New WrapPanel
        If Post.Dimensions.Count = 3 Then InfoPanel.Children.Add(CreateChip($"尺寸 {FormatDimensions(Post.Dimensions)}"))
        If Post.Stress > 0 Then InfoPanel.Children.Add(CreateChip($"应力 {Post.Stress}"))
        If Post.Delay > 0 Then InfoPanel.Children.Add(CreateChip($"间隔 {Post.Delay} tick"))
        If Post.FunctionName <> "" Then InfoPanel.Children.Add(CreateChip("分类：" & Post.FunctionName, Accent:=True))
        If InfoPanel.Children.Count > 0 Then PanInfo.Children.Add(InfoPanel)

        Dim DescriptionText As String = Detail.GetDescriptionText()
        If DescriptionText <> "" Then
            Dim Desc As New TextBlock With {
                .Text = DescriptionText, .FontSize = 13, .LineHeight = 21, .TextWrapping = TextWrapping.Wrap,
                .Margin = New Thickness(0, 10, 0, 0)
            }
            Desc.SetResourceReference(TextBlock.ForegroundProperty, "ColorBrush1")
            PanInfo.Children.Add(Desc)
        End If

        If Post.Versions IsNot Nothing AndAlso Post.Versions.Count > 0 Then
            PanInfo.Children.Add(CreateSubTitle("兼容版本"))
            Dim VersionPanel As New WrapPanel
            For Each Version As ModCmsBlueprint.BlueprintVersion In Post.Versions
                If Version.DisplayText <> "" Then VersionPanel.Children.Add(CreateChip(Version.DisplayText))
            Next
            PanInfo.Children.Add(VersionPanel)
        End If

        If Detail.Dependencies IsNot Nothing AndAlso Detail.Dependencies.Count > 0 Then
            PanInfo.Children.Add(CreateSubTitle("前置 / 联动模组"))
            Dim DepPanel As New WrapPanel
            For Each Dep As ModCmsBlueprint.BlueprintDependency In Detail.Dependencies
                Dim Tip As String = If(Dep.Identifier <> "", Dep.Identifier, Dep.Name)
                DepPanel.Children.Add(CreateChip(If(Dep.Name <> "", Dep.Name, Dep.Identifier), Tip, Accent:=True))
            Next
            PanInfo.Children.Add(DepPanel)
        End If
        If PanInfo.Children.Count = 0 Then
            PanInfo.Children.Add(New TextBlock With {.Text = "暂无更多信息", .FontSize = 12.5, .Opacity = 0.6})
        End If
        CardInfo.Visibility = Visibility.Visible
    End Sub

    Private Sub RenderFiles(Detail As ModCmsBlueprint.BlueprintDetail)
        PanFiles.Children.Clear()
        If Detail.Blueprints Is Nothing OrElse Detail.Blueprints.Count = 0 Then
            PanFiles.Children.Add(New TextBlock With {
                .Text = "这个发布没有提供可下载的蓝图附件。", .FontSize = 12.5, .Opacity = 0.6
            })
        Else
            For Each File As ModCmsBlueprint.BlueprintAttachment In Detail.Blueprints
                PanFiles.Children.Add(BuildAttachmentItem(Detail, File))
            Next
        End If
        CardFiles.Visibility = Visibility.Visible
    End Sub

    Private Function CreateSubTitle(Text As String) As TextBlock
        Dim Title As New TextBlock With {
            .Text = Text, .FontSize = 13.5, .FontWeight = FontWeights.Bold,
            .Margin = New Thickness(0, 16, 0, 6)
        }
        Title.SetResourceReference(TextBlock.ForegroundProperty, "ColorBrush1")
        Return Title
    End Function

    Private Function CreateChip(Text As String, Optional Tip As String = "", Optional Accent As Boolean = False) As Border
        Dim Chip As New Border With {
            .CornerRadius = New CornerRadius(4), .Padding = New Thickness(7, 2, 7, 2),
            .Margin = New Thickness(0, 0, 6, 6)
        }
        Chip.SetResourceReference(Border.BackgroundProperty, If(Accent, "ColorBrush6", "ColorBrush7"))
        Dim Lab As New TextBlock With {.Text = Text, .FontSize = 11.5, .TextWrapping = TextWrapping.Wrap}
        Lab.SetResourceReference(TextBlock.ForegroundProperty, If(Accent, "ColorBrush2", "ColorBrushGray3"))
        Chip.Child = Lab
        If Tip <> "" Then Chip.ToolTip = Tip
        Return Chip
    End Function

    Private Function BuildAttachmentItem(Detail As ModCmsBlueprint.BlueprintDetail,
                                         File As ModCmsBlueprint.BlueprintAttachment) As MyListItem
        Dim Ext As String = ModCmsBlueprint.NormalizeBlueprintExtension(File.Format)
        Dim DisplayName As String = If(File.Name = "", "蓝图 " & File.Id, File.Name)
        If Not DisplayName.EndsWith("." & Ext, StringComparison.OrdinalIgnoreCase) Then DisplayName &= "." & Ext

        Dim InfoParts As New List(Of String) From {$"Create 蓝图 ({Ext.ToUpperInvariant()})"}
        If File.SizeBytes > 0 Then InfoParts.Add(FormatFileSize(File.SizeBytes))
        If File.Downloads > 0 Then InfoParts.Add("下载 " & FormatCount(File.Downloads) & " 次")
        If File.BlockCount > 0 Then InfoParts.Add($"{File.BlockCount} 方块")
        If File.Dimensions.Count = 3 Then InfoParts.Add(FormatDimensions(File.Dimensions))
        If Not String.IsNullOrWhiteSpace(File.Notes) Then InfoParts.Add(File.Notes.ReplaceLineEndings(" ").Trim())
        If Not String.IsNullOrWhiteSpace(File.Warning) Then InfoParts.Add(File.Warning.Trim())
        Dim InfoText As String = String.Join(", ", InfoParts)

        Dim Item As New MyListItem With {
            .Type = MyListItem.CheckType.Clickable,
            .Height = 50,
            .Logo = PathImage & "Icons/Blueprint.png",
            .LogoScale = 1,
            .Title = DisplayName,
            .Info = InfoText,
            .Tag = File,
            .ToolTip = If(String.IsNullOrWhiteSpace(File.Notes), DisplayName & vbCrLf & InfoText,
                          DisplayName & vbCrLf & InfoText & vbCrLf & "点击下载蓝图")
        }
        Dim LogoCanvas As Canvas = TryCast(Item.PathLogo, Canvas)
        If LogoCanvas IsNot Nothing Then
            Dim LogoBrush As ImageBrush = TryCast(LogoCanvas.Background, ImageBrush)
            If LogoBrush IsNot Nothing Then
                LogoBrush.Stretch = Stretch.Uniform
                LogoBrush.AlignmentX = AlignmentX.Center
                LogoBrush.AlignmentY = AlignmentY.Center
            End If
        End If
        AddHandler Item.Click, Sub(sender, e) DownloadBlueprint(Detail, File)
        If File.PreviewUrl <> "" Then
            Dim BtnPreview As New MyIconButton With {
                .Width = 28, .Height = 28, .LogoScale = 0.82, .Logo = PreviewLogo, .ToolTip = "网页预览"
            }
            AddHandler BtnPreview.Click, Sub(sender, e) OpenWebsite(File.PreviewUrl)
            Item.Buttons = {BtnPreview}
        End If
        Return Item
    End Function

    Private Sub DownloadBlueprint(Detail As ModCmsBlueprint.BlueprintDetail, File As ModCmsBlueprint.BlueprintAttachment)
        Try
            If File Is Nothing Then Return
            If String.IsNullOrWhiteSpace(File.DownloadUrl) Then Throw New Exception("该附件没有提供下载地址")
            Dim Ext As String = ModCmsBlueprint.NormalizeBlueprintExtension(File.Format)
            Dim FileName As String = ModCmsBlueprint.BuildBlueprintFileName(File)
            If FileName = "" Then FileName = "blueprint-" & File.Id & "." & Ext

            Dim DefaultFolder As String
            If McInstanceSelected IsNot Nothing AndAlso Not String.IsNullOrWhiteSpace(McInstanceSelected.PathIndie) Then
                DefaultFolder = PathUtils.AddSlashSuffix(McInstanceSelected.PathIndie) & "schematics\"
            ElseIf Not String.IsNullOrWhiteSpace(McFolderSelected) Then
                DefaultFolder = PathUtils.AddSlashSuffix(McFolderSelected) & "schematics\"
            Else
                DefaultFolder = Paths.AppDataThenName & "Blueprints\"
            End If
            DirectoryUtils.Create(DefaultFolder)

            Dim Target As String = Dialogs.SaveFile("保存蓝图", FileName, DefaultFolder, {(Ext, "Create 蓝图文件")})
            If Target Is Nothing Then Return

            Dim Url As String = ModCmsBlueprint.BuildBlueprintDownloadUrl(File)
            Dim Checker As New FileChecker
            If File.SizeBytes > 0 Then
                Checker.ActualSize = File.SizeBytes
            Else
                Checker.MinSize = 16
            End If

            Dim Download As New LoaderDownload("下载蓝图", New List(Of NetFile) From {
                New NetFile({Url}, Target, Checker, SimulateBrowserHeaders:=True)
            }) With {.ProgressWeight = 6, .Block = True}
            Dim Loader As New LoaderCombo(Of Integer)("下载蓝图：" & PathUtils.GetFileNameWithoutExtension(Target) & " ",
                New List(Of LoaderBase) From {Download}) With {
                .OnStateChanged =
                Sub(MyLoader)
                    Select Case MyLoader.State
                        Case LoadState.Finished
                            Hint("蓝图已保存：" & Target, HintType.Green)
                        Case LoadState.Failed
                            Hint("下载蓝图失败：" & MyLoader.Error.GetDisplay(False), HintType.Red)
                        Case LoadState.Canceled
                            Hint("已取消下载蓝图", HintType.Blue)
                    End Select
                End Sub
            }
            Loader.Start(1)
            LoaderTaskbarAdd(Loader)
            FrmMain.BtnExtraDownload.ShowRefresh()
            FrmMain.BtnExtraDownload.Ribble()
        Catch ex As Exception
            Logger.Warn(ex, "下载蓝图失败")
            Hint("下载蓝图失败：" & ex.Message, HintType.Red)
        End Try
    End Sub

    Private Function FormatDimensions(Dims As IEnumerable(Of Integer)) As String
        If Dims Is Nothing Then Return "未知"
        Dim List_ As List(Of Integer) = Dims.ToList()
        If List_.Count <> 3 Then Return "未知"
        Return $"{List_(0)}×{List_(1)}×{List_(2)}"
    End Function

    Private Function FormatCount(Value As Long) As String
        If Value >= 100000000 Then Return (Value / 100000000.0).ToString("0.##") & " 亿"
        If Value >= 10000 Then Return Math.Floor(Value / 10000.0).ToString("0") & " 万"
        Return Value.ToString()
    End Function

    Private Function FormatFileSize(Bytes As Long) As String
        If Bytes < 1024 Then Return Bytes & " B"
        If Bytes < 1024 * 1024 Then Return (Bytes / 1024.0).ToString("0.#") & " KB"
        Return (Bytes / 1024.0 / 1024.0).ToString("0.##") & " MB"
    End Function

End Class
