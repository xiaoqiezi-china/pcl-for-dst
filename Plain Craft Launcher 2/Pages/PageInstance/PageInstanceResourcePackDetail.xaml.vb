Imports System.IO
Imports System.Text
Imports System.Threading
Imports System.Windows.Threading

''' <summary>
''' 版本设置 - 资源包独立管理页。
''' 从资源包列表右键进入，左侧在“材质”和“语言”两个标签间切换；
''' 材质支持缩略图、全图预览与导出，语言支持查看翻译键值并导出。
''' </summary>
Public Class PageInstanceResourcePackDetail
    Implements IRefreshable

    ''' <summary>右键进入前设置的资源包路径。</summary>
    Public Shared TargetPackPath As String = ""
    ''' <summary>列表里显示的名字，避免压缩包与停用后缀直接露在看板上。</summary>
    Public Shared TargetPackName As String = ""
    Public Shared TargetPackActive As Boolean = False
    Public Shared TargetPackIsFolder As Boolean = False

    Private Const RenderPageSize As Integer = 80
    Private Const LanguageViewerLimit As Integer = 220

    Private Const GlobeLogo As String =
        "M512 64 A448 448 0 1 0 512 960 A448 448 0 1 0 512 64 Z " &
        "M512 142 C566 142 618 206 642 334 H382 C406 206 458 142 512 142 Z " &
        "M358 142 C343 164 328 202 316 270 H180 C226 210 288 166 358 142 Z " &
        "M666 142 C736 166 798 210 844 270 H708 C696 202 681 164 666 142 Z " &
        "M148 344 H310 C304 392 302 434 302 480 C302 509 303 535 306 560 H144 C134 520 128 478 128 434 C128 402 135 372 148 344 Z " &
        "M382 344 H642 C648 381 652 422 652 461 C652 509 646 550 637 586 H387 C378 550 372 509 372 461 C372 422 376 381 382 344 Z " &
        "M714 344 H876 C889 372 896 402 896 434 C896 478 890 520 880 560 H738 C741 535 742 509 742 480 C742 434 740 392 734 344 Z " &
        "M180 634 H316 C328 702 343 740 358 762 C288 738 226 694 180 634 Z " &
        "M382 634 H642 C618 762 566 826 512 826 C458 826 406 762 382 634 Z " &
        "M666 634 H844 C798 694 736 738 666 762 C681 740 696 702 708 634 Z"

    Private Section As Integer = 0
    Private Snapshot As ModResourcePackContent.PackSnapshot = Nothing
    Private LastRefreshToken As Integer = 0
    Private ThumbnailLoadVersion As Integer = 0
    Private ReadOnly ThumbnailLoadGate As New SemaphoreSlim(1, 1)
    Private ViewingLangToken As Integer = 0
    Private UiReady As Boolean = False
    Private IsBuildingFilters As Boolean = False
    Private TextureLimit As Integer = RenderPageSize
    Private LanguageLimit As Integer = RenderPageSize

    Private TextureSearchTimer As DispatcherTimer
    Private LanguageSearchTimer As DispatcherTimer
    Private ViewerSearchTimer As DispatcherTimer

    Private TextureThumbnailJobs As New List(Of TextureThumbnailJob)
    Private ViewingLanguage As ModResourcePackContent.PackAsset = Nothing
    Private ViewingLanguageEntries As New List(Of ModResourcePackContent.TranslationEntry)

    Private Class TextureThumbnailJob
        Public Asset As ModResourcePackContent.PackAsset
        Public Row As MyListItem
        Public CachePath As String
    End Class

#Region "生命周期"

    Private Sub PageInstanceResourcePackDetail_Loaded(sender As Object, e As RoutedEventArgs) Handles Me.Loaded
        If Not UiReady Then
            UiReady = True
            BtnLangViewerClose.Logo = Logo.IconButtonCross
            TextureSearchTimer = New DispatcherTimer With {.Interval = TimeSpan.FromMilliseconds(160)}
            LanguageSearchTimer = New DispatcherTimer With {.Interval = TimeSpan.FromMilliseconds(160)}
            ViewerSearchTimer = New DispatcherTimer With {.Interval = TimeSpan.FromMilliseconds(150)}
            AddHandler TextureSearchTimer.Tick,
                Sub()
                    TextureSearchTimer.Stop()
                    TextureLimit = RenderPageSize
                    ApplyTextureFilter()
                End Sub
            AddHandler LanguageSearchTimer.Tick,
                Sub()
                    LanguageSearchTimer.Stop()
                    LanguageLimit = RenderPageSize
                    ApplyLanguageFilter()
                End Sub
            AddHandler ViewerSearchTimer.Tick,
                Sub()
                    ViewerSearchTimer.Stop()
                    RenderLanguageEntries()
                End Sub
        End If
        RefreshContent()
    End Sub

    Private Sub PageInstanceResourcePackDetail_Unloaded(sender As Object, e As RoutedEventArgs) Handles Me.Unloaded
        LastRefreshToken += 1
        ThumbnailLoadVersion += 1
        ViewingLangToken += 1
        TextureSearchTimer?.Stop()
        LanguageSearchTimer?.Stop()
        ViewerSearchTimer?.Stop()
        If PanLangViewer IsNot Nothing Then PanLangViewer.Visibility = Visibility.Collapsed
    End Sub

    ''' <summary>切换左侧标签对应的内容。</summary>
    Public Sub SetSection(Id As Integer)
        If Id < 0 OrElse Id > 1 Then Return
        Section = Id
        If PanTexture Is Nothing Then Return
        Dim ShowTexture As Boolean = Id = 0
        PanTexture.Visibility = If(ShowTexture, Visibility.Visible, Visibility.Collapsed)
        PanLanguage.Visibility = If(ShowTexture, Visibility.Collapsed, Visibility.Visible)
        RestoreVisibility(PanTexture)
        RestoreVisibility(PanLanguage)
        If ShowTexture Then PanTexture.ScrollToHome() Else PanLanguage.ScrollToHome()
    End Sub

    ''' <summary>侧栏刷新与页面重新进入时重扫资源包。</summary>
    Public Sub Refresh() Implements IRefreshable.Refresh
        RefreshContent()
    End Sub

    ''' <summary>重新扫描当前资源包并在后台解析材质、语言和图标。</summary>
    Public Sub RefreshContent()
        If PanRoot Is Nothing Then Return
        CloseLanguageViewer()
        LastRefreshToken += 1
        ThumbnailLoadVersion += 1
        Dim Token As Integer = LastRefreshToken
        Dim PackPath As String = TargetPackPath

        Snapshot = Nothing
        PanTextureList.Children.Clear()
        PanLanguageList.Children.Clear()
        LabPackName.Text = If(TargetPackName <> "", TargetPackName, ModResourcePackContent.GetPackDisplayName(PackPath))
        LabPackDesc.Text = "正在读取资源包……"
        LabPackMeta.Text = ""
        LabPackPath.Text = PackPath
        ImgPackIcon.Source = "pack://application:,,,/images/Icons/NoIcon.png"
        PanTextureList.Children.Add(StatusLine("正在解析资源包里的材质……"))
        PanLanguageList.Children.Add(StatusLine("正在解析资源包里的语言文件……"))
        LabTextureSummary.Text = "正在扫描……"
        LabLanguageSummary.Text = "正在扫描……"
        BtnTextureMore.Visibility = Visibility.Collapsed
        BtnLanguageMore.Visibility = Visibility.Collapsed

        RunInThread(
        Sub()
            Dim Result As ModResourcePackContent.PackSnapshot = ModResourcePackContent.InspectPack(PackPath)
            Dim IconPath As String = ""
            If Result.Exists Then
                Dim Item As New ModPackFolder.PackFolderItem With {
                    .PackPath = PackPath, .IsFolder = Result.IsFolder, .DisplayName = Result.PackName
                }
                Dim IconBytes As Byte() = ModPackInfo.ReadPackIconBytes(Item)
                If IconBytes IsNot Nothing AndAlso IconBytes.Length > 0 Then
                    IconPath = MyLocalModItem.CacheIcon(PackPath & "|" & Result.SourceVersion, IconBytes)
                End If
            End If
            RunInUi(
            Sub()
                If Token <> LastRefreshToken Then Return
                ApplySnapshot(Result, IconPath)
            End Sub)
        End Sub)
    End Sub

