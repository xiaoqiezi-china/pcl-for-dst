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

''' <summary>一个用户创建的收藏夹分组。</summary>
Public Class FavoriteGroupInfo
    Public Property Id As String = ""
    Public Property Name As String = ""
    Public Property ResourceType As Integer
    Public Property UpdatedTicks As Long
End Class

''' <summary>一条收藏所属的分组。GroupId 为空表示未分组，UpdatedTicks 用于多端合并。</summary>
Public Class FavoriteGroupAssignment
    Public Property GroupId As String = ""
    Public Property UpdatedTicks As Long
End Class

''' <summary>收藏夹分组、删除标记与条目归属的完整状态。</summary>
Public Class DstFavoriteGroupState
    Public Property Groups As New List(Of FavoriteGroupInfo)
    Public Property Deleted As New Dictionary(Of String, Long)(StringComparer.Ordinal)
    Public Property Assignments As New Dictionary(Of String, FavoriteGroupAssignment)(StringComparer.Ordinal)
End Class

Public Class DstFavoriteGroupParseResult
    Public Property Status As DstFavoriteParseStatus = DstFavoriteParseStatus.Invalid
    Public Property ErrorMessage As String = ""
    Public Property State As New DstFavoriteGroupState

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
    Public Const MaxGroupNameLength As Integer = 24
    Public Const CloudMaxGroups As Integer = 200
    Public Const LocalMaxGroups As Integer = 1000
    Public Const CloudMaxGroupAssignments As Integer = CloudMaxItems
    Public Const LocalMaxGroupAssignments As Integer = LocalMaxItems
    Public Const CloudMaxGroupValueBytes As Long = 1024L * 1024L
    Public Const LocalMaxGroupFileBytes As Long = 64L * 1024L * 1024L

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

    ''' <summary>单个资源分类是否允许创建收藏夹分组。</summary>
    Public Function IsFavoriteGroupType(Value As Integer) As Boolean
        Select Case Value
            Case 1, 2, 4, 8, 16, 64, 256
                Return True
            Case Else
                Return False
        End Select
    End Function

    Public Function IsValidFavoriteGroupId(Value As String) As Boolean
        If String.IsNullOrWhiteSpace(Value) OrElse Value.Length > 80 Then Return False
        Return Not Value.Any(Function(C) Char.IsControl(C) OrElse Char.IsWhiteSpace(C))
    End Function

    Public Function IsValidFavoriteGroupName(Value As String) As Boolean
        If Value Is Nothing Then Return False
        Dim Name As String = Value.Trim()
        If Name.Length = 0 OrElse Name.Length > MaxGroupNameLength Then Return False
        Return Not Name.Any(Function(C) Char.IsControl(C))
    End Function

    Public Function CloneGroupState(Source As DstFavoriteGroupState) As DstFavoriteGroupState
        Dim Result As New DstFavoriteGroupState
        If Source Is Nothing Then Return Result
        For Each Group As FavoriteGroupInfo In Source.Groups
            If Group Is Nothing Then Continue For
            Result.Groups.Add(New FavoriteGroupInfo With {
                .Id = If(Group.Id, ""),
                .Name = If(Group.Name, ""),
                .ResourceType = Group.ResourceType,
                .UpdatedTicks = Group.UpdatedTicks
            })
        Next
        For Each Pair In Source.Deleted
            Result.Deleted(Pair.Key) = Pair.Value
        Next
        For Each Pair In Source.Assignments
            If Pair.Value Is Nothing Then Continue For
            Result.Assignments(Pair.Key) = New FavoriteGroupAssignment With {
                .GroupId = If(Pair.Value.GroupId, ""),
                .UpdatedTicks = Pair.Value.UpdatedTicks
            }
        Next
        Return Result
    End Function

    Public Function ParseGroups(Json As String, IsCloudSource As Boolean) As DstFavoriteGroupParseResult
        Dim Result As New DstFavoriteGroupParseResult
        If String.IsNullOrWhiteSpace(Json) Then
            Result.Status = If(IsCloudSource, DstFavoriteParseStatus.Missing, DstFavoriteParseStatus.Success)
            If IsCloudSource Then Result.ErrorMessage = "云端还没有收藏分组数据"
            Return Result
        End If

        Dim ByteCount As Long = Encoding.UTF8.GetByteCount(Json)
        If IsCloudSource AndAlso ByteCount > CloudMaxGroupValueBytes Then
            Result.Status = DstFavoriteParseStatus.TooLarge
            Result.ErrorMessage = $"云端收藏分组数据超过 1 MB（UTF-8 {ByteCount} 字节）"
            Return Result
        End If
        If Not IsCloudSource AndAlso ByteCount > LocalMaxGroupFileBytes Then
            Result.Status = DstFavoriteParseStatus.TooLarge
            Result.ErrorMessage = $"本地收藏分组文件超过 64 MB（UTF-8 {ByteCount} 字节）"
            Return Result
        End If

        Dim Root As JObject
        Try
            Using Reader As New StringReader(Json)
                Using Jr As New JsonTextReader(Reader) With {
                    .MaxDepth = 32,
                    .DateParseHandling = DateParseHandling.None
                }
                    Root = JObject.Load(Jr)
                End Using
            End Using
        Catch ex As Exception
            Result.Status = DstFavoriteParseStatus.Invalid
            Result.ErrorMessage = "收藏分组数据不是有效 JSON 对象：" & ex.Message
            Return Result
        End Try

        Dim VersionToken As JToken = Root("v")
        If VersionToken IsNot Nothing AndAlso VersionToken.Type <> JTokenType.Null Then
            Dim VersionValue As Integer = 0
            If Not TryReadInt(VersionToken, VersionValue) OrElse VersionValue <> 1 Then
                Result.Status = DstFavoriteParseStatus.Invalid
                Result.ErrorMessage = "收藏分组数据版本不受支持"
                Return Result
            End If
        End If

        Dim MaxGroups As Integer = If(IsCloudSource, CloudMaxGroups, LocalMaxGroups)
        Dim GroupsToken As JToken = Root("groups")
        If GroupsToken IsNot Nothing AndAlso GroupsToken.Type <> JTokenType.Null Then
            Dim GroupsArr As JArray = TryCast(GroupsToken, JArray)
            If GroupsArr Is Nothing Then
                Result.Status = DstFavoriteParseStatus.Invalid
                Result.ErrorMessage = "收藏分组字段 groups 不是数组"
                Return Result
            End If
            If GroupsArr.Count > MaxGroups Then
                Result.Status = DstFavoriteParseStatus.TooMany
                Result.ErrorMessage = $"收藏分组过多（{GroupsArr.Count} 个，上限 {MaxGroups} 个）"
                Return Result
            End If
            Dim SeenIds As New HashSet(Of String)(StringComparer.Ordinal)
            For Each Token As JToken In GroupsArr
                Dim One As JObject = TryCast(Token, JObject)
                If One Is Nothing Then
                    Result.Status = DstFavoriteParseStatus.Invalid
                    Result.ErrorMessage = "收藏分组数组中包含非对象条目"
                    Return Result
                End If
                Dim Id As String = ""
                Dim RawName As String = ""
                Dim ResourceType As Integer = 0
                Dim UpdatedTicks As Long = 0
                If Not TryReadString(One("id"), Id) OrElse Not IsValidFavoriteGroupId(Id) Then
                    Result.Status = DstFavoriteParseStatus.Invalid
                    Result.ErrorMessage = "收藏分组缺少合法字符串 id"
                    Return Result
                End If
                If Not SeenIds.Add(Id) Then
                    Result.Status = DstFavoriteParseStatus.Invalid
                    Result.ErrorMessage = $"收藏分组 id 重复：{Id}"
                    Return Result
                End If
                If Not TryReadString(One("n"), RawName) Then
                    Result.Status = DstFavoriteParseStatus.Invalid
                    Result.ErrorMessage = $"收藏分组 {Id} 的名称字段非法"
                    Return Result
                End If
                Dim Name As String = RawName.Trim()
                If Not IsValidFavoriteGroupName(Name) Then
                    Result.Status = DstFavoriteParseStatus.Invalid
                    Result.ErrorMessage = $"收藏分组 {Id} 的名称长度或字符非法"
                    Return Result
                End If
                If Not TryReadInt(One("t"), ResourceType) OrElse Not IsFavoriteGroupType(ResourceType) Then
                    Result.Status = DstFavoriteParseStatus.Invalid
                    Result.ErrorMessage = $"收藏分组 {Id} 的资源类型非法"
                    Return Result
                End If
                If Not TryReadLong(One("u"), UpdatedTicks) OrElse UpdatedTicks < 0 Then
                    Result.Status = DstFavoriteParseStatus.Invalid
                    Result.ErrorMessage = $"收藏分组 {Id} 的更新时间非法"
                    Return Result
                End If
                Result.State.Groups.Add(New FavoriteGroupInfo With {
                    .Id = Id,
                    .Name = Name,
                    .ResourceType = ResourceType,
                    .UpdatedTicks = UpdatedTicks
                })
            Next
        End If

        Dim DeletedToken As JToken = Root("deleted")
        If DeletedToken IsNot Nothing AndAlso DeletedToken.Type <> JTokenType.Null Then
            Dim DeletedObj As JObject = TryCast(DeletedToken, JObject)
            If DeletedObj Is Nothing Then
                Result.Status = DstFavoriteParseStatus.Invalid
                Result.ErrorMessage = "收藏分组删除标记不是对象"
                Return Result
            End If
            If DeletedObj.Count > CloudMaxGroups * 20 Then
                Result.Status = DstFavoriteParseStatus.TooMany
                Result.ErrorMessage = "收藏分组删除标记过多"
                Return Result
            End If
            For Each Pair As JProperty In DeletedObj.Properties()
                If Not IsValidFavoriteGroupId(Pair.Name) Then
                    Result.Status = DstFavoriteParseStatus.Invalid
                    Result.ErrorMessage = "收藏分组删除标记包含非法 id"
                    Return Result
                End If
                Dim DeletedTicks As Long = 0
                If Not TryReadLong(Pair.Value, DeletedTicks) OrElse DeletedTicks < 0 Then
                    Result.Status = DstFavoriteParseStatus.Invalid
                    Result.ErrorMessage = $"收藏分组 {Pair.Name} 的删除时间非法"
                    Return Result
                End If
                Result.State.Deleted(Pair.Name) = DeletedTicks
            Next
        End If

        Dim MaxAssignments As Integer = If(IsCloudSource, CloudMaxGroupAssignments, LocalMaxGroupAssignments)
        Dim AssignmentsToken As JToken = Root("assignments")
        If AssignmentsToken IsNot Nothing AndAlso AssignmentsToken.Type <> JTokenType.Null Then
            Dim AssignmentsObj As JObject = TryCast(AssignmentsToken, JObject)
            If AssignmentsObj Is Nothing Then
                Result.Status = DstFavoriteParseStatus.Invalid
                Result.ErrorMessage = "收藏分组归属字段不是对象"
                Return Result
            End If
            If AssignmentsObj.Count > MaxAssignments Then
                Result.Status = DstFavoriteParseStatus.TooMany
                Result.ErrorMessage = $"收藏分组归属记录过多（{AssignmentsObj.Count} 条，上限 {MaxAssignments} 条）"
                Return Result
            End If
            For Each Pair As JProperty In AssignmentsObj.Properties()
                If Not IsValidAssignmentKey(Pair.Name) Then
                    Result.Status = DstFavoriteParseStatus.Invalid
                    Result.ErrorMessage = "收藏分组归属包含非法条目 id"
                    Return Result
                End If
                Dim One As JObject = TryCast(Pair.Value, JObject)
                If One Is Nothing Then
                    Result.Status = DstFavoriteParseStatus.Invalid
                    Result.ErrorMessage = $"收藏条目 {Pair.Name} 的分组归属不是对象"
                    Return Result
                End If
                Dim GroupId As String = ""
                Dim UpdatedTicks As Long = 0
                If Not TryReadString(One("g"), GroupId) OrElse
                   (GroupId <> "" AndAlso Not IsValidFavoriteGroupId(GroupId)) Then
                    Result.Status = DstFavoriteParseStatus.Invalid
                    Result.ErrorMessage = $"收藏条目 {Pair.Name} 的分组 id 非法"
                    Return Result
                End If
                If Not TryReadLong(One("u"), UpdatedTicks) OrElse UpdatedTicks < 0 Then
                    Result.Status = DstFavoriteParseStatus.Invalid
                    Result.ErrorMessage = $"收藏条目 {Pair.Name} 的分组更新时间非法"
                    Return Result
                End If
                Result.State.Assignments(Pair.Name) = New FavoriteGroupAssignment With {
                    .GroupId = GroupId,
                    .UpdatedTicks = UpdatedTicks
                }
            Next
        End If

        Result.Status = DstFavoriteParseStatus.Success
        Return Result
    End Function

    Public Function SerializeGroups(State As DstFavoriteGroupState) As String
        Dim Root As New JObject From {{"v", 1}}
        Dim GroupsArr As New JArray
        If State IsNot Nothing Then
            For Each Group As FavoriteGroupInfo In State.Groups
                If Group Is Nothing Then Continue For
                GroupsArr.Add(New JObject From {
                    {"id", If(Group.Id, "")},
                    {"n", If(Group.Name, "")},
                    {"t", Group.ResourceType},
                    {"u", Group.UpdatedTicks}
                })
            Next
        End If
        Root("groups") = GroupsArr

        Dim DeletedObj As New JObject
        If State IsNot Nothing Then
            For Each Pair In State.Deleted.OrderBy(Function(P) P.Key, StringComparer.Ordinal)
                DeletedObj(Pair.Key) = Pair.Value
            Next
        End If
        Root("deleted") = DeletedObj

        Dim AssignmentsObj As New JObject
        If State IsNot Nothing Then
            For Each Pair In State.Assignments.OrderBy(Function(P) P.Key, StringComparer.Ordinal)
                If Pair.Value Is Nothing Then Continue For
                AssignmentsObj(Pair.Key) = New JObject From {
                    {"g", If(Pair.Value.GroupId, "")},
                    {"u", Pair.Value.UpdatedTicks}
                }
            Next
        End If
        Root("assignments") = AssignmentsObj
        Return Root.ToString(Formatting.None)
    End Function

    ''' <summary>
    ''' 合并两台设备的收藏分组状态：分组和条目归属都按更新时间取较新的一份，
    ''' 删除标记阻止旧数据复活；两端并发创建同名分组时合并成一个并把归属并过去。
    ''' </summary>
    Public Function MergeGroups(LocalState As DstFavoriteGroupState,
                                RemoteState As DstFavoriteGroupState) As DstFavoriteGroupState
        Dim Result As DstFavoriteGroupState = CloneGroupState(LocalState)
        If RemoteState IsNot Nothing Then
            For Each Pair In RemoteState.Deleted
                Dim Existing As Long = -1
                If Not Result.Deleted.TryGetValue(Pair.Key, Existing) OrElse Pair.Value > Existing Then
                    Result.Deleted(Pair.Key) = Pair.Value
                End If
            Next
        End If

        Dim OrderedIds As New List(Of String)
        Dim SeenOrder As New HashSet(Of String)(StringComparer.Ordinal)
        Dim Candidates As New Dictionary(Of String, FavoriteGroupInfo)(StringComparer.Ordinal)
        AddGroupCandidates(Result.Groups, OrderedIds, SeenOrder, Candidates)
        If RemoteState IsNot Nothing Then AddGroupCandidates(RemoteState.Groups, OrderedIds, SeenOrder, Candidates)

        Dim Active As New Dictionary(Of String, FavoriteGroupInfo)(StringComparer.Ordinal)
        For Each Id As String In OrderedIds
            Dim Group As FavoriteGroupInfo = Candidates(Id)
            Dim DeletedAt As Long = -1
            If Result.Deleted.TryGetValue(Id, DeletedAt) AndAlso DeletedAt >= Group.UpdatedTicks Then Continue For
            Active(Id) = Group
        Next

        '并发创建同名且同类型的分组时确定性地保留较新的一个，并合并成员归属。
        Dim Redirect As New Dictionary(Of String, String)(StringComparer.Ordinal)
        For Each Scope In Active.Values.
            GroupBy(Function(G) G.ResourceType.ToString(Globalization.CultureInfo.InvariantCulture) & "|" &
                                If(G.Name, "").ToUpperInvariant()).ToList()
            If Scope.Count() <= 1 Then Continue For
            Dim Ordered = Scope.OrderByDescending(Function(G) G.UpdatedTicks).
                ThenBy(Function(G) G.Id, StringComparer.Ordinal).ToList()
            Dim Winner As FavoriteGroupInfo = Ordered(0)
            For i = 1 To Ordered.Count - 1
                Dim Loser As FavoriteGroupInfo = Ordered(i)
                Redirect(Loser.Id) = Winner.Id
                Dim OldDeleted As Long = -1
                If Not Result.Deleted.TryGetValue(Loser.Id, OldDeleted) OrElse Loser.UpdatedTicks > OldDeleted Then
                    Result.Deleted(Loser.Id) = Loser.UpdatedTicks
                End If
                Active.Remove(Loser.Id)
            Next
        Next

        Result.Groups.Clear()
        For Each Id As String In OrderedIds
            Dim Group As FavoriteGroupInfo = Nothing
            If Active.TryGetValue(Id, Group) Then Result.Groups.Add(Group)
        Next

        Dim AssignmentKeys As New HashSet(Of String)(StringComparer.Ordinal)
        For Each Key As String In Result.Assignments.Keys
            AssignmentKeys.Add(Key)
        Next
        If RemoteState IsNot Nothing Then
            For Each Key As String In RemoteState.Assignments.Keys
                AssignmentKeys.Add(Key)
            Next
        End If

        Dim MergedAssignments As New Dictionary(Of String, FavoriteGroupAssignment)(StringComparer.Ordinal)
        For Each Key As String In AssignmentKeys
            Dim LocalAssignment As FavoriteGroupAssignment = Nothing
            Dim RemoteAssignment As FavoriteGroupAssignment = Nothing
            Result.Assignments.TryGetValue(Key, LocalAssignment)
            If RemoteState IsNot Nothing Then RemoteState.Assignments.TryGetValue(Key, RemoteAssignment)
            Dim Chosen As FavoriteGroupAssignment = ChooseAssignment(LocalAssignment, RemoteAssignment)
            If Chosen Is Nothing Then Continue For
            Dim GroupId As String = If(Chosen.GroupId, "")
            Dim NewGroupId As String = ""
            If GroupId <> "" AndAlso Redirect.TryGetValue(GroupId, NewGroupId) Then GroupId = NewGroupId
            If GroupId <> "" AndAlso Not Active.ContainsKey(GroupId) Then GroupId = ""
            MergedAssignments(Key) = New FavoriteGroupAssignment With {
                .GroupId = GroupId,
                .UpdatedTicks = Chosen.UpdatedTicks
            }
        Next
        Result.Assignments = MergedAssignments
        Return Result
    End Function

    Public Function ValidateGroupsForCloud(State As DstFavoriteGroupState) As String
        Dim GroupCount As Integer = If(State?.Groups Is Nothing, 0, State.Groups.Count)
        If GroupCount > CloudMaxGroups Then
            Return $"收藏分组过多（{GroupCount} 个，云端上限 {CloudMaxGroups} 个）"
        End If
        Dim AssignmentCount As Integer = If(State?.Assignments Is Nothing, 0, State.Assignments.Count)
        If AssignmentCount > CloudMaxGroupAssignments Then
            Return $"收藏分组归属记录过多（{AssignmentCount} 条，云端上限 {CloudMaxGroupAssignments} 条）"
        End If
        Dim Bytes As Long = Encoding.UTF8.GetByteCount(SerializeGroups(State))
        If Bytes > CloudMaxGroupValueBytes Then
            Return $"收藏分组数据过大（UTF-8 {Bytes} 字节，云端上限 1 MB）"
        End If
        Return ""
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

    Private Function TryReadString(Token As JToken, ByRef Value As String) As Boolean
        Value = ""
        If Token Is Nothing OrElse Token.Type = JTokenType.Null Then Return True
        If Token.Type <> JTokenType.String Then Return False
        Value = Token.Value(Of String)()
        Return True
    End Function

    Private Function IsValidAssignmentKey(Value As String) As Boolean
        If String.IsNullOrWhiteSpace(Value) OrElse Value.Length > 2048 Then Return False
        Return Not Value.Any(Function(C) Char.IsControl(C))
    End Function

    Private Sub AddGroupCandidates(Source As IEnumerable(Of FavoriteGroupInfo),
                                   Order As List(Of String),
                                   SeenOrder As HashSet(Of String),
                                   Candidates As Dictionary(Of String, FavoriteGroupInfo))
        If Source Is Nothing Then Return
        For Each Group As FavoriteGroupInfo In Source
            If Group Is Nothing OrElse Not IsValidFavoriteGroupId(Group.Id) Then Continue For
            If SeenOrder.Add(Group.Id) Then Order.Add(Group.Id)
            Dim Existing As FavoriteGroupInfo = Nothing
            If Not Candidates.TryGetValue(Group.Id, Existing) OrElse
               IsPreferredGroup(Existing, Group) Then
                Candidates(Group.Id) = New FavoriteGroupInfo With {
                    .Id = Group.Id,
                    .Name = If(Group.Name, "").Trim(),
                    .ResourceType = Group.ResourceType,
                    .UpdatedTicks = Group.UpdatedTicks
                }
            End If
        Next
    End Sub

    Private Function IsPreferredGroup(Current As FavoriteGroupInfo, Candidate As FavoriteGroupInfo) As Boolean
        If Candidate.UpdatedTicks <> Current.UpdatedTicks Then Return Candidate.UpdatedTicks > Current.UpdatedTicks
        Dim NameCompare As Integer = String.CompareOrdinal(If(Candidate.Name, ""), If(Current.Name, ""))
        If NameCompare <> 0 Then Return NameCompare > 0
        If Candidate.ResourceType <> Current.ResourceType Then Return Candidate.ResourceType > Current.ResourceType
        Return False
    End Function

    Private Function ChooseAssignment(Local As FavoriteGroupAssignment,
                                      Remote As FavoriteGroupAssignment) As FavoriteGroupAssignment
        If Local Is Nothing Then Return Remote
        If Remote Is Nothing Then Return Local
        If Remote.UpdatedTicks <> Local.UpdatedTicks Then Return If(Remote.UpdatedTicks > Local.UpdatedTicks, Remote, Local)
        Dim Compare As Integer = String.CompareOrdinal(If(Remote.GroupId, ""), If(Local.GroupId, ""))
        Return If(Compare > 0, Remote, Local)
    End Function

End Module
