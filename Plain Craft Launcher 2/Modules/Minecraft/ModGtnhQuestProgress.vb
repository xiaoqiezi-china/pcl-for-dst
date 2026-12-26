Imports System.Globalization
Imports System.IO
Imports System.Text
Imports System.Text.RegularExpressions
Imports Newtonsoft.Json.Linq

''' <summary>一名玩家在某个存档中的任务书进度。</summary>
Public Class GtnhQuestPlayerProgress
    Public Uuid As String = ""
    Public PlayerName As String = ""
    Public VersionName As String = ""
    Public VersionPath As String = ""
    Public SaveName As String = ""
    Public SavePath As String = ""
    ''' <summary>已完成的唯一任务数（与 completed 记录一致，不以奖励是否领取为准）。</summary>
    Public Completed As Integer = 0
    Public Total As Integer = 0
    ''' <summary>已完成的最高明确电压里程碑（如 UXV）；尚无电压里程碑时为空。</summary>
    Public HighestVoltage As String = ""
    Public HighestVoltageTier As Integer = 0
    ''' <summary>用于展示“本章节完成量”的章节：最高里程碑所在章节，否则为当前最高有进度的阶段章节。</summary>
    Public CurrentChapter As String = ""
    Public CurrentChapterCompleted As Integer = 0
    Public CurrentChapterTotal As Integer = 0

    ''' <summary>用于比较不同任务书版本的总体推进程度。</summary>
    Public ReadOnly Property CompletionRate As Double
        Get
            If Total <= 0 Then Return 0
            Return Completed / Total
        End Get
    End Property

    Public ReadOnly Property StageText As String
        Get
            If HighestVoltage <> "" Then Return HighestVoltage
            If CurrentChapter <> "" Then Return CurrentChapter
            Return "暂无记录"
        End Get
    End Property
End Class

''' <summary>GTNH 版本下的一个存档及其可读取的玩家任务进度。</summary>
Public Class GtnhProgressSave
    Public SaveName As String = ""
    Public SavePath As String = ""
    Public Readable As Boolean = False
    Public ErrorText As String = ""
    Public Players As New List(Of GtnhQuestPlayerProgress)
End Class