#End Region

#Region "顶部信息"

    Private Sub ApplySnapshot(Result As ModResourcePackContent.PackSnapshot, IconPath As String)
        Snapshot = Result
        LabPackName.Text = If(TargetPackName <> "",
                              TargetPackName,
                              If(Result.PackName <> "", Result.PackName, ModResourcePackContent.GetPackDisplayName(TargetPackPath)))
        LabPackPath.Text = TargetPackPath
        If IconPath <> "" Then ImgPackIcon.Source = IconPath Else ImgPackIcon.Source = "pack://application:,,,/images/Icons/NoIcon.png"

        If Not Result.Exists Then
            LabPackDesc.Text = If(Result.ErrorMessage <> "", Result.ErrorMessage, "资源包不存在")
            LabPackMeta.Text = "无法读取材质与语言内容"
            PopulateNamespaceCombo(ComboTextureNamespace, New List(Of ModResourcePackContent.PackAsset))
            PopulateNamespaceCombo(ComboLanguageNamespace, New List(Of ModResourcePackContent.PackAsset))
            PanTextureList.Children.Clear()
            PanLanguageList.Children.Clear()
            PanTextureList.Children.Add(StatusLine("资源包不可用：" & LabPackDesc.Text))
            PanLanguageList.Children.Add(StatusLine("资源包不可用：" & LabPackDesc.Text))
            LabTextureSummary.Text = "没有可显示的材质"
            LabLanguageSummary.Text = "没有可显示的语言文件"
            Return
        End If

        LabPackDesc.Text = If(Result.Description <> "", CleanMinecraftText(Result.Description), "这个资源包没有填写说明文字")
        Dim StateText As String = If(Result.IsFolder, "文件夹资源包", If(TargetPackActive, "已启用", "未启用"))
        Dim FormatText As String
        If Result.FormatText <> "" Then
            FormatText = $"资源包格式 {Result.FormatText}"
        ElseIf Result.Format > 0 Then
            FormatText = $"资源包格式 {Result.Format}"
        Else
            FormatText = "未标注资源包格式"
        End If
        LabPackMeta.Text = $"{StateText} · {FormatText} · {Result.Textures.Count} 项材质 · {Result.Languages.Count} 份语言"

        PopulateNamespaceCombo(ComboTextureNamespace, Result.Textures)
        PopulateNamespaceCombo(ComboLanguageNamespace, Result.Languages)
        TextureLimit = RenderPageSize
        LanguageLimit = RenderPageSize
        ApplyTextureFilter()
        ApplyLanguageFilter()
    End Sub

    Private Sub PopulateNamespaceCombo(Combo As MyComboBox, Assets As List(Of ModResourcePackContent.PackAsset))
        Dim Previous As String = GetSelectedComboTag(Combo)
        Dim Counts As New Dictionary(Of String, Integer)(StringComparer.OrdinalIgnoreCase)
        For Each Asset In Assets
            If Asset.Namespace = "" Then Continue For
            Dim Count As Integer = 0
            Counts.TryGetValue(Asset.Namespace, Count)
            Counts(Asset.Namespace) = Count + 1
        Next
        Dim Namespaces As New List(Of String)(Counts.Keys)
        Namespaces.Sort(StringComparer.OrdinalIgnoreCase)

        IsBuildingFilters = True
        Try
            Combo.Items.Clear()
            Combo.Items.Add(New MyComboBoxItem With {.Content = "全部命名空间", .Tag = ""})
            Dim SelectedIndex As Integer = 0
            For i = 0 To Namespaces.Count - 1
                Dim Ns As String = Namespaces(i)
                Combo.Items.Add(New MyComboBoxItem With {
                    .Content = $"{Ns}（{Counts(Ns)}）",
                    .Tag = Ns
                })
                If String.Equals(Ns, Previous, StringComparison.OrdinalIgnoreCase) Then SelectedIndex = i + 1
            Next
            Combo.SelectedIndex = SelectedIndex
        Finally
            IsBuildingFilters = False
        End Try
    End Sub

    Private Shared Function GetSelectedComboTag(Combo As MyComboBox) As String
        If Combo Is Nothing Then Return ""
        Dim Item = TryCast(Combo.SelectedItem, MyComboBoxItem)
        If Item Is Nothing OrElse Item.Tag Is Nothing Then Return ""
        Return Item.Tag.ToString()
    End Function

    Private Sub BtnBack_Click(sender As Object, e As EventArgs) Handles BtnBack.Click
        FrmMain.PageBack()
    End Sub

    Private Sub BtnOpenFolder_Click(sender As Object, e As EventArgs) Handles BtnOpenFolder.Click
        If TargetPackPath = "" Then Return
        Try
            Dim OpenPath As String = TargetPackPath
            If Not TargetPackIsFolder AndAlso (Snapshot Is Nothing OrElse Not Snapshot.IsFolder) Then
                OpenPath = Path.GetDirectoryName(TargetPackPath)
            End If
            If String.IsNullOrWhiteSpace(OpenPath) Then Return
            If Directory.Exists(TargetPackPath) Then
                OpenExplorer(TargetPackPath)
            ElseIf Directory.Exists(OpenPath) Then
                OpenExplorer(OpenPath)
            End If
        Catch ex As Exception
            Logger.Error(ex, "打开资源包所在文件夹失败", LogBehavior.Alert)
        End Try
    End Sub

    Private Sub BtnRefresh_Click(sender As Object, e As EventArgs) Handles BtnRefresh.Click
        RefreshContent()
    End Sub

