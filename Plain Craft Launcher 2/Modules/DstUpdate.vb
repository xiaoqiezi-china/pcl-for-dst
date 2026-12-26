Imports System.Net.Http
Imports System.Text.RegularExpressions

''' <summary>
''' 启动器自身的更新检查与安装（版本、说明、附件均来自 GitHub 稳定 Release）；
''' 预设服务只负责可选的凭据和重大更新补充信息，不能决定安装哪个启动器。
''' </summary>
Friend Module DstUpdate

    '接口路径
    Public Const PathGetVar As String = "/v2/api/getvar"
    Public Const PathDownload As String = "/v2/api/download"

    Private ReadOnly UpdateCheckLock As New Object
    Private ReadOnly UpdateCheckWaiters As New List(Of Action(Of DstUpdateInfo))
    Private UpdateCheckRunning As Boolean
    Private ReadOnly UpdateDownloadLock As New Object
    Private UpdateDownloadRunning As Boolean

    Private Sub FinishLauncherUpdateDownload()
        SyncLock UpdateDownloadLock
            UpdateDownloadRunning = False
        End SyncLock
    End Sub

    ''' <summary>一条更新信息。</summary>
    Public Class DstUpdateInfo
        Public Property RemoteVersion As String = ""
        Public Property Announce As String = ""
        Public Property HasNew As Boolean
        Public Property CompareOk As Boolean
        ''' <summary>服务器标记的重大更新（设置里选“仅重大更新提示”时起作用）。</summary>
        Public Property Critical As Boolean
        Public Property Err As String = ""
        ''' <summary>服务端下发的微软 ClientId，可能为空。</summary>
        Public Property ClientId As String = ""
        ''' <summary>服务端下发的 CurseForge Key，可能为空。</summary>
        Public Property CurseForgeKey As String = ""
        ''' <summary>更新包下载地址（来自 GitHub Release）。</summary>
        Public Property DownloadUrl As String = ""
        ''' <summary>Release 里的更新说明。</summary>
        Public Property Notes As String = ""
    End Class


#Region "版本号"

    ''' <summary>把 "0.0.2" / "v0.0.2" / "2.99.0.0" 这类字符串转成可比较的数字数组。</summary>
    Private Function VersionParts(Version As String) As Integer()
        Dim Clean As String = If(Version, "").Trim().TrimStart("v"c, "V"c)
        Dim Result As New List(Of Integer)
        For Each Seg In Clean.Split("."c, "-"c, "+"c)
            Dim N As Integer
            If Integer.TryParse(Seg, N) Then Result.Add(N)
        Next
        If Result.Count = 0 Then Return New Integer() {}
        Return Result.ToArray()
    End Function

    ''' <summary>返回值 &gt; 0 表示 Remote 更新。无法比较时返回 0 并把 CompareOk 置 False。</summary>
    Public Function CompareVersion(Remote As String, Local As String) As Integer
        Dim A As Integer() = VersionParts(Remote)
        Dim B As Integer() = VersionParts(Local)
        If A.Length = 0 OrElse B.Length = 0 Then Return 0
        Dim Len As Integer = Math.Max(A.Length, B.Length)
        For i = 0 To Len - 1
            Dim X As Integer = If(i < A.Length, A(i), 0)
            Dim Y As Integer = If(i < B.Length, B(i), 0)
            If X <> Y Then Return If(X > Y, 1, -1)
        Next
        Return 0
    End Function

#End Region

