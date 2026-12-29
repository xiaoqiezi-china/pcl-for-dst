Imports System.Collections.Concurrent

''' <summary>
''' 整合包来源信息。记录在版本文件夹的 PCL\config.json 里，
''' 用于判断这个版本是不是从资源站下载的整合包，以及它对应哪个工程、哪个包版本。
''' </summary>
Public Class ModpackSource

    ''' <summary>来源平台，取值为 ResourcePlatforms 的名称（CurseForge / Modrinth）。</summary>
    Public Property Platform As String = ""
    ''' <summary>工程 ID。</summary>
    Public Property ProjectId As String = ""
    ''' <summary>工程名（显示用）。</summary>
    Public Property ProjectName As String = ""
    ''' <summary>整合包版本 ID（CurseForge 是 fileID，Modrinth 是 version id）。</summary>
    Public Property VersionId As String = ""
    ''' <summary>整合包版本号（显示用）。</summary>
    Public Property VersionName As String = ""
    ''' <summary>安装时对应的 Minecraft 版本。只在这个版本下检查更新。</summary>
    Public Property GameVersion As String = ""
    ''' <summary>该整合包版本的发布时间，用于判断谁更新。</summary>
    Public Property VersionDate As Date = Date.MinValue
    ''' <summary>工程页面链接。</summary>
    Public Property Url As String = ""

End Class

''' <summary>
''' 整合包自动更新：来源记录、静默检查、更新流程。
''' </summary>
Public Module ModModpackUpdate

    ''' <summary>本次覆盖更新的暂存清单与回滚记录，仅属于当前一次任务。所有路径都是规范化后的实际路径。</summary>
    Private Class PackUpdateStagingPlan
        ''' <summary>清单要求下载的全部目标文件；提交前必须逐个核对存在。</summary>
        Public ReadOnly ExpectedDownloads As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
        ''' <summary>准备阶段实际复制成功的配置相对路径（统一用 /）。</summary>
        Public ReadOnly ExpectedOverrides As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
        ''' <summary>即将被覆盖的原有配置：键为相对路径，值为它原来是否存在。备份保存在 BackupRoot。</summary>
        Public ReadOnly BackedUpOverrides As New Dictionary(Of String, Boolean)(StringComparer.OrdinalIgnoreCase)
        ''' <summary>已开始覆盖的配置相对路径；失败时这些目标都要恢复旧内容或删除新建文件。</summary>
        Public ReadOnly AppliedOverrides As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
        ''' <summary>本次任务专用的配置备份目录，位于版本目录的持久恢复区内。</summary>
        Public BackupRoot As String = ""
    End Class

    ''' <summary>当前更新任务给状态回调与日志看的最终结果，不参与持久化。</summary>
    Private Class PackUpdateTaskStatus
        Public Outcome As String = ""
        Public RecoveryDirectory As String = ""
    End Class

    ''' <summary>把目录规范成完整路径并保留且仅保留一个结尾分隔符。</summary>
    Private Function NormalizeModpackFolder(Folder As String) As String
        Return IO.Path.GetFullPath(Folder).TrimEnd(IO.Path.DirectorySeparatorChar, IO.Path.AltDirectorySeparatorChar) & IO.Path.DirectorySeparatorChar
    End Function

    ''' <summary>把清单/配置中的相对文件路径解析到指定根目录内，拒绝目录本身、绝对路径和越界路径。</summary>
    Private Function TryResolveModpackChild(RootFolder As String, RelativePath As String, ByRef FullPath As String) As Boolean
        Try
            Dim Root As String = NormalizeModpackFolder(RootFolder)
            If String.IsNullOrWhiteSpace(RelativePath) Then Return False
            Dim Clean As String = RelativePath.Trim.TrimStart(IO.Path.DirectorySeparatorChar, IO.Path.AltDirectorySeparatorChar)
            If Clean = "" Then Return False
            Dim Candidate As String = IO.Path.GetFullPath(IO.Path.Combine(Root, Clean.Replace("/"c, IO.Path.DirectorySeparatorChar)))
            If Candidate.Length <= Root.Length OrElse Not Candidate.StartsWith(Root, StringComparison.OrdinalIgnoreCase) Then Return False
            FullPath = Candidate
            Return True
        Catch
            Return False
        End Try
    End Function

    ''' <summary>取根目录内某个完整路径的相对部分，用作清单与备份的稳定键。</summary>
    Private Function GetModpackRelativePath(RootFolder As String, FullPath As String) As String
        Dim Root As String = NormalizeModpackFolder(RootFolder)
        Dim Full As String = IO.Path.GetFullPath(FullPath)
        If Full.Length <= Root.Length OrElse Not Full.StartsWith(Root, StringComparison.OrdinalIgnoreCase) Then
            Throw New ArgumentException("目标文件不在指定的暂存目录内。", NameOf(FullPath))
        End If
        Return Full.Substring(Root.Length).Replace(IO.Path.DirectorySeparatorChar, "/"c)
    End Function

    ''' <summary>更新真正开始前处理上次遗留事务；若刚完成回滚则刷新实例缓存。</summary>
    Private Function PrepareRecoveryForUpdate(Instance As McInstance, VersionFolder As String) As DstPackUpdateRecoveryResult
        Dim Result As DstPackUpdateRecoveryResult = DstPackUpdateRecovery.PrepareForNewUpdate(VersionFolder)
        If Result.DidRollback Then RefreshAfterRecovery(Instance, VersionFolder)
        Return Result
    End Function

    ''' <summary>恢复落盘后清掉配置、来源与版本设置的旧缓存。</summary>
    Private Sub RefreshAfterRecovery(Instance As McInstance, VersionFolder As String)
        Try
            GetProvider(VersionFolder).DiscardCache()
        Catch ex As Exception
            Logger.Warn(ex, "恢复更新后丢弃配置缓存失败")
        End Try
        Try
            Instance.InvalidateModpackSource()
        Catch ex As Exception
            Logger.Warn(ex, "恢复更新后丢弃整合包来源缓存失败")
        End Try
        Try
            Instance.ResetSettingsCache()
        Catch ex As Exception
            Logger.Warn(ex, "恢复更新后重置实例设置缓存失败")
        End Try
    End Sub

#Region "来源记录"

    '版本配置文件里存放来源信息的键名
    Private Const ConfigKey As String = "ModpackSource"

    '按配置文件路径共享的 Provider：同一个 config.json 必须只有一个实例，
    '否则两边各自缓存一份 JSON，谁的 Save 后落盘就把对方写入的键覆盖掉。
    Private ReadOnly Providers As New ConcurrentDictionary(Of String, JsonConfigProvider)(StringComparer.OrdinalIgnoreCase)

    ''' <summary>取某个版本 PCL\config.json 的共享配置提供器。</summary>
    Friend Function GetProvider(VersionFolder As String) As JsonConfigProvider
        Dim ConfigPath As String = PathUtils.AddSlashSuffix(VersionFolder) & "PCL\config.json"
        Return Providers.GetOrAdd(ConfigPath, Function(Path) New JsonConfigProvider(Path))
    End Function

    ''' <summary>读取某个版本记录的整合包来源；不是整合包时返回 Nothing。</summary>
    Public Function ReadSource(VersionFolder As String) As ModpackSource
        If String.IsNullOrWhiteSpace(VersionFolder) Then Return Nothing
        Try
            Dim Json As JObject = GetProvider(VersionFolder).Read(Of JObject)(ConfigKey, Nothing, False)
            If Json Is Nothing Then Return Nothing
            Dim Result = Json.ToObject(Of ModpackSource)()
            If Result Is Nothing OrElse String.IsNullOrWhiteSpace(Result.ProjectId) Then Return Nothing
            Return Result
        Catch ex As Exception
            Logger.Warn(ex, $"读取整合包来源失败（{VersionFolder}）")
            Return Nothing
        End Try
    End Function

    ''' <summary>把整合包来源写进版本的 PCL\config.json，保留文件里已有的其它配置。</summary>
    Public Sub WriteSource(VersionFolder As String, Source As ModpackSource)
        If Source Is Nothing Then Return
        Try
            Dim Provider As JsonConfigProvider = GetProvider(VersionFolder)
            Provider.Set(ConfigKey, JObject.FromObject(Source), False)
            Provider.Save()
            Logger.Info($"已记录整合包来源：{Source.ProjectName} {Source.VersionName}（{VersionFolder}）")
        Catch ex As Exception
            Logger.Warn(ex, $"记录整合包来源失败（{VersionFolder}）")
        End Try
    End Sub

#End Region