#End Region

#Region "材质列表"

    Private Sub SearchTexture_TextChanged(sender As Object, e As EventArgs) Handles SearchTexture.TextChanged
        If TextureSearchTimer Is Nothing Then Return
        TextureSearchTimer.Stop()
        TextureSearchTimer.Start()
    End Sub

    Private Sub ComboTextureNamespace_SelectionChanged(sender As Object, e As SelectionChangedEventArgs) Handles ComboTextureNamespace.SelectionChanged
        If IsBuildingFilters OrElse Not IsLoaded Then Return
        TextureLimit = RenderPageSize
        ApplyTextureFilter()
    End Sub

    Private Sub BtnTextureMore_Click(sender As Object, e As EventArgs) Handles BtnTextureMore.Click
        TextureLimit += RenderPageSize
        ApplyTextureFilter()
    End Sub

    Private Sub ApplyTextureFilter()
        If PanTextureList Is Nothing OrElse Snapshot Is Nothing Then Return
        ThumbnailLoadVersion += 1
        Dim LoadVersion As Integer = ThumbnailLoadVersion
        TextureThumbnailJobs.Clear()
        PanTextureList.Children.Clear()
        If Not Snapshot.Exists Then
            LabTextureSummary.Text = "没有可显示的材质"
            BtnTextureMore.Visibility = Visibility.Collapsed
            Return
        End If

        Dim Keyword As String = SearchTexture.Text.Trim()
        Dim SelectedNs As String = GetSelectedComboTag(ComboTextureNamespace)
        Dim Filtered As New List(Of ModResourcePackContent.PackAsset)
        For Each Asset In Snapshot.Textures
            If SelectedNs <> "" AndAlso Not String.Equals(Asset.Namespace, SelectedNs, StringComparison.OrdinalIgnoreCase) Then Continue For
            If Keyword <> "" AndAlso
               Asset.RelativePath.IndexOf(Keyword, StringComparison.OrdinalIgnoreCase) < 0 AndAlso
               Asset.Namespace.IndexOf(Keyword, StringComparison.OrdinalIgnoreCase) < 0 Then Continue For
            Filtered.Add(Asset)
        Next

        Dim Shown As Integer = Math.Min(TextureLimit, Filtered.Count)
        If Filtered.Count = 0 Then
            LabTextureSummary.Text = If(Snapshot.Textures.Count = 0,
                                        "这个资源包里没有找到材质图片",
                                        $"没有符合筛选条件的材质（资源包共 {Snapshot.Textures.Count} 项）")
            PanTextureList.Children.Add(StatusLine(If(Snapshot.Textures.Count = 0,
                                                      "材质通常位于 assets/<命名空间>/textures/ 或旧版 textures/ 目录。",
                                                      "可以清空搜索词或切换命名空间筛选。")))
            BtnTextureMore.Visibility = Visibility.Collapsed
            Return
        End If

        For i = 0 To Shown - 1
            Dim Row As MyListItem = BuildTextureRow(Filtered(i))
            PanTextureList.Children.Add(Row)
        Next

        Dim FilteredByTag As Boolean = Keyword <> "" OrElse SelectedNs <> ""
        LabTextureSummary.Text = If(FilteredByTag,
            $"筛选出 {Filtered.Count} 项材质，已显示 {Shown} 项（资源包共 {Snapshot.Textures.Count} 项）",
            $"共 {Filtered.Count} 项材质，已显示 {Shown} 项")
        If Filtered.Count > Shown Then
            BtnTextureMore.Visibility = Visibility.Visible
            BtnTextureMore.Text = $"显示更多（剩余 {Filtered.Count - Shown}）"
        Else
            BtnTextureMore.Visibility = Visibility.Collapsed
        End If

        If TextureThumbnailJobs.Count > 0 Then StartTextureThumbnailLoader(LoadVersion)
    End Sub

    Private Function BuildTextureRow(Asset As ModResourcePackContent.PackAsset) As MyListItem
        Dim SizeText As String = StringUtils.FormatByteSize(Asset.SizeBytes)
        Dim DimText As String = If(Asset.Width > 0 AndAlso Asset.Height > 0,
                                   $"{Asset.Width}×{Asset.Height}", "尺寸未知")
        Dim InfoText As String = $"{Asset.Namespace} · {DimText} · {SizeText}"
        Dim Row As New MyListItem With {
            .Height = 52,
            .Title = Asset.RelativePath,
            .Info = InfoText,
            .FontSize = 13.5,
            .MinPaddingRight = 8,
            .LogoScale = 0.92,
            .Tag = Asset,
            .ToolTip = $"{Asset.Namespace}/{Asset.EntryName}"
        }

        Dim PreviewPath As String = GetReadyThumbnailPath(Asset)
        If PreviewPath <> "" Then
            Row.Logo = PreviewPath
        ElseIf Not Asset.CanThumbnail Then
            Row.Logo = Logo.IconButtonInfo
        End If
        If PreviewPath = "" AndAlso Asset.CanThumbnail Then
            TextureThumbnailJobs.Add(New TextureThumbnailJob With {
                .Asset = Asset,
                .Row = Row,
                .CachePath = GetThumbnailCachePath(Asset)
            })
        End If

        Dim BtnPreview As New MyIconButton With {
            .Logo = Logo.IconButtonInfo, .Width = 26, .Height = 26, .LogoScale = 0.78,
            .ToolTip = If(Asset.CanPreview, "预览全图", "此格式不支持内置预览")
        }
        Dim BtnSave As New MyIconButton With {
            .Logo = Logo.IconButtonSave, .Width = 26, .Height = 26, .LogoScale = 0.78,
            .ToolTip = "导出材质"
        }
        AddHandler BtnPreview.Click, Sub() PreviewTexture(Asset)
        AddHandler BtnSave.Click, Sub() ExportAsset(Asset)
        Row.Buttons = {BtnPreview, BtnSave}

        AttachRowLeftClick(Row, Sub() PreviewTexture(Asset), BtnPreview, BtnSave)
        Return Row
    End Function

    ''' <summary>
    ''' MyListItem 自身的 Click 依赖 IsMouseDirectlyOver，在动态生成的材质行里会被子元素干扰。
    ''' 这里直接监听路由左键抬起（包括已处理事件），并排除右侧图标按钮的点击。
    ''' </summary>
    Private Shared Sub AttachRowLeftClick(Row As MyListItem, OnClick As Action,
                                          ParamArray ActionButtons As MyIconButton())
        Row.AddHandler(
            UIElement.PreviewMouseLeftButtonUpEvent,
            New MouseButtonEventHandler(
                Sub(sender As Object, e As MouseButtonEventArgs)
                    If e.ChangedButton <> MouseButton.Left Then Return
                    For Each Btn In ActionButtons
                        If Btn IsNot Nothing AndAlso Btn.IsMouseOver Then Return
                    Next
                    OnClick()
                End Sub),
            True)
    End Sub

    Private Sub StartTextureThumbnailLoader(LoadVersion As Integer)
        Dim Jobs As New List(Of TextureThumbnailJob)(TextureThumbnailJobs)
        Dim RequestToken As Integer = LastRefreshToken
        Dim PackPath As String = TargetPackPath
        RunInThread(
        Sub()
            ThumbnailLoadGate.Wait()
            Try
                If LoadVersion <> ThumbnailLoadVersion OrElse RequestToken <> LastRefreshToken Then Return
                Using Session As ModResourcePackContent.PackAssetSession = ModResourcePackContent.PackAssetSession.Open(PackPath)
                    For Each Job In Jobs
                        If LoadVersion <> ThumbnailLoadVersion OrElse RequestToken <> LastRefreshToken Then Return
                        Try
                            PrepareThumbnailCache(Session, Job.Asset, Job.CachePath)
                        Catch ex As Exception
                            '单张缩略图失败时保留占位，不影响列表继续加载
                            Continue For
                        End Try
                        Dim Row As MyListItem = Job.Row
                        Dim Path As String = Job.CachePath
                        RunInUi(
                        Sub()
                            If LoadVersion <> ThumbnailLoadVersion OrElse RequestToken <> LastRefreshToken Then Return
                            If Row.Parent Is Nothing Then Return
                            Try
                                If File.Exists(Path) Then Row.Logo = Path
                            Catch ex As Exception
                                '图片损坏时静默保留占位
                            End Try
                        End Sub)
                    Next
                End Using
            Finally
                ThumbnailLoadGate.Release()
            End Try
        End Sub)
    End Sub

    Private Sub PrepareThumbnailCache(Session As ModResourcePackContent.PackAssetSession,
                                      Asset As ModResourcePackContent.PackAsset, CachePath As String)
        If File.Exists(CachePath) AndAlso New FileInfo(CachePath).Length > 0 Then Return
        Dim DiskPath As String = Session.GetFolderDiskPath(Asset.EntryName)
        If DiskPath <> "" Then
            Directory.CreateDirectory(Path.GetDirectoryName(CachePath))
            File.Copy(DiskPath, CachePath, True)
            Return
        End If
        Dim Bytes As Byte() = Session.ReadBytes(Asset.EntryName)
        If Bytes Is Nothing OrElse Bytes.Length = 0 Then Return
        Directory.CreateDirectory(Path.GetDirectoryName(CachePath))
        WriteCacheFileAtomic(CachePath, Bytes)
    End Sub

    Private Sub WriteCacheFileAtomic(Target As String, Bytes As Byte())
        Dim Temp As String = Target & "." & Guid.NewGuid().ToString("N") & ".tmp"
        Try
            File.WriteAllBytes(Temp, Bytes)
            If File.Exists(Target) Then
                File.Replace(Temp, Target, Nothing, True)
            Else
                File.Move(Temp, Target)
            End If
        Finally
            Try
                If File.Exists(Temp) Then File.Delete(Temp)
            Catch
            End Try
        End Try
    End Sub

    Private Function GetReadyThumbnailPath(Asset As ModResourcePackContent.PackAsset) As String
        If Not Asset.CanThumbnail Then Return ""
        Dim CachePath As String = GetThumbnailCachePath(Asset)
        If File.Exists(CachePath) AndAlso New FileInfo(CachePath).Length > 0 Then Return CachePath
        If Asset.Extension = "jpeg" Then Return ""
        Dim DiskPath As String = ModResourcePackContent.GetAssetDiskPath(TargetPackPath, Asset.EntryName)
        If DiskPath <> "" AndAlso File.Exists(DiskPath) Then Return DiskPath
        Return ""
    End Function

    Private Function GetThumbnailCachePath(Asset As ModResourcePackContent.PackAsset) As String
        Dim Version As String = If(Snapshot Is Nothing, "", Snapshot.SourceVersion)
        Dim Key As String = TargetPackPath & "|" & Version & "|" & Asset.EntryName
        Dim Ext As String = If(Asset.Extension = "", "png", Asset.Extension)
        If Ext = "jpeg" Then Ext = "jpg"
        Dim Name As String = Key.GetStableHashCode().ConvertRadix(36) & "." & Ext
        Return PathTemp & "ResourcePackThumbs\" & Name
    End Function

    Private Function GetOriginalCachePath(Asset As ModResourcePackContent.PackAsset) As String
        Dim Version As String = If(Snapshot Is Nothing, "", Snapshot.SourceVersion)
        Dim Key As String = TargetPackPath & "|" & Version & "|" & Asset.EntryName
        Dim Ext As String = If(Asset.Extension = "", "png", Asset.Extension)
        If Ext = "jpeg" Then Ext = "jpg"
        Dim Name As String = Key.GetStableHashCode().ConvertRadix(36) & ".original." & Ext
        Return PathTemp & "ResourcePackOriginals\" & Name
    End Function

    Private Sub PreviewTexture(Asset As ModResourcePackContent.PackAsset)
        If Not Asset.CanPreview Then
            Hint($"该材质格式（.{Asset.Extension}）暂不支持内置预览，可以使用导出按钮保存后查看。", HintType.Blue)
            Return
        End If
        Logger.Info($"打开材质预览：{Asset.Namespace}/{Asset.EntryName}")
        Dim PackPath As String = TargetPackPath
        Dim CachePath As String = GetOriginalCachePath(Asset)
        Dim Token As Integer = LastRefreshToken
        RunInThread(
        Sub()
            Dim ReadyPath As String = ""
            Try
                Using Session As ModResourcePackContent.PackAssetSession = ModResourcePackContent.PackAssetSession.Open(PackPath)
                    Dim DiskPath As String = Session.GetFolderDiskPath(Asset.EntryName)
                    If DiskPath <> "" AndAlso File.Exists(DiskPath) Then
                        ReadyPath = DiskPath
                    Else
                        If Not File.Exists(CachePath) OrElse New FileInfo(CachePath).Length = 0 Then
                            Dim Bytes As Byte() = Session.ReadBytes(Asset.EntryName)
                            If Bytes Is Nothing OrElse Bytes.Length = 0 Then Return
                            Directory.CreateDirectory(Path.GetDirectoryName(CachePath))
                            WriteCacheFileAtomic(CachePath, Bytes)
                        End If
                        ReadyPath = CachePath
                    End If
                End Using
            Catch ex As Exception
                Logger.Warn(ex, "读取待预览材质失败：" & Asset.EntryName)
            End Try
            If ReadyPath = "" Then Return
            RunInUi(
            Sub()
                If Token <> LastRefreshToken Then Return
                Try
                    Dim Viewer As New WindowImagePreview(ReadyPath, UseNearestNeighbor:=True)
                    Viewer.ShowDialog()
                Catch ex As Exception
                    Hint("打开材质预览失败：" & ex.Message, HintType.Red)
                End Try
            End Sub)
        End Sub)
    End Sub

