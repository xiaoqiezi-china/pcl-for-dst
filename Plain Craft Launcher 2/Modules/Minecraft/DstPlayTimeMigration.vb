Imports System.IO
Imports System.Text
Imports Newtonsoft.Json
Imports Newtonsoft.Json.Linq

''' <summary>
''' 游玩时长总表与旧版按版本存放记录的迁移底层。
''' 所有读取都不会删除旧文件；只有调用方把总表成功写入并回读验证后，才能清理旧记录。
''' </summary>
Public Module DstPlayTimeMigration

    Public Const LegacyStatsFileName As String = "PlayTime.json"
    Private ReadOnly BackupLock As New Object()
    Private ReadOnly CorruptBackups As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)
    '时间由业务层按 RoundtripKind 解析。自动转成 Date 会改变时区/精度，并使 DeepEquals 把原字符串判为不同。
    Private ReadOnly TimeJsonSettings As New JsonSerializerSettings With {
        .DateParseHandling = DateParseHandling.None, .CheckAdditionalContent = True}

    Friend Function ParseTimeJson(Raw As String) As JToken
        Return JsonConvert.DeserializeObject(Of JToken)(Raw, TimeJsonSettings)
    End Function

    Private Function ReadStatsObject(FilePath As String) As JObject
        Dim Parsed = TryCast(ParseTimeJson(ReadSharedText(FilePath)), JObject)
        If Parsed Is Nothing OrElse TryCast(Parsed("Versions"), JObject) Is Nothing Then Return Nothing
        Return Parsed
    End Function

    Public Function GetLegacyPath(VersionPath As String) As String
        If String.IsNullOrWhiteSpace(VersionPath) Then Return ""
        Dim Clean As String = VersionPath.TrimEnd("\"c, "/"c)
        Return Path.Combine(Clean, "PCL", LegacyStatsFileName)
    End Function

    ''' <summary>
    ''' 读取总表。文件不存在返回合法的空表；读取失败抛 IOException；
    ''' JSON 损坏或 Versions 类型错误时保留恢复副本并抛 InvalidDataException，绝不回退成空表写回。
    ''' </summary>
    Public Function LoadStats(FilePath As String) As JObject
        If Not File.Exists(FilePath) Then Return New JObject From {{"Versions", New JObject()}}

        Dim Raw As String
        Try
            Raw = ReadSharedText(FilePath)
        Catch ex As Exception
            Throw New IOException($"读取游玩时长总表失败，已保留原文件：{FilePath}", ex)
        End Try

        Dim Stats As JObject = Nothing
        Try
            Stats = TryCast(ParseTimeJson(Raw), JObject)
        Catch ex As Exception
            Dim Backup = BackupCorruptStats(FilePath, Raw)
            Throw New InvalidDataException(
                $"游玩时长总表 JSON 已损坏，已保留恢复副本：{If(Backup = "", "（备份失败）", Backup)}", ex)
        End Try
        If Stats Is Nothing OrElse TryCast(Stats("Versions"), JObject) Is Nothing Then
            Dim Backup = BackupCorruptStats(FilePath, Raw)
            Throw New InvalidDataException(
                $"游玩时长总表结构异常（缺少 Versions 对象），已保留恢复副本：{If(Backup = "", "（备份失败）", Backup)}")
        End If
        Return Stats
    End Function

    ''' <summary>原子写入总表并重新解析、逐字段核对；失败时保留旧总表及待清理旧记录。</summary>
    Public Sub SaveStats(FilePath As String, Stats As JObject)
        If Stats Is Nothing OrElse TryCast(Stats("Versions"), JObject) Is Nothing Then
            Throw New InvalidDataException("拒绝写入结构不完整的游玩时长总表")
        End If
        Dim Parent As String = Path.GetDirectoryName(FilePath)
        If Not String.IsNullOrWhiteSpace(Parent) Then Directory.CreateDirectory(Parent)
        Dim Result = DstAtomicFile.SaveWithBackup(
            FilePath,
            FilePath & ".bak",
            Sub(TempPath As String)
                File.WriteAllText(TempPath, Stats.ToString(Formatting.Indented), New UTF8Encoding(False))
            End Sub,
            Function(TempPath) JToken.DeepEquals(ReadStatsObject(TempPath), Stats),
            ValidateBackup:=Function(BackupPath) ReadStatsObject(BackupPath) IsNot Nothing)
        If Not Result.Success Then
            Throw New IOException($"写入游玩时长总表失败（{Result.Stage}）：{Result.ErrorMessage}")
        End If

        If Not JToken.DeepEquals(ReadStatsObject(FilePath), Stats) Then
            Throw New IOException($"写入游玩时长总表后回读校验失败：{FilePath}")
        End If
    End Sub

    ''' <summary>只读旧版 PlayTime.json；文件存在但结构损坏时抛异常，旧文件保持不变。</summary>
    Public Function ReadLegacyEntry(VersionPath As String, ByRef LegacyPath As String) As JObject
        LegacyPath = ""
        Dim Candidate As String = GetLegacyPath(VersionPath)
        If Candidate = "" OrElse Not File.Exists(Candidate) Then Return Nothing
        Dim Old As JObject
        Try
            Old = TryCast(ParseTimeJson(ReadSharedText(Candidate)), JObject)
        Catch ex As Exception
            Throw New InvalidDataException($"旧游玩时长记录读取失败，已保留旧文件：{Candidate}", ex)
        End Try
        If Old Is Nothing Then Throw New InvalidDataException($"旧游玩时长记录不是有效 JSON 对象：{Candidate}")

        Dim Days As New JObject()
        Dim LegacyTotal As Double = ReadDouble(Old("TotalSeconds"), 0)
        Dim LastEndText As String = If(Old("LastEndTime") Is Nothing, "", Old("LastEndTime").ToString())
        Dim LastEndTime As Date = ParseTime(LastEndText)
        If LegacyTotal > 0 Then
            Dim Day As String = If(LastEndTime = Date.MinValue, Date.Now.ToString("yyyy'-'MM'-'dd"),
                                   LastEndTime.ToString("yyyy'-'MM'-'dd"))
            Days(Day) = LegacyTotal
        End If
        LegacyPath = Candidate
        Return New JObject From {
            {"Days", Days},
            {"LaunchCount", ReadInt(Old("LaunchCount"), 0)},
            {"LastSeconds", ReadDouble(Old("LastSeconds"), 0)},
            {"LastEndTime", LastEndText},
            {"LegacyMigrated", True}
        }
    End Function

    ''' <summary>
    ''' 把旧记录并入内存中的总表；已有记录（包括上次提交后还没清理的迁移记录）不会重复累加。
    ''' 返回 True 表示本次新增了记录，LegacyPath 非空表示存在待清理旧文件。
    ''' </summary>
    Public Function MergeLegacyVersion(Stats As JObject, VersionPath As String, VersionKey As String,
                                       DisplayName As String, ByRef LegacyPath As String) As Boolean
        LegacyPath = ""
        If Stats Is Nothing OrElse String.IsNullOrWhiteSpace(VersionPath) Then Return False
        Dim Versions As JObject = TryCast(Stats("Versions"), JObject)
        If Versions Is Nothing Then Throw New InvalidDataException("总表缺少 Versions 对象")
        If Versions(VersionKey) IsNot Nothing Then
            Dim Existing As JObject = TryCast(Versions(VersionKey), JObject)
            If Existing Is Nothing Then
                Throw New InvalidDataException("总表中的版本记录不是 JSON 对象，已保留原文件")
            End If
            If Existing.Value(Of Boolean?)("LegacyMigrated") = True Then
                Dim Candidate As String = GetLegacyPath(VersionPath)
                If File.Exists(Candidate) Then LegacyPath = Candidate
            End If
            Return False
        End If
        Dim Legacy As JObject = ReadLegacyEntry(VersionPath, LegacyPath)
        If Legacy Is Nothing Then Return False
        If Not String.IsNullOrWhiteSpace(DisplayName) Then Legacy("Name") = DisplayName
        Legacy("Path") = VersionPath
        Versions(VersionKey) = Legacy
        Return True
    End Function

    ''' <summary>总表回读确认存在迁移标记后，才删除对应旧记录。</summary>
    Public Function DeleteLegacyIfCommitted(LegacyPath As String, StatsPath As String, VersionKey As String) As Boolean
        If String.IsNullOrWhiteSpace(LegacyPath) OrElse Not File.Exists(LegacyPath) Then Return True
        Try
            Dim Stats As JObject = LoadStats(StatsPath)
            Dim Entry As JObject = TryCast(CType(Stats("Versions"), JObject)(VersionKey), JObject)
            If Entry Is Nothing OrElse Entry.Value(Of Boolean?)("LegacyMigrated") <> True Then Return False
            File.Delete(LegacyPath)
            Return True
        Catch
            Return False
        End Try
    End Function

    Private Function ReadSharedText(FilePath As String) As String
        Using Stream As New FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)
            Using Reader As New StreamReader(Stream, Encoding.UTF8, True)
                Return Reader.ReadToEnd()
            End Using
        End Using
    End Function

    Private Function BackupCorruptStats(FilePath As String, Raw As String) As String
        Dim FullPath As String = Path.GetFullPath(FilePath)
        Dim Existing As String = ""
        SyncLock BackupLock
            If CorruptBackups.TryGetValue(FullPath, Existing) AndAlso File.Exists(Existing) Then Return Existing
            Try
                Dim Parent As String = Path.GetDirectoryName(FullPath)
                Dim Backup As String = Path.Combine(Parent,
                    Path.GetFileNameWithoutExtension(FullPath) & ".corrupt-" &
                    Date.UtcNow.ToString("yyyyMMddHHmmssfff") & ".bak")
                File.WriteAllText(Backup, Raw, New UTF8Encoding(False))
                CorruptBackups(FullPath) = Backup
                Return Backup
            Catch
                Return ""
            End Try
        End SyncLock
    End Function

    Private Function ReadDouble(Token As JToken, DefaultValue As Double) As Double
        If Token Is Nothing Then Return DefaultValue
        Try
            Return Token.Value(Of Double)()
        Catch
            Return DefaultValue
        End Try
    End Function

    Private Function ReadInt(Token As JToken, DefaultValue As Integer) As Integer
        If Token Is Nothing Then Return DefaultValue
        Try
            Return Token.Value(Of Integer)()
        Catch
            Return DefaultValue
        End Try
    End Function

    Private Function ParseTime(Text As String) As Date
        Dim Parsed As Date
        If Date.TryParse(Text, Globalization.CultureInfo.InvariantCulture,
                         Globalization.DateTimeStyles.RoundtripKind, Parsed) Then Return Parsed
        Return Date.MinValue
    End Function

End Module
