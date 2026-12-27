''' <summary>
''' 版本游玩时长统计。
''' <para>
''' 每次启动都以实际启动的那个 Java 进程（PID）单独计时，因此同时打开多个版本也不会互相混淆。
''' 统计数据集中存放在 %AppData%\PCL\PlayTimeStats.json 中，这样版本被删除、启动器换目录后数据仍然保留。
''' 旧版本按版本文件夹存放的 PCL\PlayTime.json，以及旧版存放在启动器目录 PCL\ 下的统计文件，都会被自动迁移。
''' </para>
''' </summary>
Public Module ModPlayTime

    '旧版按版本存放的统计文件名
    Private Const LegacyStatsFileName As String = "PlayTime.json"
    '心跳写入间隔（秒）。启动器被关闭、下次打开时进程已经结束时，用它最后一次记录的时间作为结束时间。
    Private Const HeartbeatSaveInterval As Integer = 30

    Private ReadOnly StatsLock As New Object
    Private ReadOnly RunningLock As New Object
    ''' <summary>
    ''' 旧版按版本统计是否已经扫描过。
    ''' </summary>
    Private LegacyMigrationDone As Boolean = False
    ''' <summary>
    ''' 正在跟踪的游玩会话，键为游戏进程的 PID。
    ''' </summary>
    Private ReadOnly Sessions As New Dictionary(Of Integer, PlayTimeSession)
    Private HeartbeatThread As Thread
    Private LastRunningSave As Date = Date.MinValue

    ''' <summary>
    ''' 一次游玩会话，对应一个具体的游戏进程。
    ''' </summary>
    Public Class PlayTimeSession
        Public Pid As Integer
        Public VersionPath As String
        Public StartTime As Date
        Public LastSeen As Date
    End Class

    ''' <summary>
    ''' 某个版本的游玩时长汇总。
    ''' </summary>
    Public Class PlayTimeSummary
        ''' <summary>
        ''' 累计游玩时长。
        ''' </summary>
        Public Total As TimeSpan
        ''' <summary>
        ''' 累计启动次数。
        ''' </summary>
        Public LaunchCount As Integer
        ''' <summary>
        ''' 上一次的游玩时长。
        ''' </summary>
        Public Last As TimeSpan
        ''' <summary>
        ''' 当前是否有该版本的进程正在运行。
        ''' </summary>
        Public HasRunning As Boolean
        ''' <summary>
        ''' 当前这一局的已进行时长。
        ''' </summary>
        Public Running As TimeSpan
    End Class

    ''' <summary>同一类型的所有版本合并后的统计。</summary>
    Public Class PlayTimeGtnhSummary
        ''' <summary>各版本已结算时长与当前正在游玩时长之和。</summary>
        Public Total As TimeSpan
        Public LaunchCount As Integer
        ''' <summary>各版本中最早的启动时间；旧记录未保存启动时间时为 MinValue。</summary>
        Public FirstLaunch As Date = Date.MinValue
        ''' <summary>各版本中最晚的启动时间；尚未记录时为 MinValue。</summary>
        Public LastLaunch As Date = Date.MinValue
        ''' <summary>参与合并的版本数。</summary>
        Public VersionCount As Integer
    End Class

    ''' <summary>
    ''' 统计列表中的一条版本记录。
    ''' </summary>
    Public Class PlayTimeEntry
        Public VersionPath As String
        Public Name As String
        ''' <summary>
        ''' 记录时保存的版本图标，版本删除后仍然可用。
        ''' </summary>
        Public Logo As String
        ''' <summary>
        ''' 已结算的累计时长。
        ''' </summary>
        Public Total As TimeSpan
        Public LaunchCount As Integer
        ''' <summary>该版本是否为 GTNH 类型；已删除的版本沿用最后启动时保存的分类。</summary>
        Public IsGtnh As Boolean
        ''' <summary>该版本第一次启动的时间（游戏进程启动时间，本机时区）；升级前的旧记录没有时为 MinValue。</summary>
        Public FirstLaunch As Date = Date.MinValue
        ''' <summary>该版本最近一次启动的时间（游戏进程启动时间，本机时区）；尚未记录时为 MinValue。</summary>
        Public LastLaunch As Date = Date.MinValue
        ''' <summary>
        ''' 上一次的游玩时长。
        ''' </summary>
        Public Last As TimeSpan
        Public LastEnd As Date
        ''' <summary>
        ''' 对应的版本文件夹是否已不存在。
        ''' </summary>
        Public Deleted As Boolean
        Public HasRunning As Boolean
        Public Running As TimeSpan

        ''' <summary>
        ''' 包含当前正在进行的这一局的总时长。
        ''' </summary>
        Public ReadOnly Property TotalWithRunning As TimeSpan
            Get
                Return Total + If(HasRunning, Running, TimeSpan.Zero)
            End Get
        End Property
    End Class

#Region "开始与结束"

    ''' <summary>
    ''' 在游戏进程启动后调用，开始为该进程计时。
    ''' </summary>
    Public Sub PlayTimeStart(Instance As McInstance, GameProcess As Process)
        Try
            If Instance Is Nothing OrElse GameProcess Is Nothing Then Return
            Dim StartTime As Date
            Try
                StartTime = GameProcess.StartTime
            Catch
                StartTime = Date.Now
            End Try
            Dim Session As New PlayTimeSession With {
                .Pid = GameProcess.Id,
                .VersionPath = Instance.PathVersion,
                .StartTime = StartTime,
                .LastSeen = Date.Now
            }
            SyncLock RunningLock
                If Sessions.ContainsKey(Session.Pid) Then Return
                Sessions(Session.Pid) = Session
            End SyncLock
            '启动次数、版本类型和启动时间在打开游戏时保存，不依赖版本之后仍然存在
            Dim IsGtnh As Boolean = False
            Try
                IsGtnh = IsGtnhRuntime(Instance.JsonObject)
            Catch ex As Exception
                Logger.Warn(ex, $"识别 GTNH 版本类型失败（{Instance.Name}）")
            End Try
            PlayTimeRegisterLaunch(Session.VersionPath, Instance.Name, Instance.Logo, IsGtnh, Session.StartTime)
            Logger.Info($"开始统计游玩时长：PID {Session.Pid}（{Instance.Name}）")
            PlayTimeSaveRunning()
            PlayTimeEnsureHeartbeat()
            '单独等待这个进程退出，避免和启动器自身的生命周期绑死
            RunInNewThread(Sub() PlayTimeMonitor(Session, GameProcess), "PlayTime Monitor " & Session.Pid, ThreadPriority.BelowNormal)
        Catch ex As Exception
            Logger.Warn(ex, "开始统计游玩时长失败")
        End Try
    End Sub

    ''' <summary>
    ''' 获取启动器当前仍在跟踪的游玩会话快照。每个元素都是副本，调用方读取时无需持有内部锁。
    ''' 只读取已有的会话监测表，不自行枚举系统进程；由既有监控线程在进程退出时移除会话。
    ''' </summary>
    Public Function PlayTimeRunningSnapshot() As List(Of PlayTimeSession)
        Dim Result As New List(Of PlayTimeSession)
        SyncLock RunningLock
            For Each Session In Sessions.Values
                Result.Add(New PlayTimeSession With {
                    .Pid = Session.Pid,
                    .VersionPath = Session.VersionPath,
                    .StartTime = Session.StartTime,
                    .LastSeen = Session.LastSeen
                })
            Next
        End SyncLock
        Return Result
    End Function

    ''' <summary>
    ''' 等待指定进程退出并结算这次游玩。每个会话只会执行一次。
    ''' </summary>
    Private Sub PlayTimeMonitor(Session As PlayTimeSession, GameProcess As Process)
        Dim EndTime As Date
        Try
            GameProcess.WaitForExit()
            Try
                EndTime = GameProcess.ExitTime
            Catch
                EndTime = Date.Now
            End Try
        Catch ex As Exception
            Logger.Warn(ex, $"等待游戏进程退出失败（PID {Session.Pid}）")
            EndTime = Date.Now
        End Try
        PlayTimeFinish(Session, EndTime)
    End Sub

    Private Sub PlayTimeFinish(Session As PlayTimeSession, EndTime As Date)
        SyncLock RunningLock
            If Not Sessions.ContainsKey(Session.Pid) Then Return
            Sessions.Remove(Session.Pid)
        End SyncLock
        If EndTime < Session.StartTime Then EndTime = Session.StartTime
        Try
            PlayTimeAddSession(Session.VersionPath, Session.StartTime, EndTime)
            Logger.Info($"游玩时长已记录：PID {Session.Pid}（{PlayTimeFormat(EndTime - Session.StartTime)}）")
        Catch ex As Exception
            Logger.Warn(ex, $"保存游玩时长失败（{Session.VersionPath}）")
        End Try
        PlayTimeSaveRunning()
    End Sub

#End Region

#Region "启动器重启接续"

    ''' <summary>
    ''' 在启动器启动时调用：接续上次没有结算的会话，避免启动器关闭期间丢失计时。
    ''' </summary>
    Public Sub PlayTimeInitialize()
        PlayTimeMigrateLegacyFiles()
        PlayTimeImportAllLegacy()
        PlayTimeResolveLegacyGtnhTypes()
        Try
            Dim FilePath As String = PlayTimeRunningPath()
            If Not FileUtils.Exists(FilePath) Then Return
            Dim Arr As JArray = TryCast(FileUtils.ReadAsJson(FilePath), JArray)
            If Arr Is Nothing Then
                FileUtils.Delete(FilePath)
                Return
            End If
            For Each Token As JObject In Arr.OfType(Of JObject)()
                Try
                    Dim Pid As Integer = PlayTimeGetInt(Token("Pid"), 0)
                    Dim VersionPath As String = If(Token("VersionPath") Is Nothing, "", Token("VersionPath").ToString)
                    Dim StartTime As Date = PlayTimeParseTime(If(Token("Start") Is Nothing, "", Token("Start").ToString))
                    Dim LastSeen As Date = PlayTimeParseTime(If(Token("LastSeen") Is Nothing, "", Token("LastSeen").ToString))
                    If Pid <= 0 OrElse String.IsNullOrEmpty(VersionPath) OrElse StartTime = Date.MinValue Then Continue For
                    '进程还在，且启动时间对得上（防止 PID 被复用）则继续计时
                    Dim GameProcess As Process = Nothing
                    Try
                        GameProcess = Process.GetProcessById(Pid)
                        If Math.Abs((GameProcess.StartTime - StartTime).TotalSeconds) > 3 Then GameProcess = Nothing
                    Catch
                        GameProcess = Nothing
                    End Try
                    If GameProcess IsNot Nothing Then
                        Dim Session As New PlayTimeSession With {
                            .Pid = Pid,
                            .VersionPath = VersionPath,
                            .StartTime = StartTime,
                            .LastSeen = Date.Now
                        }
                        SyncLock RunningLock
                            If Sessions.ContainsKey(Pid) Then Continue For
                            Sessions(Pid) = Session
                        End SyncLock
                        Logger.Info($"接续统计游玩时长：PID {Pid}（{VersionPath}）")
                        RunInNewThread(Sub() PlayTimeMonitor(Session, GameProcess), "PlayTime Monitor " & Pid, ThreadPriority.BelowNormal)
                    Else
                        '进程已经结束，只能拿最后一次心跳当作结束时间，误差不超过一个心跳周期
                        If LastSeen = Date.MinValue OrElse LastSeen < StartTime Then LastSeen = StartTime
                        Logger.Info($"结算上次未记录的游玩会话：PID {Pid}（{VersionPath}）")
                        PlayTimeAddSession(VersionPath, StartTime, LastSeen)
                    End If
                Catch ex As Exception
                    Logger.Warn(ex, "接续游玩会话失败")
                End Try
            Next
            PlayTimeSaveRunning()
            SyncLock RunningLock
                If Sessions.Count > 0 Then PlayTimeEnsureHeartbeat()
            End SyncLock
        Catch ex As Exception
            Logger.Warn(ex, "初始化游玩时长统计失败")
        End Try
    End Sub