#End Region

#Region "语言列表"

    Private Sub SearchLanguage_TextChanged(sender As Object, e As EventArgs) Handles SearchLanguage.TextChanged
        If LanguageSearchTimer Is Nothing Then Return
        LanguageSearchTimer.Stop()
        LanguageSearchTimer.Start()
    End Sub

    Private Sub ComboLanguageNamespace_SelectionChanged(sender As Object, e As SelectionChangedEventArgs) Handles ComboLanguageNamespace.SelectionChanged
        If IsBuildingFilters OrElse Not IsLoaded Then Return
        LanguageLimit = RenderPageSize
        ApplyLanguageFilter()
    End Sub

    Private Sub BtnLanguageMore_Click(sender As Object, e As EventArgs) Handles BtnLanguageMore.Click
        LanguageLimit += RenderPageSize
        ApplyLanguageFilter()
    End Sub

    Private Sub ApplyLanguageFilter()
        If PanLanguageList Is Nothing OrElse Snapshot Is Nothing Then Return
        PanLanguageList.Children.Clear()
        If Not Snapshot.Exists Then
            LabLanguageSummary.Text = "没有可显示的语言文件"
            BtnLanguageMore.Visibility = Visibility.Collapsed
            Return
        End If

        Dim Keyword As String = SearchLanguage.Text.Trim()
        Dim SelectedNs As String = GetSelectedComboTag(ComboLanguageNamespace)
        Dim Filtered As New List(Of ModResourcePackContent.PackAsset)
        For Each Asset In Snapshot.Languages
            If SelectedNs <> "" AndAlso Not String.Equals(Asset.Namespace, SelectedNs, StringComparison.OrdinalIgnoreCase) Then Continue For
            If Keyword <> "" Then
                Dim LangName As String = ModResourcePackContent.GetLanguageDisplayName(Asset.Locale)
                If Asset.Locale.IndexOf(Keyword, StringComparison.OrdinalIgnoreCase) < 0 AndAlso
                   LangName.IndexOf(Keyword, StringComparison.OrdinalIgnoreCase) < 0 AndAlso
                   Asset.Namespace.IndexOf(Keyword, StringComparison.OrdinalIgnoreCase) < 0 Then Continue For
            End If
            Filtered.Add(Asset)
        Next

        Dim Shown As Integer = Math.Min(LanguageLimit, Filtered.Count)
        If Filtered.Count = 0 Then
            LabLanguageSummary.Text = If(Snapshot.Languages.Count = 0,
                                        "这个资源包里没有找到语言文件",
                                        $"没有符合筛选条件的语言文件（资源包共 {Snapshot.Languages.Count} 份）")
            Dim EmptyText As String
            If Snapshot.Languages.Count = 0 Then
                Dim OnlyFontResources As Boolean =
                    Snapshot.Textures.All(Function(A) A.RelativePath.StartsWith("font/", StringComparison.OrdinalIgnoreCase))
                EmptyText = If(OnlyFontResources AndAlso Snapshot.Textures.Count > 0,
                               "这个资源包只包含字体/贴图覆盖，没有 assets/<命名空间>/lang/ 下的 .json 或 .lang 语言文本。",
                               "语言文件通常位于 assets/<命名空间>/lang/（新版 .json）或旧版 lang/（.lang）目录。")
            Else
                EmptyText = "可以清空搜索词或切换命名空间筛选。"
            End If
            PanLanguageList.Children.Add(StatusLine(EmptyText))
            BtnLanguageMore.Visibility = Visibility.Collapsed
            Return
        End If

        For i = 0 To Shown - 1
            PanLanguageList.Children.Add(BuildLanguageRow(Filtered(i)))
        Next

        Dim FilteredByTag As Boolean = Keyword <> "" OrElse SelectedNs <> ""
        LabLanguageSummary.Text = If(FilteredByTag,
            $"筛选出 {Filtered.Count} 份语言文件，已显示 {Shown} 份（资源包共 {Snapshot.Languages.Count} 份）",
            $"共 {Filtered.Count} 份语言文件，已显示 {Shown} 份")
        If Filtered.Count > Shown Then
            BtnLanguageMore.Visibility = Visibility.Visible
            BtnLanguageMore.Text = $"显示更多（剩余 {Filtered.Count - Shown}）"
        Else
            BtnLanguageMore.Visibility = Visibility.Collapsed
        End If
    End Sub

    Private Function BuildLanguageRow(Asset As ModResourcePackContent.PackAsset) As MyListItem
        Dim LangName As String = ModResourcePackContent.GetLanguageDisplayName(Asset.Locale)
        Dim CountText As String = If(Asset.KeyCount >= 0, $"{Asset.KeyCount} 个翻译键", "无法统计键数量")
        Dim Row As New MyListItem With {
            .Height = 52,
            .Title = $"{Asset.Locale} · {LangName}",
            .Info = $"{Asset.Namespace} · {CountText} · {StringUtils.FormatByteSize(Asset.SizeBytes)}",
            .FontSize = 13.5,
            .MinPaddingRight = 8,
            .Logo = GlobeLogo,
            .LogoScale = 0.74,
            .Tag = Asset,
            .ToolTip = $"{Asset.Namespace}/{Asset.EntryName}"
        }

        Dim BtnView As New MyIconButton With {
            .Logo = Logo.IconButtonInfo, .Width = 26, .Height = 26, .LogoScale = 0.78,
            .ToolTip = "查看翻译内容"
        }
        Dim BtnSave As New MyIconButton With {
            .Logo = Logo.IconButtonSave, .Width = 26, .Height = 26, .LogoScale = 0.78,
            .ToolTip = "导出语言文件"
        }
        AddHandler BtnView.Click, Sub() OpenLanguageViewer(Asset)
        AddHandler BtnSave.Click, Sub() ExportAsset(Asset)
        Row.Buttons = {BtnView, BtnSave}

        AttachRowLeftClick(Row, Sub() OpenLanguageViewer(Asset), BtnView, BtnSave)
        Return Row
    End Function

