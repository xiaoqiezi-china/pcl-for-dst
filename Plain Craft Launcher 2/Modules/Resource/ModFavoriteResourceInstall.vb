''' <summary>
''' 收藏夹向指定版本安装资源包、光影包与地图：复用下载引擎，直接落入实例对应目录。
''' 整合包与数据包不支持从这里安装；Mod 继续走带依赖分析的 ModInstallDialog。
''' </summary>
Friend Module ModFavoriteResourceInstall

    Private Enum CandidateState
        Ready
        Unavailable
        NoMatchingVersion
    End Enum

    Private Class Candidate
        Public Entry As FavoriteEntry
        Public Project As ResourceProject
        Public Version As ResourceVersion
        Public State As CandidateState
        Public Reason As String = ""
        Public ReadOnly Property Display As String
            Get
                If Project IsNot Nothing AndAlso Project.TranslatedName <> "" Then Return Project.TranslatedName
                Return If(Entry?.Title, "未知项目")
            End Get
        End Property
    End Class

    Private Class BlueprintInstallItem
        Public Entry As FavoriteEntry
        Public Summary As ModCmsBlueprint.BlueprintSummary
        Public Detail As ModCmsBlueprint.BlueprintDetail
        Public Reason As String = ""
        Public ReadOnly Property Display As String
            Get
                If Summary IsNot Nothing AndAlso Summary.Title <> "" Then Return Summary.Title
                Return If(Entry?.Title, "未知蓝图")
            End Get
        End Property
    End Class

    ''' <summary>当前分类是否有对应的自动安装落点。</summary>
    Public Function IsSupportedType(Type As ResourceTypes) As Boolean
        Select Case Type
            Case ResourceTypes.Mod, ResourceTypes.ResourcePack, ResourceTypes.Shader, ResourceTypes.Map, ResourceTypes.Blueprint
                Return True
            Case Else
                Return False
        End Select
    End Function

    ''' <summary>判断当前目标版本是否能安装这一类资源，用于按钮可用状态。</summary>
    Public Function CanInstall(Type As ResourceTypes, Instance As McInstance) As Boolean
        If Instance Is Nothing Then Return False
        If Not IsSupportedType(Type) Then Return False
        If Type = ResourceTypes.Mod Then Return Instance.Modable
        If Type = ResourceTypes.Blueprint Then Return Not String.IsNullOrWhiteSpace(Instance.PathIndie)
        Return True
    End Function

    Public Function GetTypeName(Type As ResourceTypes) As String
        Select Case Type
            Case ResourceTypes.Mod : Return "Mod"
            Case ResourceTypes.ResourcePack : Return "资源包"
            Case ResourceTypes.Shader : Return "光影包"
            Case ResourceTypes.Map : Return "地图"
            Case ResourceTypes.Blueprint : Return "蓝图"
        End Select
        Return "资源"
    End Function

    ''' <summary>
    ''' 分析并确认安装一批非 Mod 收藏。网络取版本列表在工作线程完成，确认与任务创建回到界面线程。
    ''' </summary>
    Public Sub Show(Entries As IEnumerable(Of FavoriteEntry), Instance As McInstance, Type As ResourceTypes)
        If Not IsSupportedType(Type) OrElse Type = ResourceTypes.Mod OrElse Not CanInstall(Type, Instance) Then Return
        Dim Selected = If(Entries, Enumerable.Empty(Of FavoriteEntry)()).Where(Function(e) e IsNot Nothing).ToList()
        If Not Selected.Any() Then Return
        If Type = ResourceTypes.Blueprint Then
            ShowBlueprints(Selected, Instance)
            Return
        End If
        Hint($"正在分析可安装的{GetTypeName(Type)}……", HintType.Blue, False)
        RunInThread(
        Sub()
            Dim Items As New List(Of Candidate)
            For Each Entry In Selected
                Dim Item As New Candidate With {.Entry = Entry}
                Items.Add(Item)
                Item.Project = ModFavorite.ToProject(Entry)
                If Item.Project Is Nothing Then
                    Item.State = CandidateState.Unavailable
                    Item.Reason = "收藏的项目信息已失效"
                    Continue For
                End If
                Try
                    Dim Versions = ResourceVersion.FromProjectId(Item.Project.Id, Item.Project.Platform)
                    Item.Version = ModInstallPlanner.PickVersion(Versions, Instance, IgnoreLoaders:=True)
                Catch ex As Exception
                    Logger.Warn(ex, $"获取收藏项目 {Item.Project.Id} 的版本列表失败")
                    Item.State = CandidateState.Unavailable
                    Item.Reason = "无法获取可用文件"
                    Continue For
                End Try
                If Item.Version Is Nothing Then
                    Item.State = CandidateState.NoMatchingVersion
                    Item.Reason = $"没有适配 {Instance.Version.VanillaName} 的可用文件"
                Else
                    Item.State = CandidateState.Ready
                End If
            Next
            RunInUi(
            Sub()
                Try
                    Dim Ready = Items.Where(Function(i) i.State = CandidateState.Ready).ToList()
                    Dim Text As String = $"准备把以下{GetTypeName(Type)}安装到版本「{Instance.Name}」：" & vbCrLf & vbCrLf
                    For Each Item In Ready
                        Text &= $"- {Item.Display}（{Item.Version.FileName}）" & vbCrLf
                    Next
                    Dim Skipped = Items.Where(Function(i) i.State <> CandidateState.Ready).ToList()
                    If Skipped.Any() Then
                        Text &= vbCrLf & "无法安装：" & vbCrLf
                        For Each Item In Skipped
                            Text &= $"- {Item.Display}：{Item.Reason}" & vbCrLf
                        Next
                    End If
                    If Not Ready.Any() Then
                        MyMsgBox(Text, "没有可安装的内容", "好")
                        Return
                    End If
                    If MyMsgBox(Text, "确认安装", "开始安装", "取消") = 1 Then Run(Ready, Instance, Type)
                Catch ex As Exception
                    Logger.Error(ex, "显示收藏内容安装确认失败")
                    Hint("显示安装确认失败：" & ex.Message, HintType.Red)
                End Try
            End Sub)
        End Sub)
    End Sub

    ''' <summary>
    ''' 蓝图收藏的安装流程：后台获取每个蓝图的附件列表，确认后直接下载到选中版本的 schematics 文件夹。
    ''' 蓝图不是 MultiMC/Modrinth 版本，不需要版本匹配，也不经过依赖分析。
    ''' </summary>
    Private Sub ShowBlueprints(Selected As List(Of FavoriteEntry), Instance As McInstance)
        Hint("正在获取蓝图文件列表……", HintType.Blue, False)
        RunInThread(
        Sub()
            Dim Items As New List(Of BlueprintInstallItem)
            For Each Entry In Selected
                Dim Item As New BlueprintInstallItem With {.Entry = Entry}
                Items.Add(Item)
                Item.Summary = ModFavorite.ToBlueprint(Entry)
                If Item.Summary Is Nothing Then
                    Item.Reason = "收藏的蓝图信息已失效"
                    Continue For
                End If
                Try
                    Item.Detail = ModCmsBlueprint.FetchDetail(Item.Summary.Id, Force:=False)
                Catch ex As Exception
                    Logger.Warn(ex, $"获取收藏蓝图 {Item.Summary.Id} 的详情失败")
                    Item.Reason = ModCmsBlueprint.FormatError(ex)
                    Continue For
                End Try
                If Item.Detail Is Nothing OrElse Item.Detail.Blueprints Is Nothing OrElse Item.Detail.Blueprints.Count = 0 Then
                    Item.Reason = "这个蓝图没有可下载的文件"
                End If
            Next
            RunInUi(
            Sub()
                Try
                    Dim Ready = Items.Where(Function(i) i.Detail IsNot Nothing AndAlso i.Detail.Blueprints IsNot Nothing AndAlso i.Detail.Blueprints.Any()).ToList()
                    Dim Text As String = $"准备把以下蓝图安装到版本「{Instance.Name}」的 schematics 文件夹：" & vbCrLf & vbCrLf
                    For Each Item In Ready
                        Text &= $"- {Item.Display}（{Item.Detail.Blueprints.Count} 个文件）" & vbCrLf
                        For Each File As ModCmsBlueprint.BlueprintAttachment In Item.Detail.Blueprints
                            Text &= $"    · {ModCmsBlueprint.BuildBlueprintFileName(File)}" & vbCrLf
                        Next
                    Next
                    Dim Skipped = Items.Where(Function(i) i.Detail Is Nothing OrElse i.Detail.Blueprints Is Nothing OrElse Not i.Detail.Blueprints.Any()).ToList()
                    If Skipped.Any() Then
                        Text &= vbCrLf & "无法安装：" & vbCrLf
                        For Each Item In Skipped
                            Text &= $"- {Item.Display}：{If(Item.Reason = "", "没有可下载的蓝图文件", Item.Reason)}" & vbCrLf
                        Next
                    End If
                    If Not Ready.Any() Then
                        MyMsgBox(Text, "没有可安装的蓝图", "好")
                        Return
                    End If
                    If MyMsgBox(Text, "确认安装蓝图", "开始安装", "取消") = 1 Then
                        RunBlueprints(Ready, Instance)
                    End If
                Catch ex As Exception
                    Logger.Error(ex, "显示蓝图收藏安装确认失败")
                    Hint("显示安装确认失败：" & ex.Message, HintType.Red)
                End Try
            End Sub)
        End Sub)
    End Sub

    Private Sub RunBlueprints(Items As List(Of BlueprintInstallItem), Instance As McInstance)
        Try
            Dim Folder As String = PathUtils.AddSlashSuffix(Instance.PathIndie) & "schematics\"
            DirectoryUtils.Create(Folder)
            Dim FileList As New List(Of NetFile)
            Dim UsedTargets As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
            For Each Item In Items
                For Each File As ModCmsBlueprint.BlueprintAttachment In Item.Detail.Blueprints
                    If File Is Nothing OrElse String.IsNullOrWhiteSpace(File.DownloadUrl) Then Continue For
                    Dim FileName As String = ModCmsBlueprint.BuildBlueprintFileName(File)
                    If FileName = "" Then Continue For
                    Dim Target As String = Folder & FileName
                    If FileUtils.Exists(Target) OrElse UsedTargets.Contains(Target) Then
                        ' 不覆盖已有蓝图，也不让同批次附件互相覆盖；撞名时追加时间后缀
                        Dim BaseName As String = PathUtils.GetFileNameWithoutExtension(FileName)
                        Dim Ext As String = PathUtils.GetExtension(FileName)
                        Dim Suffix As String = Date.Now.ToString("HHmmssfff")
                        Dim Index As Integer = 2
                        Target = Folder & BaseName & "-" & Suffix & If(Ext = "", "", "." & Ext)
                        While FileUtils.Exists(Target) OrElse UsedTargets.Contains(Target)
                            Target = Folder & BaseName & "-" & Suffix & "-" & Index.ToString() & If(Ext = "", "", "." & Ext)
                            Index += 1
                        End While
                    End If
                    UsedTargets.Add(Target)
                    Dim Checker As New FileChecker
                    If File.SizeBytes > 0 Then
                        Checker.ActualSize = File.SizeBytes
                    Else
                        Checker.MinSize = 16
                    End If
                    FileList.Add(New NetFile({ModCmsBlueprint.BuildBlueprintDownloadUrl(File)}, Target, Checker,
                                             SimulateBrowserHeaders:=True))
                Next
            Next
            If Not FileList.Any() Then
                Hint("没有可以下载的蓝图文件", HintType.Red)
                Return
            End If
            Dim Download As New LoaderDownload("下载蓝图", FileList) With {.ProgressWeight = FileList.Count * 1.5}
            Dim InstallLoader As New LoaderCombo(Of Integer)($"收藏夹安装：蓝图到 {Instance.Name}",
                New List(Of LoaderBase) From {Download}) With {
                .OnStateChanged =
                Sub(MyLoader)
                    Select Case MyLoader.State
                        Case LoadState.Finished
                            Hint($"已安装 {FileList.Count} 个蓝图文件到 {Instance.Name} 的 schematics 文件夹！", HintType.Green)
                        Case LoadState.Failed
                            Hint("安装蓝图失败：" & MyLoader.Error.GetDisplay(False), HintType.Red)
                        Case LoadState.Canceled
                            Hint("安装蓝图已取消", HintType.Blue)
                    End Select
                End Sub}
            InstallLoader.Start(1)
            LoaderTaskbarAdd(InstallLoader)
            FrmMain.BtnExtraDownload.ShowRefresh()
            FrmMain.BtnExtraDownload.Ribble()
        Catch ex As Exception
            Logger.Error(ex, "启动收藏夹蓝图安装失败", LogBehavior.Alert)
        End Try
    End Sub

    Private Sub Run(Items As List(Of Candidate), Instance As McInstance, Type As ResourceTypes)
        Dim MapWorkRoot As String = ""
        Try
            Dim Folder As String
            Select Case Type
                Case ResourceTypes.ResourcePack : Folder = Instance.PathIndie & "resourcepacks\"
                Case ResourceTypes.Shader : Folder = Instance.PathIndie & "shaderpacks\"
                Case ResourceTypes.Map
                    Folder = PathUtils.AddSlashSuffix(Instance.PathIndie) & "saves\"
                    DirectoryUtils.Create(Folder)
                    MapWorkRoot = Folder & ".dst-map-install-" & Guid.NewGuid().ToString("N") & "\"
                    Folder = MapWorkRoot & "archives\"
                Case Else : Return
            End Select
            DirectoryUtils.Create(Folder)
            Dim FileList As New List(Of NetFile)
            Dim MapArchives As New List(Of String)
            Dim UsedTargets As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
            For Each Item In Items
                Dim File = Item.Version
                If File Is Nothing OrElse Not File.DownloadAvailable OrElse String.IsNullOrWhiteSpace(File.FileName) Then Continue For
                Dim FileName As String = File.FileName
                Dim Target As String = Folder & FileName
                If Type <> ResourceTypes.Map AndAlso FileUtils.Exists(Target) Then
                    ' 不覆盖用户已有文件；地图在安装成功后压缩包会被解压并删除，通常不会走到这里。
                    Target = Folder & PathUtils.GetFileNameWithoutExtension(FileName) & "-" & Date.Now.ToString("HHmmssfff") & "." & PathUtils.GetExtension(FileName)
                ElseIf Type = ResourceTypes.Map AndAlso (FileUtils.Exists(Target) OrElse UsedTargets.Contains(Target)) Then
                    ' 同一批任务里可能有同名压缩包；每个下载都必须各自落盘，不能互相覆盖。
                    Dim BaseName As String = PathUtils.GetFileNameWithoutExtension(FileName)
                    Dim Ext As String = PathUtils.GetExtension(FileName)
                    Dim Index As Integer = 2
                    Target = Folder & BaseName & "-" & Index.ToString() & If(Ext = "", "", "." & Ext)
                    While FileUtils.Exists(Target) OrElse UsedTargets.Contains(Target)
                        Index += 1
                        Target = Folder & BaseName & "-" & Index.ToString() & If(Ext = "", "", "." & Ext)
                    End While
                End If
                UsedTargets.Add(Target)
                FileList.Add(File.ToNetFile(Target, ResourceVersion.DownloadReason.Standalone, Instance.Version.VanillaName, Instance.Version.ModLoaders))
                If Type = ResourceTypes.Map Then MapArchives.Add(Target)
            Next
            If Not FileList.Any() Then
                If MapWorkRoot <> "" Then
                    Try
                        If DirectoryUtils.Exists(MapWorkRoot) Then DirectoryUtils.Delete(MapWorkRoot)
                    Catch ex As Exception
                        Logger.Warn(ex, "清理地图安装临时目录失败：" & MapWorkRoot)
                    End Try
                End If
                Hint("没有可以下载的文件", HintType.Red)
                Return
            End If
            Dim Loaders As New List(Of LoaderBase)
            Loaders.Add(New LoaderDownload($"下载{GetTypeName(Type)}", FileList) With {.ProgressWeight = FileList.Count * 1.5})
            If MapArchives.Any() Then
                Loaders.Add(New LoaderTask(Of Integer, Integer)("解压安装地图",
                Sub(Task As LoaderTask(Of Integer, Integer))
                    For Each Archive In MapArchives
                        If Not FileUtils.Exists(Archive) Then Throw New Exception("地图下载完成后未找到压缩包")
                        Dim Result = DstMapArchiveInstall.Install(Archive, Instance.PathIndie & "saves\",
                                                                  Task.CreateCancellationToken())
                        If Not Result.Success Then Throw New Exception(Result.ErrorMessage)
                        Logger.Info($"地图已安装到 {Result.InstalledDirectory}")
                        If Task.IsCanceled Then Throw New OperationCanceledException
                        If FileUtils.Exists(Archive) Then FileUtils.Delete(Archive)
                    Next
                End Sub) With {.ProgressWeight = 1})
            End If
            Dim InstallLoader As New LoaderCombo(Of Integer)($"收藏夹安装：{GetTypeName(Type)}到 {Instance.Name}", Loaders) With {
                .OnStateChanged =
                Sub(MyLoader)
                    Select Case MyLoader.State
                        Case LoadState.Finished
                            Hint($"已安装 {FileList.Count} 个{GetTypeName(Type)}到 {Instance.Name}！", HintType.Green)
                        Case LoadState.Failed
                            Hint("安装失败：" & MyLoader.Error.GetDisplay(False), HintType.Red)
                        Case LoadState.Canceled
                            Hint("安装已取消", HintType.Blue)
                    End Select
                    If MapWorkRoot <> "" AndAlso (MyLoader.State = LoadState.Finished OrElse
                                                  MyLoader.State = LoadState.Failed OrElse
                                                  MyLoader.State = LoadState.Canceled) Then
                        Try
                            If DirectoryUtils.Exists(MapWorkRoot) Then DirectoryUtils.Delete(MapWorkRoot)
                        Catch ex As Exception
                            Logger.Warn(ex, "清理地图安装临时目录失败：" & MapWorkRoot)
                        End Try
                    End If
                End Sub}
            InstallLoader.Start(1)
            LoaderTaskbarAdd(InstallLoader)
            FrmMain.BtnExtraDownload.ShowRefresh()
            FrmMain.BtnExtraDownload.Ribble()
        Catch ex As Exception
            If MapWorkRoot <> "" Then
                Try
                    If DirectoryUtils.Exists(MapWorkRoot) Then DirectoryUtils.Delete(MapWorkRoot)
                Catch ex2 As Exception
                    Logger.Warn(ex2, "清理地图安装临时目录失败：" & MapWorkRoot)
                End Try
            End If
            Logger.Error(ex, $"启动收藏夹{GetTypeName(Type)}安装失败", LogBehavior.Alert)
        End Try
    End Sub

End Module
