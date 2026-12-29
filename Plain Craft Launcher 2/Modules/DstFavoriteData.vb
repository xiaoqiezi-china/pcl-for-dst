Imports System.IO
Imports System.Linq
Imports System.Text
Imports Newtonsoft.Json
Imports Newtonsoft.Json.Linq

''' <summary>一条收藏记录。存 ResourceProject 的完整 JSON，重启后能还原成可跳转的对象。</summary>
Public Class FavoriteEntry
    Public Property ResourceType As Integer
    Public Property Title As String = ""
    Public Property SubTitle As String = ""
    Public Property Description As String = ""
    Public Property Logo As String = ""
    Public Property ProjectJson As String = ""
    Public Property TimeTicks As Long
    Public Property Key As String = ""
End Class

Public Enum DstFavoriteParseStatus
    Success = 0
    Missing = 1
    Invalid = 2
    TooLarge = 3
    TooMany = 4
End Enum

Public Class DstFavoriteParseResult
    Public Property Status As DstFavoriteParseStatus = DstFavoriteParseStatus.Invalid
    Public Property ErrorMessage As String = ""
    Public Property Items As New List(Of FavoriteEntry)

    Public ReadOnly Property Success As Boolean
        Get
            Return Status = DstFavoriteParseStatus.Success
        End Get
    End Property
End Class

''' <summary>
''' 收藏夹纯数据逻辑。网络协议仍是原来的数组，不改动云端结构；
''' 本地删除标记单独保存在 tombstone 文件中，旧客户端会忽略它，本客户端合并时过滤旧条目。
''' </summary>
Public Module DstFavoriteData

    ''' <summary>云端协议的保护上限：按 UTF-8 字节而不是 .NET 字符数计算。</summary>
    Public Const CloudMaxValueBytes As Long = 1024L * 1024L
    Public Const CloudMaxItems As Integer = 10000
    Public Const ScreenshotResourceType As Integer = 128
    ''' <summary>本地文件只防异常大文件，不套用云端限制（本地可合法超过 1,048,576 字符）。</summary>
    Public Const LocalMaxFileBytes As Long = 64L * 1024L * 1024L
    Public Const LocalMaxItems As Integer = 250000

    Public Function Parse(Json As String, IsCloudSource As Boolean) As DstFavoriteParseResult
        Dim Result As New DstFavoriteParseResult
        If String.IsNullOrWhiteSpace(Json) Then
            If IsCloudSource Then
                Result.Status = DstFavoriteParseStatus.Missing
                Result.ErrorMessage = "云端还没有收藏夹数据"
            Else
                Result.Status = DstFavoriteParseStatus.Success
            End If
            Return Result
        End If

        Dim ByteCount As Long = Encoding.UTF8.GetByteCount(Json)
        If IsCloudSource AndAlso ByteCount > CloudMaxValueBytes Then
            Result.Status = DstFavoriteParseStatus.TooLarge
            Result.ErrorMessage = $"云端收藏数据超过 1 MB（UTF-8 {ByteCount} 字节）"
            Return Result
        End If
        If Not IsCloudSource AndAlso ByteCount > LocalMaxFileBytes Then
            Result.Status = DstFavoriteParseStatus.TooLarge
            Result.ErrorMessage = $"本地收藏文件超过 64 MB（UTF-8 {ByteCount} 字节）"
            Return Result
        End If

        Dim Arr As JArray
        Try
            Using Reader As New StringReader(Json)
                Using Jr As New JsonTextReader(Reader) With {
                    .MaxDepth = 32,
                    .DateParseHandling = DateParseHandling.None
                }
                    Arr = JArray.Load(Jr)
                End Using
            End Using
        Catch ex As Exception
            Result.Status = DstFavoriteParseStatus.Invalid
            Result.ErrorMessage = "收藏数据不是有效 JSON 数组：" & ex.Message
            Return Result
        End Try

        Dim MaxItems As Integer = If(IsCloudSource, CloudMaxItems, LocalMaxItems)
        If Arr.Count > MaxItems Then
            Result.Status = DstFavoriteParseStatus.TooMany
            Result.ErrorMessage = $"收藏条目过多（{Arr.Count} 条，上限 {MaxItems} 条）"
            Return Result
        End If

        Dim ParsedItems As New List(Of FavoriteEntry)
        For Each Token As JToken In Arr
            Dim One As JObject = TryCast(Token, JObject)
            If One Is Nothing Then
                Result.Status = DstFavoriteParseStatus.Invalid
                Result.ErrorMessage = "收藏数组中包含非对象条目"
                Return Result
            End If
            Dim KeyToken As JToken = One("id")
            If KeyToken Is Nothing OrElse KeyToken.Type <> JTokenType.String Then
                Result.Status = DstFavoriteParseStatus.Invalid
                Result.ErrorMessage = "收藏条目缺少字符串 id"
                Return Result
            End If
            Dim Key As String = KeyToken.Value(Of String)().Trim()
            If Key = "" Then
                Result.Status = DstFavoriteParseStatus.Invalid
                Result.ErrorMessage = "收藏条目 id 为空"
                Return Result
            End If
            Dim ResourceType As Integer = 0
            Dim TimeTicks As Long = 0
            If Not TryReadInt(One("t"), ResourceType) OrElse Not TryReadLong(One("k"), TimeTicks) Then
                Result.Status = DstFavoriteParseStatus.Invalid
                Result.ErrorMessage = $"收藏条目 {Key} 的类型或时间字段非法"
                Return Result
            End If
            ' 旧客户端可能把带本机路径的截图条目传到云端；本客户端恢复时直接忽略，绝不带回本地或再次上传。
            If IsCloudSource AndAlso ResourceType = ScreenshotResourceType Then Continue For
            ParsedItems.Add(New FavoriteEntry With {
                .ResourceType = ResourceType,
                .Title = ReadString(One("n")),
                .SubTitle = ReadString(One("s")),
                .Description = ReadString(One("d")),
                .Logo = ReadString(One("l")),
                .ProjectJson = ReadString(One("p")),
                .TimeTicks = TimeTicks,
                .Key = Key
            })
        Next
        Result.Items = ParsedItems
        Result.Status = DstFavoriteParseStatus.Success
        Return Result
    End Function

    ''' <summary>云端序列化剔除截图收藏，避免 Key/SubTitle/Logo 中的本机绝对路径离开设备。</summary>
    Public Function SerializeForCloud(Entries As IEnumerable(Of FavoriteEntry)) As String
        If Entries Is Nothing Then Return "[]"
        Return Serialize(Entries.Where(Function(E) E IsNot Nothing AndAlso E.ResourceType <> ScreenshotResourceType))
    End Function

    Public Function Serialize(Entries As IEnumerable(Of FavoriteEntry)) As String
        Dim Arr As New JArray
        If Entries IsNot Nothing Then
            For Each E In Entries
                If E Is Nothing Then Continue For
                Arr.Add(New JObject From {
                    {"t", E.ResourceType},
                    {"n", If(E.Title, "")},
                    {"s", If(E.SubTitle, "")},
                    {"d", If(E.Description, "")},
                    {"l", If(E.Logo, "")},
                    {"p", If(E.ProjectJson, "")},
                    {"k", E.TimeTicks},
                    {"id", If(E.Key, "")}
                })
            Next
        End If
        Return Arr.ToString(Formatting.None)
    End Function

    ''' <summary>
    ''' 合并本地与远端：同一 Key 取 TimeTicks 较新的那份；远端条目若不长于本地墓碑记录，
    ''' 则视为已删除，不会复活。返回新列表，不修改输入集合。
    ''' </summary>
    Public Function Merge(LocalItems As IEnumerable(Of FavoriteEntry),
                          RemoteItems As IEnumerable(Of FavoriteEntry),
                          Tombstones As IDictionary(Of String, Long)) As List(Of FavoriteEntry)
        Dim Merged As New List(Of FavoriteEntry)
        If LocalItems IsNot Nothing Then Merged.AddRange(LocalItems)
        If RemoteItems IsNot Nothing Then
            For Each Remote In RemoteItems
                If Remote Is Nothing Then Continue For
                Dim DeletedAt As Long
                If Tombstones IsNot Nothing AndAlso Tombstones.TryGetValue(Remote.Key, DeletedAt) AndAlso
                   Remote.TimeTicks <= DeletedAt Then
                    Continue For
                End If
                Dim Local As FavoriteEntry = Merged.FirstOrDefault(Function(E) E.Key = Remote.Key)
                If Local Is Nothing Then
                    Merged.Add(Remote)
                ElseIf Remote.TimeTicks > Local.TimeTicks Then
                    Merged(Merged.IndexOf(Local)) = Remote
                End If
            Next
        End If
        Return Merged
    End Function

    ''' <summary>序列化前检查云端协议上限；返回空串表示可以发送。</summary>
    Public Function ValidateForCloud(Entries As ICollection(Of FavoriteEntry)) As String
        Dim CloudEntries As ICollection(Of FavoriteEntry) =
            If(Entries Is Nothing, New List(Of FavoriteEntry)(),
               Entries.Where(Function(E) E IsNot Nothing AndAlso E.ResourceType <> ScreenshotResourceType).ToList())
        If CloudEntries.Count > CloudMaxItems Then
            Return $"收藏条目过多（{CloudEntries.Count} 条，云端上限 {CloudMaxItems} 条）"
        End If
        Dim Json As String = Serialize(CloudEntries)
        Dim Bytes As Long = Encoding.UTF8.GetByteCount(Json)
        If Bytes > CloudMaxValueBytes Then
            Return $"收藏数据过大（UTF-8 {Bytes} 字节，云端上限 1 MB）"
        End If
        Return ""
    End Function

    Public Function SerializeTombstones(Tombstones As IDictionary(Of String, Long)) As String
        Dim Root As New JObject()
        If Tombstones IsNot Nothing Then
            For Each Pair In Tombstones
                Root(Pair.Key) = Pair.Value
            Next
        End If
        Return Root.ToString(Formatting.None)
    End Function

    Public Function ParseTombstones(Json As String) As Dictionary(Of String, Long)
        Dim Result As New Dictionary(Of String, Long)(StringComparer.Ordinal)
        If String.IsNullOrWhiteSpace(Json) Then Return Result
        Dim Root As JObject = JObject.Parse(Json)
        For Each Pair As JProperty In Root.Properties()
            Dim Ticks As Long
            If Pair.Value.Type = JTokenType.Integer AndAlso
               Long.TryParse(Pair.Value.ToString(), Globalization.NumberStyles.Integer,
                             Globalization.CultureInfo.InvariantCulture, Ticks) AndAlso Ticks >= 0 Then
                Result(Pair.Name) = Ticks
            End If
        Next
        Return Result
    End Function

    Private Function TryReadInt(Token As JToken, ByRef Value As Integer) As Boolean
        Value = 0
        If Token Is Nothing OrElse Token.Type <> JTokenType.Integer Then Return False
        Try
            Value = Token.Value(Of Integer)()
            Return True
        Catch
            Return False
        End Try
    End Function

    Private Function TryReadLong(Token As JToken, ByRef Value As Long) As Boolean
        Value = 0
        If Token Is Nothing OrElse Token.Type <> JTokenType.Integer Then Return False
        Try
            Value = Token.Value(Of Long)()
            Return True
        Catch
            Return False
        End Try
    End Function

    Private Function ReadString(Token As JToken) As String
        If Token Is Nothing OrElse Token.Type = JTokenType.Null Then Return ""
        Return Token.ToString()
    End Function

End Module