#End Region

#Region "语言内容预览"

    Private Sub OpenLanguageViewer(Asset As ModResourcePackContent.PackAsset)
        ViewingLanguage = Asset
        ViewingLanguageEntries = New List(Of ModResourcePackContent.TranslationEntry)
        ViewingLangToken += 1
        Dim Token As Integer = ViewingLangToken
        Dim PackPath As String = TargetPackPath

        LabLangViewerTitle.Text = $"{Asset.Locale} · {ModResourcePackContent.GetLanguageDisplayName(Asset.Locale)}"
        LabLangViewerSub.Text = $"{Asset.Namespace}/{Asset.EntryName} · 正在读取……"
        LabLangViewerInfo.Text = ""
        SearchLangEntries.Text = ""
        PanLangEntries.Children.Clear()
        PanLangEntries.Children.Add(StatusLine("正在解析语言文件……"))
        PanLangViewer.Visibility = Visibility.Visible

        RunInThread(
        Sub()
            Dim Entries As List(Of ModResourcePackContent.TranslationEntry) =
                ModResourcePackContent.ReadLanguageEntries(PackPath, Asset.EntryName)
            RunInUi(
            Sub()
                If Token <> ViewingLangToken OrElse PanLangViewer.Visibility <> Visibility.Visible Then Return
                ViewingLanguageEntries = Entries
                LabLangViewerSub.Text = $"{Asset.Namespace}/{Asset.EntryName} · {Entries.Count} 条翻译"
                RenderLanguageEntries()
            End Sub)
        End Sub)
    End Sub

    Private Sub CloseLanguageViewer()
        ViewingLangToken += 1
        ViewingLanguage = Nothing
        ViewingLanguageEntries.Clear()
        If PanLangViewer IsNot Nothing Then PanLangViewer.Visibility = Visibility.Collapsed
        If PanLangEntries IsNot Nothing Then PanLangEntries.Children.Clear()
    End Sub

    Private Sub PanLangViewer_MouseLeftButtonDown(sender As Object, e As MouseButtonEventArgs)
        If e.OriginalSource Is PanLangViewer Then CloseLanguageViewer()
    End Sub

    Private Sub BtnLangViewerClose_Click(sender As Object, e As EventArgs) Handles BtnLangViewerClose.Click
        CloseLanguageViewer()
    End Sub

    Private Sub BtnLangViewerExport_Click(sender As Object, e As EventArgs) Handles BtnLangViewerExport.Click
        If ViewingLanguage IsNot Nothing Then ExportAsset(ViewingLanguage)
    End Sub

    Private Sub SearchLangEntries_TextChanged(sender As Object, e As EventArgs) Handles SearchLangEntries.TextChanged
        If ViewerSearchTimer Is Nothing OrElse PanLangViewer.Visibility <> Visibility.Visible Then Return
        ViewerSearchTimer.Stop()
        ViewerSearchTimer.Start()
    End Sub

    Private Sub RenderLanguageEntries()
        If PanLangEntries Is Nothing OrElse PanLangViewer.Visibility <> Visibility.Visible Then Return
        PanLangEntries.Children.Clear()
        If ViewingLanguage Is Nothing Then Return
        If ViewingLanguageEntries.Count = 0 Then
            PanLangEntries.Children.Add(StatusLine("语言文件为空，或者没有可解析的键值内容。"))
            LabLangViewerInfo.Text = "0 条翻译"
            BtnLangViewerExport.IsEnabled = True
            Return
        End If

        Dim Keyword As String = SearchLangEntries.Text.Trim()
        Dim Filtered As New List(Of ModResourcePackContent.TranslationEntry)
        For Each Entry In ViewingLanguageEntries
            If Keyword <> "" AndAlso
               Entry.Key.IndexOf(Keyword, StringComparison.OrdinalIgnoreCase) < 0 AndAlso
               Entry.Value.IndexOf(Keyword, StringComparison.OrdinalIgnoreCase) < 0 Then Continue For
            Filtered.Add(Entry)
        Next

        If Filtered.Count = 0 Then
            PanLangEntries.Children.Add(StatusLine("没有符合搜索词的翻译键或译文。"))
            LabLangViewerInfo.Text = $"共 {ViewingLanguageEntries.Count} 条翻译，找到 0 条"
            Return
        End If

        Dim Shown As Integer = Math.Min(LanguageViewerLimit, Filtered.Count)
        For i = 0 To Shown - 1
            PanLangEntries.Children.Add(BuildTranslationRow(Filtered(i)))
        Next
        LabLangViewerInfo.Text = If(Filtered.Count > Shown,
            $"找到 {Filtered.Count} 条翻译，当前显示前 {Shown} 条",
            $"找到 {Filtered.Count} 条翻译")
    End Sub

    Private Function BuildTranslationRow(Entry As ModResourcePackContent.TranslationEntry) As FrameworkElement
        Dim KeyText As New TextBlock With {
            .Text = Entry.Key,
            .FontSize = 11,
            .TextTrimming = TextTrimming.CharacterEllipsis,
            .ToolTip = Entry.Key
        }
        KeyText.SetResourceReference(TextBlock.ForegroundProperty, "ColorBrush3")

        Dim DisplayValue As String = CleanMinecraftText(Entry.Value)
        Dim IsLong As Boolean = DisplayValue.Length > 800
        Dim ValueText As New TextBlock With {
            .Text = If(IsLong, DisplayValue.Substring(0, 800) & "…", DisplayValue),
            .FontSize = 12.5,
            .TextWrapping = TextWrapping.Wrap,
            .Margin = New Thickness(0, 3, 0, 0),
            .ToolTip = If(IsLong, DisplayValue, Nothing)
        }
        Dim Content As New StackPanel
        Content.Children.Add(KeyText)
        Content.Children.Add(ValueText)
        Dim Row As New Border With {
            .Padding = New Thickness(2, 9, 2, 10),
            .BorderThickness = New Thickness(0, 0, 0, 1),
            .Child = Content
        }
        Row.SetResourceReference(Border.BorderBrushProperty, "ColorBrush6")
        Return Row
    End Function