#End Region

#Region "心跳与运行中会话"

    Private Sub PlayTimeEnsureHeartbeat()
        SyncLock RunningLock
            If HeartbeatThread IsNot Nothing Then Return
            HeartbeatThread = RunInNewThread(AddressOf PlayTimeHeartbeatLoop, "PlayTime Heartbeat", ThreadPriority.BelowNormal)
        End SyncLock
    End Sub

    Private Sub PlayTimeHeartbeatLoop()
        Do
            Thread.Sleep(5000)
            Dim ShouldSave As Boolean = False
            Dim ExitNow As Boolean = False
            SyncLock RunningLock
                If Sessions.Count = 0 Then
                    HeartbeatThread = Nothing
                    ExitNow = True
                Else
                    For Each Session In Sessions.Values
                        Session.LastSeen = Date.Now
                    Next
                    ShouldSave = (Date.Now - LastRunningSave).TotalSeconds >= HeartbeatSaveInterval
                End If
            End SyncLock
            If ExitNow Then
                PlayTimeSaveRunning()
                Return
            End If
            If ShouldSave Then PlayTimeSaveRunning()
        Loop
    End Sub

    ''' <summary>
    ''' 游玩时长数据的存放目录（%AppData%\PCL\），以反斜杠结尾。
    ''' 不放在启动器目录，避免启动器换位置后统计丢失，也避免多个启动器副本各存一份。
    ''' </summary>
    Private Function PlayTimeDataFolder() As String
        Return Paths.AppDataThenName
    End Function

    ''' <summary>
    ''' 游玩时长数据的存放目录（%AppData%\PCL\），供设置页打开目录使用。
    ''' </summary>
    Public Function PlayTimeDataFolderPath() As String
        Return PlayTimeDataFolder()
    End Function

    ''' <summary>
    ''' 游玩时长数据占用（字节），用于设置页的本地数据统计。
    ''' </summary>
    Public Function PlayTimeDataSize() As Long
        Try
            Dim Total As Long = 0
            For Each FilePath In {PlayTimeStatsPathGlobal(), PlayTimeRunningPath()}
                If FileUtils.Exists(FilePath) Then Total += FileUtils.GetInfo(FilePath).Length
            Next
            Return Total
        Catch ex As Exception
            Return 0
        End Try
    End Function

    ''' <summary>
    ''' 清空全部游玩时长统计（不可恢复）。
    ''' 正在运行的会话不会被中断，退出后仍会照常结算。
    ''' </summary>
    Public Sub PlayTimeClearAll()
        Try
            SyncLock StatsLock
                FileUtils.Delete(PlayTimeStatsPathGlobal())
            End SyncLock
            Dim HasRunning As Boolean
            SyncLock RunningLock
                HasRunning = Sessions.Count > 0
                If Not HasRunning Then FileUtils.Delete(PlayTimeRunningPath())
            End SyncLock
            '还有会话在跑的话，保留运行中记录，避免启动器重启后丢掉这一局
            If HasRunning Then PlayTimeSaveRunning()
            Logger.Info("已清空全部游玩时长统计")
        Catch ex As Exception
            Logger.Warn(ex, "清空游玩时长统计失败")
        End Try
    End Sub

    Private Function PlayTimeRunningPath() As String
        Return PlayTimeDataFolder() & "PlayTimeRunning.json"
    End Function

    ''' <summary>
    ''' 把旧版存放在启动器目录 PCL\ 下的统计文件迁移到 AppData。
    ''' 两边都存在时以 AppData 为准，并清理旧文件，避免下次启动重复判断。
    ''' </summary>
    Private Sub PlayTimeMigrateLegacyFiles()
        Try
            DirectoryUtils.Create(PlayTimeDataFolder())
            For Each FileName In {"PlayTimeStats.json", "PlayTimeRunning.json"}
                Dim OldPath As String = Paths.Base & "PCL\" & FileName
                If Not FileUtils.Exists(OldPath) Then Continue For
                Dim NewPath As String = PlayTimeDataFolder() & FileName
                If FileUtils.Exists(NewPath) Then
                    If FileUtils.ReadAsBytes(OldPath).SequenceEqual(FileUtils.ReadAsBytes(NewPath)) Then
                        Try
                            FileUtils.Delete(OldPath)
                        Catch ex As Exception
                            Logger.Warn(ex, $"清理已迁移的重复统计文件失败：{OldPath}")
                        End Try
                    Else
                        Logger.Warn($"检测到 AppData 与旧目录的 {FileName} 内容不同，为防数据丢失已同时保留")
                    End If
                Else
                    If Not MoveFileVerified(OldPath, NewPath) Then
                        Logger.Warn($"迁移 {FileName} 时目标已有不同内容，保留两份文件")
                        Continue For
                    End If
                    Logger.Info($"已迁移游玩时长数据到 AppData：{FileName}")
                End If
            Next
        Catch ex As Exception
            Logger.Warn(ex, "迁移游玩时长数据到 AppData 失败")
        End Try
    End Sub

    ''' <summary>
    ''' 把当前仍在运行的会话写入启动器目录，供下次启动接续。
    ''' </summary>
    Private Sub PlayTimeSaveRunning()
        Try
            Dim Arr As New JArray
            SyncLock RunningLock
                For Each Session In Sessions.Values
                    Arr.Add(New JObject From {
                        {"Pid", Session.Pid},
                        {"VersionPath", Session.VersionPath},
                        {"Start", PlayTimeToTimeString(Session.StartTime)},
                        {"LastSeen", PlayTimeToTimeString(Session.LastSeen)}
                    })
                Next
                LastRunningSave = Date.Now
            End SyncLock
            Dim FilePath As String = PlayTimeRunningPath()
            DirectoryUtils.Create(PlayTimeDataFolder())
            If Arr.Count = 0 Then
                FileUtils.Delete(FilePath)
            Else
                FileUtils.WriteAtomic(FilePath, Arr.ToString(Formatting.None))
            End If
        Catch ex As Exception
            Logger.Warn(ex, "保存正在运行的游玩会话失败")
        End Try
    End Sub

#End Region

#Region "统计读写"

    Private Function PlayTimeStatsPathGlobal() As String
        Return PlayTimeDataFolder() & "PlayTimeStats.json"
    End Function

    Private Function PlayTimeKey(VersionPath As String) As String
        Try
            Return PathUtils.ForCompare(VersionPath).ToLowerInvariant()
        Catch
            Return VersionPath.ToLowerInvariant()
        End Try
    End Function

    '以下读写统计总表的方法必须在持有 StatsLock 时调用
    Private Function PlayTimeLoadStats() As JObject
        Try
            Dim FilePath As String = PlayTimeStatsPathGlobal()
            If FileUtils.Exists(FilePath) Then
                Dim Stats As JObject = TryCast(FileUtils.ReadAsJson(FilePath), JObject)
                If Stats IsNot Nothing Then
                    If TryCast(Stats("Versions"), JObject) Is Nothing Then Stats("Versions") = New JObject()
                    Return Stats
                End If
            End If
        Catch ex As Exception
            Logger.Warn(ex, "读取游玩时长总表失败")
        End Try
        Return New JObject From {{"Versions", New JObject()}}
    End Function

    Private Sub PlayTimeSaveStats(Stats As JObject)
        DirectoryUtils.Create(PlayTimeDataFolder())
        FileUtils.WriteAtomic(PlayTimeStatsPathGlobal(), Stats.ToString(Formatting.Indented))
    End Sub

    ''' <summary>
    ''' 把记录的存储格式统一为按天累计。旧格式的 TotalSeconds 会折算到结束日期那一天。
    ''' </summary>
    Private Sub PlayTimeNormalizeEntry(Entry As JObject)
        If Entry Is Nothing Then Return
        If TryCast(Entry("Days"), JObject) IsNot Nothing Then Return
        Dim Days As New JObject()
        Dim LegacyTotal As Double = PlayTimeGetDouble(Entry("TotalSeconds"), 0)
        If LegacyTotal > 0 Then
            Dim EndTime As Date = PlayTimeParseTime(If(Entry("LastEndTime") Is Nothing, "", Entry("LastEndTime").ToString))
            Dim Day As String = If(EndTime = Date.MinValue, Date.Now.ToString("yyyy'-'MM'-'dd"), EndTime.ToString("yyyy'-'MM'-'dd"))
            Days(Day) = LegacyTotal
        End If
        Entry("Days") = Days
        Entry.Remove("TotalSeconds")
    End Sub

    ''' <summary>
    ''' 从按天记录中求某个版本的累计时长（秒）。
    ''' </summary>
    Private Function PlayTimeEntryTotal(Entry As JObject) As Double
        If Entry Is Nothing Then Return 0
        PlayTimeNormalizeEntry(Entry)
        Dim Total As Double = 0
        Dim Days As JObject = TryCast(Entry("Days"), JObject)
        If Days IsNot Nothing Then
            For Each Pair As KeyValuePair(Of String, JToken) In Days
                Total += PlayTimeGetDouble(Pair.Value, 0)
            Next
        End If
        Return Total
    End Function

    ''' <summary>
    ''' 把一次游玩按自然日拆分后累加到按天记录中。
    ''' </summary>
    Private Sub PlayTimeAddToDays(Entry As JObject, StartTime As Date, EndTime As Date)
        PlayTimeNormalizeEntry(Entry)
        Dim Days As JObject = CType(Entry("Days"), JObject)
        Dim Cursor As Date = StartTime
        Do While Cursor < EndTime
            Dim NextDay As Date = Cursor.Date.AddDays(1)
            Dim PartEnd As Date = If(EndTime < NextDay, EndTime, NextDay)
            Dim Key As String = Cursor.ToString("yyyy'-'MM'-'dd")
            Days(Key) = PlayTimeGetDouble(Days(Key), 0) + (PartEnd - Cursor).TotalSeconds
            Cursor = PartEnd
        Loop
    End Sub

    ''' <summary>
    ''' 取得某个版本的记录，没有则新建；必要时从旧版按版本存放的文件迁移。
    ''' </summary>
    Private Function PlayTimeEnsureEntry(Stats As JObject, VersionPath As String) As JObject
        Dim Versions As JObject = CType(Stats("Versions"), JObject)
        Dim Key As String = PlayTimeKey(VersionPath)
        Dim Entry As JObject = TryCast(Versions(Key), JObject)
        If Entry IsNot Nothing Then Return Entry
        Entry = PlayTimeImportLegacy(VersionPath)
        If Entry Is Nothing Then Entry = New JObject()
        If Entry("Name") Is Nothing Then Entry("Name") = PathUtils.GetLastPart(VersionPath)
        Entry("Path") = VersionPath
        Versions(Key) = Entry
        Return Entry
    End Function

    ''' <summary>
    ''' 从旧版版本文件夹中的 PCL\PlayTime.json 读取统计。读取成功后删除旧文件，避免删除记录后又被重新导入。
    ''' </summary>
    Private Function PlayTimeImportLegacy(VersionPath As String) As JObject
        Try
            If String.IsNullOrEmpty(VersionPath) Then Return Nothing
            Dim LegacyPath As String = PathUtils.AddSlashSuffix(VersionPath) & "PCL\" & LegacyStatsFileName
            If Not FileUtils.Exists(LegacyPath) Then Return Nothing
            Dim Old As JObject = TryCast(FileUtils.ReadAsJson(LegacyPath), JObject)
            If Old Is Nothing Then Return Nothing
            '旧格式只有总时长，折算到结束日期那一天
            Dim Days As New JObject()
            Dim LegacyTotal As Double = PlayTimeGetDouble(Old("TotalSeconds"), 0)
            Dim LastEndTime As Date = PlayTimeParseTime(If(Old("LastEndTime") Is Nothing, "", Old("LastEndTime").ToString))
            If LegacyTotal > 0 Then
                Dim Day As String = If(LastEndTime = Date.MinValue, Date.Now.ToString("yyyy'-'MM'-'dd"), LastEndTime.ToString("yyyy'-'MM'-'dd"))
                Days(Day) = LegacyTotal
            End If
            Dim Entry As New JObject From {
                {"Days", Days},
                {"LaunchCount", PlayTimeGetInt(Old("LaunchCount"), 0)},
                {"LastSeconds", PlayTimeGetDouble(Old("LastSeconds"), 0)},
                {"LastEndTime", If(Old("LastEndTime") Is Nothing, "", Old("LastEndTime").ToString)}
            }
            FileUtils.Delete(LegacyPath)
            Logger.Info($"已迁移旧游玩时长记录：{VersionPath}")
            Return Entry
        Catch ex As Exception
            Logger.Warn(ex, $"迁移旧游玩时长记录失败（{VersionPath}）")
            Return Nothing
        End Try
    End Function

    ''' <summary>
    ''' 扫描当前 Minecraft 文件夹下的所有版本，把旧版的按版本统计迁移到总表。
    ''' </summary>
    Public Sub PlayTimeImportAllLegacy()
        If LegacyMigrationDone Then Return
        Try
            If String.IsNullOrEmpty(McFolderSelected) Then Return
            Dim VersionsFolder As String = McFolderSelected & "versions\"
            If Not DirectoryUtils.Exists(VersionsFolder) Then Return
            Dim Changed As Boolean = False
            SyncLock StatsLock
                Dim Stats As JObject = PlayTimeLoadStats()
                Dim Versions As JObject = CType(Stats("Versions"), JObject)
                For Each Dir As String In Directory.GetDirectories(PathUtils.ForApi(VersionsFolder))
                    Dim VersionPath As String = PathUtils.AddSlashSuffix(PathUtils.RemoveExtendedPrefix(Dir))
                    If Versions(PlayTimeKey(VersionPath)) IsNot Nothing Then Continue For
                    Dim Entry As JObject = PlayTimeImportLegacy(VersionPath)
                    If Entry Is Nothing Then Continue For
                    Entry("Name") = PathUtils.GetLastPart(VersionPath)
                    Entry("Path") = VersionPath
                    Versions(PlayTimeKey(VersionPath)) = Entry
                    Changed = True
                Next
                If Changed Then PlayTimeSaveStats(Stats)
            End SyncLock
            LegacyMigrationDone = True
        Catch ex As Exception
            Logger.Warn(ex, "扫描旧游玩时长记录失败")
        End Try
    End Sub

    ''' <summary>
    ''' 为升级前已有的记录补充类型：仅在当前安装目录仍带有 GTNH 标记时写入，不猜测已删除或损坏的版本。
    ''' 已由启动流程记录的类型不会被覆盖。
    ''' </summary>
    Public Sub PlayTimeResolveLegacyGtnhTypes()
        Try
            SyncLock StatsLock
                Dim Stats As JObject = PlayTimeLoadStats()
                Dim Changed As Boolean = False
                For Each Pair As KeyValuePair(Of String, JToken) In CType(Stats("Versions"), JObject)
                    Dim Entry As JObject = TryCast(Pair.Value, JObject)
                    If Entry Is Nothing OrElse Entry("IsGtnh") IsNot Nothing Then Continue For
                    Dim VersionPath As String = If(Entry("Path") Is Nothing, "", Entry("Path").ToString)
                    If String.IsNullOrEmpty(VersionPath) OrElse Not DirectoryUtils.Exists(VersionPath) Then Continue For
                    If IsGtnhRuntimeAtPath(VersionPath) Then
                        Entry("IsGtnh") = True
                        Changed = True
                    End If
                Next
                If Changed Then PlayTimeSaveStats(Stats)
            End SyncLock
        Catch ex As Exception
            Logger.Warn(ex, "补充旧统计记录的 GTNH 类型失败")
        End Try
    End Sub

    ''' <summary>
    ''' 打开游戏时就把启动次数加一，并保存版本类型与首次、最近一次启动时间。
    ''' </summary>
    Private Sub PlayTimeRegisterLaunch(VersionPath As String, Name As String, Logo As String, IsGtnh As Boolean, StartTime As Date)
        If StartTime = Date.MinValue Then StartTime = Date.Now
        SyncLock StatsLock
            Dim Stats As JObject = PlayTimeLoadStats()
            Dim Entry As JObject = PlayTimeEnsureEntry(Stats, VersionPath)
            If Not String.IsNullOrEmpty(Name) Then Entry("Name") = Name
            If Not String.IsNullOrEmpty(Logo) Then Entry("Logo") = Logo
            Dim PreviousCount As Integer = PlayTimeGetInt(Entry("LaunchCount"), 0)
            Dim FirstLaunch As Date = PlayTimeParseTime(If(Entry("FirstLaunchTime") Is Nothing, "", Entry("FirstLaunchTime").ToString))
            Dim LastLaunch As Date = PlayTimeParseTime(If(Entry("LastLaunchTime") Is Nothing, "", Entry("LastLaunchTime").ToString))
            '旧记录只有启动次数而没有启动时间时，不把升级后的第一次启动冒充为历史首次启动。
            If FirstLaunch = Date.MinValue Then
                If PreviousCount = 0 Then Entry("FirstLaunchTime") = PlayTimeToTimeString(StartTime)
            ElseIf StartTime < FirstLaunch Then
                Entry("FirstLaunchTime") = PlayTimeToTimeString(StartTime)
            End If
            If LastLaunch = Date.MinValue OrElse StartTime > LastLaunch Then Entry("LastLaunchTime") = PlayTimeToTimeString(StartTime)
            Entry("LaunchCount") = PreviousCount + 1
            Entry("IsGtnh") = IsGtnh
            PlayTimeSaveStats(Stats)
        End SyncLock
    End Sub

    Private Sub PlayTimeAddSession(VersionPath As String, StartTime As Date, EndTime As Date)
        Dim Seconds As Double = Math.Max(0, (EndTime - StartTime).TotalSeconds)
        SyncLock StatsLock
            Dim Stats As JObject = PlayTimeLoadStats()
            Dim Entry As JObject = PlayTimeEnsureEntry(Stats, VersionPath)
            PlayTimeAddToDays(Entry, StartTime, EndTime)
            Entry("LastSeconds") = CLng(Math.Round(Seconds))
            Entry("LastEndTime") = PlayTimeToTimeString(EndTime)
            PlayTimeSaveStats(Stats)
        End SyncLock
    End Sub

    ''' <summary>
    ''' 读取某个版本的游玩时长汇总。
    ''' </summary>
    Public Function PlayTimeGetSummary(VersionPath As String) As PlayTimeSummary
        Dim Summary As New PlayTimeSummary
        Try
            SyncLock StatsLock
                Dim Stats As JObject = PlayTimeLoadStats()
                Dim Entry As JObject = TryCast(CType(Stats("Versions"), JObject)(PlayTimeKey(VersionPath)), JObject)
                If Entry IsNot Nothing Then
                    Summary.Total = TimeSpan.FromSeconds(PlayTimeEntryTotal(Entry))
                    Summary.LaunchCount = PlayTimeGetInt(Entry("LaunchCount"), 0)
                    Summary.Last = TimeSpan.FromSeconds(PlayTimeGetDouble(Entry("LastSeconds"), 0))
                End If
            End SyncLock
        Catch ex As Exception
            Logger.Warn(ex, $"读取游玩时长失败（{VersionPath}）")
        End Try
        '已经启动、但还没结算的会话（同一版本多开时累加）
        SyncLock RunningLock
            For Each Session In Sessions.Values
                If PathUtils.IsSame(Session.VersionPath, VersionPath) Then
                    Summary.HasRunning = True
                    Summary.Running += Date.Now - Session.StartTime
                End If
            Next
        End SyncLock
        Return Summary
    End Function

    ''' <summary>
    ''' 读取全部版本的游玩时长，包括已经删除的版本。
    ''' </summary>
    Public Function PlayTimeGetAll() As List(Of PlayTimeEntry)
        Dim Result As New List(Of PlayTimeEntry)
        Try
            SyncLock StatsLock
                Dim Stats As JObject = PlayTimeLoadStats()
                For Each Pair As KeyValuePair(Of String, JToken) In CType(Stats("Versions"), JObject)
                    Dim Entry As JObject = TryCast(Pair.Value, JObject)
                    If Entry Is Nothing Then Continue For
                    Dim Item As New PlayTimeEntry With {
                        .VersionPath = If(Entry("Path") Is Nothing, "", Entry("Path").ToString),
                        .Name = If(Entry("Name") Is Nothing, "", Entry("Name").ToString),
                        .Logo = If(Entry("Logo") Is Nothing, "", Entry("Logo").ToString),
                        .Total = TimeSpan.FromSeconds(PlayTimeEntryTotal(Entry)),
                        .LaunchCount = PlayTimeGetInt(Entry("LaunchCount"), 0),
                        .IsGtnh = PlayTimeGetBool(Entry("IsGtnh"), False),
                        .FirstLaunch = PlayTimeParseTime(If(Entry("FirstLaunchTime") Is Nothing, "", Entry("FirstLaunchTime").ToString)),
                        .LastLaunch = PlayTimeParseTime(If(Entry("LastLaunchTime") Is Nothing, "", Entry("LastLaunchTime").ToString)),
                        .Last = TimeSpan.FromSeconds(PlayTimeGetDouble(Entry("LastSeconds"), 0))
                    }
                    If String.IsNullOrEmpty(Item.Name) Then
                        Item.Name = If(String.IsNullOrEmpty(Item.VersionPath), Pair.Key, PathUtils.GetLastPart(Item.VersionPath))
                    End If
                    Item.Deleted = String.IsNullOrEmpty(Item.VersionPath) OrElse Not DirectoryUtils.Exists(Item.VersionPath)
                    Result.Add(Item)
                Next
            End SyncLock
        Catch ex As Exception
            Logger.Warn(ex, "读取游玩时长列表失败")
        End Try
        '叠加正在进行的会话
        SyncLock RunningLock
            For Each Session In Sessions.Values
                Dim Item As PlayTimeEntry = Nothing
                For Each One As PlayTimeEntry In Result
                    If PathUtils.IsSame(One.VersionPath, Session.VersionPath) Then Item = One : Exit For
                Next
                If Item Is Nothing Then
                    Item = New PlayTimeEntry With {
                        .VersionPath = Session.VersionPath,
                        .Name = PathUtils.GetLastPart(Session.VersionPath),
                        .Deleted = Not DirectoryUtils.Exists(Session.VersionPath)
                    }
                    Result.Add(Item)
                End If
                Item.HasRunning = True
                Item.Running += Date.Now - Session.StartTime
            Next
        End SyncLock
        Return Result
    End Function

    ''' <summary>
    ''' 合并所有 GTNH 类型的版本：总时长含当前进行中的会话，启动时间为各版本中最早 / 最晚的一次。
    ''' </summary>
    Public Function PlayTimeSummarizeGtnh(Entries As IEnumerable(Of PlayTimeEntry)) As PlayTimeGtnhSummary
        Dim Summary As New PlayTimeGtnhSummary
        If Entries Is Nothing Then Return Summary
        For Each Entry As PlayTimeEntry In Entries
            If Entry Is Nothing OrElse Not Entry.IsGtnh Then Continue For
            Summary.VersionCount += 1
            Summary.Total += Entry.TotalWithRunning
            Summary.LaunchCount += Entry.LaunchCount
            If Entry.FirstLaunch <> Date.MinValue AndAlso (Summary.FirstLaunch = Date.MinValue OrElse Entry.FirstLaunch < Summary.FirstLaunch) Then Summary.FirstLaunch = Entry.FirstLaunch
            If Entry.LastLaunch <> Date.MinValue AndAlso (Summary.LastLaunch = Date.MinValue OrElse Entry.LastLaunch > Summary.LastLaunch) Then Summary.LastLaunch = Entry.LastLaunch
        Next
        Return Summary
    End Function

    ''' <summary>
    ''' 只清空 GTNH 类型的时长记录，普通版本数据不受影响。
    ''' 正在游玩的 GTNH 会话不会中断，会按当前仍运行的会话重新建立记录，退出后照常结算。
    ''' </summary>
    Public Function PlayTimeClearGtnh() As Integer
        PlayTimeResolveLegacyGtnhTypes()
        '先记录仍存活的 GTNH 会话；分类与单版本删除重建时保持一致，按当前安装标记识别。
        Dim RunningPaths As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)
        Dim RunningStarts As New Dictionary(Of String, List(Of Date))(StringComparer.OrdinalIgnoreCase)
        SyncLock RunningLock
            For Each Session In Sessions.Values
                If Not IsGtnhRuntimeAtPath(Session.VersionPath) Then Continue For
                Dim Key As String = PlayTimeKey(Session.VersionPath)
                If Not RunningStarts.ContainsKey(Key) Then
                    RunningPaths(Key) = Session.VersionPath
                    RunningStarts(Key) = New List(Of Date)
                End If
                RunningStarts(Key).Add(Session.StartTime)
            Next
        End SyncLock
        Try
            SyncLock StatsLock
                Dim Stats As JObject = PlayTimeLoadStats()
                Dim Versions As JObject = CType(Stats("Versions"), JObject)
                Dim RemovedKeys As New List(Of String)
                Dim RemovedEntries As New Dictionary(Of String, JObject)
                For Each Pair As KeyValuePair(Of String, JToken) In Versions
                    Dim Entry As JObject = TryCast(Pair.Value, JObject)
                    If Entry Is Nothing OrElse Not PlayTimeGetBool(Entry("IsGtnh"), False) Then Continue For
                    RemovedKeys.Add(Pair.Key)
                    RemovedEntries(Pair.Key) = Entry
                Next
                For Each Key As String In RemovedKeys
                    Versions.Remove(Key)
                Next
                '当前正在玩的 GTNH 不算历史数据：只保留这些实际启动的会话，下一局仍正常计时。
                For Each Pair As KeyValuePair(Of String, List(Of Date)) In RunningStarts
                    Dim Key As String = Pair.Key
                    Dim OldEntry As JObject = Nothing
                    RemovedEntries.TryGetValue(Key, OldEntry)
                    Dim OldInVersions As JObject = TryCast(Versions(Key), JObject)
                    If OldInVersions IsNot Nothing Then OldEntry = OldInVersions
                    Dim VersionPath As String = If(OldEntry IsNot Nothing AndAlso OldEntry("Path") IsNot Nothing, OldEntry("Path").ToString, RunningPaths(Key))
                    Dim EntryName As String = If(OldEntry IsNot Nothing AndAlso OldEntry("Name") IsNot Nothing, OldEntry("Name").ToString, PathUtils.GetLastPart(VersionPath))
                    Dim EntryLogo As String = If(OldEntry IsNot Nothing AndAlso OldEntry("Logo") IsNot Nothing, OldEntry("Logo").ToString, "")
                    Dim FirstRunning As Date = Pair.Value.Min()
                    Dim LastRunning As Date = Pair.Value.Max()
                    Versions(Key) = New JObject From {
                        {"Name", EntryName},
                        {"Logo", EntryLogo},
                        {"Path", VersionPath},
                        {"Days", New JObject()},
                        {"LaunchCount", Pair.Value.Count},
                        {"LastSeconds", 0},
                        {"LastEndTime", ""},
                        {"IsGtnh", True},
                        {"FirstLaunchTime", PlayTimeToTimeString(FirstRunning)},
                        {"LastLaunchTime", PlayTimeToTimeString(LastRunning)}
                    }
                Next
                If RemovedKeys.Count > 0 OrElse RunningStarts.Count > 0 Then PlayTimeSaveStats(Stats)
                Return RemovedKeys.Count
            End SyncLock
        Catch ex As Exception
            Logger.Warn(ex, "清空 GTNH 游玩时长失败")
            Return 0
        End Try
    End Function

    ''' <summary>
    ''' 删除某个版本的游玩时长记录。只是清理统计信息，不影响版本本身。
    ''' 若该版本正在游玩，删除后会立即按当前这一局重新建立记录，退出时照常结算。
    ''' </summary>
    Public Sub PlayTimeDelete(VersionPath As String)
        Dim RunningCount As Integer = 0
        Dim FirstRunning As Date = Date.MinValue
        Dim LastRunning As Date = Date.MinValue
        SyncLock RunningLock
            For Each Session In Sessions.Values
                If Not PathUtils.IsSame(Session.VersionPath, VersionPath) Then Continue For
                RunningCount += 1
                If FirstRunning = Date.MinValue OrElse Session.StartTime < FirstRunning Then FirstRunning = Session.StartTime
                If LastRunning = Date.MinValue OrElse Session.StartTime > LastRunning Then LastRunning = Session.StartTime
            Next
        End SyncLock
        SyncLock StatsLock
            Dim Stats As JObject = PlayTimeLoadStats()
            Dim Versions As JObject = CType(Stats("Versions"), JObject)
            Dim Key As String = PlayTimeKey(VersionPath)
            Dim OldEntry As JObject = TryCast(Versions(Key), JObject)
            Dim EntryName As String = If(OldEntry IsNot Nothing AndAlso OldEntry("Name") IsNot Nothing,
                                         OldEntry("Name").ToString, PathUtils.GetLastPart(VersionPath))
            Dim EntryLogo As String = If(OldEntry IsNot Nothing AndAlso OldEntry("Logo") IsNot Nothing,
                                         OldEntry("Logo").ToString, "")
            Dim EntryIsGtnh As Boolean? = Nothing
            If OldEntry IsNot Nothing AndAlso OldEntry("IsGtnh") IsNot Nothing Then
                Try
                    EntryIsGtnh = OldEntry("IsGtnh").Value(Of Boolean)()
                Catch
                    EntryIsGtnh = Nothing
                End Try
            End If
            Versions.Remove(Key)
            If RunningCount > 0 Then
                '正在游玩的版本：删除后立即按当前正在运行的会话重新建立统计信息，分类与本次启动时间随当前会话保留。
                Dim Fresh As New JObject From {
                    {"Name", EntryName},
                    {"Logo", EntryLogo},
                    {"Path", VersionPath},
                    {"Days", New JObject()},
                    {"LaunchCount", RunningCount},
                    {"LastSeconds", 0},
                    {"LastEndTime", ""}
                }
                If EntryIsGtnh.HasValue Then
                    Fresh("IsGtnh") = EntryIsGtnh.Value
                ElseIf IsGtnhRuntimeAtPath(VersionPath) Then
                    Fresh("IsGtnh") = True
                End If
                If FirstRunning <> Date.MinValue Then
                    Fresh("FirstLaunchTime") = PlayTimeToTimeString(FirstRunning)
                    Fresh("LastLaunchTime") = PlayTimeToTimeString(LastRunning)
                End If
                Versions(Key) = Fresh
            End If
            PlayTimeSaveStats(Stats)
        End SyncLock
    End Sub

    ''' <summary>
    ''' 格式化游玩时长，例如 “3 小时 24 分钟”“42 秒”。
    ''' </summary>
    Public Function PlayTimeFormat(Span As TimeSpan) As String
        If Span.TotalSeconds < 1 Then Return "0 秒"
        If Span.TotalHours >= 1 Then
            Return CInt(Math.Floor(Span.TotalHours)) & " 小时" & If(Span.Minutes > 0, " " & Span.Minutes & " 分钟", "")
        ElseIf Span.TotalMinutes >= 1 Then
            Return CInt(Math.Floor(Span.TotalMinutes)) & " 分钟" & If(Span.Seconds > 0 AndAlso Span.TotalMinutes < 10, " " & Span.Seconds & " 秒", "")
        Else
            Return CInt(Math.Floor(Span.TotalSeconds)) & " 秒"
        End If
    End Function

    Private Function PlayTimeGetDouble(Token As JToken, DefaultValue As Double) As Double
        If Token Is Nothing Then Return DefaultValue
        Try
            Return Token.Value(Of Double)()
        Catch
            Return DefaultValue
        End Try
    End Function

    Private Function PlayTimeGetBool(Token As JToken, DefaultValue As Boolean) As Boolean
        If Token Is Nothing Then Return DefaultValue
        Try
            Return Token.Value(Of Boolean)()
        Catch
            Return DefaultValue
        End Try
    End Function

    Private Function PlayTimeGetInt(Token As JToken, DefaultValue As Integer) As Integer
        If Token Is Nothing Then Return DefaultValue
        Try
            Return Token.Value(Of Integer)()
        Catch
            Return DefaultValue
        End Try
    End Function

    Private Function PlayTimeToTimeString(Time As Date) As String
        Return Time.ToString("o", Globalization.CultureInfo.InvariantCulture)
    End Function

    Private Function PlayTimeParseTime(Text As String) As Date
        Dim Result As Date
        If Date.TryParse(Text, Globalization.CultureInfo.InvariantCulture, Globalization.DateTimeStyles.RoundtripKind, Result) Then Return Result
        Return Date.MinValue
    End Function

#End Region

End Module