#Region "更新状态缓存"

    ''' <summary>
    ''' 整合包版本的显示文本。
    ''' <para>
    ''' CurseForge 的文件没有独立的版本号字段（解析时 Version 恒为 Nothing），
    ''' 只有 displayName 可读，所以这里统一回退到 Display，避免拼出一句「有新的版本：」后面什么都没有。
    ''' </para>
    ''' </summary>
    Public Function VersionText(V As ResourceVersion) As String
        If V Is Nothing Then Return ""
        If Not String.IsNullOrWhiteSpace(V.Version) Then Return V.Version
        If Not String.IsNullOrWhiteSpace(V.Display) Then Return V.Display
        Return "未知版本"
    End Function

    ''' <summary>整合包相对远端的状态。</summary>
    Public Enum PackUpdateStates
        ''' <summary>还没检查过。</summary>
        Unknown = 0
        ''' <summary>正在检查。</summary>
        Checking = 1
        ''' <summary>已经是最新的（或远端不再提供这个游戏版本）。</summary>
        Latest = 2
        ''' <summary>有新的整合包版本。</summary>
        Outdated = 3
        ''' <summary>检查失败，可以重试。</summary>
        Failed = 4
    End Enum

    ''' <summary>某个版本的整合包检查结果。</summary>
    Public Class PackUpdateResult
        Public State As PackUpdateStates = PackUpdateStates.Unknown
        ''' <summary>可更新时对应的最新版本。</summary>
        Public Latest As ResourceVersion = Nothing
    End Class

    '以版本文件夹（规范化后）为键
    Private ReadOnly UpdateResults As New ConcurrentDictionary(Of String, PackUpdateResult)

    ''' <summary>取某个版本的检查结果，没有则返回 Unknown。</summary>
    Public Function GetUpdateResult(VersionFolder As String) As PackUpdateResult
        Dim Result As PackUpdateResult = Nothing
        If UpdateResults.TryGetValue(NormalizeKey(VersionFolder), Result) AndAlso Result IsNot Nothing Then Return Result
        Return New PackUpdateResult()
    End Function

    Private Function NormalizeKey(VersionFolder As String) As String
        Return PathUtils.ForCompare(VersionFolder).TrimEnd("\")
    End Function

    Private Sub SetResult(VersionFolder As String, State As PackUpdateStates, Optional Latest As ResourceVersion = Nothing)
        Dim Result As New PackUpdateResult With {.State = State, .Latest = Latest}
        UpdateResults(NormalizeKey(VersionFolder)) = Result
    End Sub

    ''' <summary>这个版本是不是有待更新的整合包。</summary>
    Public Function HasUpdate(VersionFolder As String) As Boolean
        Return GetUpdateResult(VersionFolder).State = PackUpdateStates.Outdated
    End Function

    ''' <summary>
    ''' 取某个整合包在同一个游戏版本下的全部版本文件，按发布时间从新到旧。
    ''' <para>
    ''' 面板与整合包安装页共用同一份文件列表缓存，来回切换不会重复请求。
    ''' </para>
    ''' </summary>
    Public Function ListPackVersions(Source As ModpackSource) As List(Of ResourceVersion)
        If Source Is Nothing OrElse String.IsNullOrWhiteSpace(Source.ProjectId) Then Return New List(Of ResourceVersion)
        Dim Platform As ResourcePlatforms = PlatformOf(Source.Platform)
        If Not Platform.Flags.IsSingle Then Throw New Exception("无法识别这个整合包的来源平台：" & Source.Platform)
        Dim All As List(Of ResourceVersion) = ResourceVersion.FromProjectId(Source.ProjectId, Platform, LoadDependencies:=False)
        '只留同一个游戏版本的，这里不做任何回退。
        '整合包跳到别的 MC 版本就等于换了个包：切过去会得到一个加载器与模组全错位的版本，
        '所以宁可列表是空的，也不能把跨版本的包摆出来让用户点。
        Dim GameVersion As String = Source.GameVersion
        Dim Matched As List(Of ResourceVersion)
        If String.IsNullOrWhiteSpace(GameVersion) Then
            Logger.Warn($"整合包 {Source.ProjectName} 没有记录游戏版本，无法筛选可切换的版本")
            Matched = New List(Of ResourceVersion)
        Else
            Matched = All.Where(Function(V) V.GameVersions.Any(
                Function(G) String.Equals(G, GameVersion, StringComparison.OrdinalIgnoreCase))).ToList
        End If
        If Not Matched.Any() Then Logger.Warn($"整合包 {Source.ProjectName} 没有匹配 {GameVersion} 的文件")
        Return Matched.OrderByDescending(Function(V) V.ReleaseDate).ToList()
    End Function

#End Region

#Region "检查"

    ''' <summary>启动后静默检查所有整合包。只跑一次，失败不影响使用。</summary>
    Public Sub CheckAllInBackground()
        If IsCheckingAll Then Return
        IsCheckingAll = True
        RunInThread(
        Sub()
            Try
                '等版本列表就绪，否则一个版本都拿不到
                Dim Waited As Integer = 0
                Do While McInstanceList Is Nothing OrElse Not McInstanceList.Any() OrElse McInstanceListLoader.State = LoadState.Loading
                    Thread.Sleep(500)
                    Waited += 1
                    If Waited > 120 Then Return '最多等一分钟
                Loop
                Dim Instances As New List(Of McInstance)
                For Each Card In McInstanceList.Values
                    For Each Instance In Card
                        If Instance.State = McInstance.McInstanceState.Error Then Continue For
                        If Instance.ModpackSource Is Nothing Then Continue For
                        Instances.Add(Instance)
                    Next
                Next
                If Not Instances.Any() Then
                    Logger.Info("没有需要检查更新的整合包")
                    Return
                End If
                Logger.Info($"开始检查 {Instances.Count} 个整合包的更新")
                For Each Instance In Instances
                    Try
                        CheckOneInternal(Instance)
                    Catch ex As Exception
                        Logger.Warn(ex, $"检查整合包更新失败（{Instance.Name}）")
                    End Try
                Next
                '标识可能从「整合包」变成「可更新」，一律重画一次
                RunInUi(Sub() RefreshInstanceList())
            Catch ex As Exception
                Logger.Warn(ex, "检查整合包更新时出错")
            Finally
                IsCheckingAll = False
            End Try
        End Sub)
    End Sub
    Private IsCheckingAll As Boolean = False

    ''' <summary>单个整合包的用户主动检查。会在界面上给出结果提示。</summary>
    Public Sub CheckOne(Instance As McInstance, Optional ShowHint As Boolean = True)
        If Instance Is Nothing OrElse Instance.ModpackSource Is Nothing Then Return
        Dim Source As ModpackSource = Instance.ModpackSource
        If ShowHint Then Hint($"正在检查 {Instance.Name} 的更新……", HintType.Blue, False)
        SetResult(Instance.PathVersion, PackUpdateStates.Checking)
        RefreshInstanceList()
        RunInThread(
        Sub()
            Dim Outdated As Boolean = False
            Dim Message As String = ""
            Try
                Outdated = CheckOneInternal(Instance)
                Message = If(Outdated,
                    $"{Instance.Name} 有新的整合包版本：{VersionText(GetUpdateResult(Instance.PathVersion).Latest)}",
                    $"{Instance.Name} 已经是最新的整合包版本")
            Catch ex As Exception
                Logger.Warn(ex, $"检查整合包更新失败（{Instance.Name}）")
                Message = $"检查 {Instance.Name} 的更新失败：{ex.Message}"
                SetResult(Instance.PathVersion, PackUpdateStates.Failed)
            End Try
            RunInUi(
            Sub()
                RefreshInstanceList()
                If Not ShowHint Then Return
                '查到新版本就直接把更新确认摆出来：只丢一句提示，用户还得再点一次按钮才知道要干什么
                If Outdated AndAlso GetUpdateResult(Instance.PathVersion).Latest IsNot Nothing Then
                    StartUpdate(Instance)
                Else
                    Hint(Message, HintType.Blue)
                End If
            End Sub)
        End Sub)
    End Sub

    ''' <summary>
    ''' 检查一个整合包并写回结果，返回状态是否发生了变化。必须在工作线程调用。
    ''' </summary>
    Private Function CheckOneInternal(Instance As McInstance) As Boolean
        Dim Source As ModpackSource = Instance.ModpackSource
        Dim Latest As ResourceVersion = FindLatest(Source)
        Dim After As PackUpdateStates
        If Latest Is Nothing Then
            '远端已经没有这个游戏版本的包了，按“没有新版本”处理
            After = PackUpdateStates.Latest
        ElseIf SameFile(Latest.Id, Source.VersionId) Then
            After = PackUpdateStates.Latest
        Else
            '整合包普遍没有版本号，没法比大小：同游戏版本下发布时间最新的那个就是最新版，
            '它不是当前装的那个文件，就说明有更新。
            After = PackUpdateStates.Outdated
        End If
        SetResult(Instance.PathVersion, After, If(After = PackUpdateStates.Outdated, Latest, Nothing))
        Logger.Info($"整合包更新检查：{Instance.Name} → {After}（当前 {Source.VersionName}，远端 {VersionText(Latest)}）")
        '返回「有没有新版本」，不是「状态有没有变化」：
        '调用方拿它决定要不要弹更新确认，从未知变最新也会让状态变化，但那不代表有更新。
        Return After = PackUpdateStates.Outdated
    End Function

    ''' <summary>比较两个平台文件 ID，忽略空白与大小写。</summary>
    Private Function SameFile(A As String, B As String) As Boolean
        Return String.Equals(If(A, "").Trim(), If(B, "").Trim(), StringComparison.OrdinalIgnoreCase)
    End Function

    ''' <summary>
    ''' 找到与当前游戏版本对应的最新整合包版本。
    ''' <para>
    ''' 只认同一个 Minecraft 版本：整合包如果跳到别的游戏版本，就不算这个整合包的新版本。
    ''' </para>
    ''' </summary>
    Public Function FindLatest(Source As ModpackSource) As ResourceVersion
        If Source Is Nothing Then Return Nothing
        Dim Platform As ResourcePlatforms = PlatformOf(Source.Platform)
        If Not Platform.Flags.IsSingle Then Return Nothing
        Dim Versions As List(Of ResourceVersion) = ResourceVersion.FromProjectId(Source.ProjectId, Platform, LoadDependencies:=False)
        Dim GameVersion As String = Source.GameVersion
        '整合包普遍不填版本号，能用来排序的只有发布时间，
        '所以「同游戏版本下发布时间最新的那个文件」就是最新版。
        Dim Matched = Versions.
            Where(Function(V) String.IsNullOrWhiteSpace(GameVersion) OrElse
                V.GameVersions.Any(Function(G) String.Equals(G, GameVersion, StringComparison.OrdinalIgnoreCase))).
            OrderByDescending(Function(V) V.ReleaseDate).
            ToList()
        If Not Matched.Any() Then
            '清单里的游戏版本写法可能和本地记录不一致（作者改过、带后缀等），
            '退回整份文件列表，宁可多报一次也不要漏报。
            Logger.Warn($"整合包 {Source.ProjectName} 没有匹配 {GameVersion} 的文件，改用全部文件判断最新版")
            Matched = Versions.OrderByDescending(Function(V) V.ReleaseDate).ToList()
        End If
        If Not Matched.Any() Then Return Nothing
        Dim Latest As ResourceVersion = Matched(0)
        Logger.Info($"整合包 {Source.ProjectName}：候选 {Matched.Count} 个文件，最新为 {VersionText(Latest)}（{Latest.Id}，发布于 {Latest.ReleaseDate:yyyy-MM-dd}）")
        Return Latest
    End Function

    ''' <summary>把平台名转成枚举，无法识别时返回一个多值标志（调用方应当放弃）。</summary>
    Public Function PlatformOf(Name As String) As ResourcePlatforms
        Select Case Name
            Case "CurseForge" : Return ResourcePlatforms.CurseForge
            Case "Modrinth" : Return ResourcePlatforms.Modrinth
            Case Else : Return ResourcePlatforms.Any '多值标志，调用方会用 IsSingle 判断并放弃
        End Select
    End Function

    ''' <summary>重画版本列表，让标识与按钮状态跟上。</summary>
    Private Sub RefreshInstanceList()
        Try
            '不判断当前页：检查结果可能在别的页面上拿到，列表必须重画才看得到新标识
            LoaderFolderRun(McInstanceListLoader, McFolderSelected, LoaderFolderRunType.ForceRun, MaxDepth:=1, ExtraPath:="versions\")
        Catch ex As Exception
            Logger.Warn(ex, "刷新版本列表失败")
        End Try
    End Sub

#End Region

#Region "更新流程"

    ''' <summary>更新到最新版整合包。会先确认，再建立任务。</summary>
    Public Sub StartUpdate(Instance As McInstance)
        If Instance Is Nothing Then Return
        StartSwitch(Instance, GetUpdateResult(Instance.PathVersion).Latest)
    End Sub

    ''' <summary>
    ''' 用一个本地的整合包文件覆盖当前版本。用于没有来源记录、或来源已失效的版本：
    ''' 用户自己把更新包拖进来，走和在线切换完全相同的提交与回滚流程。
    ''' </summary>
    ''' <param name="PackFile">用户提供的整合包文件。</param>
    ''' <param name="SkipConfirm">
    ''' 为 True 时不再弹确认框，直接开始。给「调用方自己已经确认过」的场景用，
    ''' 避免同一件事问两遍。
    ''' </param>
    Public Function StartApplyPack(Instance As McInstance, PackFile As String, Optional OnDone As Action = Nothing,
                                   Optional SkipConfirm As Boolean = False) As Boolean
        If Instance Is Nothing OrElse String.IsNullOrWhiteSpace(PackFile) Then Return False
        If Not FileUtils.Exists(PackFile) Then
            Hint("找不到这个整合包文件", HintType.Red)
            Return False
        End If
        If McInstanceLock.IsLocked(Instance) Then
            Hint("该版本正在被修改，请稍后再更新！", HintType.Red)
            Return False
        End If
        If Not SkipConfirm Then
            Dim ConfirmText As String =
                $"是否用「{PathUtils.GetLastPart(PackFile)}」覆盖版本「{Instance.Name}」？" & vbCrLf & vbCrLf &
                "存档不受影响。但整合包自带的模组与配置会被整体替换，你自己添加的模组也不会保留（不会为它们做备份）。" & vbCrLf &
                "中途出错会自动回滚到当前版本。"
            If MyMsgBox(ConfirmText, "用整合包更新", "更新", "取消", IsWarn:=True) <> 1 Then Return False
        End If

        Dim VersionFolder As String = Instance.PathVersion
        Dim Recovery = PrepareRecoveryForUpdate(Instance, VersionFolder)
        If Not Recovery.Success Then
            Hint("无法开始更新：" & Recovery.ErrorMessage, HintType.Red)
            Return False
        End If
        If Recovery.DidRollback Then Hint("已恢复上次未完成的整合包更新", HintType.Blue, False)
        Dim OldSource As ModpackSource = Instance.ModpackSource
        '解压后的清单会给出游戏版本；先用当前版本顶替，准备阶段再按清单校正
        Dim GameVersion As String = If(OldSource IsNot Nothing AndAlso Not String.IsNullOrWhiteSpace(OldSource.GameVersion),
                                       OldSource.GameVersion, Instance.Version.VanillaName)
        Dim TaskStatus As New PackUpdateTaskStatus

        Dim WorkFolder As String = NormalizeModpackFolder(RequestTaskTempFolder())
        Dim LocalPack As String = WorkFolder & "manual." & If(PathUtils.GetExtension(PackFile) = "mrpack", "mrpack", "zip")
        Dim ExtractFolder As String = WorkFolder & "extract\"
        Dim StagingRoot As String = WorkFolder & "staging\"
        Dim OverrideStage As String = WorkFolder & "overrides\"
        Dim Plan As New PackUpdateStagingPlan
        '记录本次实际用到的来源：清单里没写工程信息就留 Nothing，不臆造
        Dim NewSource As ModpackSource = Nothing

        Dim Loaders As New List(Of LoaderBase)
        '1. 拷贝用户选的文件（不能动原文件，后面要解压、也可能被用户同时删除）
        Loaders.Add(New LoaderTask(Of Integer, Integer)("读取整合包文件",
            Sub(Task)
                DirectoryUtils.Create(WorkFolder)
                FileUtils.Copy(PackFile, LocalPack)
            End Sub) With {.ProgressWeight = 0.5, .Block = True})
        '2. 解压、准备模组清单与配置暂存区（此时不动游戏文件）
        Loaders.Add(New LoaderTask(Of Integer, List(Of NetFile))("解析整合包",
            Sub(Task)
                Task.Output = PrepareUpdate(Task, LocalPack, ExtractFolder, StagingRoot, OverrideStage, GameVersion, Plan)
            End Sub) With {.ProgressWeight = 3, .Block = True})
        '3. 加载器换成暂不支持的种类时，必须在动游戏文件之前就停下
        '输入输出都用 List(Of NetFile)：LoaderCombo 只认 LoaderTask 的 Output 作为下一个加载器的 Input，
        '写成 Integer 会把它截断，导致后面的「下载新的模组」拿到 Nothing、一个文件都不下。
        Loaders.Add(New LoaderTask(Of List(Of NetFile), List(Of NetFile))("检查模组加载器",
            Sub(Task)
                CheckLoaderSwitch(Instance, ExtractFolder)
                Task.Output = Task.Input '原样透传给下游的下载加载器
            End Sub) With {.ProgressWeight = 0.1, .Show = False})
        '4. 下载模组到暂存区
        Loaders.Add(New LoaderDownload("下载新的模组", New List(Of NetFile)) With {.ProgressWeight = 6, .Block = True})
        '5. 全部就绪后才提交
        Loaders.Add(New LoaderTask(Of Integer, Integer)("覆盖到当前版本",
            Sub(Task)
                '清单里带了工程信息才记录来源：这样更新完就能认回自己是从哪下的
                NewSource = ReadSourceFromPack(ExtractFolder, GameVersion)
                CommitSwitch(Task, Instance, VersionFolder, StagingRoot & "mods\", OverrideStage, ExtractFolder,
                             GameVersion, NewSource, Plan, TaskStatus)
            End Sub) With {.ProgressWeight = 8, .Block = True})

        Dim LoaderName As String = $"整合包更新：{Instance.Name} "
        If LoaderTaskbar.Any(Function(L) L.Name = LoaderName) Then
            Hint("该整合包正在更新中！", HintType.Red)
            Return False
        End If

        Dim Combo As New LoaderCombo(Of String)(LoaderName, Loaders) With
            {.OnStateChanged = Sub(L) UpdateState(L, TaskStatus)}
        Dim Worker As New RedoableWorker(Sub() Combo.WaitForExit(VersionFolder))
        If Not McInstanceLock.TryAcquire(Worker, VersionFolder) Then
            Hint("该版本正在被修改，请稍后再更新！", HintType.Red)
            Try
                DirectoryUtils.Delete(WorkFolder)
            Catch
            End Try
            Return False
        End If
        AddHandler Worker.Stopped,
            Sub()
                ' WaitForExit 返回时工作线程上的所有加载器都已结束，再清理不会再撞到占用中的临时文件。
                Try
                    DirectoryUtils.Delete(WorkFolder)
                Catch ex As Exception
                    Logger.Warn(ex, "清理整合包更新临时目录失败")
                End Try
                RunInUi(
                Sub()
                    LoaderFolderRun(McInstanceListLoader, McFolderSelected, LoaderFolderRunType.ForceRun, MaxDepth:=1, ExtraPath:="versions")
                    If OnDone IsNot Nothing Then OnDone()
                End Sub)
            End Sub
        Worker.Start()
        LoaderTaskbarAdd(Combo)
        FrmMain.BtnExtraDownload.ShowRefresh()
        FrmMain.PageChange(FormMain.PageType.TaskManager)
        Return True
    End Function

    ''' <summary>
    ''' 从用户提供的整合包里读出工程信息。读不到就返回 Nothing——
    ''' 宁可让这个版本继续「未识别」，也不要把一个错误的工程 ID 记进去。
    ''' </summary>
    Private Function ReadSourceFromPack(ExtractFolder As String, GameVersion As String) As ModpackSource
        Try
            Dim Manifest As JObject = ReadPackManifest(FindPackRoot(ExtractFolder), ExtractFolder)
            If Manifest Is Nothing Then Return Nothing
            '只有 CurseForge 清单会在根上写 projectID / fileID
            Dim ProjectId As String = If(Manifest("projectID"), "").ToString.Trim()
            Dim FileId As String = If(Manifest("fileID"), "").ToString.Trim()
            If ProjectId = "" Then Return Nothing
            Dim Name As String = If(Manifest("name"), "").ToString.Trim()
            If Name = "" Then Name = "整合包 " & ProjectId
            Logger.Info($"整合包更新：从清单读到工程 {Name}（{ProjectId}），记录为 CurseForge 来源")
            Return New ModpackSource With {
                .Platform = ResourcePlatforms.CurseForge.ToString,
                .ProjectId = ProjectId,
                .ProjectName = Name,
                .VersionId = If(FileId = "", "", FileId),
                .VersionName = If(FileId = "", "手动更新", "file " & FileId),
                .GameVersion = GameVersion,
                .VersionDate = Date.Now,
                .Url = $"https://www.curseforge.com/minecraft/modpacks/{ProjectId}"}
        Catch ex As Exception
            Logger.Warn(ex, "从整合包清单读取工程信息失败")
            Return Nothing
        End Try
    End Function

    ''' <summary>
    ''' 把整合包切换到指定版本。会先确认，再建立任务。
    ''' <para>
    ''' 下载、解压、下载新模组全部在临时目录完成，在此之前不碰任何游戏文件；
    ''' 真正提交时才替换 mods 并换加载器，任何一步失败都会回滚到切换前。
    ''' 存档与个人文件全程不参与，也不会被备份。
    ''' </para>
    ''' </summary>
    Public Function StartSwitch(Instance As McInstance, Target As ResourceVersion, Optional OnDone As Action = Nothing) As Boolean
        If Instance Is Nothing Then Return False
        Dim Source As ModpackSource = Instance.ModpackSource
        If Source Is Nothing Then Return False
        If Target Is Nothing Then
            Hint("没有可切换的整合包版本", HintType.Red)
            Return False
        End If
        If McInstanceLock.IsLocked(Instance) Then
            Hint("该版本正在被修改，请稍后再切换！", HintType.Red)
            Return False
        End If
        Dim FromText As String = If(String.IsNullOrWhiteSpace(Source.VersionName), "未知版本", Source.VersionName)
        Dim ToText As String = VersionText(Target)
        If SameFile(Target.Id, Source.VersionId) Then
            Hint($"当前已经是 {ToText} 了", HintType.Blue)
            Return False
        End If
        Dim ConfirmText As String =
            $"是否把「{Instance.Name}」切换到整合包版本 {ToText}？" & vbCrLf &
            $"当前版本：{FromText}" & vbCrLf & vbCrLf &
            "存档不受影响。但整合包自带的模组与配置会被新版本整体替换，你自己添加的模组也不会保留（不会为它们做备份）。" & vbCrLf &
            "切换中途出错会自动回滚到当前版本。"
        If MyMsgBox(ConfirmText, "切换整合包版本", "切换", "取消", IsWarn:=True) <> 1 Then Return False

        Dim VersionFolder As String = Instance.PathVersion
        Dim Recovery = PrepareRecoveryForUpdate(Instance, VersionFolder)
        If Not Recovery.Success Then
            Hint("无法开始切换：" & Recovery.ErrorMessage, HintType.Red)
            Return False
        End If
        If Recovery.DidRollback Then
            Hint("已恢复上次未完成的整合包更新", HintType.Blue, False)
            Dim RefreshedSource As ModpackSource = Instance.ModpackSource
            If RefreshedSource IsNot Nothing Then Source = RefreshedSource
        End If
        Dim GameVersion As String = Source.GameVersion
        If String.IsNullOrWhiteSpace(GameVersion) Then GameVersion = Instance.Version.VanillaName
        Dim TaskStatus As New PackUpdateTaskStatus

        '安装包、解压目录、模组暂存区、配置暂存区全在任务临时目录，流程结束时清掉
        Dim WorkFolder As String = NormalizeModpackFolder(RequestTaskTempFolder())
        Dim PackFile As String = WorkFolder & "switch." & If(Source.Platform = "CurseForge", "zip", "mrpack")
        Dim ExtractFolder As String = WorkFolder & "extract\"
        Dim StagingRoot As String = WorkFolder & "staging\"
        Dim OverrideStage As String = WorkFolder & "overrides\"
        Dim Plan As New PackUpdateStagingPlan

        Dim NewSource As New ModpackSource With {
            .Platform = Source.Platform,
            .ProjectId = Source.ProjectId,
            .ProjectName = Source.ProjectName,
            .VersionId = Target.Id,
            .VersionName = ToText,
            .GameVersion = GameVersion,
            .VersionDate = Target.ReleaseDate,
            .Url = Source.Url}

        Dim Loaders As New List(Of LoaderBase)
        '1. 下载目标版本的安装包
        Loaders.Add(New LoaderDownload("下载整合包 " & ToText,
            {Target.ToNetFile(PackFile, ResourceVersion.DownloadReason.Update, GameVersion, Target.ModLoaders)}) With
            {.ProgressWeight = Math.Max(3, Target.Size / 1024 / 1024 / 6), .Block = True})
        '2. 解压安装包，准备模组清单与配置暂存区（此时不动游戏文件）
        Loaders.Add(New LoaderTask(Of Integer, List(Of NetFile))("解析新的安装包",
            Sub(Task)
                Task.Output = PrepareUpdate(Task, PackFile, ExtractFolder, StagingRoot, OverrideStage, GameVersion, Plan)
            End Sub) With {.ProgressWeight = 3, .Block = True})
        '3. 加载器换成暂不支持的种类时，必须在动游戏文件之前就停下
        '输入输出都用 List(Of NetFile)：LoaderCombo 只认 LoaderTask 的 Output 作为下一个加载器的 Input，
        '写成 Integer 会把它截断，导致后面的「下载新的模组」拿到 Nothing、一个文件都不下。
        Loaders.Add(New LoaderTask(Of List(Of NetFile), List(Of NetFile))("检查模组加载器",
            Sub(Task)
                CheckLoaderSwitch(Instance, ExtractFolder)
                Task.Output = Task.Input '原样透传给下游的下载加载器
            End Sub) With {.ProgressWeight = 0.1, .Show = False})
        '4. 下载新的模组到暂存区
        Loaders.Add(New LoaderDownload("下载新的模组", New List(Of NetFile)) With {.ProgressWeight = 6, .Block = True})
        '5. 全部就绪后才提交：换模组、覆盖配置、换加载器、写来源
        Loaders.Add(New LoaderTask(Of Integer, Integer)("切换到新版本",
            Sub(Task)
                CommitSwitch(Task, Instance, VersionFolder, StagingRoot & "mods\", OverrideStage, ExtractFolder,
                             GameVersion, NewSource, Plan, TaskStatus)
            End Sub) With {.ProgressWeight = 8, .Block = True})

        Dim LoaderName As String = $"整合包切换：{Instance.Name} "
        If LoaderTaskbar.Any(Function(L) L.Name = LoaderName) Then
            Hint("该整合包正在切换中！", HintType.Red)
            Return False
        End If

        '不能用 McInstallState：它在失败时会删掉 Loader.Input，而这里 Input 就是版本文件夹本身，
        '一旦失败就会连存档一起清掉。这里只允许清理自己的临时目录。
        Dim Combo As New LoaderCombo(Of String)(LoaderName, Loaders) With
            {.OnStateChanged = Sub(L) UpdateState(L, TaskStatus)}
        Dim Worker As New RedoableWorker(Sub() Combo.WaitForExit(VersionFolder))
        If Not McInstanceLock.TryAcquire(Worker, VersionFolder) Then
            Hint("该版本正在被修改，请稍后再切换！", HintType.Red)
            Try
                DirectoryUtils.Delete(WorkFolder)
            Catch
            End Try
            Return False
        End If
        AddHandler Worker.Stopped,
            Sub()
                '位置必须等 Combo.WaitForExit 真正返回之后再删，固定延时无法证明加载线程已经结束。
                Try
                    DirectoryUtils.Delete(WorkFolder)
                Catch ex As Exception
                    Logger.Warn(ex, "清理整合包切换临时目录失败")
                End Try
                RunInUi(
                Sub()
                    '来源刚被改写，但内存里有两层旧值必须一起作废：
                    '1) Provider 自己缓存的 config.json（跨实例共享同一个 Provider，只在构造时读过一次文件）
                    '2) McInstance 里缓存的 ModpackSource
                    '只换实例不清 Provider 的话，新实例读出来仍然是旧来源，
                    '界面就会一直把「当前」标在切换前的那一行，必须重启才正常。
                    Try
                        GetProvider(VersionFolder).DiscardCache()
                    Catch ex As Exception
                        Logger.Warn(ex, "丢弃整合包来源缓存失败")
                    End Try
                    If PageInstanceLeft.Instance IsNot Nothing AndAlso
                       PathUtils.IsSame(PageInstanceLeft.Instance.PathVersion, VersionFolder) Then
                        PageInstanceLeft.Instance = New McInstance(VersionFolder).Load()
                    End If
                    LoaderFolderRun(McInstanceListLoader, McFolderSelected, LoaderFolderRunType.ForceRun, MaxDepth:=1, ExtraPath:="versions\")
                    If OnDone IsNot Nothing Then OnDone()
                End Sub)
            End Sub
        Worker.Start()
        LoaderTaskbarAdd(Combo)
        FrmMain.BtnExtraDownload.ShowRefresh()
        FrmMain.PageChange(FormMain.PageType.TaskManager)
        Return True
    End Function

    ''' <summary>
    ''' 更新任务的状态回调。
    ''' <para>
    ''' 刻意不复用 McInstallState：那套逻辑失败时会删除 Loader.Input，
    ''' 对整合包更新来说 Input 是版本文件夹，删掉就连存档一起没了。
    ''' 这里只展示状态；临时目录由 Worker.Stopped 在工作线程真正结束后清理。
    ''' </para>
    ''' </summary>
    Private Sub UpdateState(Loader As LoaderBase, Status As PackUpdateTaskStatus)
        RunInUi(
        Sub()
            Try
                Select Case Loader.State
                    Case LoadState.Finished
                        Hint($"{Loader.Name}成功！", HintType.Green)
                    Case LoadState.Failed
                        Dim Message As String = If(Status IsNot Nothing AndAlso Status.Outcome <> "",
                                                   Status.Outcome, Loader.Error.GetDisplay(False))
                        Hint($"{Loader.Name}失败：{Message}", HintType.Red)
                    Case LoadState.Canceled
                        Dim Message As String = If(Status IsNot Nothing AndAlso Status.Outcome <> "",
                                                   Status.Outcome, "游戏文件未改动")
                        Hint($"{Loader.Name}已取消：{Message}", HintType.Blue)
                    Case Else
                        Return
                End Select
                LoaderFolderRun(McInstanceListLoader, McFolderSelected, LoaderFolderRunType.ForceRun, MaxDepth:=1, ExtraPath:="versions\")
            Catch ex As Exception
                Logger.Warn(ex, "处理整合包更新状态失败")
            End Try
        End Sub)
    End Sub

    ''' <summary>
    ''' 解压新包，生成模组下载清单（目标指向暂存区），并把配置复制到暂存区。
    ''' <para>
    ''' 这一步完全不碰游戏目录：模组要等全部下载成功后才替换，
    ''' 否则下载失败会留下一个被清空 mods 却装不回模组的版本。
    ''' </para>
    ''' </summary>
    Private Function PrepareUpdate(Task As LoaderTask(Of Integer, List(Of NetFile)),
                                   PackFile As String, ExtractFolder As String,
                                   StagingRoot As String, OverrideStage As String,
                                   GameVersion As String, Plan As PackUpdateStagingPlan) As List(Of NetFile)
        '所有根目录先规范化；配置目标必须从带结尾分隔符的暂存根目录派生。
        ExtractFolder = NormalizeModpackFolder(ExtractFolder)
        StagingRoot = NormalizeModpackFolder(StagingRoot)
        OverrideStage = NormalizeModpackFolder(OverrideStage)
        Dim StagingMods As String = StagingRoot & "mods\"
        Plan.ExpectedDownloads.Clear()
        Plan.ExpectedOverrides.Clear()
        DirectoryUtils.Delete(ExtractFolder)
        DirectoryUtils.Delete(StagingRoot)
        DirectoryUtils.Delete(OverrideStage)
        FileUtils.ExtractToDirectory(PackFile, ExtractFolder, Task.CreateCancellationToken(),
                                     Task.CreateSyncProgressProvider(ToPercentage:=0.5))
        Dim BaseFolder As String = NormalizeModpackFolder(FindPackRoot(ExtractFolder))
        Dim Manifest As JObject = ReadPackManifest(BaseFolder, ExtractFolder)
        If Manifest Is Nothing Then Throw New Exception("解压后的整合包里找不到 manifest.json 或 modrinth.index.json，无法确定模组清单")
        If Manifest("files") Is Nothing Then Throw New Exception("整合包清单里没有 files 项，无法确定要下载哪些模组")
        DirectoryUtils.Create(StagingMods)
        DirectoryUtils.Create(OverrideStage)
        Task.Progress = 0.6
        '配置全部先复制到暂存区；任何文件写不进去都必须中止。复制成功不代表可以忽略失败。
        Dim OverrideFolders As New List(Of String)
        CollectOverrideFolders(BaseFolder, ExtractFolder, OverrideFolders)
        For Each OverrideFolder In OverrideFolders
            If Not DirectoryUtils.Exists(OverrideFolder) Then Continue For
            For Each Relative In EnumerateOverrideFiles(OverrideFolder)
                If IsProtectedPath(Relative) Then
                    Logger.Info($"整合包更新：保留受保护的存档或来源记录，不覆盖 {Relative}")
                    Continue For
                End If
                Dim TargetFile As String = Nothing
                If Not TryResolveModpackChild(OverrideStage, Relative, TargetFile) Then
                    Throw New Exception($"整合包配置路径无效，无法安全暂存：{Relative}")
                End If
                Try
                    DirectoryUtils.Create(PathUtils.RemoveLastPart(TargetFile))
                    FileUtils.Copy(PathUtils.AddSlashSuffix(OverrideFolder) & Relative, TargetFile)
                Catch ex As Exception
                    Throw New Exception($"暂存整合包配置失败：{Relative}", ex)
                End Try
                Plan.ExpectedOverrides.Add(GetModpackRelativePath(OverrideStage, TargetFile))
            Next
        Next
        '逐一核对计划中的配置都已真正落到暂存目录，避免把失败当成功带入提交阶段。
        For Each Relative In Plan.ExpectedOverrides
            Dim Expected As String = Nothing
            If Not TryResolveModpackChild(OverrideStage, Relative, Expected) OrElse Not FileUtils.Exists(Expected) Then
                Throw New Exception($"整合包配置未完整暂存，已中止更新：{Relative}")
            End If
        Next
        Logger.Info($"整合包更新：已暂存 {Plan.ExpectedOverrides.Count} 个配置文件")
        Task.Progress = 0.75
        '按新清单生成全部待安装文件的下载信息，目标保持在暂存区镜像目录。
        Dim Files As New List(Of NetFile)
        Dim TargetVersion As New McVersion(GameVersion)
        For Each Loader In InstanceModLoaders(Manifest)
            If Loader.Key = ModLoaders.None Then Continue For
            TargetVersion.ModLoaderVersions(Loader.Key) = Loader.Value
        Next
        Dim SkippedOptional As Integer = 0
        If MeaningItIsCurseForge(Manifest) Then
            'CurseForge 清单里只有 fileID，必须批量换成下载地址：一个文件一次请求会被限流。
            Dim FileIds As New List(Of String)
            For Each Entry In Manifest("files")
                If Entry("required") IsNot Nothing AndAlso Not Entry("required").ToObject(Of Boolean) Then
                    SkippedOptional += 1
                    Logger.Info($"整合包更新：跳过清单标为可选的文件，fileID {Entry("fileID")}")
                    Continue For
                End If
                Dim FileId As String = If(Entry("fileID"), "").ToString.Trim
                If FileId = "" Then Throw New Exception("CurseForge 整合包清单中有必需的模组缺少 fileID，无法验证完整性，已中止更新。")
                FileIds.Add(FileId)
            Next
            '暂存根是父级，CurseForge 分支会按资源类型自己拼 mods / resourcepacks / shaderpacks 子目录。
            For Each Item In BuildCurseForgeNetFiles(FileIds, StagingRoot, GameVersion, TargetVersion)
                Dim RelativePath As String = GetModpackRelativePath(StagingRoot, Item.LocalPath)
                If IsProtectedPath(RelativePath) Then
                    Logger.Info($"整合包更新：跳过会触及存档或来源记录的清单文件：{RelativePath}")
                    Continue For
                End If
                If Not Plan.ExpectedDownloads.Add(Item.LocalPath) Then
                    Throw New Exception($"整合包清单中有多个必需文件指向同一目标，无法保证全部安装：{RelativePath}")
                End If
                Files.Add(Item)
            Next
        Else
            'Modrinth 清单 files 可按相对路径放模组、资源包、配置等任意文件，不只是 mods/。
            Dim EntryIndex As Integer = -1
            For Each Entry In Manifest("files")
                EntryIndex += 1
                'env 只声明客户端是否需要该文件，不影响真实目标路径。
                If Entry("env") IsNot Nothing AndAlso Entry("env")("client") IsNot Nothing Then
                    Dim Client As String = Entry("env")("client").ToString.Trim.ToLowerInvariant
                    If Client = "optional" OrElse Client = "unsupported" Then
                        SkippedOptional += 1
                        Logger.Info($"整合包更新：跳过清单标为 {Client} 的文件：{Entry("path")}")
                        Continue For
                    End If
                End If
                Dim RawPath As String = If(Entry("path"), "").ToString
                Dim TargetPath As String = Nothing
                If Not TryResolveModpackChild(StagingRoot, RawPath, TargetPath) Then
                    Throw New Exception($"Modrinth 整合包清单第 {EntryIndex + 1} 项文件路径无效，已中止更新：{RawPath}")
                End If
                Dim RelativePath As String = GetModpackRelativePath(StagingRoot, TargetPath)
                If IsProtectedPath(RelativePath) Then
                    Logger.Info($"整合包更新：跳过会触及存档或来源记录的清单文件：{RelativePath}")
                    Continue For
                End If
                Dim DownloadsToken As JArray = TryCast(Entry("downloads"), JArray)
                If DownloadsToken Is Nothing Then Throw New Exception($"Modrinth 清单文件缺少下载地址：{RelativePath}")
                Dim Urls As List(Of String) = DownloadsToken.
                    Select(Function(U) If(U, "").ToString.Trim).
                    Where(Function(U) U <> "").
                    SelectMany(Function(U) ResourceVersion.ParseCurseForgeDownloadUrls(U)).
                    Where(Function(U) Not String.IsNullOrWhiteSpace(U)).
                    Distinct(StringComparer.OrdinalIgnoreCase).ToList()
                If Not Urls.Any() Then Throw New Exception($"Modrinth 清单文件没有可用的下载地址：{RelativePath}")
                Dim HashesToken = Entry("hashes")
                Dim Hash As String = If(HashesToken IsNot Nothing AndAlso HashesToken("sha1") IsNot Nothing, HashesToken("sha1").ToString(), "").Trim
                If Hash = "" Then Throw New Exception($"Modrinth 清单文件缺少 SHA1 校验值，无法验证下载完整性：{RelativePath}")
                If Not Plan.ExpectedDownloads.Add(TargetPath) Then
                    Throw New Exception($"整合包清单中有多个必需文件指向同一目标，无法保证全部安装：{RelativePath}")
                End If
                Files.Add(New NetFile(Urls, TargetPath, New FileChecker With {.Hash = Hash}, True))
            Next
        End If
        If Files.Count <> Plan.ExpectedDownloads.Count Then
            Throw New Exception($"整合包下载计划不一致：生成 {Files.Count} 条下载项，但只登记了 {Plan.ExpectedDownloads.Count} 个目标文件，已中止更新。")
        End If
        Logger.Info($"整合包更新：已生成 {Files.Count} 条必需文件下载项（跳过可选/客户端不支持的文件 {SkippedOptional} 项），暂存 {Plan.ExpectedOverrides.Count} 个配置文件")
        Return Files
    End Function

    ''' <summary>
    ''' 提交一次整合包版本切换。全部危险操作都在这里，任何一步失败都回滚本次已做的改动。
    ''' <para>
    ''' 提交前先核对全部已下载文件并备份待覆盖的旧配置。模组靠目录改名替换，
    ''' 旧模组留在同盘的 mods.old 供退回；版本 JSON、PCL 配置和配置备份写入持久恢复目录，
    ''' 回滚不完整时跨重启保留。存档目录（saves）与来源记录不参与覆盖。
    ''' </para>
    ''' </summary>
    Private Sub CommitSwitch(Task As LoaderTask(Of Integer, Integer), Instance As McInstance, VersionFolder As String,
                             StagingMods As String, OverrideStage As String, ExtractFolder As String,
                             GameVersion As String, NewSource As ModpackSource, Plan As PackUpdateStagingPlan,
                             Status As PackUpdateTaskStatus)
        VersionFolder = NormalizeModpackFolder(VersionFolder)
        StagingMods = NormalizeModpackFolder(StagingMods)
        OverrideStage = NormalizeModpackFolder(OverrideStage)
        Dim StagingRoot As String = NormalizeModpackFolder(IO.Path.GetDirectoryName(StagingMods.TrimEnd(IO.Path.DirectorySeparatorChar)))
        Plan.BackedUpOverrides.Clear()
        Plan.AppliedOverrides.Clear()
        Dim C As CancellationToken = Task.CreateCancellationToken()
        Dim ModsFolder As String = VersionFolder & "mods\"
        Dim NewMods As String = VersionFolder & "mods.new\"
        Dim OldMods As String = VersionFolder & "mods.old\"

        Dim Recovery = PrepareRecoveryForUpdate(Instance, VersionFolder)
        If Not Recovery.Success Then
            Status.Outcome = Recovery.ErrorMessage
            Throw New Exception("无法启动整合包更新：" & Recovery.ErrorMessage)
        End If
        If Recovery.DidRollback Then Logger.Info("整合包更新：已先恢复上次未完成的回滚")

        '游戏正在跑的时候换 mods，轻则文件占用失败，重则把正在读的 jar 抽走导致崩溃
        For Each File In DirectoryUtils.EnumerateFiles(GetNativesFolder(Instance), includeSubDirectories:=True, searchPattern:="*.dll")
            If Not FileUtils.IsAvailable(File) Then Throw New Exception($"Natives 文件正在被占用，请关闭游戏后再次尝试：{File}")
        Next

        Dim MainJsonPath As String = Instance.GetJsonPath()
        Dim JsonRelative As String = GetModpackRelativePath(VersionFolder, MainJsonPath)
        Try
            Dim UnusedManifest = Configs.McInstallManifest.Get(Instance.Config)
        Catch ex As Exception
            Throw New Exception("读取当前版本的安装清单失败，为避免更新失败后无法回滚，已中止。", ex)
        End Try
        Try
            Instance.Config.Save()
        Catch ex As Exception
            Throw New Exception("保存当前版本配置失败，无法创建恢复快照，已中止更新。", ex)
        End Try

        Dim Journal As DstPackUpdateJournalState = DstPackUpdateRecovery.Begin(VersionFolder, JsonRelative)
        Plan.BackupRoot = NormalizeModpackFolder(DstPackUpdateRecovery.GetOverridesBackupDirectory(VersionFolder))
        Dim OverlaySources As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)

        '提交前只动任务临时目录：逐个确认下载齐全、归并 mods 覆盖文件、备份即将改写的旧配置。
        '任何一步出错都在这里停下，此时游戏目录还完全没被碰过。
        Try
            DirectoryUtils.Delete(Plan.BackupRoot)
            DirectoryUtils.Create(Plan.BackupRoot)
        Dim MissingDownloads = Plan.ExpectedDownloads.Where(Function(FilePath) Not FileUtils.Exists(FilePath)).ToList()
        If MissingDownloads.Any() Then
            Dim Sample As String = MissingDownloads.Take(5).Select(Function(FilePath) GetModpackRelativePath(StagingRoot, FilePath)).Join("、")
            Throw New Exception($"还有 {MissingDownloads.Count} 个清单必需文件未下载到暂存区，已中止更新，游戏文件未改动：{Sample}")
        End If
        '先核对覆盖目录仍包含准备阶段登记的每个文件，防止被误删后静默少装配置。
        Dim MissingOverrides = Plan.ExpectedOverrides.Where(Function(Relative) Not FileUtils.Exists(OverrideStage & Relative.Replace("/"c, IO.Path.DirectorySeparatorChar))).ToList()
        If MissingOverrides.Any() Then
            Throw New Exception($"有 {MissingOverrides.Count} 个清单配置文件在下载期间从暂存区丢失，已中止更新，游戏文件未改动：{MissingOverrides.Take(5).Join("、")}")
        End If
        'overrides 中的 mods 也属于本次模组集合，先归入镜像目录，再随整个 mods 一次性替换。
        For Each SourceFile In DirectoryUtils.EnumerateFiles(OverrideStage, includeSubDirectories:=True)
            Dim Relative As String = GetModpackRelativePath(OverrideStage, SourceFile)
            If Not Relative.StartsWith("mods/", StringComparison.OrdinalIgnoreCase) Then Continue For
            Dim TargetFile As String = Nothing
            If Not TryResolveModpackChild(StagingMods, Relative.Substring("mods/".Length), TargetFile) Then
                Throw New Exception($"整合包覆盖目录中的模组路径无效：{Relative}")
            End If
            Try
                DirectoryUtils.Create(PathUtils.RemoveLastPart(TargetFile))
                FileUtils.Copy(SourceFile, TargetFile)
            Catch ex As Exception
                Throw New Exception($"准备覆盖目录中的模组失败：{Relative}", ex)
            End Try
        Next
        '最终应用清单 = 清单直接声明的非 mods 文件，再用 overrides 的同名文件覆盖。
        For Each SourceFile In DirectoryUtils.EnumerateFiles(StagingRoot, includeSubDirectories:=True)
            Dim Relative As String = GetModpackRelativePath(StagingRoot, SourceFile)
            If Relative.StartsWith("mods/", StringComparison.OrdinalIgnoreCase) OrElse IsProtectedPath(Relative) Then Continue For
            OverlaySources(Relative) = SourceFile
        Next
        For Each SourceFile In DirectoryUtils.EnumerateFiles(OverrideStage, includeSubDirectories:=True)
            Dim Relative As String = GetModpackRelativePath(OverrideStage, SourceFile)
            If Relative.StartsWith("mods/", StringComparison.OrdinalIgnoreCase) OrElse IsProtectedPath(Relative) Then Continue For
            OverlaySources(Relative) = SourceFile
        Next
        For Each Relative In OverlaySources.Keys
            Dim TargetFile As String = Nothing
            If Not TryResolveModpackChild(VersionFolder, Relative, TargetFile) Then Throw New Exception($"整合包中的配置文件路径越过了版本目录：{Relative}")
            If DirectoryUtils.Exists(TargetFile) Then Throw New Exception($"不能覆盖配置文件 {Relative}：目标位置是一个文件夹。")
            Dim Existed As Boolean = FileUtils.Exists(TargetFile)
            If Existed Then
                Dim BackupFile As String = Plan.BackupRoot & Relative.Replace("/"c, IO.Path.DirectorySeparatorChar)
                DirectoryUtils.Create(PathUtils.RemoveLastPart(BackupFile))
                FileUtils.Copy(TargetFile, BackupFile)
            End If
            Plan.BackedUpOverrides(Relative) = Existed
        Next
            For Each Pair In Plan.BackedUpOverrides
                Journal.BackedUpOverrides(Pair.Key) = Pair.Value
            Next
            DstPackUpdateRecovery.Save(VersionFolder, Journal)
        Catch ex As Exception
            Try
                DstPackUpdateRecovery.AbandonUncommitted(VersionFolder, Journal)
            Catch cleanupEx As Exception
                Logger.Warn(cleanupEx, "清理未提交的恢复快照失败")
            End Try
            Status.Outcome = "启动更新失败，游戏文件未改动"
            Throw New Exception(Status.Outcome & "：" & ex.Message, ex)
        End Try

        Try
            '从这里开始可能修改游戏文件：先把日志推进到提交中并标出将被改写的核心文件。
            Journal.VersionJsonTouched = True
            Journal.ConfigTouched = True
            DstPackUpdateRecovery.MarkCommitting(VersionFolder, Journal)

            '1. 换加载器（新版整合包可能换了 Fabric 版本）
            UpdateModLoader(Instance, ExtractFolder, GameVersion, Task, ThrowOnUnsupported:=True)
            C.ThrowIfCancellationRequested()
            Task.Progress = 0.4

            '2. 把已经核对齐全的暂存模组（含覆盖目录中的 mods）准备成新目录。
            Dim StagedModsCount As Integer = 0
            If DirectoryUtils.Exists(StagingMods) Then
                StagedModsCount = DirectoryUtils.EnumerateFiles(StagingMods, includeSubDirectories:=True).Count
            End If
            Logger.Info($"整合包切换：暂存区实有 {StagedModsCount} 个模组文件")
            DirectoryUtils.Delete(NewMods)
            If DirectoryUtils.Exists(StagingMods) Then DirectoryUtils.Copy(StagingMods, NewMods)
            Dim CopiedModsCount As Integer = If(DirectoryUtils.Exists(NewMods), DirectoryUtils.EnumerateFiles(NewMods, includeSubDirectories:=True).Count(), 0)
            If CopiedModsCount <> StagedModsCount Then
                Throw New Exception($"模组复制到新目录时不完整：应有 {StagedModsCount} 个，实际 {CopiedModsCount} 个，已中止更新。")
            End If
            C.ThrowIfCancellationRequested()
            Task.Progress = 0.55
            '这一步先备份待被替换的旧目录。哪怕新目录改名失败，也已经在回滚范围内。
            If DirectoryUtils.Exists(ModsFolder) Then DirectoryUtils.Move(ModsFolder, OldMods)
            Journal.NewModsApplied = True
            DstPackUpdateRecovery.Save(VersionFolder, Journal)
            If DirectoryUtils.Exists(NewMods) Then DirectoryUtils.Move(NewMods, ModsFolder)
            C.ThrowIfCancellationRequested()
            Task.Progress = 0.7

            '3. 按预备清单覆盖配置。任何文件出错都必须回滚，不能留下“新模组 + 半套配置”的版本。
            For Each Pair In OverlaySources
                Dim TargetFile As String = Nothing
                If Not TryResolveModpackChild(VersionFolder, Pair.Key, TargetFile) Then Throw New Exception($"整合包配置文件路径无效：{Pair.Key}")
                DirectoryUtils.Create(PathUtils.RemoveLastPart(TargetFile))
                '先登记再复制：即使中途抛出，已经产生或半写的目标也会进入回滚恢复。
                Plan.AppliedOverrides.Add(Pair.Key)
                Journal.AppliedOverrides.Add(Pair.Key)
                DstPackUpdateRecovery.Save(VersionFolder, Journal)
                FileUtils.Copy(Pair.Value, TargetFile)
            Next
            Dim Applied As Integer = Plan.AppliedOverrides.Count
            '4. 恢复版本隔离，避免整合包自带的 Setup.ini 把它关掉导致存档跑到公共目录
            Dim VersionIni As String = VersionFolder & "PCL\Setup.ini"
            Journal.SetupIniTouched = True
            DstPackUpdateRecovery.Save(VersionFolder, Journal)
            Try
                WriteIni(VersionIni, "VersionArgumentIndie", 1)
                WriteIni(VersionIni, "VersionArgumentIndieV2", True)
                IniClearCache(VersionIni)
            Catch ex As Exception
                Logger.Warn(ex, "恢复版本隔离设置失败")
            End Try
            Task.Progress = 0.85

            '5. 写入新来源。到这一步才算切完了，之后不再有可失败的动作。
            '手动更新包可能根本没有工程信息，那时保持「未识别」原样，不写空来源
            If NewSource IsNot Nothing Then
                WriteSource(VersionFolder, NewSource)
                'Provider 里缓存的仍是切换前的 config.json：不清掉的话，
                '后续任何新建的 McInstance 读到的都还是旧来源
                Try
                    GetProvider(VersionFolder).DiscardCache()
                Catch ex As Exception
                    Logger.Warn(ex, "丢弃整合包来源缓存失败")
                End Try
                Instance.InvalidateModpackSource()
                SetResult(VersionFolder, PackUpdateStates.Unknown)
            End If
            Task.Progress = 0.95

            '6. 先把“提交成功”原子落盘，再清理旧模组；清理失败会留下可续做记录。
            Dim CommittedResult = DstPackUpdateRecovery.MarkCommitted(VersionFolder, Journal)
            If Not CommittedResult.Success Then
                Dim Persisted = DstPackUpdateRecovery.TryReadJournal(VersionFolder)
                If Persisted Is Nothing OrElse Persisted.Phase <> DstPackUpdatePhase.Committed Then
                    Throw New Exception("提交成功状态未能安全落盘，将按未完成事务回滚：" & CommittedResult.ErrorMessage)
                End If
                Logger.Warn($"整合包更新已完成，但旧文件暂未清理，将在下次更新前续做：{CommittedResult.ErrorMessage}")
            End If
            Logger.Info($"整合包切换：已覆盖 {Applied} 个配置文件，模组已替换为 {If(NewSource?.VersionName, "手动更新包")}")
        Catch ex As Exception
            Logger.Warn(ex, $"整合包切换失败，开始回滚（{Instance.Name}）")
            RollbackSwitch(Instance, VersionFolder, ex, Journal, Status)
        Finally
            Try
                DirectoryUtils.Delete(NewMods)
            Catch ex As Exception
                Logger.Warn(ex, "清理切换临时文件失败")
            End Try
        End Try
    End Sub

    ''' <summary>
    ''' 按持久化日志把已改动的游戏文件退回切换前状态。
    ''' 回滚完整时刷新实例缓存并保留原来的失败/取消语义；不完整时明确提示恢复目录，
    ''' 绝不把“未能回滚”伪装成“游戏文件未改动”。
    ''' </summary>
    Private Sub RollbackSwitch(Instance As McInstance, VersionFolder As String, Original As Exception,
                               Journal As DstPackUpdateJournalState, Status As PackUpdateTaskStatus)
        Dim Result As DstPackUpdateRecoveryResult = DstPackUpdateRecovery.Rollback(VersionFolder, Journal)
        If Result.Success Then RefreshAfterRecovery(Instance, VersionFolder)

        If Not Result.Success Then
            Status.Outcome = "回滚不完整，恢复材料已保留在：" & Result.RecoveryDirectory &
                             "（" & Result.ErrorMessage & "）"
            Status.RecoveryDirectory = Result.RecoveryDirectory
            Logger.Warn(Original, Status.Outcome)
            Throw New Exception(Status.Outcome & "。原始错误：" & Original.Message, Original)
        End If

        If TypeOf Original Is OperationCanceledException Then
            Status.Outcome = "已取消，并已回滚到更新前状态"
            Throw New OperationCanceledException(Status.Outcome & "。", Original)
        End If
        Status.Outcome = "更新失败，已回滚到更新前状态"
        Throw New Exception(Status.Outcome & "。原始错误：" & Original.Message, Original)
    End Sub

    ''' <summary>
    ''' 找出目标整合包与当前版本相比需要变更的模组加载器。读不到清单时返回空字典。
    ''' </summary>
    Private Function DiffLoaders(Instance As McInstance, TargetLoaders As Dictionary(Of ModLoaders, String),
                                 ByRef Current As McComponents) As Dictionary(Of ModLoaders, String)
        Dim Changed As New Dictionary(Of ModLoaders, String)
        If Not TargetLoaders.Any() Then Return Changed
        Try
            Current = Configs.McInstallManifest.Get(Instance.Config)?.Components
        Catch ex As Exception
            Logger.Warn(ex, "读取当前版本的组件信息失败")
        End Try
        If Current Is Nothing Then
            Logger.Info("版本没有组件清单，跳过加载器切换")
            Return Changed
        End If
        For Each Loader In TargetLoaders
            Dim Old As String = Nothing
            If Not Current.ModLoaderVersions.TryGetValue(Loader.Key, Old) Then Old = ""
            If Not String.Equals(Old, Loader.Value, StringComparison.OrdinalIgnoreCase) Then Changed(Loader.Key) = Loader.Value
        Next
        Return Changed
    End Function

    ''' <summary>
    ''' 提交之前先确认加载器能自动切过去。
    ''' <para>
    ''' Forge / NeoForge 的 profile 要靠各自的安装器生成，合并规则和 Fabric 不同，
    ''' 目前只支持 Fabric。这种包必须在动游戏文件之前就拒绝，否则模组换完才发现加载器没换，
    ''' 版本就变成了一个「新模组配旧加载器」的坏档。
    ''' </para>
    ''' </summary>
    Private Sub CheckLoaderSwitch(Instance As McInstance, ExtractFolder As String)
        Dim Manifest As JObject = ReadPackManifest(FindPackRoot(ExtractFolder), ExtractFolder)
        If Manifest Is Nothing Then Return
        Dim Current As McComponents = Nothing
        Dim Changed As Dictionary(Of ModLoaders, String) = DiffLoaders(Instance, InstanceModLoaders(Manifest), Current)
        If Not Changed.Any() Then Return
        If Changed.Count = 1 AndAlso Changed.ContainsKey(ModLoaders.Fabric) Then Return
        Throw New Exception("这个整合包版本更换了 " & Changed.Keys.Join("、") & " 加载器，目前只能自动切换 Fabric 加载器。" &
                            "请先用「修改」页面手动改成对应的加载器，再切换整合包版本。")
    End Sub

    ''' <summary>
    ''' 新版整合包如果换了模组加载器版本，就地把加载器换掉。
    ''' <para>
    ''' 不复用「修改版本」的整套安装流程：那要先重新下载原版 JSON 与资源，
    ''' 只是换个加载器版本却要依赖 Mojang 元数据可达，代价和风险都不成比例。
    ''' 这里只取新加载器的 profile JSON，合并进现有版本 JSON，再补下新增的库文件。
    ''' 目前只支持 Fabric；<paramref name="ThrowOnUnsupported"/> 为 True 时遇到其它加载器直接抛异常。
    ''' </para>
    ''' </summary>
    Private Sub UpdateModLoader(Instance As McInstance, ExtractFolder As String, GameVersion As String,
                                Task As LoaderTask(Of Integer, Integer), Optional ThrowOnUnsupported As Boolean = False)
        Dim Manifest As JObject = ReadPackManifest(FindPackRoot(ExtractFolder), ExtractFolder)
        If Manifest Is Nothing Then Return
        Dim TargetLoaders As Dictionary(Of ModLoaders, String) = InstanceModLoaders(Manifest)
        If Not TargetLoaders.Any() Then Return
        Dim Current As McComponents = Nothing
        Dim Changed As Dictionary(Of ModLoaders, String) = DiffLoaders(Instance, TargetLoaders, Current)
        If Not Changed.Any() Then
            Logger.Info("整合包切换：模组加载器版本没有变化")
            Return
        End If
        For Each Loader In Changed
            Dim Old As String = Nothing
            If Not Current.ModLoaderVersions.TryGetValue(Loader.Key, Old) Then Old = "无"
            Logger.Info($"整合包切换：模组加载器 {Loader.Key} 将由 {Old} 更新至 {Loader.Value}")
        Next
        If Changed.Count <> 1 OrElse Not Changed.ContainsKey(ModLoaders.Fabric) Then
            Logger.Warn($"整合包切换：暂不支持自动切换加载器 {Changed.Keys.Join("、")}")
            If ThrowOnUnsupported Then Throw New Exception("暂不支持自动切换 " & Changed.Keys.Join("、") & " 加载器")
            Hint("整合包换了 " & Changed.Keys.Join("、") & " 加载器版本，已跳过自动切换，请到版本设置里手动修改", HintType.Red)
            Return
        End If

        Dim FabricVersion As String = Changed(ModLoaders.Fabric)
        Task.Progress = 0.15
        '1. 只下载新加载器的 profile JSON
        Dim WorkFolder As String = RequestTaskTempFolder()
        Dim ProfileFolder As String = WorkFolder & "loader\"
        Dim ProfilePath As String = ProfileFolder & "fabric-loader-" & FabricVersion & "-" & GameVersion & ".json"
        Try
            DirectoryUtils.Create(ProfileFolder)
            Dim ProfileLoader As New LoaderDownload("下载新的加载器信息", {
                New NetFile({
                    "https://bmclapi2.bangbang93.com/fabric-meta/v2/versions/loader/" & GameVersion & "/" & FabricVersion & "/profile/json",
                    "https://meta.fabricmc.net/v2/versions/loader/" & GameVersion & "/" & FabricVersion & "/profile/json"
                }, ProfilePath, New FileChecker With {.IsJson = True})})
            ProfileLoader.WaitForExit(Nothing, Task, c:=Task.CreateCancellationToken(),
                                      p:=Task.CreateSyncProgressProvider(FromPercentage:=0.2, ToPercentage:=0.5))
            Task.Progress = 0.5
            '2. 合并进现有版本 JSON
            MergeLoaderProfile(Instance, ProfilePath)
            Task.Progress = 0.65
            '3. 补下加载器新增的库文件（含主 jar，缺的才会真的下载）
            Dim NewInstance As McInstance = New McInstance(Instance.PathVersion)
            NewInstance.ResetSettingsCache()
            NewInstance.Load()
            Dim LibFiles As List(Of NetFile) = McLibNetFilesFromInstance(NewInstance)
            If LibFiles.Any() Then
                Dim LibLoader As New LoaderDownload("下载新的加载器库文件", LibFiles)
                LibLoader.WaitForExit(Nothing, Task, c:=Task.CreateCancellationToken(),
                                      p:=Task.CreateSyncProgressProvider(FromPercentage:=0.7, ToPercentage:=0.95))
            End If
            Task.Progress = 0.97
            '4. 更新组件清单
            Dim NewLoaders As New Dictionary(Of ModLoaders, String)(Current.ModLoaderVersions)
            For Each Pair In Changed
                NewLoaders(Pair.Key) = Pair.Value
            Next
            Dim OldFiles = If(Configs.McInstallManifest.Get(Instance.Config)?.ManagedFiles, {})
            Dim NewComponents As New McComponents(Current.MinecraftVersion, NewLoaders, Current.OptiFineEntry,
                                                  Current.FabricApiVersion, Current.OptiFabricVersion)
            Configs.McInstallManifest.Set(New McInstallManifest(Versions.McInstallManifestVersion, NewComponents, Date.UtcNow, OldFiles), Instance.Config)
            Instance.Config.Save()
            Instance.ResetSettingsCache()
            Logger.Info("整合包更新：模组加载器已更新")
        Finally
            Try
                DirectoryUtils.Delete(WorkFolder)
            Catch ex As Exception
                Logger.Warn(ex, "清理加载器更新临时目录失败")
            End Try
        End Try
    End Sub

    ''' <summary>
    ''' 把加载器 profile 合并进现有版本 JSON。
    ''' <para>
    ''' 以现有 JSON 为底：它已经是完整的（整合包安装时就把原版合并进来了），
    ''' 加载器的 mainClass、库与参数覆盖上去即可。绝不能保留 profile 里的
    ''' inheritsFrom ——整合包版本通常没有对应的原版文件夹，写了就会解析失败，
    ''' 整个版本从列表里消失。
    ''' </para>
    ''' </summary>
    Private Sub MergeLoaderProfile(Instance As McInstance, ProfilePath As String)
        Dim MainJsonPath As String = Instance.GetJsonPath()
        If Not FileUtils.Exists(MainJsonPath) Then Throw New Exception("找不到当前版本的 JSON，无法更新加载器")
        Dim CurrentJson As JObject = FileUtils.ReadAsJson(MainJsonPath)
        If CurrentJson Is Nothing Then Throw New Exception("当前版本的 JSON 无法解析，无法更新加载器")
        Dim ProfileJson As JObject = FileUtils.ReadAsJson(ProfilePath)
        If ProfileJson Is Nothing Then Throw New Exception("下载到的加载器信息无法解析")

        '合并本体：现有 JSON 为底，profile 覆盖主类等字段
        Dim Merged As JObject = CType(CurrentJson.DeepClone(), JObject)
        For Each Key In {"mainClass", "arguments", "minecraftArguments", "minimumLauncherVersion"}
            If ProfileJson(Key) IsNot Nothing Then Merged(Key) = ProfileJson(Key).DeepClone()
        Next
        '库列表：加载器的库排在前面（同名类优先用加载器的），再补上原有的
        Dim ProfileLibs As JArray = TryCast(ProfileJson("libraries"), JArray)
        Dim CurrentLibs As JArray = TryCast(CurrentJson("libraries"), JArray)
        Dim MergedLibs As New JArray()
        Dim Seen As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
        If ProfileLibs IsNot Nothing Then
            For Each Library In ProfileLibs
                Dim LibraryName As String = If(Library("name")?.ToString(), "")
                If LibraryName = "" OrElse Not Seen.Add(LibraryName) Then Continue For
                MergedLibs.Add(Library.DeepClone())
            Next
        End If
        If CurrentLibs IsNot Nothing Then
            For Each Library In CurrentLibs
                Dim LibraryName As String = If(Library("name")?.ToString(), "")
                If LibraryName = "" OrElse Not Seen.Add(LibraryName) Then Continue For
                MergedLibs.Add(Library.DeepClone())
            Next
        End If
        Merged("libraries") = MergedLibs
        '这两项只在「以原版为父版本」时才有意义，整合包版本里必须去掉
        Merged.Remove("inheritsFrom")
        Merged.Remove("jar")
        Merged.Remove("releaseTime")
        Merged.Remove("time")
        Merged("id") = Instance.Name
        FileUtils.WriteAtomic(MainJsonPath, Merged.ToString())
        Logger.Info($"整合包更新：已把新加载器合并进版本 JSON（{MainJsonPath}，库 {MergedLibs.Count} 项）")
    End Sub

    ''' <summary>列出整合包里所有可能存放配置的目录。</summary>
    Private Sub CollectOverrideFolders(BaseFolder As String, ExtractFolder As String, Result As List(Of String))
        Dim Manifest As JObject = ReadPackManifest(BaseFolder, ExtractFolder)
        'CurseForge 只认清单声明的覆盖目录；Modrinth 规范固定是 overrides 与优先级更高的 client-overrides。
        If MeaningItIsCurseForge(Manifest) Then
            Dim Declared As String = If(Manifest?("overrides")?.ToString(), "").Replace("\"c, "/"c).Trim().TrimEnd("/"c)
            If Declared <> "" AndAlso Declared <> "." Then
                Dim DeclaredFolder As String = Nothing
                If Not TryResolveModpackChild(BaseFolder, Declared, DeclaredFolder) Then
                    Throw New Exception($"整合包清单声明的覆盖目录路径无效，无法安全解压配置：{Declared}")
                End If
                Result.Add(NormalizeModpackFolder(DeclaredFolder))
            End If
        Else
            Result.Add(NormalizeModpackFolder(BaseFolder & "overrides"))
            Result.Add(NormalizeModpackFolder(BaseFolder & "client-overrides"))
        End If
        '去重：清单里声明的名字常常就是 overrides
        Dim Seen As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
        For i = Result.Count - 1 To 0 Step -1
            If Not Seen.Add(PathUtils.ForCompare(Result(i))) Then Result.RemoveAt(i)
        Next
    End Sub

    ''' <summary>列出某个配置目录下所有文件的相对路径。</summary>
    Private Iterator Function EnumerateOverrideFiles(OverrideFolder As String) As IEnumerable(Of String)
        For Each File In DirectoryUtils.EnumerateFiles(OverrideFolder, includeSubDirectories:=True)
            Yield File.Substring(OverrideFolder.Length)
        Next
    End Function