#End Region

#Region "导出与工具"

    Private Sub ExportAsset(Asset As ModResourcePackContent.PackAsset)
        If Asset Is Nothing Then Return
        Dim FilterDesc As String
        If Asset.Extension = "json" OrElse Asset.Extension = "lang" Then
            FilterDesc = "语言文件"
        Else
            FilterDesc = "材质图片"
        End If
        Dim Target As String = Dialogs.SaveFile("导出资源包文件", Asset.FileName,
                                                filter:={(Asset.Extension, FilterDesc)})
        If String.IsNullOrWhiteSpace(Target) Then Return
        If ModResourcePackContent.ExtractAssetToFile(TargetPackPath, Asset.EntryName, Target) Then
            Hint("已导出：" & Asset.FileName, HintType.Green)
        Else
            Hint("导出失败，资源包可能已经发生变化。", HintType.Red)
        End If
    End Sub

    Private Shared Function StatusLine(Text As String) As FrameworkElement
        Return New TextBlock With {
            .Text = Text,
            .FontSize = 11.5,
            .Opacity = 0.55,
            .TextWrapping = TextWrapping.Wrap,
            .Margin = New Thickness(3, 8, 3, 8)
        }
    End Function

    ''' <summary>去掉 Minecraft 的颜色与格式控制符，让预览区只显示可读文字。</summary>
    Private Shared Function CleanMinecraftText(Value As String) As String
        If String.IsNullOrEmpty(Value) Then Return ""
        Dim Builder As New StringBuilder(Value.Length)
        Dim SkipNext As Boolean = False
        For Each C As Char In Value
            If SkipNext Then
                SkipNext = False
                Continue For
            End If
            If C = ChrW(&HA7) Then
                SkipNext = True
                Continue For
            End If
            Builder.Append(C)
        Next
        Return Builder.ToString()
    End Function

    ''' <summary>切换内部标签时恢复被页面切换动画改过的透明度与位移。</summary>
    Private Sub RestoreVisibility(Target As FrameworkElement)
        If Target Is Nothing Then Return
        For Each Control In GetAllAnimControls(Target, True)
            Control.Opacity = 1
            Control.IsHitTestVisible = True
            If TypeOf Control.RenderTransform Is TranslateTransform Then Control.RenderTransform = Nothing
        Next
    End Sub

#End Region

End Class
