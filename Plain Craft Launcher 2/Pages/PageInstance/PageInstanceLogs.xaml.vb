Public Class PageInstanceLogs
    Private Root As String
    Private Entries As List(Of DstGameLogs.LogEntry)
    Private ScanTask As CancellationTokenSource

    Private Sub StopScan() Handles Me.Unloaded
        ScanTask?.Cancel()
    End Sub

    Public Async Sub Refresh() Handles Me.Loaded, BtnRefresh.Click
        StopScan()
        Dim Folder = PageInstanceLeft.Instance?.PathIndie
        If String.IsNullOrWhiteSpace(Folder) Then Return
        Entries = Nothing
        If Root <> Folder Then
            Root = Folder
            SearchBox.Text = ""
            BtnAll.Checked = True
            PanBack.ScrollToHome()
        End If
        PanList.Children.Clear()
        LabStatus.Text = "正在读取日志列表……"
        LabStatus.Visibility = Visibility.Visible
        Using Pending As New CancellationTokenSource
            ScanTask = Pending
            Try
                Dim Result = Await Task.Run(Function() DstGameLogs.Scan(Folder, Pending.Token))
                If Pending.IsCancellationRequested Then Return
                Entries = Result
                RenderList()
            Catch ex As OperationCanceledException
                Return
            Catch ex As Exception
                If Not Pending.IsCancellationRequested Then LabStatus.Text = "读取日志列表失败：" & ex.Message
            Finally
                If ScanTask Is Pending Then ScanTask = Nothing
            End Try
        End Using
    End Sub

    Private Sub RenderList() Handles SearchBox.TextChanged, BtnAll.Check, BtnGame.Check, BtnReports.Check
        If Entries Is Nothing Then Return
        Dim Keyword = SearchBox.Text.Trim()
        Dim Results = Entries.Where(Function(Item) Item.Name.IndexOf(Keyword, StringComparison.OrdinalIgnoreCase) >= 0).ToList()
        Dim Crashes = Results.Where(Function(Item) Item.IsCrash).Count()
        BtnAll.Text = $"全部 ({Results.Count})"
        BtnGame.Text = $"游戏日志 ({Results.Count - Crashes})"
        BtnReports.Text = $"崩溃报告 ({Crashes})"
        PanList.Children.Clear()
        For Each Entry In Results
            If (BtnGame.Checked AndAlso Entry.IsCrash) OrElse (BtnReports.Checked AndAlso Not Entry.IsCrash) Then Continue For
            Dim Item = Entry
            PanList.Children.Add(New MyVirtualizingElement(Of MyListItem)(Function() BuildRow(Item)) With {.Height = 52})
        Next
        LabStatus.Text = If(Entries.Count = 0, "当前版本还没有日志。", "没有符合条件的日志。")
        LabStatus.Visibility = (PanList.Children.Count = 0).ToVisibility()
    End Sub

    Private Function BuildRow(Entry As DstGameLogs.LogEntry) As MyListItem
        Dim Open As New MyIconButton With {.Logo = Logo.IconButtonOpen, .ToolTip = "打开所在文件夹", .LogoScale = 0.8, .Width = 27, .Height = 27}
        Dim Save As New MyIconButton With {.Logo = Logo.IconButtonSave, .ToolTip = "另存为原文件", .LogoScale = 0.8, .Width = 27, .Height = 27}
        AddHandler Open.Click, Sub() OpenExplorer(Entry.FullPath)
        AddHandler Save.Click, Async Sub() Await SaveCopy(Entry)
        Dim Row As New MyListItem With {
            .Type = MyListItem.CheckType.Clickable, .Height = 52, .Title = Entry.Name,
            .Logo = PathImage & If(Entry.IsCrash, "Icons/CrashReport.png", "Icons/GameLog.png"),
            .Info = If(Entry.IsCrash, "崩溃报告", "游戏日志") & "  ·  " & Entry.Modified.ToString("yyyy-MM-dd HH:mm:ss") &
                    "  ·  " & StringUtils.FormatByteSize(Entry.Size), .Buttons = {Open, Save}}
        RenderOptions.SetBitmapScalingMode(Row.PathLogo, BitmapScalingMode.NearestNeighbor)
        If Not Entry.IsCrash Then Row.PathLogo.RenderTransform = New RotateTransform(-20)
        AddHandler Row.Click,
            Sub() FrmMain.PageChange(New FormMain.PageStackData With {.Page = FormMain.PageType.InstanceLogDetail, .Additional = Entry})
        Return Row
    End Function

    Private Sub OpenFolder(sender As Object, e As EventArgs) Handles BtnLogs.Click, BtnCrash.Click
        Dim Folder = Path.Combine(Root, If(sender Is BtnLogs, "logs", "crash-reports"))
        If Directory.Exists(Folder) Then
            OpenExplorer(Folder & "\")
        Else
            Hint("游戏尚未生成这个文件夹。", HintType.Blue)
        End If
    End Sub

    Friend Shared Async Function SaveCopy(Entry As DstGameLogs.LogEntry, Optional Edited As String = Nothing) As Task(Of Boolean)
        Try
            Dim Name = Entry.Name
            If Edited IsNot Nothing Then
                If Name.EndsWith(".gz", StringComparison.OrdinalIgnoreCase) Then Name = Path.GetFileNameWithoutExtension(Name)
                Name = Path.GetFileNameWithoutExtension(Name) & " - 副本" & Path.GetExtension(Name)
            End If
            Dim Target = Dialogs.SaveFile("日志另存为", Name, filter:={(Path.GetExtension(Name).TrimStart("."c), "日志文件")})
            If String.IsNullOrWhiteSpace(Target) Then Return False
            Await Task.Run(Sub() DstGameLogs.Export(Entry.FullPath, Target, Edited))
            Hint("已另存为 " & Path.GetFileName(Target), HintType.Green)
            Return True
        Catch ex As Exception
            Logger.Error(ex, "日志另存为失败", LogBehavior.Toast)
            Return False
        End Try
    End Function
End Class
