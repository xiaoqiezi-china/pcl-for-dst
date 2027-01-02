Imports System.Globalization
Imports System.IO
Imports System.Text
Imports System.Text.RegularExpressions
Imports Newtonsoft.Json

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
    Public StargateCompleted As Boolean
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
        Public QuestKeys As New List(Of String)
        Public IsTierLine As Boolean = False
        Public TierNumber As Double = 0
        Public VoltageAbbr As String = ""
    End Class

    Private Class VoltageMilestoneInfo
        Public Tier As Integer = 0
        Public Abbreviation As String = ""
        Public ChapterName As String
    End Class

    Private Class QuestDatabaseInfo
        Public Total As Integer = 0
        Public QuestKeys As New HashSet(Of String)
        Public Lines As New List(Of QuestLineInfo)
        Public Milestones As New Dictionary(Of String, VoltageMilestoneInfo)
        Public PrimitiveCircuitQuest As String
        Public FirstElectronicCircuitQuest As String
        Public StargateQuest As String
    End Class

    Private ReadOnly QuestScanLock As New Object()
    Private QuestWorkerRunning As Boolean
    Private QuestScanPending As Date?

    '合并进入成就页、心跳和游戏退出发出的检查；全量检查优先，任务书解析不占用计时线程。
    Public Sub QueueGtnhQuestCheck(Optional ChangedSinceUtc As Date = Nothing)
        SyncLock QuestScanLock
            If Not QuestScanPending.HasValue OrElse ChangedSinceUtc < QuestScanPending.Value Then QuestScanPending = ChangedSinceUtc
            If QuestWorkerRunning Then Return
            QuestWorkerRunning = True
        End SyncLock
        RunInNewThread(
            Sub()
                Do
                    Dim Since As Date
                    SyncLock QuestScanLock
                        If Not QuestScanPending.HasValue Then
                            QuestWorkerRunning = False
                            Return
                        End If
                        Since = QuestScanPending.Value
                        QuestScanPending = Nothing
                    End SyncLock
                    Try
                        Dim Folder = McFolderSelected
                        Dim Snapshot = GtnhProgressScan(Since)
                        If Folder = McFolderSelected Then CheckGtnhQuestAchievements(Snapshot)
                    Catch ex As Exception
                        Logger.Warn(ex, "扫描 GTNH 任务书成就失败")
                    End Try
                Loop
            End Sub, "GTNH Quest Achievements", ThreadPriority.BelowNormal)
    End Sub

    Public Sub CheckGtnhQuestAchievements(Snapshot As GtnhProgressSnapshot)
        Try
            Dim Filter = If(Settings.Get(Of String)("DstGtnhProgressPlayer"), "").Trim()
            Dim Voltages As New List(Of String)
            Dim StargateCompleted As Boolean = False
            For Each Version As GtnhProgressVersion In Snapshot.Versions
                For Each World As GtnhProgressSave In Version.Saves
                    If Not World.Readable Then Continue For
                    For Each Player As GtnhQuestPlayerProgress In World.Players
                        If Filter <> "" AndAlso Not String.Equals(Filter, Player.PlayerName, StringComparison.OrdinalIgnoreCase) Then Continue For
                        Voltages.Add(Player.HighestVoltage)
                        If Player.StargateCompleted Then StargateCompleted = True
                    Next
                Next
            Next
            If DstAchievements.RecordGtnhQuests(Voltages, StargateCompleted) Then RunInUi(Sub() FrmMy?.RefreshAchievements())
        Catch ex As Exception
            Logger.Warn(ex, "检查 GTNH 任务书成就失败")
        End Try
    End Sub

    ''' <summary>扫描当前 Minecraft 目录中所有带 GTNH 标记的已安装版本及其存档。</summary>
    Public Function GtnhProgressScan(Optional ChangedSinceUtc As Date = Nothing) As GtnhProgressSnapshot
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
                    Result.Versions.Add(GtnhProgressReadVersion(Instance.Name, VersionPath, SaveRoot, ChangedSinceUtc))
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
    Public Function GtnhProgressReadVersion(VersionName As String, VersionPath As String, SaveRoot As String,
                                            Optional ChangedSinceUtc As Date = Nothing) As GtnhProgressVersion
        Dim Result As New GtnhProgressVersion With {.VersionName = VersionName, .VersionPath = VersionPath, .SaveRoot = PathUtils.AddSlashSuffix(SaveRoot)}
        Try
            If Not DirectoryUtils.Exists(Result.SaveRoot) Then Return Result
            For Each Dir As String In DirectoryUtils.EnumerateDirectories(Result.SaveRoot, False)
                Dim SavePath As String = PathUtils.AddSlashSuffix(Dir)
                If Not FileUtils.Exists(SavePath & "level.dat") Then Continue For
                If ChangedSinceUtc <> Date.MinValue Then
                    Dim ProgressRoot = SavePath & "betterquesting\QuestProgress\"
                    If Not DirectoryUtils.Exists(ProgressRoot) OrElse Not DirectoryUtils.EnumerateFiles(ProgressRoot, False, "*.json").
                        Any(Function(FileName) File.GetLastWriteTimeUtc(PathUtils.ForApi(FileName)) >= ChangedSinceUtc) Then Continue For
                End If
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
            Dim Db = DatabaseCache.Read(DatabasePath, AddressOf ReadDatabase)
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
                    Dim Done = CompletionCache.Read(ProgressFile, AddressOf ReadCompleted)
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

    '统计页和成就检查共用只读摘要。按最近使用顺序限量保留，避免遍历多个世界后一直占用内存。
    Private ReadOnly DatabaseCache As New QuestFileCache(Of QuestDatabaseInfo)(8)
    Private ReadOnly CompletionCache As New QuestFileCache(Of HashSet(Of String))(32)
    Private ReadOnly PlayerNameCache As New QuestFileCache(Of Dictionary(Of String, String))(8)

    Private Class QuestFileCache(Of T As Class)
        Private Class Entry
            Public File As FileInfo
            Public Value As T
        End Class

        Private ReadOnly Entries As New List(Of Entry)
        Private ReadOnly Capacity As Integer

        Public Sub New(Limit As Integer)
            Capacity = Limit
        End Sub

        Public Function Read(FilePath As String, Parse As Func(Of JsonTextReader, T)) As T
            '仅后台线程调用；同一类文件串行读取，避免切页与心跳同时解析同一份大文件。
            SyncLock Entries
                Dim Source As New FileInfo(FilePath)
                Source.Refresh()
                Dim Previous = Entries.Find(Function(Item) String.Equals(Item.File.FullName, Source.FullName, StringComparison.OrdinalIgnoreCase))
                If Previous IsNot Nothing Then
                    Entries.Remove(Previous)
                    If Matches(Previous.File, Source) Then
                        Entries.Add(Previous)
                        Return Previous.Value
                    End If
                End If
                Dim Value As T
                Using Stream As New StreamReader(FilePath, Encoding.UTF8), Reader As New JsonTextReader(Stream) With {.DateParseHandling = DateParseHandling.None}
                    If Not ReadToken(Reader) OrElse Reader.TokenType <> JsonToken.StartObject Then Throw New InvalidDataException("无效的任务书文件")
                    Value = Parse(Reader)
                    If ReadToken(Reader) Then Throw New InvalidDataException("任务书文件尾部存在多余内容")
                End Using
                If Not Matches(Source, New FileInfo(FilePath)) Then Throw New IOException("读取任务书期间文件发生变化")
                If Value IsNot Nothing Then
                    If Entries.Count >= Capacity Then Entries.RemoveAt(0)
                    Entries.Add(New Entry With {.File = Source, .Value = Value})
                End If
                Return Value
            End SyncLock
        End Function

        Private Shared Function Matches(A As FileInfo, B As FileInfo) As Boolean
            Return A.Exists AndAlso B.Exists AndAlso A.LastWriteTimeUtc = B.LastWriteTimeUtc AndAlso A.Length = B.Length
        End Function
    End Class

    Private Function ReadToken(Reader As JsonTextReader) As Boolean
        While Reader.Read()
            If Reader.TokenType <> JsonToken.Comment Then Return True
        End While
        Return False
    End Function

    '进入时指向对象开头；每次迭代停在属性值。调用方只深入需要的字段，其余子树直接跳过。
    Private Iterator Function Fields(Reader As JsonTextReader) As IEnumerable(Of String)
        If Reader.TokenType <> JsonToken.StartObject Then Return
        While ReadToken(Reader)
            If Reader.TokenType = JsonToken.EndObject Then Return
            If Reader.TokenType <> JsonToken.PropertyName Then Throw New InvalidDataException("任务书字段无效")
            Dim Name = DirectCast(Reader.Value, String)
            If Not ReadToken(Reader) Then Exit While
            Yield Name
            Reader.Skip()
        End While
        Throw New EndOfStreamException("任务书文件不完整")
    End Function

    Private Function ReadDatabase(Reader As JsonTextReader) As QuestDatabaseInfo
        Dim Result As New QuestDatabaseInfo
        Dim HasLines As Boolean = False
        For Each Field In Fields(Reader)
            If Reader.TokenType <> JsonToken.StartObject Then Continue For
            Select Case Field
                Case "questDatabase:9"
                    For Each Quest In Fields(Reader)
                        If Reader.TokenType = JsonToken.StartObject Then ReadQuest(Reader, Result)
                    Next
                Case "questLines:9"
                    HasLines = True
                    For Each Chapter In Fields(Reader)
                        If Reader.TokenType = JsonToken.StartObject Then Result.Lines.Add(ReadChapter(Reader))
                    Next
            End Select
        Next
        If Not HasLines OrElse Result.QuestKeys.Count = 0 Then Return Nothing
        Result.Total = Result.QuestKeys.Count
        '章节可能先于任务出现。读取完毕后再过滤引用，里程碑沿用首次出现的章节。
        For Each Line In Result.Lines
            Line.QuestKeys.RemoveAll(Function(Key) Not Result.QuestKeys.Contains(Key))
            For Each Key In Line.QuestKeys
                Dim Milestone As VoltageMilestoneInfo = Nothing
                If Result.Milestones.TryGetValue(Key, Milestone) AndAlso Milestone.ChapterName Is Nothing Then Milestone.ChapterName = Line.Name
            Next
        Next
        Result.Lines.RemoveAll(Function(Line) Line.QuestKeys.Count = 0)
        Return Result
    End Function

    Private Function ReadChapter(Reader As JsonTextReader) As QuestLineInfo
        Dim Info As New QuestLineInfo
        For Each Field In Fields(Reader)
            Select Case Field
                Case "properties:10"
                    For Each Prop In BetterQuestingFields(Reader)
                        If Prop = "name:8" Then Info.Name = Convert.ToString(Reader.Value)
                    Next
                Case "quests:9"
                    For Each Member In Fields(Reader)
                        If Reader.TokenType = JsonToken.StartObject Then Info.QuestKeys.Add(ReadQuestKey(Reader))
                    Next
            End Select
        Next
        Dim TierMatch = Regex.Match(Info.Name, "^Tier\s+([0-9]+(?:\.[0-9]+)?)\s*-\s*([A-Za-z]+)$")
        If TierMatch.Success Then
            Info.IsTierLine = True
            Double.TryParse(TierMatch.Groups(1).Value, NumberStyles.Float, CultureInfo.InvariantCulture, Info.TierNumber)
            If VoltageAbbreviations.Contains(TierMatch.Groups(2).Value) Then Info.VoltageAbbr = TierMatch.Groups(2).Value
        End If
        Return Info
    End Function

    Private Sub ReadQuest(Reader As JsonTextReader, Result As QuestDatabaseInfo)
        Dim High, Low, Damage As Long
        Dim Title As String = "", Icon As String = "", Sound As String = ""
        For Each Field In Fields(Reader)
            Select Case Field
                Case "questIDHigh:4" : High = ReadNumber(Reader)
                Case "questIDLow:4" : Low = ReadNumber(Reader)
                Case "properties:10"
                    For Each Prop In BetterQuestingFields(Reader)
                        Select Case Prop
                            Case "name:8" : Title = Regex.Replace(Convert.ToString(Reader.Value), "§.", "")
                            Case "snd_complete:8" : Sound = Convert.ToString(Reader.Value)
                            Case "icon:10"
                                For Each Part In Fields(Reader)
                                    If Part = "id:8" Then Icon = Convert.ToString(Reader.Value)
                                    If Part = "Damage:2" Then Damage = ReadNumber(Reader)
                                Next
                        End Select
                    Next
            End Select
        Next
        Dim Key = QuestKey(High, Low)
        Result.QuestKeys.Add(Key)
        'GTNH 2.9.3 的星门终章需同时满足图标与稳定 ID，改过 ID 时要求专属音效。
        If String.Equals(Icon, "SGCraft:sgIrisUpgrade", StringComparison.OrdinalIgnoreCase) AndAlso
           (Key = "0:2598" OrElse Sound = "tierthemes:stargate") Then Result.StargateQuest = Key
        '蒸汽章节用电路任务表示 ULV/LV，不能仅凭同名任务或奖励物品授予电压。
        If Icon = "gregtech:gt.metaitem.01" AndAlso Damage = 32700 AndAlso
           (Key = "0:66" OrElse Title = "Time For Some Logic") Then Result.PrimitiveCircuitQuest = Key
        If Icon = "IC2:itemPartCircuit" AndAlso
           (Key = "0:68" OrElse Title = "Your First Electronic Circuit") Then Result.FirstElectronicCircuitQuest = Key
        '明确里程碑：Tier N (ABBR)，UXV 里程碑位于 Endgame Goals，而不是名为 Tier 13 的章节。
        Dim MilestoneMatch = Regex.Match(Title.Trim(), "^Tier\s+(\d+)\s+\(\s*([A-Za-z]+)\s*\)$")
        If Not MilestoneMatch.Success OrElse Not VoltageAbbreviations.Contains(MilestoneMatch.Groups(2).Value) Then Return
        Dim Tier As Integer
        If Not Integer.TryParse(MilestoneMatch.Groups(1).Value, NumberStyles.Integer, CultureInfo.InvariantCulture, Tier) Then Return
        Result.Milestones(Key) = New VoltageMilestoneInfo With {.Tier = Tier, .Abbreviation = MilestoneMatch.Groups(2).Value}
    End Sub

    Private Function ReadNameCache(FilePath As String) As Dictionary(Of String, String)
        Try
            If FileUtils.Exists(FilePath) Then Return PlayerNameCache.Read(FilePath, AddressOf ReadPlayerNames)
        Catch ex As Exception
            Logger.Warn(ex, "读取任务书玩家名字缓存失败")
        End Try
        Return New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)
    End Function

    Private Function ReadPlayerNames(Reader As JsonTextReader) As Dictionary(Of String, String)
        Dim Result As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)
        For Each Field In Fields(Reader)
            If Field <> "nameCache:9" Then Continue For
            For Each Entry In Fields(Reader)
                Dim Uuid As String = "", Name As String = ""
                For Each Prop In Fields(Reader)
                    If Prop = "uuid:8" Then Uuid = Convert.ToString(Reader.Value)
                    If Prop = "name:8" Then Name = Convert.ToString(Reader.Value)
                Next
                If Not String.IsNullOrWhiteSpace(Uuid) AndAlso Not String.IsNullOrWhiteSpace(Name) Then Result(Uuid) = Name
            Next
        Next
        Return Result
    End Function

    Private Function ReadCompleted(Reader As JsonTextReader) As HashSet(Of String)
        Dim Result As New HashSet(Of String)
        For Each Field In Fields(Reader)
            If Field <> "questProgress:9" Then Continue For
            For Each Entry In Fields(Reader)
                Dim Completed As Boolean = False
                Dim Key = ReadQuestKey(Reader, Completed)
                If Completed Then Result.Add(Key)
            Next
        Next
        Return Result
    End Function

    Private Sub EvaluatePlayer(Player As GtnhQuestPlayerProgress, Done As HashSet(Of String), Db As QuestDatabaseInfo)
        Player.Total = Db.Total
        Player.StargateCompleted = Db.StargateQuest IsNot Nothing AndAlso Done.Contains(Db.StargateQuest)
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
            ChapterName = If(Best.ChapterName, "")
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
        If Player.HighestVoltage = "" Then
            If Db.FirstElectronicCircuitQuest IsNot Nothing AndAlso Done.Contains(Db.FirstElectronicCircuitQuest) Then
                Player.HighestVoltage = "LV"
                Player.HighestVoltageTier = 1
            ElseIf Db.PrimitiveCircuitQuest IsNot Nothing AndAlso Done.Contains(Db.PrimitiveCircuitQuest) Then
                Player.HighestVoltage = "ULV"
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

    Private Iterator Function BetterQuestingFields(Reader As JsonTextReader) As IEnumerable(Of String)
        For Each Group In Fields(Reader)
            If Group <> "betterquesting:10" Then Continue For
            For Each Prop In Fields(Reader)
                Yield Prop
            Next
        Next
    End Function

    Private Function ReadQuestKey(Reader As JsonTextReader, Optional ByRef Completed As Boolean = False) As String
        Dim High, Low As Long
        For Each Field In Fields(Reader)
            Select Case Field
                Case "questIDHigh:4" : High = ReadNumber(Reader)
                Case "questIDLow:4" : Low = ReadNumber(Reader)
                Case "completed:9"
                    For Each Record In Fields(Reader)
                        Completed = True
                    Next
            End Select
        Next
        Return QuestKey(High, Low)
    End Function

    Private Function QuestKey(High As Long, Low As Long) As String
        Return High.ToString(CultureInfo.InvariantCulture) & ":" & Low.ToString(CultureInfo.InvariantCulture)
    End Function

    Private Function ReadNumber(Reader As JsonTextReader) As Long
        If TypeOf Reader.Value Is Long Then Return DirectCast(Reader.Value, Long)
        Dim Value As Long
        Long.TryParse(Convert.ToString(Reader.Value, CultureInfo.InvariantCulture), NumberStyles.Integer, CultureInfo.InvariantCulture, Value)
        Return Value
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
