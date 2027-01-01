Public Class PageDownloadBlueprintDetail
    Private Const PreviewLogo As String =
        "M12 4.5C7 4.5 2.73 7.61 1 12c1.73 4.39 6 7.5 11 7.5s9.27-3.11 11-7.5c-1.73-4.39-6-7.5-11-7.5zM12 17c-2.76 0-5-2.24-5-5s2.24-5 5-5 5 2.24 5 5-2.24 5-5 5zm0-8c-1.66 0-3 1.34-3 3s1.34 3 3 3 3-1.34 3-3-1.34-3-3-3z"

    Private CurrentSummary As BlueprintSummary
    Private HeaderItem As MyResourceItem
    Private ReadOnly DetailLoader As New LoaderTask(Of Integer, BlueprintDetail)("获取蓝图详情",
        Sub(Task)
            Dim Id = Task.Input
            Try
                Dim Detail = FetchDetail(Id, Task.IsForceRestarting)
                If Task.IsCanceled Then Return
                Task.Output = Detail
            Catch ex As Exception When Not ex.IsCanceled
                Throw New IOException(ModCmsBlueprint.FormatError(ex), ex)
            End Try
        End Sub)

    Private Sub LoadPage() Handles Me.Loaded
        Dim Post = TryCast(FrmMain.PageCurrent.Additional, BlueprintSummary)
        If Post Is Nothing OrElse Post.Id <= 0 Then Return
        If CurrentSummary Is Nothing Then
            RenderHeader(Post)
            PageLoaderInit(Load, PanLoad, PanMain, CardIntro, DetailLoader, AddressOf RenderDetail, Function() CurrentSummary.Id)
        ElseIf CurrentSummary.Id <> Post.Id Then
            RenderHeader(Post)
            PageLoaderRestart(Post.Id, IsForceRestart:=False)
        Else
            HeaderItem.IsFavorite = ModFavorite.IsBlueprintFavorite(CurrentSummary)
            If DetailLoader.State = LoadState.Failed OrElse DetailLoader.State = LoadState.Canceled Then
                PageLoaderRestart(Post.Id)
            End If
        End If
    End Sub

    Private Sub RenderDetail()
        Dim Detail = DetailLoader.Output
        If Detail Is Nothing OrElse Detail.Summary.Id <> CurrentSummary.Id Then Return
        RenderHeader(Detail.Summary)
        RenderInfo(Detail)
        PanFiles.Children.Clear()
        For Each File In Detail.Blueprints
            Dim Item = BuildAttachmentItem(File)
            AddHandler Item.Click, Sub() DownloadBlueprint(File, Nothing, Nothing)
            PanFiles.Children.Add(Item)
        Next
        If Not Detail.Blueprints.Any Then
            PanFiles.Children.Add(New TextBlock With {.Text = "这个发布没有提供可下载的蓝图附件。", .Opacity = 0.6, .Margin = New Thickness(12)})
        End If
        PanBack.ScrollToHome()
    End Sub

    Private Sub RenderHeader(Post As BlueprintSummary)
        CurrentSummary = Post
        If HeaderItem IsNot Nothing Then PanIntro.Children.Remove(HeaderItem)
        HeaderItem = PageDownloadBlueprint.BuildItem(Post)
        HeaderItem.CanInteraction = False
        HeaderItem.Margin = New Thickness(-8.5, -8.5, 0, 6.5)
        HeaderItem.LabVersion.MaxWidth = HeaderItem.LabVersion.Width
        HeaderItem.LabVersion.Width = Double.NaN
        HeaderItem.LabVersion.Margin = New Thickness(4, 0, 30, 0)
        If Post.CoverUrl <> "" Then
            HeaderItem.LogoBorder.IsHitTestVisible = True
            HeaderItem.LogoBorder.Cursor = Cursors.Hand
            HeaderItem.LogoBorder.ToolTip = "点击查看大图"
            AddHandler HeaderItem.LogoBorder.MouseLeftButtonUp,
                Sub(sender, e)
                    e.Handled = True
                    Try
                        Dim Win As New WindowImagePreview(Post.CoverUrl)
                        Win.ShowDialog()
                    Catch ex As Exception
                        Logger.Error(ex, "打开蓝图封面预览失败", LogBehavior.Toast)
                    End Try
                End Sub
        End If
        PanIntro.Children.Insert(0, HeaderItem)
        BtnIntroWeb.Visibility = (Post.Url <> "").ToVisibility
    End Sub

    Private Sub OpenSite() Handles BtnIntroWeb.Click
        OpenWebsite(CurrentSummary.Url)
    End Sub

    Private Sub CopyName() Handles BtnIntroCopy.Click
        ClipboardSet(HeaderItem.Title)
    End Sub

    Private Sub RefreshDetail() Handles BtnRefresh.Click
        PageLoaderRestart()
    End Sub

    Private Sub RenderInfo(Detail As BlueprintDetail)
        PanInfo.Children.Clear()
        Dim Post = Detail.Summary
        Dim Info As New List(Of String) From {"作者：" & If(Post.Author = "", "未知", Post.Author)}
        If Post.CreatedAt <> Date.MinValue Then Info.Add("发布于 " & Post.CreatedAt.ToString("yyyy-MM-dd HH:mm"))
        If Post.Dimensions.Count = 3 Then Info.Add("尺寸 " & String.Join("×", Post.Dimensions))
        If Post.Stress > 0 Then Info.Add($"应力 {Post.Stress}")
        If Post.Delay > 0 Then Info.Add($"间隔 {Post.Delay} tick")
        PanInfo.Children.Add(New TextBlock With {.Text = Info.Join(" · "), .TextWrapping = TextWrapping.Wrap, .Opacity = 0.7})
        Dim Description = Detail.GetDescriptionText()
        If Description <> "" Then
            PanInfo.Children.Add(New TextBlock With {.Text = Description, .LineHeight = 21, .TextWrapping = TextWrapping.Wrap,
                                                      .Margin = New Thickness(0, 10, 0, 0)})
        End If
        AddInfoGroup("兼容版本", Post.Versions.Select(Function(v) v.DisplayText))
        AddInfoGroup("前置 / 联动模组", Detail.Dependencies.Select(Function(d) If(d.Name = "", d.Identifier, d.Name)),
                     Detail.Dependencies.Select(Function(d) d.Identifier).ToArray())
    End Sub

    Private Sub AddInfoGroup(Title As String, Values As IEnumerable(Of String), Optional Tips As String() = Nothing)
        If Not Values.Any() Then Return
        PanInfo.Children.Add(New TextBlock With {.Text = Title, .FontWeight = FontWeights.Bold, .Margin = New Thickness(0, 16, 0, 6)})
        Dim Group As New WrapPanel
        For Each Value In Values
            Dim Chip As New Border With {.CornerRadius = New CornerRadius(4), .Padding = New Thickness(7, 2, 7, 2),
                .Margin = New Thickness(0, 0, 6, 6), .Child = New TextBlock With {.Text = Value, .FontSize = 12, .TextWrapping = TextWrapping.Wrap}}
            Chip.SetResourceReference(Border.BackgroundProperty, "ColorBrush7")
            If Tips IsNot Nothing Then Chip.ToolTip = Tips(Group.Children.Count)
            Group.Children.Add(Chip)
        Next
        PanInfo.Children.Add(Group)
    End Sub

    Private Shared Function BuildAttachmentItem(File As BlueprintAttachment) As MyListItem
        Dim Parts As New List(Of String) From {"Create 蓝图"}
        If File.SizeBytes > 0 Then Parts.Add(StringUtils.FormatByteSize(File.SizeBytes))
        If File.Downloads > 0 Then Parts.Add($"下载 {File.Downloads} 次")
        If File.BlockCount > 0 Then Parts.Add($"{File.BlockCount} 方块")
        If File.Dimensions.Count = 3 Then Parts.Add(String.Join("×", File.Dimensions))
        If File.Notes <> "" Then Parts.Add(File.Notes.ReplaceLineEndings(" ").Trim())
        If File.Warning <> "" Then Parts.Add(File.Warning)
        Dim Item As New MyListItem With {
            .Type = MyListItem.CheckType.Clickable, .Height = 50, .Logo = PathImage & "Icons/Blueprint.png",
            .Title = BuildBlueprintFileName(File), .Info = Parts.Join(", "), .Tag = File}
        Item.ToolTip = Item.Title & vbCrLf & Item.Info
        Dim Brush = TryCast(TryCast(Item.PathLogo, Canvas)?.Background, ImageBrush)
        If Brush IsNot Nothing Then Brush.Stretch = Stretch.Uniform
        If File.PreviewUrl <> "" Then
            Dim BtnPreview As New MyIconButton With {
                .Width = 28, .Height = 28, .LogoScale = 0.82, .Logo = PreviewLogo, .ToolTip = "网页预览"}
            AddHandler BtnPreview.Click, Sub() OpenWebsite(File.PreviewUrl)
            Item.Buttons = {BtnPreview}
        End If
        Return Item
    End Function

    Friend Shared Function ChooseAttachment(Detail As BlueprintDetail) As BlueprintAttachment
        Dim Files = Detail.Blueprints.Where(Function(f) f.DownloadUrl <> "").ToList()
        If Files.Count = 0 Then
            Hint("这个发布没有可下载的蓝图文件。", HintType.Red)
            Return Nothing
        End If
        If Files.Count = 1 AndAlso Files(0).Warning = "" Then Return Files(0)
        Dim Options = Files.Select(Function(f) BuildAttachmentItem(f)).ToList()
        Options(0).Type = MyListItem.CheckType.RadioBox
        Options(0).Checked = True
        Dim Choice = MyMsgBoxSelect(Options, "选择蓝图文件：" & Detail.Summary.Title, "确认", "取消")
        Return If(Choice.HasValue, Files(Choice.Value), Nothing)
    End Function

    Friend Shared Function DownloadBlueprint(File As BlueprintAttachment, Instance As McInstance, Folder As String) As LoaderBase
        Try
            PageResource.CheckTarget(Instance, Folder)
            Dim Ext = NormalizeBlueprintExtension(File.Format)
            Dim FileName = BuildBlueprintFileName(File)
            If FileName.IndexOfAny(IO.Path.GetInvalidFileNameChars()) >= 0 Then Throw New IOException("无效的蓝图文件名")
            Dim Target As String
            Dim Original As String = Nothing
            If Instance Is Nothing Then
                Dim Base = If(McInstanceSelected?.PathIndie, McFolderSelected)
                Dim DefaultFolder = If(String.IsNullOrWhiteSpace(Base), Paths.AppDataThenName & "Blueprints\", PathUtils.AddSlashSuffix(Base) & "schematics\")
                DirectoryUtils.Create(DefaultFolder)
                Target = Dialogs.SaveFile("保存蓝图", FileName, DefaultFolder, {(Ext, "Create 蓝图文件")})
                If Target Is Nothing Then Return Nothing
                If FileUtils.Exists(Target) Then Original = Target
            Else
                Dim Directory = PathUtils.AddSlashSuffix(Folder) & "schematics\"
                Target = Directory & FileName
                If Not PathUtils.IsParentOf(Directory, Target) Then Throw New IOException("无效的蓝图文件名")
                If FileUtils.Exists(Target) Then
                    If MyMsgBox($"已存在同名文件，是否覆盖？{vbCrLf}{FileName}", "覆盖确认", "覆盖", "取消") <> 1 Then Return Nothing
                    Original = Target
                End If
                DirectoryUtils.Create(Directory)
            End If
            Dim Checker As New FileChecker
            If File.SizeBytes > 0 Then
                Checker.ActualSize = File.SizeBytes
            Else
                Checker.MinSize = 16
            End If
            Dim Temp = Path.Combine(PathUtils.RemoveLastPart(Target), Guid.NewGuid().ToString("N") & ".tmp")
            Dim Moves As New List(Of ResourceTransfer) From {New ResourceTransfer With {
                .Destination = Target, .Original = Original,
                .Download = New NetFile({BuildBlueprintDownloadUrl(File)}, Temp, Checker, SimulateBrowserHeaders:=True)}}
            Dim Loader As New LoaderCombo(Of Integer)("蓝图下载：" & PathUtils.GetFileNameWithoutExtension(Target) & " ",
                PageResource.TransferSteps(Moves, Instance, Folder))
            AddHandler Loader.OnStateChangedUi,
                Async Sub(l, State, OldState)
                    If State < LoadState.Finished Then Return
                    If State = LoadState.Finished Then
                        Hint(If(Instance Is Nothing, "蓝图已保存：" & Target, $"蓝图已安装到 {Instance.Name} 的 schematics 文件夹！"), HintType.Green)
                    Else
                        Await Task.Run(Sub() ResourceTransfer.Cleanup(Moves))
                        LoaderStateChangedHintOnly(l)
                    End If
                End Sub
            Loader.Start(1)
            LoaderTaskbarAdd(Loader)
            FrmMain.BtnExtraDownload.ShowRefresh()
            FrmMain.BtnExtraDownload.Ribble()
            Return Loader
        Catch ex As Exception
            Logger.Error(ex, "下载蓝图失败", LogBehavior.Toast)
            Return Nothing
        End Try
    End Function
End Class
