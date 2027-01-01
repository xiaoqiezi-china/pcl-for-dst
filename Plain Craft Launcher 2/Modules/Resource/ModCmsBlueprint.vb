Imports Newtonsoft.Json.Linq
Imports System.Net.Http
Imports System.Text.RegularExpressions

''' <summary>
''' CMS 蓝图站公开 API v1 客户端与数据模型。
''' 文档：https://www.creativemechanicserver.com/api/
''' </summary>
Public Module ModCmsBlueprint

    Public Const SiteBase As String = "https://www.creativemechanicserver.com"
    Public Const SiteTreeUrl As String = SiteBase & "/tree/"
    Private Const ApiPosts As String = "/api/v1/posts/"
    Private Const DefaultPageSize As Integer = 20

    Private ReadOnly CacheLock As New Object
    Private ReadOnly SearchCache As New Dictionary(Of String, BlueprintSearchResult)
    Private ReadOnly DetailCache As New Dictionary(Of Integer, BlueprintDetail)

    Public Class BlueprintQuery
        Public Keyword As String = ""
        Public McVersionIds As String() = {}
        Public LoaderIds As String() = {}
        Public FunctionId As String = ""
        Public Sort As String = "download"
        Public Order As String = "down"
        Public Page As Integer = 1
        Public PageSize As Integer = DefaultPageSize
    End Class

    Public Class BlueprintSearchResult
        Public Count As Integer
        Public Page As Integer = 1
        Public PageSize As Integer = DefaultPageSize
        Public Pages As Integer = 1
        Public Results As New List(Of BlueprintSummary)
    End Class

    Public Class BlueprintVersion
        Public Minecraft As String = ""
        Public Create As String = ""
        Public Loader As String = ""

        Public ReadOnly Property DisplayText As String
            Get
                Dim Parts As New List(Of String)
                If Minecraft <> "" Then Parts.Add("MC " & Minecraft)
                If Create <> "" Then Parts.Add("Create " & Create)
                If Loader <> "" Then Parts.Add(Loader)
                Return String.Join(" · ", Parts)
            End Get
        End Property
    End Class

    Public Class BlueprintSummary
        Public Id As Integer
        Public Title As String = ""
        Public Description As String = ""
        Public Author As String = ""
        Public CreatedAt As Date = Date.MinValue
        Public UpdatedAt As Date = Date.MinValue
        Public Url As String = ""
        Public ApiUrl As String = ""
        Public CoverUrl As String = ""
        Public Dimensions As New List(Of Integer)
        Public Stress As Long
        Public Delay As Integer
        Public Downloads As Long
        Public BlueprintCount As Integer
        Public FunctionId As Integer = -1
        Public FunctionName As String = ""
        Public Tags As New List(Of String)
        Public Versions As New List(Of BlueprintVersion)
    End Class

    Public Class BlueprintDependency
        Public Name As String = ""
        Public Identifier As String = ""
        Public IconUrl As String = ""
    End Class

    Public Class BlueprintMaterial
        Public Id As String = ""
        Public Count As Long
    End Class

    Public Class BlueprintAttachment
        Public Id As Long
        Public Name As String = ""
        Public Notes As String = ""
        Public Format As String = "nbt"
        Public SizeBytes As Long
        Public Downloads As Long
        Public Warning As String = ""
        Public DownloadUrl As String = ""
        Public SourceUrl As String = ""
        Public PreviewUrl As String = ""
        Public ToolboxUrl As String = ""
        Public BlockCount As Long
        Public Dimensions As New List(Of Integer)
        Public Materials As New List(Of BlueprintMaterial)
    End Class

    Public Class BlueprintDetail
        Public Summary As New BlueprintSummary
        Public ContentHtml As String = ""
        Public Dependencies As New List(Of BlueprintDependency)
        Public Images As New List(Of String)
        Public Blueprints As New List(Of BlueprintAttachment)

        ''' <summary>优先返回纯文本简介；简介为空时从正文 HTML 粗略提取纯文本。</summary>
        Public Function GetDescriptionText() As String
            If Summary IsNot Nothing AndAlso Not String.IsNullOrWhiteSpace(Summary.Description) Then
                Return Summary.Description.Trim()
            End If
            Dim Text As String = If(ContentHtml, "")
            If String.IsNullOrWhiteSpace(Text) Then Return ""
            Text = Regex.Replace(Text, "<br\s*/?>", vbLf, RegexOptions.IgnoreCase)
            Text = Regex.Replace(Text, "</(p|div|li|h[1-6])>", vbLf, RegexOptions.IgnoreCase)
            Text = Regex.Replace(Text, "<[^>]+>", "")
            Text = Net.WebUtility.HtmlDecode(Text)
            Return Regex.Replace(Text.Replace(vbCrLf, vbLf), "\n{3,}", vbLf & vbLf).Trim()
        End Function
    End Class

    ''' <summary>清空搜索与详情内存缓存。</summary>
    Public Sub ClearCache()
        SyncLock CacheLock
            SearchCache.Clear()
            DetailCache.Clear()
        End SyncLock
    End Sub

    ''' <summary>搜索蓝图（工作线程调用）。</summary>
    Public Function SearchPosts(Query As BlueprintQuery, Optional Force As Boolean = False) As BlueprintSearchResult
        Dim Url As String = BuildSearchUrl(Query)
        If Not Force Then
            SyncLock CacheLock
                Dim Cached As BlueprintSearchResult = Nothing
                If SearchCache.TryGetValue(Url, Cached) Then Return Cached
            End SyncLock
        End If
        Dim Obj As JObject = RequestJson(Url)
        Dim Result As BlueprintSearchResult = ParseSearchResult(Obj, Query)
        SyncLock CacheLock
            SearchCache(Url) = Result
        End SyncLock
        Return Result
    End Function

    ''' <summary>获取单个发布详情（工作线程调用）。</summary>
    Public Function FetchDetail(PostId As Integer, Optional Force As Boolean = False) As BlueprintDetail
        If PostId <= 0 Then Throw New ArgumentOutOfRangeException(NameOf(PostId))
        If Not Force Then
            SyncLock CacheLock
                Dim Cached As BlueprintDetail = Nothing
                If DetailCache.TryGetValue(PostId, Cached) Then Return Cached
            End SyncLock
        End If
        Dim Obj As JObject = RequestJson(SiteBase & ApiPosts & PostId & "/")
        Dim Detail As BlueprintDetail = ParseDetail(Obj)
        If Detail.Summary.Id <> PostId Then Throw New FormatException("蓝图详情与所选项目不符")
        SyncLock CacheLock
            DetailCache(PostId) = Detail
        End SyncLock
        Return Detail
    End Function

    ''' <summary>
    ''' 把蓝图摘要序列化成适合收藏夹持久化的紧凑 JSON 快照。
    ''' 结构尽量贴近 API 原始字段，方便 <see cref="ParseSummarySnapshot"/> 直接复用解析逻辑。
    ''' </summary>
    Public Function SerializeSummary(Post As BlueprintSummary) As String
        If Post Is Nothing OrElse Post.Id <= 0 Then Return ""
        Dim DimensionArray As New JArray
        If Post.Dimensions IsNot Nothing Then
            For Each Value As Integer In Post.Dimensions
                DimensionArray.Add(Value)
            Next
        End If
        Dim Obj As New JObject From {
            {"id", Post.Id},
            {"title", If(Post.Title, "")},
            {"description", If(Post.Description, "")},
            {"author", If(Post.Author, "")},
            {"created_at", FormatIsoDate(Post.CreatedAt)},
            {"updated_at", FormatIsoDate(Post.UpdatedAt)},
            {"url", If(Post.Url, "")},
            {"api_url", If(Post.ApiUrl, "")},
            {"cover_url", If(Post.CoverUrl, "")},
            {"dimensions", DimensionArray},
            {"stress", Post.Stress},
            {"delay", Post.Delay},
            {"downloads", Post.Downloads},
            {"blueprint_count", Post.BlueprintCount}
        }
        If Post.FunctionId > 0 OrElse Post.FunctionName <> "" Then
            Obj("function") = New JObject From {
                {"id", Post.FunctionId},
                {"name", If(Post.FunctionName, "")}
            }
        End If
        If Post.Tags IsNot Nothing AndAlso Post.Tags.Count > 0 Then
            Dim TagArray As New JArray
            For Each Tag As String In Post.Tags
                If Tag <> "" Then TagArray.Add(New JObject From {{"name", Tag}})
            Next
            If TagArray.Count > 0 Then
                Obj("tags") = New JObject From {{"snapshot", TagArray}}
            End If
        End If
        If Post.Versions IsNot Nothing AndAlso Post.Versions.Count > 0 Then
            Dim VersionArray As New JArray
            For Each Version As BlueprintVersion In Post.Versions
                If Version Is Nothing Then Continue For
                VersionArray.Add(New JObject From {
                    {"minecraft", New JObject From {{"name", If(Version.Minecraft, "")}}},
                    {"create", New JObject From {{"name", If(Version.Create, "")}}},
                    {"loader", New JObject From {{"name", If(Version.Loader, "")}}}
                })
            Next
            If VersionArray.Count > 0 Then Obj("versions") = VersionArray
        End If
        Return Obj.ToString(Newtonsoft.Json.Formatting.None)
    End Function

    ''' <summary>从收藏夹里保存的摘要快照还原蓝图信息；内容损坏时返回 Nothing。</summary>
    Public Function ParseSummarySnapshot(Json As String) As BlueprintSummary
        If String.IsNullOrWhiteSpace(Json) OrElse Json.Length > 256 * 1024 Then Return Nothing
        Try
            Dim Obj As JObject
            Using Reader As New IO.StringReader(Json)
                ' 不要自动把 ISO 时间字符串转成 DateTime，否则会丢时区信息
                Using Jr As New Newtonsoft.Json.JsonTextReader(Reader) With {
                        .DateParseHandling = Newtonsoft.Json.DateParseHandling.None, .MaxDepth = 32}
                    Obj = TryCast(JToken.Load(Jr), JObject)
                End Using
            End Using
            If Obj Is Nothing Then Return Nothing
            Dim Summary As BlueprintSummary = ParseSummary(Obj)
            If Summary Is Nothing OrElse Summary.Id <= 0 Then Return Nothing
            Return Summary
        Catch ex As Exception
            Return Nothing
        End Try
    End Function

    Private Function FormatIsoDate(Value As Date) As String
        If Value = Date.MinValue Then Return ""
        Dim Utc As Date = If(Value.Kind = DateTimeKind.Utc, Value, Value.ToUniversalTime())
        Return Utc.ToString("o", Globalization.CultureInfo.InvariantCulture)
    End Function

    ''' <summary>蓝图附件的扩展名，统一转小写并去掉前导点；空值回退到 nbt。</summary>
    Public Function NormalizeBlueprintExtension(Format As String) As String
        Dim Ext As String = If(Format, "nbt").Trim().TrimStart("."c).ToLowerInvariant()
        Return If(Ext = "", "nbt", Ext)
    End Function

    ''' <summary>把蓝图文件名清理成可安全写入磁盘的名称。</summary>
    Public Function SanitizeBlueprintFileName(Value As String) As String
        If String.IsNullOrWhiteSpace(Value) Then Return ""
        Dim Result As String = Value.Trim()
        For Each InvalidChar As Char In IO.Path.GetInvalidFileNameChars()
            Result = Result.Replace(InvalidChar, "_"c)
        Next
        Result = Result.Trim().TrimEnd("."c, " "c)
        If Result.Length > 100 Then Result = Result.Substring(0, 100).TrimEnd()
        Return Result
    End Function

    ''' <summary>计算附件最终落盘文件名，自动补上正确的扩展名。</summary>
    Public Function BuildBlueprintFileName(File As BlueprintAttachment) As String
        If File Is Nothing Then Return ""
        Dim Ext As String = NormalizeBlueprintExtension(File.Format)
        Dim BaseName As String = SanitizeBlueprintFileName(File.Name)
        If BaseName = "" Then BaseName = "blueprint-" & File.Id.ToString()
        If Not BaseName.EndsWith("." & Ext, StringComparison.OrdinalIgnoreCase) Then
            BaseName &= "." & Ext
        End If
        Return BaseName
    End Function

    ''' <summary>附加唯一 operation 参数，避免 CDN/客户端缓存导致重复下载到旧文件。</summary>
    Public Function BuildBlueprintDownloadUrl(File As BlueprintAttachment) As String
        If File Is Nothing OrElse String.IsNullOrWhiteSpace(File.DownloadUrl) Then
            Throw New ArgumentException("该附件没有提供下载地址", NameOf(File))
        End If
        Dim Url As String = File.DownloadUrl.Trim()
        Dim Separator As String = If(Url.Contains("?"), "&", "?")
        Return Url & Separator & "operation=" & Guid.NewGuid().ToString()
    End Function

    Public Function BuildSearchUrl(Query As BlueprintQuery) As String
        If Query Is Nothing Then Query = New BlueprintQuery
        Dim Params As New List(Of String)
        AddQueryParam(Params, "q", Query.Keyword)
        'CMS 的多选使用重复键，各维度内取并集，版本和加载器须在同一组合中匹配。
        For Each Id In Query.McVersionIds
            AddQueryParam(Params, "mc_ver", Id)
        Next
        For Each Id In Query.LoaderIds
            AddQueryParam(Params, "loader", Id)
        Next
        AddQueryParam(Params, "function", Query.FunctionId)
        AddQueryParam(Params, "sort", If(String.IsNullOrWhiteSpace(Query.Sort), "time", Query.Sort))
        AddQueryParam(Params, "order", If(String.IsNullOrWhiteSpace(Query.Order), "down", Query.Order))
        AddQueryParam(Params, "page", Math.Max(1, Query.Page).ToString())
        AddQueryParam(Params, "page_size", Math.Max(1, Math.Min(100, Query.PageSize)).ToString())
        Return SiteBase & ApiPosts & If(Params.Count > 0, "?" & String.Join("&", Params), "")
    End Function

    Private Sub AddQueryParam(Params As List(Of String), Key As String, Value As String)
        If String.IsNullOrWhiteSpace(Value) Then Return
        Params.Add(Key & "=" & Uri.EscapeDataString(Value.Trim()))
    End Sub

    Private Function RequestJson(Url As String) As JObject
        Dim Headers(0, 1) As String
        Headers(0, 0) = "Accept"
        Headers(0, 1) = "application/json"
        Dim Body As String = NetRequestByClient(Url, HttpMethod.Get, Accept:="application/json",
                                                Timeout:=15000, Headers:=Headers, MakeLog:=False)
        Dim Obj As JObject = TryCast(JToken.Parse(Body), JObject)
        If Obj Is Nothing Then Throw New FormatException("蓝图站返回了无法识别的数据")
        Return Obj
    End Function

    Public Function FormatError(ex As Exception) As String
        If ex Is Nothing Then Return "未知错误"
        Dim Msg As String = If(ex.Message, "").Trim()
        If Msg.Contains("418") Then Return "蓝图站传输限频，请稍后再试"
        If Msg.Contains("429") Then Return "请求过于频繁，请稍后再试"
        If Msg.Contains("404") Then Return "发布不存在或已被删除"
        If Msg.Contains("400") Then Return "搜索参数不被蓝图站接受"
        If Msg.Contains("超时") OrElse Msg.IndexOf("Timeout", StringComparison.OrdinalIgnoreCase) >= 0 Then Return "连接蓝图站超时"
        Dim FirstLine As String = Msg.Replace(vbCrLf, vbLf).Split(ChrW(10))(0).Trim()
        If FirstLine.Length > 90 Then FirstLine = FirstLine.Substring(0, 90) & "…"
        Return If(FirstLine = "", "连接蓝图站失败", FirstLine)
    End Function

    Private Function ParseSearchResult(Obj As JObject, Query As BlueprintQuery) As BlueprintSearchResult
        Dim Result As New BlueprintSearchResult With {
            .Count = CInt(Math.Min(Integer.MaxValue, GetLong(Obj("count")))),
            .Page = CInt(Math.Max(1, Math.Min(Integer.MaxValue, GetLong(Obj("page"), 1)))),
            .PageSize = CInt(Math.Max(1, Math.Min(100, GetLong(Obj("page_size"), If(Query Is Nothing, DefaultPageSize, Query.PageSize))))),
            .Pages = CInt(Math.Max(1, Math.Min(Integer.MaxValue, GetLong(Obj("pages"), 1))))
        }
        Dim Arr As JArray = TryCast(Obj("results"), JArray)
        If Arr IsNot Nothing Then
            For Each Token As JToken In Arr
                Dim Item As JObject = TryCast(Token, JObject)
                If Item Is Nothing Then Continue For
                Dim Summary As BlueprintSummary = ParseSummary(Item)
                If Summary IsNot Nothing AndAlso Summary.Id > 0 Then Result.Results.Add(Summary)
            Next
        End If
        Return Result
    End Function

    Private Function ParseSummary(Item As JObject) As BlueprintSummary
        If Item Is Nothing Then Return Nothing
        Dim Summary As New BlueprintSummary With {
            .Id = CInt(GetLong(Item("id"))),
            .Title = GetText(Item("title")),
            .Description = GetText(Item("description")),
            .Author = GetText(Item("author")),
            .CreatedAt = ParseDate(Item("created_at")),
            .UpdatedAt = ParseDate(Item("updated_at")),
            .Url = GetText(Item("url")),
            .ApiUrl = GetText(Item("api_url")),
            .CoverUrl = GetText(Item("cover_url")),
            .Stress = GetLong(Item("stress")),
            .Delay = CInt(GetLong(Item("delay"))),
            .Downloads = GetLong(Item("downloads")),
            .BlueprintCount = CInt(GetLong(Item("blueprint_count")))
        }
        Summary.Dimensions = ParseIntList(Item("dimensions"))
        Dim FuncObj As JObject = TryCast(Item("function"), JObject)
        If FuncObj IsNot Nothing Then
            Summary.FunctionId = CInt(GetLong(FuncObj("id")))
            Summary.FunctionName = GetText(FuncObj("name"))
        End If
        Dim TagsObj As JObject = TryCast(Item("tags"), JObject)
        If TagsObj IsNot Nothing Then
            For Each Prop As JProperty In TagsObj.Properties
                Dim Arr As JArray = TryCast(Prop.Value, JArray)
                If Arr Is Nothing Then Continue For
                For Each TagToken As JToken In Arr
                    Dim TagObj As JObject = TryCast(TagToken, JObject)
                    Dim TagName As String = If(TagObj Is Nothing, "", GetText(TagObj("name")))
                    If TagName <> "" AndAlso Not Summary.Tags.Contains(TagName) Then Summary.Tags.Add(TagName)
                Next
            Next
        End If
        Dim VersionsArr As JArray = TryCast(Item("versions"), JArray)
        If VersionsArr IsNot Nothing Then
            For Each VersionToken As JToken In VersionsArr
                Dim VersionObj As JObject = TryCast(VersionToken, JObject)
                If VersionObj Is Nothing Then Continue For
                Dim McObj As JObject = TryCast(VersionObj("minecraft"), JObject)
                Dim CreateObj As JObject = TryCast(VersionObj("create"), JObject)
                Dim LoaderObj As JObject = TryCast(VersionObj("loader"), JObject)
                Dim Version As New BlueprintVersion With {
                    .Minecraft = If(McObj Is Nothing, "", GetText(McObj("name"))),
                    .Create = If(CreateObj Is Nothing, "", GetText(CreateObj("name"))),
                    .Loader = If(LoaderObj Is Nothing, "", GetText(LoaderObj("name")))
                }
                If Version.Minecraft <> "" OrElse Version.Create <> "" OrElse Version.Loader <> "" Then
                    Summary.Versions.Add(Version)
                End If
            Next
        End If
        Return Summary
    End Function

    Private Function ParseDetail(Obj As JObject) As BlueprintDetail
        Dim Detail As New BlueprintDetail With {
            .Summary = ParseSummary(Obj),
            .ContentHtml = GetText(Obj("content_html"))
        }
        Dim DependenciesArr As JArray = TryCast(Obj("dependencies"), JArray)
        If DependenciesArr IsNot Nothing Then
            For Each Token As JToken In DependenciesArr
                Dim DepObj As JObject = TryCast(Token, JObject)
                If DepObj Is Nothing Then Continue For
                Detail.Dependencies.Add(New BlueprintDependency With {
                    .Name = GetText(DepObj("name")),
                    .Identifier = GetText(DepObj("identifier")),
                    .IconUrl = GetText(DepObj("icon_url"))
                })
            Next
        End If
        Dim ImagesArr As JArray = TryCast(Obj("images"), JArray)
        If ImagesArr IsNot Nothing Then
            For Each Token As JToken In ImagesArr
                Dim ImageObj As JObject = TryCast(Token, JObject)
                Dim Url As String = If(ImageObj Is Nothing, "", GetText(ImageObj("url")))
                If Url <> "" Then Detail.Images.Add(Url)
            Next
        End If
        Dim FilesArr As JArray = TryCast(Obj("blueprints"), JArray)
        If FilesArr IsNot Nothing Then
            For Each Token As JToken In FilesArr
                Dim FileObj As JObject = TryCast(Token, JObject)
                If FileObj Is Nothing Then Continue For
                Dim File As New BlueprintAttachment With {
                    .Id = GetLong(FileObj("id")),
                    .Name = GetText(FileObj("name")),
                    .Notes = GetText(FileObj("notes")),
                    .Format = GetText(FileObj("format"), "nbt"),
                    .SizeBytes = GetLong(FileObj("size_bytes")),
                    .Downloads = GetLong(FileObj("downloads")),
                    .Warning = GetText(FileObj("warning")),
                    .DownloadUrl = GetText(FileObj("download_url")),
                    .SourceUrl = GetText(FileObj("source_url")),
                    .PreviewUrl = GetText(FileObj("preview_url")),
                    .ToolboxUrl = GetText(FileObj("toolbox_url"))
                }
                If File.Format = "" Then File.Format = "nbt"
                If File.DownloadUrl = "" AndAlso File.Id > 0 Then
                    File.DownloadUrl = SiteBase & "/api/v1/blueprints/" & File.Id & "/download/"
                End If
                If File.Name = "" Then File.Name = "蓝图 " & File.Id
                Dim Analysis As JObject = TryCast(FileObj("analysis"), JObject)
                If Analysis IsNot Nothing Then
                    File.BlockCount = GetLong(Analysis("block_count"))
                    File.Dimensions = ParseIntList(Analysis("dimensions"))
                End If
                Dim MaterialsObj As JObject = TryCast(FileObj("materials"), JObject)
                If MaterialsObj IsNot Nothing Then
                    For Each Prop As JProperty In MaterialsObj.Properties
                        Dim Count As Long = GetLong(Prop.Value)
                        If Count > 0 Then File.Materials.Add(New BlueprintMaterial With {.Id = Prop.Name, .Count = Count})
                    Next
                    File.Materials.Sort(Function(A, B) B.Count.CompareTo(A.Count))
                End If
                Detail.Blueprints.Add(File)
            Next
        End If
        Return Detail
    End Function

    Private Function ParseIntList(Token As JToken) As List(Of Integer)
        Dim Result As New List(Of Integer)
        Dim Arr As JArray = TryCast(Token, JArray)
        If Arr Is Nothing Then Return Result
        For Each Item As JToken In Arr
            Result.Add(CInt(Math.Max(0, Math.Min(Integer.MaxValue, GetLong(Item)))))
        Next
        Return Result
    End Function

    Private Function ParseDate(Token As JToken) As Date
        Dim Text As String = GetText(Token)
        If Text = "" Then Return Date.MinValue
        Dim Offset As DateTimeOffset
        If DateTimeOffset.TryParse(Text, Globalization.CultureInfo.InvariantCulture,
                                   Globalization.DateTimeStyles.None, Offset) Then Return Offset.LocalDateTime
        Dim Value As Date
        If Date.TryParse(Text, Globalization.CultureInfo.InvariantCulture,
                         Globalization.DateTimeStyles.RoundtripKind, Value) Then
            If Value.Kind = DateTimeKind.Utc Then Return Value.ToLocalTime()
            Return Value
        End If
        Return Date.MinValue
    End Function

    Private Function GetText(Token As JToken, Optional DefaultValue As String = "") As String
        If Token Is Nothing OrElse Token.Type = JTokenType.Null Then Return DefaultValue
        Return Token.ToString().Trim()
    End Function

    Private Function GetLong(Token As JToken, Optional DefaultValue As Long = 0) As Long
        If Token Is Nothing OrElse Token.Type = JTokenType.Null Then Return DefaultValue
        Try
            If Token.Type = JTokenType.Integer Then Return Token.Value(Of Long)()
            If Token.Type = JTokenType.Float Then Return CLng(Token.Value(Of Double)())
            Dim Result As Long
            If Long.TryParse(Token.ToString(), Globalization.NumberStyles.Integer,
                             Globalization.CultureInfo.InvariantCulture, Result) Then Return Result
        Catch ex As Exception
        End Try
        Return DefaultValue
    End Function

End Module
