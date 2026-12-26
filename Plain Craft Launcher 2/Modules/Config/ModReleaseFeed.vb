Imports System.Net
Imports System.Text

''' <summary>
''' 一条 GitHub Release 信息。
''' </summary>
Friend Class ReleaseInfo
    Public Property Version As String = ""
    Public Property Notes As String = ""
    Public Property AssetUrl As String = ""
    Public Property AssetName As String = ""
    ''' <summary>Release 里声明的 SHA-256（小写十六进制）；空串表示该 Release 没提供。</summary>
    Public Property AssetSha256 As String = ""
    Public Property Err As String = ""
    ''' <summary>只拿到了版本号，附件列表取不到（多半是 API 限流）。</summary>
    Public Property VersionOnly As Boolean = False
    Public ReadOnly Property Ok As Boolean
        Get
            Return Err = "" AndAlso Version <> ""
        End Get
    End Property
    ''' <summary>能否直接下载。</summary>
    Public ReadOnly Property CanDownload As Boolean
        Get
            Return Ok AndAlso AssetUrl <> ""
        End Get
    End Property
End Class

''' <summary>
''' 从一个 GitHub 仓库的 Release 取版本与附件，并给出可用的下载源。
''' <para>
''' 启动器自身的更新与各种副程序（汉化工具等）都从这里取：它们的区别只是
''' 「哪个仓库、要什么后缀的附件」，取版本、展开镜像、测速、算摘要这套逻辑完全一样，
''' 所以抽成一层，避免每个副程序各抄一遍镜像表。
''' </para>
''' <para>
    ''' 查询优先保证通道语义正确，并在 API 不可用时尽量降级到低配额的网页兜底：
''' </para>
''' <para>
''' 1. 需要稳定通道时直接走 API 的 <c>/releases/latest</c>，由 GitHub 判定最新正式版并返回附件；
''' 2. 其他通道走 Release 列表，按调用方规则选目标；
''' 3. 正文与附件取不到时，再请求 <c>github.com/…/releases/latest</c> 看 302 目标拿版本号。
'''    网页跳转不计入 API 配额，但只能降级成「知道有新版本、需手动下载」。
''' </para>
''' </summary>
Friend Class ReleaseFeed

    ''' <summary>仓库所有者。</summary>
    Public ReadOnly Property Owner As String

    ''' <summary>仓库名。</summary>
    Public ReadOnly Property Repo As String

    Public Sub New(Owner As String, Repo As String)
        Me.Owner = Owner
        Me.Repo = Repo
    End Sub

    ''' <summary>Release 列表 API。会消耗匿名配额。</summary>
    Private ReadOnly Property ApiReleases As String
        Get
            '一次返回更多历史版本，减少副程序查询时误取旧缓存或遗漏候选。
            Return $"https://api.github.com/repos/{Owner}/{Repo}/releases?per_page=100"
        End Get
    End Property

    ''' <summary>GitHub 官方定义的当前最新正式 Release；自动排除草稿和 Pre-release。</summary>
    Private ReadOnly Property ApiLatest As String
        Get
            Return $"https://api.github.com/repos/{Owner}/{Repo}/releases/latest"
        End Get
    End Property

    ''' <summary>最新 Release 的页面地址。只做 302 跳转，不吃 API 配额。</summary>
    Private ReadOnly Property LatestPage As String
        Get
            Return $"https://github.com/{Owner}/{Repo}/releases/latest"
        End Get
    End Property

    ''' <summary>仓库 Releases 页，用于「手动下载」。</summary>
    Public ReadOnly Property ReleasesPage As String
        Get
            Return $"https://github.com/{Owner}/{Repo}/releases"
        End Get
    End Property

    ''' <summary>
    ''' 拼一个「最新版固定附件」的直链：<c>releases/latest/download/&lt;文件名&gt;</c>。
    ''' <para>
    ''' 这条地址由 GitHub 做 302 跳到当前最新的 tag，**不消耗 API 配额**，
    ''' 也不需要先知道版本号——只要附件名保持不变就能一直用。
    ''' 相比走 API 再解析 JSON，它对限流与代理出口 IP 被占满都免疫，
    ''' 是「查不到 Release 信息」时最稳的兜底。
    ''' </para>
    ''' </summary>
    Public Function LatestAssetUrl(FileName As String) As String
        Return $"https://github.com/{Owner}/{Repo}/releases/latest/download/{FileName}"
    End Function

    ''' <summary>加速镜像前缀。按顺序尝试，空串代表官方地址。</summary>
    Private ReadOnly Mirrors As String() = {
        "",
        "https://ghfast.top/",
        "https://gh-proxy.com/"
    }

    ''' <summary>
    ''' 查询接口用的加速前缀。
    ''' <para>
    ''' 只有 gh-proxy 能转发 api.github.com：实测 ghfast 对 API 地址返回 403 Invalid input，
    ''' 所以这里不能照抄下载用的那组镜像。
    ''' </para>
    ''' </summary>
    Private ReadOnly ApiMirrors As String() = {
        "",
        "https://gh-proxy.com/"
    }

    ''' <summary>
    ''' 查询最新 Release。必须在工作线程调用。
    ''' <para>
    ''' 不做任何缓存：更新检查要回答的是「现在有没有新版」，
    ''' 拿上一次的结果没有意义——发了版用户还是看到旧版本号。
    ''' 请求失败就如实报错，也不拿旧结果充数。
    ''' </para>
    ''' </summary>
    ''' <param name="AssetSuffix">
    ''' 要取哪个后缀的附件。启动器更新取 <c>.exe</c>，副程序取 <c>.zip</c>。
    ''' 传空串则取第一个附件。
    ''' </param>
    ''' <param name="AssetFilter">
    ''' 额外的附件名筛选。同一后缀下可能有多个附件（例如安装版与便携版都是 .exe），
    ''' 用它把范围收窄到真正要的那一个；Nothing 表示只按后缀取第一个。
    ''' </param>
    ''' <param name="SkipPrerelease">
    ''' 为 True 时直接使用 GitHub <c>/releases/latest</c> 稳定通道，自动排除草稿和 Pre-release。
    ''' </param>
    Public Function FetchLatest(Optional AssetSuffix As String = ".exe", Optional AssetFilter As Func(Of String, Boolean) = Nothing,
                                Optional SkipPrerelease As Boolean = False) As ReleaseInfo
        Dim Result As ReleaseInfo = FetchFromApi(AssetSuffix, AssetFilter, SkipPrerelease)
        'API 拿不到就退一步：只要版本号，至少能提示有新版
        If Not Result.Ok Then
            Dim VersionOnly As ReleaseInfo = FetchVersionOnly()
            If VersionOnly IsNot Nothing Then
                VersionOnly.Err = ""
                VersionOnly.VersionOnly = True
                If Result.Err <> "" Then VersionOnly.Notes = ""
                Result = VersionOnly
            End If
        End If
        Return Result
    End Function

    ''' <summary>走 API 拿完整的 Release 信息。</summary>
    Private Function FetchFromApi(AssetSuffix As String, AssetFilter As Func(Of String, Boolean), SkipPrerelease As Boolean) As ReleaseInfo
        '官方 api.github.com 在国内并不稳定，也不能只靠它：
        '按官方 → gh-proxy 依次试，第一个拿到的用
        Dim Result As New ReleaseInfo
        Dim ApiPath As String = If(SkipPrerelease, ApiLatest, ApiReleases)
        For Each Mirror As String In ApiMirrors
            Result = FetchFromApiOnce(If(Mirror = "", ApiPath, Mirror & ApiPath), AssetSuffix, AssetFilter, SkipPrerelease)
            If Result.Ok Then Return Result
        Next
        Return Result
    End Function

    Private Function FetchFromApiOnce(Url As String, AssetSuffix As String, AssetFilter As Func(Of String, Boolean), SkipPrerelease As Boolean) As ReleaseInfo
        Dim Result As New ReleaseInfo
        Try
            Dim Json As String = HttpGetText(Url)
            If String.IsNullOrWhiteSpace(Json) Then
                Result.Err = "服务器返回为空"
                Return Result
            End If
            Dim Target As JObject = Nothing
            If SkipPrerelease Then
                '稳定通道直接采用 GitHub /releases/latest，不再自行翻列表猜测正式版。
                Target = TryCast(JToken.Parse(Json), JObject)
                If Target Is Nothing OrElse Target("tag_name") Is Nothing Then
                    Result.Err = "没有获取到最新的正式 Release"
                    Return Result
                End If
            Else
                Dim Arr = TryCast(JToken.Parse(Json), JArray)
                If Arr Is Nothing Then
                    Result.Err = "Release 列表格式异常"
                    Return Result
                End If
                If Arr.Count = 0 Then
                    Result.Err = "仓库里还没有发布过 Release"
                    Return Result
                End If
                For Each Candidate As JToken In Arr
                    Dim Item = TryCast(Candidate, JObject)
                    If Item Is Nothing Then Continue For
                    Dim Draft = Item("draft")
                    If Draft IsNot Nothing AndAlso Draft.Type = JTokenType.Boolean AndAlso Draft.Value(Of Boolean)() Then Continue For
                    Target = Item
                    Exit For
                Next
                If Target Is Nothing Then
                    Result.Err = "仓库里还没有可用的 Release"
                    Return Result
                End If
            End If
            'tag 形如 v1.0.0 或 1.0.0，去掉前导 v 就是版本号
            Result.Version = If(Target("tag_name"), "").ToString().Trim().TrimStart("v"c, "V"c)
            Result.Notes = If(Target("body"), "").ToString()
            '取第一个符合后缀的附件
            Dim Assets As JArray = TryCast(Target("assets"), JArray)
            If Assets IsNot Nothing Then
                For Each Item As JToken In Assets
                    Dim Name As String = If(Item("name"), "").ToString()
                    If (AssetSuffix = "" OrElse Name.EndsWith(AssetSuffix, StringComparison.OrdinalIgnoreCase)) AndAlso
                       (AssetFilter Is Nothing OrElse AssetFilter(Name)) Then
                        Result.AssetName = Name
                        Result.AssetUrl = If(Item("browser_download_url"), "").ToString()
                        'GitHub 给出 sha256:… 形式的摘要，用来校验下载到的文件
                        Dim Digest As String = If(Item("digest"), "").ToString().Trim()
                        If Digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) Then
                            Result.AssetSha256 = Digest.Substring(7).Trim().ToLowerInvariant()
                        End If
                        Exit For
                    End If
                Next
            End If
            If Result.Version = "" Then Result.Err = "Release 里没有版本号"
        Catch ex As System.Net.WebException
            'HttpGetText 走的是原生 HttpWebRequest，403/429 抛的是 WebException；
            '只有 ModNet 那套封装才会抛 HttpRequestCodeException，这里要按状态码自己判断
            Result.Err = FriendlyError(ex.Message)
            Dim Status As Integer = 0
            Dim Resp As System.Net.HttpWebResponse = TryCast(ex.Response, System.Net.HttpWebResponse)
            If Resp IsNot Nothing Then Status = CInt(Resp.StatusCode)
            '403/429 是配额，404 是仓库本身拿不到（私有仓库对匿名请求就是这么回的，
            '和「仓库不存在」同一个响应，区分不开）。这两类必须报准，
            '否则用户看到「接口尚未部署」会以为是对方服务没上线，白等。
            If Status = 403 OrElse Status = 429 Then
                Result.Err = "API 请求失败（多半是匿名配额用尽），请稍后再试"
            ElseIf Status = 404 Then
                If SkipPrerelease Then
                    Result.Err = "仓库里还没有发布过正式 Release"
                Else
                    Result.Err = $"GitHub 上找不到公开的 {Owner}/{Repo}，仓库可能尚未公开或名称有误"
                End If
            End If
            Logger.Info($"查询 Release 失败（{Owner}/{Repo}）：HTTP {Status}，{ex.Message}")
        Catch ex As Exception
            Result.Err = FriendlyError(ex.Message)
            Logger.Warn(ex, $"查询 GitHub Release 失败（{Owner}/{Repo}）")
        End Try
        Return Result
    End Function

    ''' <summary>
    ''' 只取版本号：请求 releases/latest，读 302 跳转后的地址。
    ''' 这条路径不消耗 API 配额，是最稳的兜底。
    ''' </summary>
    Private Function FetchVersionOnly() As ReleaseInfo
        Try
            Dim Req As HttpWebRequest = CType(WebRequest.Create(LatestPage), HttpWebRequest)
            Req.Method = "GET"
            Req.Timeout = 15000
            Req.UserAgent = "PCL-Updater"
            Req.AllowAutoRedirect = False
            Using Resp As HttpWebResponse = CType(Req.GetResponse(), HttpWebResponse)
                Dim Location As String = Resp.Headers("Location")
                If String.IsNullOrEmpty(Location) Then Return Nothing
                '形如 https://github.com/owner/repo/releases/tag/1.0.0
                Dim Marker As String = "/releases/tag/"
                Dim Index As Integer = Location.IndexOf(Marker, StringComparison.OrdinalIgnoreCase)
                If Index < 0 Then Return Nothing
                Dim Tag As String = Location.Substring(Index + Marker.Length)
                If Tag = "" Then Return Nothing
                Return New ReleaseInfo With {.Version = Tag.Trim().TrimStart("v"c, "V"c)}
            End Using
        Catch ex As Exception
            Logger.Info($"只取版本号也失败了（{Owner}/{Repo}）：{ex.Message}")
            Return Nothing
        End Try
    End Function

    ''' <summary>
    ''' 把一个 Release 附件地址展开成所有可用下载源：官方在前，镜像在后。
    ''' 交给 NetFile 依次尝试，前一个失败会自动换下一个。
    ''' </summary>
    Public Function BuildSources(Url As String) As String()
        Dim Result As New List(Of String)
        For Each Mirror As String In Mirrors
            Result.Add(If(Mirror = "", Url, Mirror & Url))
        Next
        Return Result.ToArray()
    End Function

    ''' <summary>算文件的 SHA-256，返回小写十六进制。失败返回空串。</summary>
    Public Function GetFileSha256(FilePath As String) As String
        Try
            Using Sha As System.Security.Cryptography.SHA256 = System.Security.Cryptography.SHA256.Create()
                Using Fs As New IO.FileStream(FilePath, IO.FileMode.Open, IO.FileAccess.Read, IO.FileShare.Read)
                    Dim Hash As Byte() = Sha.ComputeHash(Fs)
                    Dim Sb As New Text.StringBuilder(Hash.Length * 2)
                    For Each B As Byte In Hash
                        Sb.Append(B.ToString("x2"))
                    Next
                    Return Sb.ToString()
                End Using
            End Using
        Catch ex As Exception
            Logger.Warn(ex, $"计算文件 SHA-256 失败：{FilePath}")
            Return ""
        End Try
    End Function

    ''' <summary>GET 文本。GitHub API 要求带 User-Agent 与 Accept，否则直接 403。</summary>
    Private Function HttpGetText(Url As String) As String
        Dim Req As HttpWebRequest = CType(WebRequest.Create(Url), HttpWebRequest)
        Req.Method = "GET"
        Req.Timeout = 15000
        Req.UserAgent = "PCL-Updater"
        Req.Accept = "application/vnd.github+json"
        Using Resp As HttpWebResponse = CType(Req.GetResponse(), HttpWebResponse)
            Using Reader As New IO.StreamReader(Resp.GetResponseStream(), Encoding.UTF8)
                Return Reader.ReadToEnd()
            End Using
        End Using
    End Function

    ''' <summary>
    ''' 测一批下载源的速度，按从快到慢返回。
    ''' <para>
    ''' 只取每个源的前若干字节，测完就断开——目的是比较谁快，不是下完。
    ''' 测不出来的源（超时、报错）排到最后，仍然保留作为兜底。
    ''' </para>
    ''' </summary>
    ''' <param name="Urls">候选地址。</param>
    ''' <param name="ProbeBytes">每个源试探下载的字节数。</param>
    ''' <param name="TimeoutMs">单个源的超时。</param>
    Public Function RankSourcesBySpeed(Urls As String(), Optional ProbeBytes As Integer = 256 * 1024, Optional TimeoutMs As Integer = 5000) As String()
        If Urls Is Nothing OrElse Urls.Length <= 1 Then Return Urls
        Dim Results As New List(Of KeyValuePair(Of String, Double))
        Dim LockObj As New Object()
        Dim Tasks As New List(Of Threading.Tasks.Task)
        For Each Url In Urls
            Dim Target As String = Url
            Tasks.Add(Threading.Tasks.Task.Run(
                Sub()
                    Dim Speed As Double = MeasureOne(Target, ProbeBytes, TimeoutMs)
                    SyncLock LockObj
                        Results.Add(New KeyValuePair(Of String, Double)(Target, Speed))
                    End SyncLock
                End Sub))
        Next
        Try
            '超时返回 False 而不是抛异常：这时后台任务还在往 Results 里写，
            '必须继续等它们收尾，否则下面的排序会撞上「集合已修改」
            If Not Threading.Tasks.Task.WaitAll(Tasks.ToArray, TimeoutMs + 3000) Then
                Logger.Warn("测速超时，等待未完成的源收尾")
                Try
                    Threading.Tasks.Task.WaitAll(Tasks.ToArray, 5000)
                Catch ex As Exception
                    Logger.Warn(ex, "测速任务收尾失败，按已有结果排序")
                End Try
            End If
        Catch ex As Exception
            Logger.Warn(ex, "测速过程出错")
        End Try
        '按速度降序；测不出来的（0）排最后。
        '在锁里复制一份再排序，避免还有任务在写
        Dim Snapshot As List(Of KeyValuePair(Of String, Double))
        SyncLock LockObj
            Snapshot = Results.ToList()
        End SyncLock
        Dim Sorted As List(Of String) = Snapshot.OrderByDescending(Function(P) P.Value).Select(Function(P) P.Key).ToList()
        '没测出结果的源也要保留，否则会少一条兜底
        For Each Url In Urls
            If Not Sorted.Contains(Url) Then Sorted.Add(Url)
        Next
        Return Sorted.ToArray()
    End Function

    ''' <summary>测单个源：返回字节/秒，失败返回 0。</summary>
    Private Function MeasureOne(Url As String, ProbeBytes As Integer, TimeoutMs As Integer) As Double
        Try
            Dim Req As HttpWebRequest = CType(WebRequest.Create(Url), HttpWebRequest)
            Req.Method = "GET"
            Req.Timeout = TimeoutMs
            Req.ReadWriteTimeout = TimeoutMs
            Req.UserAgent = "PCL-Updater"
            '只要前一段，服务器支持 Range 就能省流量；不支持也无所谓，读完就断
            Req.AddRange(0, ProbeBytes - 1)
            Dim Watch As Stopwatch = Stopwatch.StartNew()
            Using Resp As HttpWebResponse = CType(Req.GetResponse(), HttpWebResponse)
                Using Stream As IO.Stream = Resp.GetResponseStream()
                    Dim Buffer(8191) As Byte
                    Dim Total As Long = 0
                    Do While Total < ProbeBytes AndAlso Watch.ElapsedMilliseconds < TimeoutMs
                        Dim Read As Integer = Stream.Read(Buffer, 0, Buffer.Length)
                        If Read <= 0 Then Exit Do
                        Total += Read
                    Loop
                    Watch.Stop()
                    If Total <= 0 OrElse Watch.ElapsedMilliseconds <= 0 Then Return 0
                    Return Total * 1000.0 / Watch.ElapsedMilliseconds
                End Using
            End Using
        Catch ex As Exception
            Logger.Info($"测速失败（{Url}）：{ex.Message}")
            Return 0
        End Try
    End Function

End Class
