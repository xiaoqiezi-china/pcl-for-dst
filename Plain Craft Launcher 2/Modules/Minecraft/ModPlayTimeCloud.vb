Imports Newtonsoft.Json.Linq

''' <summary>
''' 游戏时长统计的云端快照格式。
''' <para>
''' 只负责把本地统计整理成稳定的 JSON，不参与上传和网络请求，
''' 这样格式与排序可以直接做纯逻辑回归测试。
''' </para>
''' </summary>
Public Module ModPlayTimeCloud

    ''' <summary>个人云变量名。</summary>
    Public Const CloudVariableKey As String = "mcPlayTime"

    ''' <summary>当前 JSON 结构版本。</summary>
    Public Const SchemaVersion As Integer = 1

    ''' <summary>云端变量解析的三种情况：不存在、格式或读取失败、合法快照。</summary>
    Public Enum CloudSnapshotParseState
        Missing = 0
        Invalid = 1
        Valid = 2
    End Enum

    ''' <summary>云端总时长最多允许比本地高出这么多秒而不触发数据保护。</summary>
    Public Const CloudProtectionToleranceSeconds As Long = 60

    ''' <summary>一条待写入快照的版本统计。</summary>
    Public Class PlayTimeCloudItem
        ''' <summary>本地统计表里的稳定键；只用于算匿名版本 ID，不会上传原文。</summary>
        Public VersionKey As String = ""
        Public Name As String = ""
        Public IsGtnh As Boolean
        Public TotalSeconds As Double
        Public LaunchCount As Integer
        Public LastSeconds As Double
        Public FirstLaunch As Date = Date.MinValue
        Public LastLaunch As Date = Date.MinValue
    End Class

    ''' <summary>从云端 JSON 解析出的单版本统计（用于手动拉取恢复）。</summary>
    Public Class CloudVersion
        Public Id As String = ""
        Public Name As String = ""
        Public IsGtnh As Boolean
        Public TotalSeconds As Long
        Public LaunchCount As Integer
        Public LastSeconds As Long
        Public FirstLaunch As Date = Date.MinValue
        Public LastLaunch As Date = Date.MinValue
    End Class

    ''' <summary>解析后的完整云端快照。</summary>
    Public Class CloudSnapshot
        Public TotalSeconds As Long
        Public Versions As New List(Of CloudVersion)
    End Class

    ''' <summary>
    ''' 生成 mcPlayTime 的 JSON 快照。所有时长均为四舍五入后的整数秒，
    ''' 时间统一为带 Z 的 UTC ISO 8601；不包含本机路径和 Logo。
    ''' </summary>
    Public Function BuildSnapshot(Items As IEnumerable(Of PlayTimeCloudItem), UpdatedAtUtc As Date) As JObject
        Dim Rows As New List(Of JObject)
        Dim TotalSeconds As Long = 0
        Dim TotalLaunches As Integer = 0
        Dim GtnhSeconds As Long = 0
        Dim GtnhLaunches As Integer = 0
        Dim GtnhVersions As Integer = 0
        Dim GtnhFirst As Date = Date.MinValue
        Dim GtnhLast As Date = Date.MinValue

        If Items IsNot Nothing Then
            For Each Item In Items
                If Item Is Nothing Then Continue For
                Dim Seconds As Long = RoundSeconds(Item.TotalSeconds)
                Dim LastSeconds As Long = RoundSeconds(Item.LastSeconds)
                Dim Launches As Integer = Math.Max(0, Item.LaunchCount)
                Dim Key As String = If(Item.VersionKey, "").Trim()
                If Key = "" Then Key = "name:" & If(Item.Name, "")
                Dim Row As New JObject From {
                    {"id", VersionId(Key)},
                    {"name", If(Item.Name, "")},
                    {"isGtnh", Item.IsGtnh},
                    {"totalSeconds", Seconds},
                    {"launchCount", Launches},
                    {"lastSeconds", LastSeconds},
                    {"firstLaunchAt", FormatUtcTime(Item.FirstLaunch)},
                    {"lastLaunchAt", FormatUtcTime(Item.LastLaunch)}
                }
                Rows.Add(Row)
                TotalSeconds += Seconds
                TotalLaunches += Launches
                If Item.IsGtnh Then
                    GtnhSeconds += Seconds
                    GtnhLaunches += Launches
                    GtnhVersions += 1
                    If Item.FirstLaunch <> Date.MinValue AndAlso
                       (GtnhFirst = Date.MinValue OrElse Item.FirstLaunch < GtnhFirst) Then GtnhFirst = Item.FirstLaunch
                    If Item.LastLaunch <> Date.MinValue AndAlso
                       (GtnhLast = Date.MinValue OrElse Item.LastLaunch > GtnhLast) Then GtnhLast = Item.LastLaunch
                End If
            Next
        End If

        ' 与本地统计页一致按累计时长降序；同长度时固定按名称和 ID 排，保证上传结果稳定。
        Dim SortedRows = Rows.
            OrderByDescending(Function(R) R("totalSeconds").Value(Of Long)()).
            ThenBy(Function(R) R("name").Value(Of String)(), StringComparer.OrdinalIgnoreCase).
            ThenBy(Function(R) R("id").Value(Of String)(), StringComparer.Ordinal)
        Dim Versions As New JArray
        For Each Row In SortedRows
            Versions.Add(Row)
        Next

        Dim Updated As Date = If(UpdatedAtUtc = Date.MinValue, Date.UtcNow, UpdatedAtUtc)
        Return New JObject From {
            {"schema", SchemaVersion},
            {"updatedAt", FormatUtcTime(Updated)},
            {"totalSeconds", TotalSeconds},
            {"launchCount", TotalLaunches},
            {"versionCount", Versions.Count},
            {"gtnh", New JObject From {
                {"totalSeconds", GtnhSeconds},
                {"launchCount", GtnhLaunches},
                {"versionCount", GtnhVersions},
                {"firstLaunchAt", FormatUtcTime(GtnhFirst)},
                {"lastLaunchAt", FormatUtcTime(GtnhLast)}
            }},
            {"versions", Versions}
        }
    End Function

    ''' <summary>取来源字符串的 SHA-256 前 8 字节，生成 16 位小写十六进制匿名 ID。</summary>
    Public Function VersionId(Source As String) As String
        Using Sha As System.Security.Cryptography.SHA256 = System.Security.Cryptography.SHA256.Create()
            Dim Hash As Byte() = Sha.ComputeHash(Encoding.UTF8.GetBytes(If(Source, "")))
            If Hash.Length < 8 Then Return ""
            Return BitConverter.ToString(Hash, 0, 8).Replace("-", "").ToLowerInvariant()
        End Using
    End Function

    ''' <summary>
    ''' 云端总时长明显高于本地时返回 True，用于阻止自动上传把较多数据覆盖掉。
    ''' 允许 60 秒误差，覆盖逐版本取整造成的小幅偏差。
    ''' </summary>
    Public Function IsCloudSignificantlyHigher(CloudSeconds As Long, LocalSeconds As Long) As Boolean
        If CloudSeconds <= LocalSeconds Then Return False
        Return CloudSeconds - LocalSeconds > CloudProtectionToleranceSeconds
    End Function

    ''' <summary>
    ''' 只读云端总时长，专用于覆盖前保护判断。兼容已知旧格式（没有 schema 字段），
    ''' 但未知/未来的 schema 或非法数值一律返回 False。
    ''' </summary>
    Public Function TryReadTotalSeconds(Json As String, ByRef TotalSeconds As Long) As Boolean
        TotalSeconds = 0
        If String.IsNullOrWhiteSpace(Json) Then Return False
        Dim Root As JObject
        Try
            Root = TryCast(ParseJsonPreservingStrings(Json), JObject)
        Catch
            Return False
        End Try
        If Root Is Nothing Then Return False

        Dim SchemaToken As JToken = Root("schema")
        Dim HasSchema As Boolean = SchemaToken IsNot Nothing
        If SchemaToken IsNot Nothing Then
            Dim Schema As Long = 0
            If Not TryReadStrictNonNegativeLong(SchemaToken, Schema) OrElse Schema <> SchemaVersion Then Return False
        End If

        Dim RootTotal As JToken = Root("totalSeconds")
        If RootTotal IsNot Nothing Then
            Return If(HasSchema, TryReadStrictNonNegativeLong(RootTotal, TotalSeconds),
                      TryReadNonNegativeLong(RootTotal, TotalSeconds))
        End If

        Dim Versions As JArray = TryCast(Root("versions"), JArray)
        If Versions Is Nothing Then Return False
        Dim Sum As Long = 0
        For Each Token As JToken In Versions
            Dim Item As JObject = TryCast(Token, JObject)
            If Item Is Nothing Then Return False
            Dim ItemTotal As Long = 0
            Dim ReadOk As Boolean = If(HasSchema,
                TryReadStrictNonNegativeLong(Item("totalSeconds"), ItemTotal),
                TryReadNonNegativeLong(Item("totalSeconds"), ItemTotal))
            If Not ReadOk Then Return False
            If Sum > Long.MaxValue - ItemTotal Then Return False
            Sum += ItemTotal
        Next
        TotalSeconds = Sum
        Return True
    End Function

    ''' <summary>严格解析可用于覆盖本地的完整快照。纯逻辑入口，空字符串不算有效快照。</summary>
    Public Function TryParseSnapshot(Json As String, ByRef Result As CloudSnapshot) As Boolean
        Return ClassifySnapshot(Json, Result) = CloudSnapshotParseState.Valid
    End Function

    ''' <summary>区分云端不存在、格式无效与合法空/非空快照。</summary>
    Public Function ClassifySnapshot(Json As String, ByRef Result As CloudSnapshot) As CloudSnapshotParseState
        Dim Failure As String = ""
        Return ClassifySnapshotDetailed(Json, Result, Failure)
    End Function

    ''' <summary>与 ClassifySnapshot 相同，并通过 Failure 返回首个校验失败原因，便于日志定位。</summary>
    Public Function ClassifySnapshotDetailed(Json As String, ByRef Result As CloudSnapshot,
                                             ByRef Failure As String) As CloudSnapshotParseState
        Result = Nothing
        Failure = ""
        If String.IsNullOrWhiteSpace(Json) Then
            Failure = "云端变量不存在或为空"
            Return CloudSnapshotParseState.Missing
        End If
        Try
            Dim Root As JObject = TryCast(ParseJsonPreservingStrings(Json), JObject)
            If Root Is Nothing Then Return FailSnapshot(Failure, "根节点不是 JSON 对象")

            Dim Schema As Long = 0
            If Not TryReadStrictNonNegativeLong(Root("schema"), Schema) OrElse Schema <> SchemaVersion Then
                Return FailSnapshot(Failure, "schema 缺失、非法或不是受支持版本")
            End If
            Dim UpdatedValues As Date
            If Not TryReadRequiredCloudTime(Root("updatedAt"), UpdatedValues) OrElse UpdatedValues = Date.MinValue Then
                Return FailSnapshot(Failure, "updatedAt 缺失或非法")
            End If

            Dim Snapshot As New CloudSnapshot
            Dim RootTotal As Long = 0
            Dim RootLaunches As Long = 0
            Dim RootVersionCount As Long = 0
            If Not TryReadStrictNonNegativeLong(Root("totalSeconds"), RootTotal) OrElse
               Not TryReadStrictNonNegativeLong(Root("launchCount"), RootLaunches) OrElse
               Not TryReadStrictNonNegativeLong(Root("versionCount"), RootVersionCount) Then
                Return FailSnapshot(Failure, "根 totalSeconds/launchCount/versionCount 缺失或非法")
            End If
            Dim Versions As JArray = TryCast(Root("versions"), JArray)
            If Versions Is Nothing OrElse CLng(Versions.Count) <> RootVersionCount Then
                Return FailSnapshot(Failure, "versions 不是数组或与 versionCount 数量不一致")
            End If

            Dim SeenIds As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
            Dim SumTotal As Long = 0
            Dim SumLaunches As Long = 0
            Dim GtnhTotal As Long = 0
            Dim GtnhLaunches As Long = 0
            Dim GtnhVersions As Long = 0
            Dim GtnhFirst As Date = Date.MinValue
            Dim GtnhLast As Date = Date.MinValue
            For Each Token As JToken In Versions
                Dim Item As JObject = TryCast(Token, JObject)
                If Item Is Nothing Then Return FailSnapshot(Failure, "versions 包含非对象项")
                Dim Version As New CloudVersion
                Dim IdToken As JToken = Item("id")
                If IdToken Is Nothing OrElse IdToken.Type <> JTokenType.String Then
                    Return FailSnapshot(Failure, "版本缺少字符串 id")
                End If
                Version.Id = IdToken.Value(Of String)().Trim()
                If Not IsStableVersionId(Version.Id) OrElse Not SeenIds.Add(Version.Id) Then
                    Return FailSnapshot(Failure, "版本 id 非稳定 ID 格式或重复")
                End If
                Dim NameToken As JToken = Item("name")
                If NameToken Is Nothing OrElse NameToken.Type <> JTokenType.String Then
                    Return FailSnapshot(Failure, "版本缺少字符串 name")
                End If
                Version.Name = NameToken.Value(Of String)().Trim()
                Dim IsGtnhToken As JToken = Item("isGtnh")
                If IsGtnhToken Is Nothing OrElse IsGtnhToken.Type <> JTokenType.Boolean Then
                    Return FailSnapshot(Failure, "版本缺少布尔 isGtnh")
                End If
                Version.IsGtnh = IsGtnhToken.Value(Of Boolean)()
                Dim LaunchCount As Long = 0
                If Not TryReadStrictNonNegativeLong(Item("totalSeconds"), Version.TotalSeconds) OrElse
                   Not TryReadStrictNonNegativeLong(Item("lastSeconds"), Version.LastSeconds) OrElse
                   Not TryReadStrictNonNegativeLong(Item("launchCount"), LaunchCount) OrElse
                   LaunchCount > Integer.MaxValue Then
                    Return FailSnapshot(Failure, "版本时长或启动次数缺失/非法")
                End If
                Version.LaunchCount = CInt(LaunchCount)
                If Not TryReadRequiredCloudTime(Item("firstLaunchAt"), Version.FirstLaunch) OrElse
                   Not TryReadRequiredCloudTime(Item("lastLaunchAt"), Version.LastLaunch) Then
                    Return FailSnapshot(Failure, "版本启动时间缺失/非法")
                End If
                If SumTotal > Long.MaxValue - Version.TotalSeconds OrElse
                   SumLaunches > Long.MaxValue - LaunchCount Then
                    Return FailSnapshot(Failure, "版本累计值溢出")
                End If
                SumTotal += Version.TotalSeconds
                SumLaunches += LaunchCount
                If Version.IsGtnh Then
                    If GtnhTotal > Long.MaxValue - Version.TotalSeconds OrElse
                       GtnhLaunches > Long.MaxValue - LaunchCount Then
                        Return FailSnapshot(Failure, "GTNH 累计值溢出")
                    End If
                    GtnhTotal += Version.TotalSeconds
                    GtnhLaunches += LaunchCount
                    GtnhVersions += 1
                    If Version.FirstLaunch <> Date.MinValue AndAlso
                       (GtnhFirst = Date.MinValue OrElse Version.FirstLaunch < GtnhFirst) Then GtnhFirst = Version.FirstLaunch
                    If Version.LastLaunch <> Date.MinValue AndAlso
                       (GtnhLast = Date.MinValue OrElse Version.LastLaunch > GtnhLast) Then GtnhLast = Version.LastLaunch
                End If
                Snapshot.Versions.Add(Version)
            Next

            If SumTotal <> RootTotal OrElse SumLaunches <> RootLaunches Then
                Return FailSnapshot(Failure, "根累计值与 versions 明细之和不一致")
            End If

            Dim GtnhObject As JObject = TryCast(Root("gtnh"), JObject)
            If GtnhObject Is Nothing Then Return FailSnapshot(Failure, "缺少 gtnh 聚合对象")
            Dim DeclaredGtnhTotal As Long = 0
            Dim DeclaredGtnhLaunches As Long = 0
            Dim DeclaredGtnhVersions As Long = 0
            If Not TryReadStrictNonNegativeLong(GtnhObject("totalSeconds"), DeclaredGtnhTotal) OrElse
               Not TryReadStrictNonNegativeLong(GtnhObject("launchCount"), DeclaredGtnhLaunches) OrElse
               Not TryReadStrictNonNegativeLong(GtnhObject("versionCount"), DeclaredGtnhVersions) Then
                Return FailSnapshot(Failure, "gtnh 累计字段缺失/非法")
            End If
            Dim DeclaredGtnhFirst As Date
            Dim DeclaredGtnhLast As Date
            If Not TryReadRequiredCloudTime(GtnhObject("firstLaunchAt"), DeclaredGtnhFirst) OrElse
               Not TryReadRequiredCloudTime(GtnhObject("lastLaunchAt"), DeclaredGtnhLast) Then
                Return FailSnapshot(Failure, "gtnh 启动时间缺失/非法")
            End If
            If DeclaredGtnhTotal <> GtnhTotal OrElse DeclaredGtnhLaunches <> GtnhLaunches OrElse
               DeclaredGtnhVersions <> GtnhVersions OrElse DeclaredGtnhFirst <> GtnhFirst OrElse
               DeclaredGtnhLast <> GtnhLast Then
                Return FailSnapshot(Failure, "gtnh 聚合值与版本明细不一致")
            End If

            Snapshot.TotalSeconds = RootTotal
            Result = Snapshot
            Return CloudSnapshotParseState.Valid
        Catch ex As Exception
            Failure = ex.GetType().FullName & "：" & ex.Message
            Return CloudSnapshotParseState.Invalid
        End Try
    End Function

    Private Function FailSnapshot(ByRef Failure As String, Reason As String) As CloudSnapshotParseState
        Failure = Reason
        Return CloudSnapshotParseState.Invalid
    End Function

    Private Function RoundSeconds(Value As Double) As Long
        If Double.IsNaN(Value) OrElse Double.IsInfinity(Value) OrElse Value <= 0 Then Return 0
        If Value >= Long.MaxValue Then Return Long.MaxValue
        Return CLng(Math.Round(Value, MidpointRounding.AwayFromZero))
    End Function

    Private Function ParseJsonPreservingStrings(Json As String) As JToken
        Using TextReader As New IO.StringReader(Json)
            Using Reader As New Newtonsoft.Json.JsonTextReader(TextReader)
                Reader.DateParseHandling = Newtonsoft.Json.DateParseHandling.None
                Return JToken.ReadFrom(Reader)
            End Using
        End Using
    End Function

    Private Function TryReadNonNegativeLong(Token As JToken, ByRef Value As Long) As Boolean
        Value = 0
        If Token Is Nothing OrElse Token.Type = JTokenType.Null Then Return False
        Try
            Dim Number As Double
            If Token.Type = JTokenType.Integer Then
                Dim Raw As Long = Token.Value(Of Long)()
                If Raw < 0 Then Return False
                Value = Raw
                Return True
            End If
            If Not Double.TryParse(Token.ToString(), Globalization.NumberStyles.Float,
                                   Globalization.CultureInfo.InvariantCulture, Number) Then Return False
            If Double.IsNaN(Number) OrElse Double.IsInfinity(Number) OrElse Number < 0 Then Return False
            Value = If(Number >= Long.MaxValue, Long.MaxValue,
                       CLng(Math.Round(Number, MidpointRounding.AwayFromZero)))
            Return True
        Catch ex As Exception
            Return False
        End Try
    End Function

    Private Function TryReadStrictNonNegativeLong(Token As JToken, ByRef Value As Long) As Boolean
        Value = 0
        If Token Is Nothing OrElse Token.Type <> JTokenType.Integer Then Return False
        Try
            Dim Raw As Long = Token.Value(Of Long)()
            If Raw < 0 Then Return False
            Value = Raw
            Return True
        Catch
            Return False
        End Try
    End Function

    Private Function TryReadRequiredCloudTime(Token As JToken, ByRef Value As Date) As Boolean
        Value = Date.MinValue
        If Token Is Nothing Then Return False
        If Token.Type = JTokenType.Null Then Return True
        If Token.Type <> JTokenType.String Then Return False
        Dim Text As String = Token.Value(Of String)()
        If String.IsNullOrWhiteSpace(Text) Then Return False
        Value = ParseCloudTime(Token)
        Return Value <> Date.MinValue
    End Function

    Private Function IsStableVersionId(Id As String) As Boolean
        If String.IsNullOrEmpty(Id) OrElse Id.Length <> 16 Then Return False
        For Each Ch As Char In Id
            If Not ((Ch >= "0"c AndAlso Ch <= "9"c) OrElse (Ch >= "a"c AndAlso Ch <= "f"c)) Then Return False
        Next
        Return True
    End Function

    Private Function SafeText(Token As JToken) As String
        If Token Is Nothing OrElse Token.Type = JTokenType.Null Then Return ""
        Return Token.ToString().Trim()
    End Function

    Private Function ReadBool(Token As JToken) As Boolean
        If Token Is Nothing OrElse Token.Type = JTokenType.Null Then Return False
        Try
            Return Token.Value(Of Boolean)()
        Catch ex As Exception
            Dim Text As String = Token.ToString().Trim()
            Return Text.Equals("true", StringComparison.OrdinalIgnoreCase) OrElse Text = "1"
        End Try
    End Function

    Private Function ParseCloudTime(Token As JToken) As Date
        If Token Is Nothing OrElse Token.Type = JTokenType.Null Then Return Date.MinValue
        Dim Text As String = Token.ToString().Trim()
        If Text = "" Then Return Date.MinValue
        Dim Offset As DateTimeOffset
        If DateTimeOffset.TryParse(Text, Globalization.CultureInfo.InvariantCulture,
                                   Globalization.DateTimeStyles.None, Offset) Then Return Offset.LocalDateTime
        Dim Parsed As Date
        If Date.TryParse(Text, Globalization.CultureInfo.InvariantCulture,
                         Globalization.DateTimeStyles.RoundtripKind, Parsed) Then
            If Parsed.Kind = DateTimeKind.Utc Then Return Parsed.ToLocalTime()
            If Parsed.Kind = DateTimeKind.Unspecified Then Return DateTime.SpecifyKind(Parsed, DateTimeKind.Local)
            Return Parsed
        End If
        Return Date.MinValue
    End Function

    Private Function FormatUtcTime(Value As Date) As JToken
        If Value = Date.MinValue Then Return JValue.CreateNull()
        Return New JValue(Value.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'",
                                                           Globalization.CultureInfo.InvariantCulture))
    End Function

End Module