''' <summary>一个已安装的 GTNH 版本与其全部存档。</summary>
Public Class GtnhProgressVersion
    Public VersionName As String = ""
    Public VersionPath As String = ""
    Public SaveRoot As String = ""
    Public Saves As New List(Of GtnhProgressSave)
End Class

Public Class GtnhProgressSnapshot
    Public Versions As New List(Of GtnhProgressVersion)
End Class

''' <summary>
''' 只读汇总 GTNH 存档的 Better Questing 任务书。任务总数、章节成员与电压里程碑来自 QuestDatabase；
''' 每名玩家的完成集合来自 QuestProgress/&lt;UUID&gt;.json 的 completed 记录。UUID 与名字由 NameCache 关联。
''' </summary>
Public Module GtnhQuestProgress

    Private ReadOnly VoltageAbbreviations As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase) From {
        "ULV", "LV", "MV", "HV", "EV", "IV", "LuV", "ZPM", "UV", "UHV", "UEV", "UIV", "UMV", "UXV", "MAX"
    }

    Private Class QuestLineInfo
        Public Name As String = ""
        Public Order As Integer = 0
        Public QuestKeys As New List(Of String)
        Public IsTierLine As Boolean = False
        Public TierNumber As Double = 0
        Public VoltageAbbr As String = ""
    End Class

    Private Class VoltageMilestoneInfo
        Public Tier As Integer = 0
        Public Abbreviation As String = ""
        Public ChapterName As String = ""
    End Class

    Private Class QuestDatabaseInfo
        Public Total As Integer = 0
        Public QuestKeys As New HashSet(Of String)
        Public Lines As New List(Of QuestLineInfo)
        Public Milestones As New Dictionary(Of String, VoltageMilestoneInfo)
    End Class

    ''' <summary>扫描当前 Minecraft 目录中所有带 GTNH 标记的已安装版本及其存档。</summary>
    Public Function GtnhProgressScan() As GtnhProgressSnapshot
        Dim Result As New GtnhProgressSnapshot
        Try
            If String.IsNullOrEmpty(McFolderSelected) Then Return Result
            Dim VersionsRoot As String = PathUtils.AddSlashSuffix(McFolderSelected) & "versions\"
            If Not DirectoryUtils.Exists(VersionsRoot) Then Return Result
            For Each Folder As String In Directory.GetDirectories(PathUtils.ForApi(VersionsRoot))
                Dim VersionPath As String = PathUtils.RemoveExtendedPrefix(Folder)
                If Not IsGtnhRuntimeAtPath(VersionPath) Then Continue For
                Try
                    Dim Instance As New McInstance(VersionPath)
                    Dim SaveRoot As String = PathUtils.AddSlashSuffix(Instance.PathIndie) & "saves\"
                    Result.Versions.Add(GtnhProgressReadVersion(Instance.Name, VersionPath, SaveRoot))
                Catch ex As Exception
                    Logger.Warn(ex, "读取 GTNH 版本存档进度失败：" & VersionPath)
                End Try
            Next
        Catch ex As Exception
            Logger.Warn(ex, "扫描 GTNH 版本任务进度失败")
        End Try
        Result.Versions.Sort(Function(A, B) String.Compare(A.VersionName, B.VersionName, StringComparison.OrdinalIgnoreCase))
        Return Result
    End Function

    ''' <summary>读取一个 GTNH 版本下 saves 目录的全部世界。</summary>
    Public Function GtnhProgressReadVersion(VersionName As String, VersionPath As String, SaveRoot As String) As GtnhProgressVersion
        Dim Result As New GtnhProgressVersion With {.VersionName = VersionName, .VersionPath = VersionPath, .SaveRoot = PathUtils.AddSlashSuffix(SaveRoot)}
        Try
            If Not DirectoryUtils.Exists(Result.SaveRoot) Then Return Result
            For Each Dir As String In DirectoryUtils.EnumerateDirectories(Result.SaveRoot, False)
                Dim SavePath As String = PathUtils.AddSlashSuffix(Dir)
                If Not FileUtils.Exists(SavePath & "level.dat") Then Continue For
                Dim Save As GtnhProgressSave = GtnhProgressReadSave(SavePath, VersionName, VersionPath)
                '无法解析任务书的存档视为不存在，不能以空壳卡片混进有效存档列表。
                If Not Save.Readable Then
                    Logger.Info($"跳过无法解析任务书的 GTNH 存档：{SavePath}{If(Save.ErrorText = "", "", "（" & Save.ErrorText & "）")}")
                    Continue For
                End If
                Result.Saves.Add(Save)
            Next
        Catch ex As Exception
            Logger.Warn(ex, $"枚举 GTNH 存档失败：{VersionName}")
        End Try
        Result.Saves.Sort(Function(A, B) String.Compare(A.SaveName, B.SaveName, StringComparison.OrdinalIgnoreCase))
        Return Result
    End Function

    ''' <summary>只读解析单个存档。没有任务书目录时仍返回可展开的存档，Readable=False、Players 为空。</summary>
    Public Function GtnhProgressReadSave(SavePath As String, Optional VersionName As String = "", Optional VersionPath As String = "") As GtnhProgressSave
        Dim Result As New GtnhProgressSave
        Try
            Dim Base As String = PathUtils.AddSlashSuffix(SavePath)
            Result.SavePath = Base
            Result.SaveName = Path.GetFileName(Base.TrimEnd("\"c, "/"c))
            Dim QuestDir As String = Base & "betterquesting\"
            Dim DatabasePath As String = QuestDir & "QuestDatabase.json"
            Dim ProgressRoot As String = QuestDir & "QuestProgress\"
            If Not FileUtils.Exists(DatabasePath) OrElse Not DirectoryUtils.Exists(ProgressRoot) Then Return Result
            Dim Db As QuestDatabaseInfo = ReadDatabase(DatabasePath)
            If Db Is Nothing OrElse Db.Total = 0 Then
                Result.ErrorText = "任务书数据库为空"
                Return Result
            End If
            Dim Names As Dictionary(Of String, String) = ReadNameCache(QuestDir & "NameCache.json")
            For Each ProgressFile As String In DirectoryUtils.EnumerateFiles(ProgressRoot, False, "*.json")
                Dim Uuid As String = Path.GetFileNameWithoutExtension(ProgressFile)
                Dim PlayerName As String = ""
                If Not Names.TryGetValue(Uuid, PlayerName) OrElse String.IsNullOrWhiteSpace(PlayerName) Then Continue For
                Try
                    Dim Progress As New GtnhQuestPlayerProgress With {.Uuid = Uuid, .PlayerName = PlayerName, .VersionName = VersionName, .VersionPath = VersionPath, .SaveName = Result.SaveName, .SavePath = Base}
                    Dim Done As HashSet(Of String) = ReadCompleted(ProgressFile)
                    EvaluatePlayer(Progress, Done, Db)
                    Result.Players.Add(Progress)
                Catch ex As Exception
                    Logger.Warn(ex, "读取玩家任务书进度失败：" & ProgressFile)
                End Try
            Next
            Result.Players.Sort(Function(A, B)
                                    Dim Cmp As Integer = B.CompletionRate.CompareTo(A.CompletionRate)
                                    If Cmp <> 0 Then Return Cmp
                                    Cmp = B.Completed.CompareTo(A.Completed)
                                    If Cmp <> 0 Then Return Cmp
                                    Return String.Compare(A.PlayerName, B.PlayerName, StringComparison.OrdinalIgnoreCase)
                                End Function)
            Result.Readable = True
        Catch ex As Exception
            Result.ErrorText = ex.Message
            Logger.Warn(ex, "读取 GTNH 任务进度失败：" & SavePath)
        End Try
        Return Result
    End Function

    Private Function ReadDatabase(FilePath As String) As QuestDatabaseInfo
        Dim Json As JObject = JObject.Parse(File.ReadAllText(FilePath, Encoding.UTF8))
        Dim Roots As JObject = TryCast(Json("questDatabase:9"), JObject)
        Dim Lines As JObject = TryCast(Json("questLines:9"), JObject)
        If Roots Is Nothing OrElse Lines Is Nothing Then Return Nothing
        Dim Result As New QuestDatabaseInfo
        For Each PropertyValue As JProperty In Roots.Properties()
            Dim Tag As JObject = TryCast(PropertyValue.Value, JObject)
            If Tag Is Nothing Then Continue For
            Dim Key As String = QuestKey(Tag)
            If Result.QuestKeys.Add(Key) Then Result.Total += 1
        Next
        Dim LineOfQuest As New Dictionary(Of String, QuestLineInfo)
        For Each PropertyValue As JProperty In Lines.Properties()
            Dim Tag As JObject = TryCast(PropertyValue.Value, JObject)
            If Tag Is Nothing Then Continue For
            Dim Props As JObject = BetterQuestingProperties(Tag)
            Dim Info As New QuestLineInfo With {
                .Name = If(Props Is Nothing, "", Convert.ToString(Props("name:8"))),
                .Order = ParseInt(Props, "order:3", 0)
            }
            Dim TierMatch As Match = Regex.Match(Info.Name, "^Tier\s+([0-9]+(?:\.[0-9]+)?)\s*-\s*([A-Za-z]+)$")
            If TierMatch.Success Then
                Info.IsTierLine = True
                Double.TryParse(TierMatch.Groups(1).Value, NumberStyles.Float, CultureInfo.InvariantCulture, Info.TierNumber)
                If VoltageAbbreviations.Contains(TierMatch.Groups(2).Value) Then Info.VoltageAbbr = TierMatch.Groups(2).Value
            End If
            Dim Members As JObject = TryCast(Tag("quests:9"), JObject)
            If Members IsNot Nothing Then
                For Each Member As JProperty In Members.Properties()
                    Dim RefTag As JObject = TryCast(Member.Value, JObject)
                    If RefTag Is Nothing Then Continue For
                    Dim RefKey As String = QuestKey(RefTag)
                    If Not Result.QuestKeys.Contains(RefKey) Then Continue For
                    Info.QuestKeys.Add(RefKey)
                    If Not LineOfQuest.ContainsKey(RefKey) Then LineOfQuest(RefKey) = Info
                Next
            End If
            If Info.QuestKeys.Count > 0 Then Result.Lines.Add(Info)
        Next
        '明确里程碑：Tier N (ABBR)，UXV 里程碑位于 Endgame Goals，而不是名为 Tier 13 的章节。
        For Each PropertyValue As JProperty In Roots.Properties()
            Dim Tag As JObject = TryCast(PropertyValue.Value, JObject)
            If Tag Is Nothing Then Continue For
            Dim Props As JObject = BetterQuestingProperties(Tag)
            Dim Title As String = Regex.Replace(If(Props Is Nothing, "", Convert.ToString(Props("name:8"))), "§.", "")
            Dim MilestoneMatch As Match = Regex.Match(Title.Trim(), "^Tier\s+(\d+)\s+\(\s*([A-Za-z]+)\s*\)$")
            If Not MilestoneMatch.Success OrElse Not VoltageAbbreviations.Contains(MilestoneMatch.Groups(2).Value) Then Continue For
            Dim Tier As Integer
            If Not Integer.TryParse(MilestoneMatch.Groups(1).Value, NumberStyles.Integer, CultureInfo.InvariantCulture, Tier) Then Continue For
            Dim Key As String = QuestKey(Tag)
            Dim Line As QuestLineInfo = Nothing
            Dim ChapterName As String = ""
            If LineOfQuest.TryGetValue(Key, Line) Then ChapterName = Line.Name
            Result.Milestones(Key) = New VoltageMilestoneInfo With {.Tier = Tier, .Abbreviation = MilestoneMatch.Groups(2).Value, .ChapterName = ChapterName}
        Next
        Return Result
    End Function

    Private Function ReadNameCache(FilePath As String) As Dictionary(Of String, String)
        Dim Result As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)
        If Not FileUtils.Exists(FilePath) Then Return Result
        Try
            Dim Root As JObject = TryCast(JObject.Parse(File.ReadAllText(FilePath, Encoding.UTF8))("nameCache:9"), JObject)
            If Root Is Nothing Then Return Result
            For Each PropertyValue As JProperty In Root.Properties()
                Dim Entry As JObject = TryCast(PropertyValue.Value, JObject)
                If Entry Is Nothing Then Continue For
                Dim Uuid As String = Convert.ToString(Entry("uuid:8"))
                Dim Name As String = Convert.ToString(Entry("name:8"))
                If Not String.IsNullOrWhiteSpace(Uuid) AndAlso Not String.IsNullOrWhiteSpace(Name) Then Result(Uuid) = Name
            Next
        Catch ex As Exception
            Logger.Warn(ex, "读取任务书玩家名字缓存失败")
        End Try
        Return Result
    End Function

    Private Function ReadCompleted(FilePath As String) As HashSet(Of String)
        Dim Result As New HashSet(Of String)
        Dim Json As JObject = JObject.Parse(File.ReadAllText(FilePath, Encoding.UTF8))
        Dim Progress As JObject = TryCast(Json("questProgress:9"), JObject)
        If Progress Is Nothing Then Return Result
        For Each PropertyValue As JProperty In Progress.Properties()
            Dim Entry As JObject = TryCast(PropertyValue.Value, JObject)
            If Entry Is Nothing Then Continue For
            Dim Records As JObject = TryCast(Entry("completed:9"), JObject)
            If Records IsNot Nothing AndAlso Records.Count > 0 Then Result.Add(QuestKey(Entry))
        Next
        Return Result
    End Function

    Private Sub EvaluatePlayer(Player As GtnhQuestPlayerProgress, Done As HashSet(Of String), Db As QuestDatabaseInfo)
        Player.Total = Db.Total
        Player.Completed = 0
        For Each Key As String In Done
            If Db.QuestKeys.Contains(Key) Then Player.Completed += 1
        Next
        '电压最有力的证据是明确里程碑的完成记录。
        Dim Best As VoltageMilestoneInfo = Nothing
        For Each Pair As KeyValuePair(Of String, VoltageMilestoneInfo) In Db.Milestones
            If Not Done.Contains(Pair.Key) Then Continue For
            If Best Is Nothing OrElse Pair.Value.Tier > Best.Tier Then Best = Pair.Value
        Next
        Dim ChapterName As String = ""
        If Best IsNot Nothing Then
            Player.HighestVoltage = Best.Abbreviation
            Player.HighestVoltageTier = Best.Tier
            ChapterName = Best.ChapterName
        Else
            '没有明确里程碑时，用有完成记录的最高电压章节兜底（例如早期 LV）。
            Dim BestVoltageLine As QuestLineInfo = Nothing
            For Each Line As QuestLineInfo In Db.Lines
                If Line.VoltageAbbr = "" OrElse Not Line.QuestKeys.Any(Function(K) Done.Contains(K)) Then Continue For
                If BestVoltageLine Is Nothing OrElse Line.TierNumber > BestVoltageLine.TierNumber Then BestVoltageLine = Line
            Next
            If BestVoltageLine IsNot Nothing Then
                Player.HighestVoltage = BestVoltageLine.VoltageAbbr
                Player.HighestVoltageTier = CInt(BestVoltageLine.TierNumber)
                ChapterName = BestVoltageLine.Name
            End If
        End If
        If ChapterName = "" Then
            '仍处于石器 / 蒸汽等前电压阶段时，展示当前最高有进度的阶段章节。
            Dim BestStage As QuestLineInfo = Nothing
            For Each Line As QuestLineInfo In Db.Lines
                If Not Line.IsTierLine OrElse Not Line.QuestKeys.Any(Function(K) Done.Contains(K)) Then Continue For
                If BestStage Is Nothing OrElse Line.TierNumber > BestStage.TierNumber Then BestStage = Line
            Next
            If BestStage IsNot Nothing Then ChapterName = BestStage.Name
        End If
        Player.CurrentChapter = ChapterName
        Dim Current As QuestLineInfo = Db.Lines.FirstOrDefault(Function(L) L.Name = ChapterName)
        If Current IsNot Nothing Then
            Player.CurrentChapterTotal = Current.QuestKeys.Count
            Player.CurrentChapterCompleted = Current.QuestKeys.Where(Function(K) Done.Contains(K)).Count
        End If
    End Sub

    Private Function QuestKey(Tag As JObject) As String
        Dim High As Long = ParseLong(Tag, "questIDHigh:4")
        Dim Low As Long = ParseLong(Tag, "questIDLow:4")
        Return High.ToString(CultureInfo.InvariantCulture) & ":" & Low.ToString(CultureInfo.InvariantCulture)
    End Function

    Private Function ParseLong(Tag As JObject, Key As String) As Long
        If Tag Is Nothing OrElse Tag(Key) Is Nothing Then Return 0L
        Dim Value As Long
        If Long.TryParse(Convert.ToString(Tag(Key), CultureInfo.InvariantCulture), NumberStyles.Integer, CultureInfo.InvariantCulture, Value) Then Return Value
        Return 0L
    End Function

    Private Function ParseInt(Tag As JObject, Key As String, DefaultValue As Integer) As Integer
        If Tag Is Nothing OrElse Tag(Key) Is Nothing Then Return DefaultValue
        Dim Value As Integer
        If Integer.TryParse(Convert.ToString(Tag(Key), CultureInfo.InvariantCulture), NumberStyles.Integer, CultureInfo.InvariantCulture, Value) Then Return Value
        Return DefaultValue
    End Function

    Private Function BetterQuestingProperties(Tag As JObject) As JObject
        If Tag Is Nothing Then Return Nothing
        Dim Properties As JObject = TryCast(Tag("properties:10"), JObject)
        If Properties Is Nothing Then Return Nothing
        Return TryCast(Properties("betterquesting:10"), JObject)
    End Function

    ''' <summary>所有版本、所有存档中的具名玩家；过滤按名字匹配且不区分大小写，指定时返回其中进度最高的一项。</summary>
    Public Function GtnhProgressTopPlayer(Snapshot As GtnhProgressSnapshot, Optional NameFilter As String = "") As GtnhQuestPlayerProgress
        If Snapshot Is Nothing Then Return Nothing
        Dim Filter As String = If(NameFilter, "").Trim()
        Dim Best As GtnhQuestPlayerProgress = Nothing
        For Each Version As GtnhProgressVersion In Snapshot.Versions
            For Each Save As GtnhProgressSave In Version.Saves
                For Each Player As GtnhQuestPlayerProgress In Save.Players
                    If Filter <> "" AndAlso Not Player.PlayerName.Equals(Filter, StringComparison.OrdinalIgnoreCase) Then Continue For
                    If Best Is Nothing OrElse Player.CompletionRate > Best.CompletionRate OrElse
                       (Player.CompletionRate = Best.CompletionRate AndAlso Player.Completed > Best.Completed) Then Best = Player
                Next
            Next
        Next
        Return Best
    End Function

    ''' <summary>在全部可读取存档里精确匹配玩家名（不区分大小写），返回缓存里的规范名字；不存在返回空串。</summary>
    Public Function GtnhProgressFindPlayerName(Snapshot As GtnhProgressSnapshot, Name As String) As String
        Dim Target As String = If(Name, "").Trim()
        If Target = "" OrElse Snapshot Is Nothing Then Return ""
        For Each Version As GtnhProgressVersion In Snapshot.Versions
            For Each Save As GtnhProgressSave In Version.Saves
                For Each Player As GtnhQuestPlayerProgress In Save.Players
                    If Player.PlayerName.Equals(Target, StringComparison.OrdinalIgnoreCase) Then Return Player.PlayerName
                Next
            Next
        Next
        Return ""
    End Function

End Module
