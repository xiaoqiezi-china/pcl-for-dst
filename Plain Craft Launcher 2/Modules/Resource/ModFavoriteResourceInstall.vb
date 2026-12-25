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

    ''' <summary>当前分类是否有对应的自动安装落点。</summary>
    Public Function IsSupportedType(Type As ResourceTypes) As Boolean
        Select Case Type
            Case ResourceTypes.Mod, ResourceTypes.ResourcePack, ResourceTypes.Shader, ResourceTypes.Map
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
        Return True
    End Function

    Public Function GetTypeName(Type As ResourceTypes) As String
        Select Case Type
            Case ResourceTypes.Mod : Return "Mod"
            Case ResourceTypes.ResourcePack : Return "资源包"
            Case ResourceTypes.Shader : Return "光影包"
            Case ResourceTypes.Map : Return "地图"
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

    Private Sub Run(Items As List(Of Candidate), Instance As McInstance, Type As ResourceTypes)
        Try
            Dim Folder As String
            Select Case Type
                Case ResourceTypes.ResourcePack : Folder = Instance.PathIndie & "resourcepacks\"
                Case ResourceTypes.Shader : Folder = Instance.PathIndie & "shaderpacks\"
                Case ResourceTypes.Map : Folder = Instance.PathIndie & "saves\"
                Case Else : Return
            End Select
            DirectoryUtils.Create(Folder)
            Dim FileList As New List(Of NetFile)
            Dim MapArchives As New List(Of String)
            For Each Item In Items
                Dim File = Item.Version
                If File Is Nothing OrElse Not File.DownloadAvailable OrElse String.IsNullOrWhiteSpace(File.FileName) Then Continue For
                Dim FileName As String = File.FileName
                Dim Target As String = Folder & FileName
                If FileUtils.Exists(Target) Then
                    ' 不覆盖用户已有文件；地图在安装成功后压缩包会被解压并删除，通常不会走到这里。
                    Target = Folder & PathUtils.GetFileNameWithoutExtension(FileName) & "-" & Date.Now.ToString("HHmmssfff") & "." & PathUtils.GetExtension(FileName)
                End If
                FileList.Add(File.ToNetFile(Target, ResourceVersion.DownloadReason.Standalone, Instance.Version.VanillaName, Instance.Version.ModLoaders))
                If Type = ResourceTypes.Map AndAlso PathUtils.GetExtension(Target).Equals("zip", StringComparison.OrdinalIgnoreCase) Then MapArchives.Add(Target)
            Next
            If Not FileList.Any() Then
                Hint("没有可以下载的文件", HintType.Red)
                Return
            End If
            Dim Loaders As New List(Of LoaderBase)
            Loaders.Add(New LoaderDownload($"下载{GetTypeName(Type)}", FileList) With {.ProgressWeight = FileList.Count * 1.5})
            If MapArchives.Any() Then
                Loaders.Add(New LoaderTask(Of Integer, Integer)("解压地图",
                Sub(Task As LoaderTask(Of Integer, Integer))
                    For Each Archive In MapArchives
                        If FileUtils.Exists(Archive) Then
                            FileUtils.ExtractToDirectory(Archive, Folder, Task.CreateCancellationToken())
                            FileUtils.Delete(Archive)
                        End If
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
                End Sub}
            InstallLoader.Start(1)
            LoaderTaskbarAdd(InstallLoader)
            FrmMain.BtnExtraDownload.ShowRefresh()
            FrmMain.BtnExtraDownload.Ribble()
        Catch ex As Exception
            Logger.Error(ex, $"启动收藏夹{GetTypeName(Type)}安装失败", LogBehavior.Alert)
        End Try
    End Sub

End Module