#End Region

    ''' <summary>存档与整合包来源记录不允许被整合包覆盖。</summary>
    Private Function IsProtectedPath(RelativePath As String) As Boolean
        Dim Normalized As String = RelativePath.Replace("\", "/").TrimStart("/")
        If Normalized.StartsWithF("saves/", True) Then Return True
        If Normalized.Equals("PCL/config.json", StringComparison.OrdinalIgnoreCase) Then Return True
        Return False
    End Function

    ''' <summary>找到解压目录里真正放着 manifest 的那一层。</summary>
    Private Function FindPackRoot(ExtractFolder As String) As String
        ExtractFolder = PathUtils.AddSlashSuffix(ExtractFolder)
        If FileUtils.Exists(ExtractFolder & "manifest.json") OrElse FileUtils.Exists(ExtractFolder & "modrinth.index.json") Then Return ExtractFolder
        For Each Folder In DirectoryUtils.EnumerateDirectories(ExtractFolder)
            Dim Sub1 As String = PathUtils.AddSlashSuffix(Folder)
            If FileUtils.Exists(Sub1 & "manifest.json") OrElse FileUtils.Exists(Sub1 & "modrinth.index.json") Then Return Sub1
        Next
        Return ExtractFolder
    End Function

    Private Function ReadPackManifest(BaseFolder As String, ExtractFolder As String) As JObject
        For Each Name In {"manifest.json", "modrinth.index.json"}
            Dim Path As String = BaseFolder & Name
            If Not FileUtils.Exists(Path) Then Continue For
            Try
                Return TryCast(FileUtils.ReadAsJson(Path), JObject)
            Catch ex As Exception
                Logger.Warn(ex, $"读取整合包清单失败：{Path}")
            End Try
        Next
        Return Nothing
    End Function

    ''' <summary>Modrinth 清单没有 manifest.json 的 files 结构，用文件里的键区分。</summary>
    Private Function MeaningItIsCurseForge(Manifest As JObject) As Boolean
        Return Manifest("minecraft") IsNot Nothing OrElse Manifest("files")?.First?("fileID") IsNot Nothing
    End Function

    ''' <summary>从清单里读出加载器版本，用于给 Modrinth 下载地址打追踪参数。</summary>
    Private Function InstanceModLoaders(Manifest As JObject) As Dictionary(Of ModLoaders, String)
        Dim Result As New Dictionary(Of ModLoaders, String)
        Try
            If Manifest("minecraft") IsNot Nothing AndAlso Manifest("minecraft")("modLoaders") IsNot Nothing Then
                For Each Entry In Manifest("minecraft")("modLoaders")
                    Dim Id As String = If(Entry("id"), "").ToString.Lower
                    If Id.StartsWithF("forge-") Then
                        Result(ModLoaders.Forge) = Id.Replace("forge-", "")
                    ElseIf Id.StartsWithF("neoforge-") Then
                        Result(ModLoaders.NeoForge) = Id.Replace("neoforge-", "")
                    ElseIf Id.StartsWithF("fabric-") Then
                        Result(ModLoaders.Fabric) = Id.Replace("fabric-", "")
                    End If
                Next
            End If
            If Manifest("dependencies") IsNot Nothing Then
                For Each Entry As JProperty In Manifest("dependencies")
                    Select Case Entry.Name.Lower
                        Case "forge" : Result(ModLoaders.Forge) = Entry.Value.ToString
                        Case "neoforge", "neo-forge" : Result(ModLoaders.NeoForge) = Entry.Value.ToString
                        Case "fabric-loader" : Result(ModLoaders.Fabric) = Entry.Value.ToString
                    End Select
                Next
            End If
        Catch ex As Exception
            Logger.Warn(ex, "读取整合包加载器信息失败")
        End Try
        Return Result
    End Function

    'CurseForge 的文件查询接口一次最多接受 1000 个 ID，分批更稳妥
    Private Const CurseForgeBatchSize As Integer = 500

    ''' <summary>把一批 CurseForge fileID 批量换成下载信息。缺少任何必需文件的元数据或下载地址都终止更新，不返回残缺清单。</summary>
    Private Function BuildCurseForgeNetFiles(FileIds As List(Of String), VersionFolder As String,
                                             GameVersion As String, TargetVersion As McVersion) As List(Of NetFile)
        Dim Result As New List(Of NetFile)
        Dim Distinct As List(Of String) = FileIds.Where(Function(Id) Not String.IsNullOrWhiteSpace(Id)).Distinct(StringComparer.OrdinalIgnoreCase).ToList()
        If Not Distinct.Any() Then Return Result
        For Offset As Integer = 0 To Distinct.Count - 1 Step CurseForgeBatchSize
            Dim Batch As List(Of String) = Distinct.Skip(Offset).Take(CurseForgeBatchSize).ToList()
            Dim ExpectedIds As New HashSet(Of String)(Batch, StringComparer.OrdinalIgnoreCase)
            Dim Response As JObject
            Try
                Response = DlModRequest("https://api.curseforge.com/v1/mods/files", HttpMethod.Post,
                                        "{""fileIds"": [" & Batch.Join(",") & "]}", "application/json")
            Catch ex As Exception
                '缺任何一批都不能当成作者删了文件继续，否则会把整合包换成残缺版本。
                Throw New Exception($"批量获取 CurseForge 必需文件信息失败（本批 {Batch.Count} 项），本次更新已中止。", ex)
            End Try
            Dim Data As JArray = TryCast(Response?("data"), JArray)
            If Data Is Nothing Then
                Throw New Exception($"CurseForge 对 {Batch.Count} 个必需文件的查询没有返回有效数据，本次更新已中止。")
            End If
            Dim ReturnedIds As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
            For Each Token In Data
                Dim ModJson As JObject = TryCast(Token, JObject)
                Dim FileId As String = If(ModJson?("id"), "").ToString.Trim
                If ModJson Is Nothing OrElse Not ExpectedIds.Contains(FileId) Then
                    Throw New Exception($"CurseForge 返回了不在本次请求批次内的文件记录（{If(FileId, "?")}），无法确认必需文件的完整性。")
                End If
                If Not ReturnedIds.Add(FileId) Then Throw New Exception($"CurseForge 返回了重复的必需文件记录（{FileId}），已中止更新。")
                Dim NetFileItem As NetFile = Nothing
                Try
                    NetFileItem = CurseForgeJsonToNetFile(ModJson, VersionFolder, GameVersion, TargetVersion)
                Catch ex As Exception
                    Throw New Exception($"解析 CurseForge 必需文件 {FileId} 的下载信息失败，已中止更新。", ex)
                End Try
                If NetFileItem Is Nothing Then
                    Throw New Exception($"CurseForge 必需文件 {FileId} 没有可用的下载地址（作者可能关闭了第三方下载），无法安装完整的整合包，已中止更新。")
                End If
                Result.Add(NetFileItem)
            Next
            Dim MissingIds As List(Of String) = Batch.Where(Function(Id) Not ReturnedIds.Contains(Id)).ToList()
            If MissingIds.Any() Then
                Throw New Exception($"CurseForge 没有返回以下必需文件的信息，本次更新已中止以免丢失模组：{MissingIds.Join("、")}")
            End If
        Next
        If Result.Count <> Distinct.Count Then
            Throw New Exception($"CurseForge 下载计划不完整：请求 {Distinct.Count} 个必需文件，只生成了 {Result.Count} 项下载信息，已中止更新。")
        End If
        Return Result
    End Function

    ''' <summary>
    ''' 把 CurseForge 的文件 JSON 转成下载信息。整合包安装与更新共用这一处判断资源类型。
    ''' </summary>
    Friend Function CurseForgeJsonToNetFile(ModJson As JObject, VersionFolder As String,
                                            GameVersion As String, TargetVersion As McVersion) As NetFile
        Dim TargetFolder As String, Type As ResourceTypes
        If ModJson("modules").Any Then
            Dim ModuleNames = CType(ModJson("modules"), JArray).Select(Function(L) L("name").ToString).ToList
            If ModuleNames.Contains("META-INF") OrElse ModuleNames.Contains("mcmod.info") OrElse ModuleNames.Contains("fabric.mod.json") OrElse
                ModJson?("FileName")?.ToString.EndsWithF(".jar", True) Then
                TargetFolder = "mods" : Type = ResourceTypes.Mod
            ElseIf ModuleNames.Contains("pack.mcmeta") Then
                TargetFolder = "resourcepacks" : Type = ResourceTypes.ResourcePack
            ElseIf ModuleNames.Contains("shaders") Then
                TargetFolder = "shaderpacks" : Type = ResourceTypes.Shader
            Else
                TargetFolder = "saves" : Type = ResourceTypes.Map
            End If
        Else
            TargetFolder = "mods" : Type = ResourceTypes.Mod
        End If
        Dim File = ResourceVersion.FromPlatformJson(ModJson, Type)
        If Not File.DownloadAvailable Then Return Nothing
        Return File.ToNetFile(PathUtils.AddSlashSuffix(Path.Combine(VersionFolder, TargetFolder)),
            ResourceVersion.DownloadReason.ModPack, GameVersion, TargetVersion.ModLoaders)
    End Function


End Module