#Region "getvar"

    ''' <summary>
    ''' 取全部远程变量。服务端会把所有变量一次性返回，这里统一拿回来再挑。
    ''' 必须在工作线程调用。
    ''' </summary>
    Public Function FetchVars() As JObject
        '1. POST（带个 name 只是为了兼容只认参数的实现）
        Try
            Dim Body As New JObject From {{"name", "dclversion"}, {"key", "dclversion"}}
            Dim Json As String = DstBot.RequestJson(PathGetVar, Body.ToString())
            Dim Vars As JObject = ParseVars(Json)
            If Vars IsNot Nothing AndAlso Vars.Count > 0 Then Return Vars
        Catch ex As Exception
            Logger.Info($"getvar(POST) 失败：{FriendlyError(ex.Message)}")
        End Try
        '2. GET
        Try
            Dim Vars As JObject = ParseVars(DstBot.RequestJson(PathGetVar, Nothing))
            If Vars IsNot Nothing Then Return Vars
        Catch ex As Exception
            Logger.Info($"getvar(GET) 失败：{FriendlyError(ex.Message)}")
        End Try
        Return New JObject
    End Function

    ''' <summary>
    ''' 从预设服务器同步一次凭据（ClientId / CurseForge Key），写进 config.ini。
    ''' <para>
    ''' 这两个值平时只在启动器的更新检查里顺带拉一次。用户如果是启动之后才切换预设，
    ''' 要等下次启动才生效——表现就是「明明选了预设服务器，正版登录却提示缺少应用ID」。
    ''' 换预设时主动同步一次，就不必依赖重启。
    ''' </para>
    ''' </summary>
    Public Function SyncCredentials() As Boolean
        Try
            Dim Vars As JObject = FetchVars()
            If Vars Is Nothing OrElse Vars.Count = 0 Then Return False
            Dim ClientId As String = PickVar(Vars, "clientid", "clientId", "dclclientid")
            Dim CfKey As String = PickVar(Vars, "cfapikey", "curseforgekey", "dclcfapikey")
            If ClientId = "" AndAlso CfKey = "" Then Return False
            '写进注册表（加密项）：下次启动 MsClientIdResolve 直接就能读到。
            '这两个是敏感凭据，落成明文文件等于谁都能看，所以不放 config.ini。
            If ClientId <> "" Then Settings.Set("DstSyncedClientId", ClientId)
            If CfKey <> "" Then Settings.Set("DstSyncedCurseForgeKey", CfKey)
            Logger.Info("已从预设服务器同步凭据")
            Return True
        Catch ex As Exception
            Logger.Info("同步预设凭据失败：" & ex.Message)
            Return False
        End Try
    End Function

    Private Function ParseVars(Json As String) As JObject
        If String.IsNullOrWhiteSpace(Json) Then Return Nothing
        Dim Trimmed As String = Json.Trim()
        If Not Trimmed.StartsWithF("{") Then Return Nothing
        Try
            Dim Obj As JObject = JObject.Parse(Trimmed)
            Dim Nested As JObject = TryCast(Obj("data"), JObject)
            If Nested IsNot Nothing AndAlso Nested.Count > 0 Then Return Nested
            Return Obj
        Catch ex As Exception
            Logger.Info("解析 getvar 返回失败：" & ex.Message)
            Return Nothing
        End Try
    End Function

    ''' <summary>
    ''' 从变量表里挑一个值。键名允许少量拼写差异（服务端出现过 dclupgardinfo 这种漏字母的情况）。
    ''' </summary>
    Private Function PickVar(Vars As JObject, ParamArray Keys As String()) As String
        If Vars Is Nothing Then Return ""
        For Each Key In Keys
            Dim Prop As JToken = Vars(Key)
            If Prop IsNot Nothing AndAlso Prop.Type <> JTokenType.Object AndAlso Prop.Type <> JTokenType.Array Then
                Dim V As String = Prop.ToString()
                If V <> "" Then Return V
            End If
        Next
        '模糊匹配：忽略大小写，允许 1~2 个字符的差异
        For Each Item As JProperty In Vars.Properties()
            Dim PropName As String = Item.Name.ToLowerInvariant()
            For Each Key In Keys
                Dim Target As String = Key.ToLowerInvariant()
                If PropName = Target OrElse EditDistance(PropName, Target) <= 2 Then
                    Dim V As String = Item.Value.ToString()
                    If V <> "" Then Return V
                End If
            Next
        Next
        Return ""
    End Function

    ''' <summary>
    ''' 把服务器返回的公告整理成可以直接显示的文本。
    ''' <para>
    ''' 服务器把它存在 JSON 的一个字符串字段里，换行往往写成字面的反斜杠加 n，
    ''' 而不是真正的换行符。这里统一转成真换行，顺便归一 Windows 换行与 &lt;br&gt; 写法，
    ''' 并去掉行尾空白、压缩连续空行。
    ''' </para>
    ''' </summary>
    Public Function NormalizeAnnounce(Raw As String) As String
        If String.IsNullOrEmpty(Raw) Then Return ""
        Dim Bs As Char = ChrW(92) '反斜杠，避免在源码里写转义
        Dim Text As String = Raw
        '字面的转义换行（服务器把 \n 当普通字符存了进来）
        Text = Text.Replace(Bs & "r" & Bs & "n", vbLf)
        Text = Text.Replace(Bs & "n", vbLf)
        Text = Text.Replace(Bs & "r", vbLf)
        '真正的 CRLF / CR 也归一成 LF
        Text = Text.Replace(vbCrLf, vbLf).Replace(vbCr, vbLf)
        'HTML 换行写法
        Text = Regex.Replace(Text, "<br" & Bs & "s*/?>", vbLf, RegexOptions.IgnoreCase)
        '字面的制表符展开成空格
        Text = Text.Replace(Bs & "t", "    ")
        '逐行去掉行尾空白，并压缩连续空行
        Dim Lines As New List(Of String)
        For Each Line In Text.Split(ChrW(10))
            Lines.Add(Line.TrimEnd())
        Next
        Text = String.Join(vbLf, Lines)
        Text = Regex.Replace(Text, vbLf & "{3,}", vbLf & vbLf)
        Return Text.Trim()
    End Function

    ''' <summary>编辑距离，用于容忍键名拼写差异。</summary>
    Private Function EditDistance(A As String, B As String) As Integer
        Dim D(A.Length, B.Length) As Integer
        For i = 0 To A.Length
            D(i, 0) = i
        Next
        For j = 0 To B.Length
            D(0, j) = j
        Next
        For i = 1 To A.Length
            For j = 1 To B.Length
                Dim Cost As Integer = If(A(i - 1) = B(j - 1), 0, 1)
                D(i, j) = Math.Min(Math.Min(D(i - 1, j) + 1, D(i, j - 1) + 1), D(i - 1, j - 1) + Cost)
            Next
        Next
        Return D(A.Length, B.Length)
    End Function
#End Region

#Region "更新检查"
    ''' <summary>检查启动器更新（工作线程取数据，回调在 UI 线程）。</summary>
    Public Sub CheckLauncherUpdate(OnDone As Action(Of DstUpdateInfo))
        '启动公告、自动检查和手动点击可能同时发生。只让一个请求真正访问 GitHub，
        '其余调用合并等待同一结果，既避免限流，也避免同一新版本触发多次安装。
        Dim StartRequest As Boolean = False
        SyncLock UpdateCheckLock
            If OnDone IsNot Nothing Then UpdateCheckWaiters.Add(OnDone)
            If Not UpdateCheckRunning Then
                UpdateCheckRunning = True
                StartRequest = True
            End If
        End SyncLock
        If Not StartRequest Then Return

        RunInThread(
        Sub()
            Dim Info As New DstUpdateInfo
            '预设服务只补充重大更新标记和凭据，最多等一小段时间；它的在线状态绝不能拖住 GitHub 更新检查。
            Dim VarsTask = Threading.Tasks.Task.Run(
                Function()
                    Try
                        Dim Vars As JObject = FetchVars()
                        If Vars IsNot Nothing Then
                            Dim ClientId As String = PickVar(Vars, "clientid", "clientId", "dclclientid")
                            Dim CurseForgeKey As String = PickVar(Vars, "cfapikey", "curseforgekey", "dclcfapikey")
                            If ClientId <> "" Then Settings.Set("DstSyncedClientId", ClientId)
                            If CurseForgeKey <> "" Then Settings.Set("DstSyncedCurseForgeKey", CurseForgeKey)
                        End If
                        Return Vars
                    Catch ex As Exception
                        Logger.Info("获取预设服务变量失败，不影响更新：" & ex.Message)
                        Return Nothing
                    End Try
                End Function)
            Try
                '版本与下载地址一律来自 GitHub Release，
                '不再依赖预设服务器：那个地址是用户可选的第三方，
                '让它决定装哪个启动器风险太大。
                Dim Release As ReleaseInfo = ModUpdateSource.FetchLatest()
                If Release.Ok Then
                    Info.RemoteVersion = Release.Version
                    Info.DownloadUrl = Release.AssetUrl
                    Info.Notes = NormalizeAnnounce(Release.Notes)
                Else
                    Info.Err = Release.Err
                End If
                Dim Vars As JObject = Nothing
                Dim NeedsCriticalFlag As Boolean = Settings.Get(Of Integer)("SystemSystemUpdate") = 2
                If VarsTask.IsCompleted Then
                    Vars = VarsTask.Result
                ElseIf NeedsCriticalFlag AndAlso VarsTask.Wait(4000) Then
                    Vars = VarsTask.Result
                Else
                    Logger.Info("预设服务尚未响应，本次启动器更新检查立即继续，不等待其补充信息")
                End If
                If Vars IsNot Nothing Then
                    Info.Announce = NormalizeAnnounce(PickVar(Vars, "dclupgradeinfo", "dclupgradinfo", "upgradeinfo", "upgradenote"))
                    Dim CriticalText As String = PickVar(Vars, "dclcritical", "critical", "important")
                    Info.Critical = CriticalText.Trim().ToLower() = "1" OrElse CriticalText.Trim().ToLower() = "true"
                    Info.ClientId = PickVar(Vars, "clientid", "clientId", "dclclientid")
                    Info.CurseForgeKey = PickVar(Vars, "cfapikey", "curseforgekey", "dclcfapikey")
                End If
                If Info.RemoteVersion = "" Then
                    If Info.Err = "" Then Info.Err = "没有获取到版本号"
                Else
                    Dim Cmp As Integer = CompareVersion(Info.RemoteVersion, VersionBaseName)
                    Info.HasNew = Cmp > 0
                    Info.CompareOk = Cmp <> 0 OrElse Info.RemoteVersion = VersionBaseName
                End If
            Catch ex As Exception
                Info.Err = FriendlyError(ex.Message)
            End Try

            Dim Callbacks As New List(Of Action(Of DstUpdateInfo))
            SyncLock UpdateCheckLock
                Callbacks.AddRange(UpdateCheckWaiters)
                UpdateCheckWaiters.Clear()
                UpdateCheckRunning = False
            End SyncLock
            '每个调用方单独排队，避免公告弹窗等回调阻塞自动更新回调。
            For Each Callback As Action(Of DstUpdateInfo) In Callbacks
                RunInUi(
                Sub()
                    Try
                        Callback(Info)
                    Catch ex As Exception
                        Logger.Warn(ex, "处理启动器更新检查结果失败")
                    End Try
                End Sub)
            Next
        End Sub)
    End Sub

    ''' <summary>检查按钮的统一入口：结果用弹窗呈现，可选择直接下载更新。</summary>
    Public Sub CheckLauncherUpdateByButton()
        Hint("正在检查更新……", HintType.Blue)
        CheckLauncherUpdate(
        Sub(Info)
            If Info.Err <> "" Then
                MyMsgBox($"检查更新失败：{Info.Err}", "更新检查", "关闭", IsWarn:=True, AiEnabled:=True)
                Return
            End If
            Dim Text As String = $"当前版本：{VersionDisplay}" & vbCrLf &
                                 $"服务器版本：{Info.RemoteVersion}" & vbCrLf & vbCrLf &
                                 If(Info.Notes = "", If(Info.Announce = "", "（未提供更新说明）", Info.Announce), Info.Notes)
            If Not Info.HasNew Then
                MyMsgBox(Text & vbCrLf & vbCrLf & "已经是最新版本。", "更新检查", "关闭")
                Return
            End If
            If MyMsgBox(Text, "发现新版本", "下载并安装", "稍后再说") = 1 Then
                DownloadLauncherUpdate(Info.RemoteVersion)
            End If
        End Sub)
    End Sub

    ''' <summary>
    ''' 每次启动时的自动检查。按设置 SystemSystemUpdate 决定行为：
    ''' 0 自动下载 / 1 提示 / 2 仅重大更新提示 / 3 关闭。
    ''' 检查失败的静默处理，不打扰用户。
    ''' </summary>
    Public Sub AutoCheckOnStartup()
        Dim Mode As Integer = Settings.Get(Of Integer)("SystemSystemUpdate")
        If Mode >= 3 Then
            Logger.Info("启动器更新：已按设置关闭自动检查")
            Return
        End If
        Logger.Info($"启动器更新：开始自动检查（模式 {Mode}）")
        CheckLauncherUpdate(
        Sub(Info)
            If Info.Err <> "" Then
                Logger.Info($"启动器更新：检查失败（{Info.Err}），本次跳过")
                Return
            End If
            If Not Info.HasNew Then
                Logger.Info($"启动器更新：已是最新（本地 {VersionBaseName}，服务器 {Info.RemoteVersion}）")
                Return
            End If
            Logger.Info($"启动器更新：发现新版本 {Info.RemoteVersion}（重大={Info.Critical}）")
            Select Case Mode
                Case 0 '自动下载
                    Hint($"发现新版本 {Info.RemoteVersion}，正在后台下载……", HintType.Blue)
                    DownloadLauncherUpdate(Info.RemoteVersion)
                Case 1 '提示
                    ShowPrompt(Info)
                Case 2 '仅重大更新
                    If Info.Critical Then
                        ShowPrompt(Info)
                    Else
                        Logger.Info("启动器更新：非重大更新，按设置不提示")
                    End If
            End Select
        End Sub)
    End Sub

    Private Sub ShowPrompt(Info As DstUpdateInfo)
        Dim Text As String = $"当前版本：{VersionDisplay}" & vbCrLf &
                             $"服务器版本：{Info.RemoteVersion}" & vbCrLf & vbCrLf &
                             If(Info.Notes = "", If(Info.Announce = "", "（未提供更新说明）", Info.Announce), Info.Notes)
        If MyMsgBox(Text, "发现新版本", "下载并安装", "稍后再说") = 1 Then
            DownloadLauncherUpdate(Info.RemoteVersion)
        End If
    End Sub

#End Region

#Region "启动器自更新"

    ''' <summary>
    ''' 下载并安装启动器自身的更新。
    ''' <para>
    ''' 更新包一律来自 GitHub Release，不走预设服务器。
    ''' 预设服务器仍然负责服务器列表与整合包下载，但它不能决定
    ''' 用户装哪个启动器，两者职责分开。
    ''' </para>
    ''' <para>
    ''' 下载走 PCL 自己的 LoaderDownload：断点续传、多源重试、限速与进度都是现成的，
    ''' 任务卡片也挂到任务管理器上，用户能直接看到进度。
    ''' </para>
    ''' </summary>
    Public Sub DownloadLauncherUpdate(RemoteVersion As String)
        Dim StartDownload As Boolean = False
        SyncLock UpdateDownloadLock
            If Not UpdateDownloadRunning Then
                UpdateDownloadRunning = True
                StartDownload = True
            End If
        End SyncLock
        If Not StartDownload Then
            RunInUi(Sub() Hint("启动器更新正在处理中，请稍候", HintType.Blue, False))
            Return
        End If

        RunInThread(
        Sub()
            Try
                Dim Release As ReleaseInfo = ModUpdateSource.FetchLatest()
                If Not Release.Ok Then Throw New Exception(If(Release.Err = "", "没有取到版本信息", Release.Err))
                If CompareVersion(Release.Version, VersionBaseName) <= 0 Then
                    FinishLauncherUpdateDownload()
                    RunInUi(Sub() Hint("当前已经是最新版本", HintType.Green, False))
                    Return
                End If
                'API 被限流时只能拿到版本号，下载地址缺失：引导去发布页
                If Not Release.CanDownload Then
                    FinishLauncherUpdateDownload()
                    RunInUi(Sub()
                                If MyMsgBox($"已经获取到新版本 {Release.Version}，但暂时拿不到下载地址（可能是 GitHub 接口限流）。" & vbCrLf &
                                                             "要打开发布页手动下载吗？", "需要手动下载", "打开发布页", "稍后") = 1 Then
                                    OpenWebsite(ModUpdateSource.ReleasesPage)
                                End If
                            End Sub)
                    Return
                End If
                '文件名带上时间戳与随机后缀：PCL 的下载任务会按路径复用可续传的旧文件，
                '固定名字会让它把上次残留的半个文件当成断点，于是「下载完成」但内容不全。
                '更新包本来就是一次性的，每次用新路径最省事。
                Dim Stamp As String = Date.Now.ToString("yyyyMMddHHmmss") & "-" & GetUuid()
                Dim LocalFile As String = PathTemp & "Update\DST-" & RemoteVersion & "-" & Stamp & ".bin"
                DirectoryUtils.Create(PathUtils.RemoveLastPart(LocalFile))

                '先测各源速度，从快到慢排；慢的源仍然保留作兜底
                Dim Ranked As String() = ModUpdateSource.RankSourcesBySpeed(ModUpdateSource.BuildSources(Release.AssetUrl))
                Dim Download As New LoaderDownload("下载启动器更新",
                    New List(Of NetFile) From {
                        New NetFile(Ranked, LocalFile,
                                    New FileChecker With {.MinSize = 1024 * 1024})}) With {.ProgressWeight = 1}
                Dim Install As New LoaderTask(Of Integer, Integer)("准备安装",
                    Sub()
                        '下载完先确认拿到的确实是启动器，避免把镜像的错误页当成更新包
                        If Not FileUtils.Exists(LocalFile) Then Throw New Exception("下载后未找到更新文件")
                        If DstUpdate.SniffPackage(LocalFile) = "unknown" Then Throw New Exception("下载到的不是有效的启动器文件")
                        '关键一步：用 Release 声明的 SHA-256 校验内容。
                        '前面只看了文件头 4 个字节，任何 1MB 以上的 PE 都能通过，
                        '而下载会经过第三方镜像，没有摘要就等于信任链断了。
                        If Release.AssetSha256 <> "" Then
                            Dim Actual As String = ModUpdateSource.GetFileSha256(LocalFile)
                            If Not String.Equals(Actual, Release.AssetSha256, StringComparison.OrdinalIgnoreCase) Then
                                Logger.Warn($"更新包校验失败：期望 {Release.AssetSha256}，实际 {Actual}")
                                Throw New Exception("更新包校验失败，文件可能已损坏或被篡改，请到发布页手动下载")
                            End If
                            Logger.Info($"更新包 SHA-256 校验通过：{Actual}")
                        Else
                            '稳定更新会经过第三方镜像；没有发布摘要就无法建立完整性信任链，必须拒绝自动安装。
                            Throw New Exception("该 Release 没有提供 SHA-256 摘要，已拒绝自动安装；请到发布页手动下载")
                        End If
                        '等安装确认真正返回后，LoaderCombo 才会进入 Finished 并释放“更新处理中”锁。
                        RunInUiWait(Sub() InstallDownloadedUpdate(LocalFile, Release.AssetName))
                    End Sub) With {.ProgressWeight = 0.1}

                Dim Combo As New LoaderCombo(Of Integer)("更新启动器：" & Release.Version,
                    New List(Of LoaderBase) From {Download, Install})
                Combo.OnStateChanged =
                Sub()
                    Select Case Combo.State
                        Case LoadState.Failed
                            FinishLauncherUpdateDownload()
                            RunInUi(Sub() MyMsgBox($"下载更新失败：{Combo.Error.GetDisplay(False)}", "更新失败", "关闭", IsWarn:=True, AiEnabled:=True))
                        Case LoadState.Canceled
                            FinishLauncherUpdateDownload()
                            RunInUi(Sub() Hint("已取消更新", HintType.Blue))
                        Case LoadState.Finished
                            FinishLauncherUpdateDownload()
                    End Select
                End Sub
                Combo.Start()
                LoaderTaskbarAdd(Combo)
                FrmMain.BtnExtraDownload.ShowRefresh()
                FrmMain.BtnExtraDownload.Ribble()
            Catch ex As Exception
                FinishLauncherUpdateDownload()
                ex.ThrowIfCanceled()
                Logger.Warn(ex, "下载启动器更新失败")
                RunInUi(Sub() MyMsgBox($"下载更新失败：{FriendlyError(ex.Message)}", "更新失败", "关闭", IsWarn:=True, AiEnabled:=True))
            End Try
        End Sub)
    End Sub

    ''' <summary>把下载好的更新包装好，用 --update 参数交给新进程完成替换。</summary>
    Private Sub InstallDownloadedUpdate(Package As String, SuggestedName As String)
        Try
            '每次解压到新目录：固定路径会残留上次的内容，出现「新程序」其实是旧文件的情况
            Dim Root As String = PathTemp & "Update\Extract-" & Date.Now.ToString("yyyyMMddHHmmss") & "\"
            DirectoryUtils.Create(Root)
            '按文件内容判断类型，不依赖扩展名
            Dim Kind As String = SniffPackage(Package)
            If Kind = "unknown" Then
                MyMsgBox($"下载到的文件不是有效的更新包（{New IO.FileInfo(Package).Length} 字节，服务器文件名：{If(SuggestedName = "", "未知", SuggestedName)}）。", "更新失败", "关闭", IsWarn:=True)
                Return
            End If
            Dim Extracted As String = ExtractOrCopy(Package, Root, Kind)
            Dim NewExe As String = FindExe(Extracted)
            If NewExe = "" Then
                MyMsgBox("更新包里没有找到启动器主程序，已取消更新。", "更新失败", "关闭", IsWarn:=True)
                Return
            End If
            Dim OldExe As String = PathExe
            Dim FileCount As Integer = DirectoryUtils.EnumerateFiles(Extracted, True).Count()
            Dim Text As String = $"更新包已就绪：{vbCrLf}主程序：{PathUtils.GetLastPart(NewExe)}{vbCrLf}共 {FileCount} 个文件{vbCrLf}{vbCrLf}" &
                                 $"现在重启并把启动器目录里的文件替换成新版本吗？{vbCrLf}（PCL、.minecraft 等用户数据不会覆盖）"
            If MyMsgBox(Text, "准备更新", "立即更新", "稍后") <> 1 Then Return
            '用新程序带 --update 启动，然后退出自己
            Dim Updater As Process = StartProcess(New ProcessStartInfo(NewExe,
                $"--update {Process.GetCurrentProcess.Id} ""{OldExe}"" ""{NewExe}"" 1") With {.UseShellExecute = True})
            If Updater Is Nothing Then Throw New Exception("无法启动更新替换进程")
            Updater?.Dispose()
            FormMain.EndProgramForce(ProcessReturnValues.TaskDone)
        Catch ex As Exception
            Logger.Warn(ex, "准备更新失败")
            MyMsgBox($"准备更新失败：{FriendlyError(ex.Message)}", "更新失败", "关闭", IsWarn:=True, AiEnabled:=True)
        End Try
    End Sub

    ''' <summary>按文件头判断更新包类型：zip / exe / rar / 未知。</summary>
    Friend Function SniffPackage(Package As String) As String
        Try
            Dim Head(3) As Byte
            Using Fs As New IO.FileStream(Package, IO.FileMode.Open, IO.FileAccess.Read, IO.FileShare.ReadWrite)
                If Fs.Read(Head, 0, 4) < 4 Then Return "unknown"
            End Using
            If Head(0) = &H50 AndAlso Head(1) = &H4B Then Return "zip"      ' PK.. = zip
            If Head(0) = &H4D AndAlso Head(1) = &H5A Then Return "exe"      ' MZ   = PE
            If Head(0) = &H52 AndAlso Head(1) = &H61 Then Return "rar"      ' Ra   = rar
        Catch ex As Exception
        End Try
        Return "unknown"
    End Function

    ''' <summary>解压更新包；不是压缩包就直接当 exe 复制。统一返回目录。</summary>
    Private Function ExtractOrCopy(Package As String, Root As String, Kind As String) As String
        If Kind = "exe" Then
            '单程序更新：把 exe 放进临时目录，后面按“目录”统一处理
            IO.File.Copy(Package, Root & "newlauncher.exe", True)
            Return Root
        End If
        Dim DestFile As String = Root & "package.zip"
        IO.File.Copy(Package, DestFile, True)
        Using Archive = FileUtils.OpenZip(DestFile)
            Dim RootFull As String = IO.Path.GetFullPath(Root)
            For Each Entry As IO.Compression.ZipArchiveEntry In Archive.Entries
                Dim Rel As String = Entry.FullName.Replace("/"c, "\"c)
                If Rel.EndsWith("\", StringComparison.Ordinal) Then Continue For
                '防 zip slip：包内条目可能带 ..\..\ 试图写到解压目录之外，
                '归一化后必须仍然落在 Root 之下，否则直接跳过。
                Dim Full As String
                Try
                    Full = IO.Path.GetFullPath(IO.Path.Combine(RootFull, Rel))
                Catch ex As Exception
                    Logger.Warn(ex, $"跳过路径非法的压缩包条目：{Entry.FullName}")
                    Continue For
                End Try
                If Not Full.StartsWith(RootFull, StringComparison.OrdinalIgnoreCase) Then
                    Logger.Warn($"跳过越界的压缩包条目：{Entry.FullName}")
                    Continue For
                End If
                DirectoryUtils.Create(PathUtils.RemoveLastPart(Full))
                Entry.ExtractToFile(Full, True)
            Next
        End Using
        Return Root
    End Function

    Private Function FindExe(Root As String) As String
        For Each F In DirectoryUtils.EnumerateFiles(Root, True)
            If PathUtils.GetExtension(F).ToLower() = "exe" Then Return F
        Next
        Return ""
    End Function

#End Region

End Module
