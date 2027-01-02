''' <summary>
''' 版本游玩时长统计。
''' <para>
''' 每次启动都以实际启动的那个 Java 进程（PID）单独计时，因此同时打开多个版本也不会互相混淆。
''' 统计数据集中存放在 %AppData%\PCL\PlayTimeStats.json 中，这样版本被删除、启动器换目录后数据仍然保留。
''' 旧版本按版本文件夹存放的 PCL\PlayTime.json，以及旧版存放在启动器目录 PCL\ 下的统计文件，都会被自动迁移。
''' </para>
''' </summary>
Public Module ModPlayTime

    '心跳写入间隔（秒）。启动器被关闭、下次打开时进程已经结束时，用它最后一次记录的时间作为结束时间。
    Private Const HeartbeatSaveInterval As Integer = 30

    Private ReadOnly StatsLock As New Object
    Private ReadOnly RunningLock As New Object
    Private ReadOnly EntryCacheLock As New Object
    Private ReadOnly EntryCacheGate As New DstPlayTimeSnapshotGate
    Private CachedBaseEntries As New List(Of PlayTimeEntry)
    Private CachedBaseVersion As Long = -1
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
    Private ReadOnly CloudSyncLock As New Object
    Private ReadOnly CloudIOLock As New Object
    Private CloudSyncWorkerRunning As Boolean
    Private CloudSyncRequested As Boolean
    Private CloudForceRequested As Boolean
    Private ReadOnly CloudStateLock As New Object
    Private CloudSyncStateValue As PlayTimeCloudSyncState = PlayTimeCloudSyncState.Idle
    Private CloudSyncError As String = ""
    Private CloudLastSuccess As Date = Date.MinValue
    Private CloudLastAttempt As Date = Date.MinValue
    Private CloudProtectedRemoteSeconds As Long = 0
    Private CloudProtectedLocalSeconds As Long = 0
    Private CloudStateLoaded As Boolean = False
    Private CloudSyncTimer As Threading.Timer

    ''' <summary>游戏时长云同步状态。</summary>
    Public Enum PlayTimeCloudSyncState
        Idle = 0
        Syncing = 1
        Success = 2
        Failed = 3
        DataProtected = 4
    End Enum

    ''' <summary>供界面读取的游戏时长云同步状态快照。</summary>
    Public Class PlayTimeCloudStatus
        Public Property State As PlayTimeCloudSyncState
        Public Property LastSuccess As Date = Date.MinValue
        Public Property ErrorText As String = ""
        Public Property CloudTotalSeconds As Long
        Public Property LocalTotalSeconds As Long
    End Class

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
        ''' <summary>本地统计表里的键，用于生成稳定的云端匿名版本 ID。</summary>
        Public VersionKey As String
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
        Public LongestRunning As TimeSpan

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
            '总表暂时不可写时，也要保留会话并在进程退出时尝试结算。
            Dim Registered As Boolean = False
            Try
                PlayTimeRegisterLaunch(Session.VersionPath, Instance.Name, Instance.Logo, IsGtnh, Session.StartTime)
                Registered = True
            Catch ex As Exception
                Logger.Warn(ex, $"保存启动记录失败，继续统计本次游玩时长（PID {Session.Pid}）")
            End Try
            PlayTimeSaveRunning()
            '单独等待这个进程退出，避免和启动器自身的生命周期绑死
            RunInNewThread(Sub() PlayTimeMonitor(Session, GameProcess), "PlayTime Monitor " & Session.Pid, ThreadPriority.BelowNormal)
            PlayTimeEnsureHeartbeat()
            Logger.Info($"开始统计游玩时长：PID {Session.Pid}（{Instance.Name}）")
            If Registered AndAlso IsGtnh Then CheckPlayAchievements(Refresh:=True)
            If Registered Then PlayTimeRequestCloudSync()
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
            '只有实际监测到游戏退出才查任务书；启动时补结算历史会话不扫描存档。
            If PlayTimeAddSession(Session.VersionPath, Session.StartTime, EndTime) Then QueueGtnhQuestCheck()
            Logger.Info($"游玩时长已记录：PID {Session.Pid}（{PlayTimeFormat(EndTime - Session.StartTime)}）")
        Catch ex As Exception
            Logger.Warn(ex, $"保存游玩时长失败（{Session.VersionPath}）")
        End Try
        PlayTimeSaveRunning()
        PlayTimeRequestCloudSync()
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
        PlayTimeRestoreRunningSessions()
        CheckPlayAchievements(Refresh:=True)
        PlayTimeInitializeCloudScheduler()
    End Sub

    ''' <summary>接续或结算运行中会话；没有会话文件时直接返回，不影响同步调度初始化。</summary>
    Private Sub PlayTimeRestoreRunningSessions()
        Try
            Dim FilePath As String = PlayTimeRunningPath()
            If Not FileUtils.Exists(FilePath) Then Return
            Dim Arr As JArray = TryCast(DstPlayTimeMigration.ParseTimeJson(FileUtils.ReadAsString(FilePath)), JArray)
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
            Logger.Warn(ex, "接续尚未结算的游玩会话失败")
        End Try
    End Sub

    ''' <summary>冷启动也初始化唯一的周期检查器，并按持久化成功时间判断是否到期。</summary>
    Private Sub PlayTimeInitializeCloudScheduler()
        PlayTimeEnsureCloudStateLoaded()
        PlayTimeEnsureCloudSyncTimer()
        PlayTimeCloudSyncIfDue()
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
        Dim LastQuestCheck As Date = Date.UtcNow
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
            If CheckPlayAchievements() AndAlso (Date.UtcNow - LastQuestCheck).TotalMinutes >= 1 Then
                QueueGtnhQuestCheck(LastQuestCheck.AddSeconds(-5))
                LastQuestCheck = Date.UtcNow
            End If
        Loop
    End Sub

    '仅在启动、结算或恢复数据后刷新磁盘快照。心跳复用统计页的缓存。
    Private Function CheckPlayAchievements(Optional Refresh As Boolean = False) As Boolean
        Try
            If Refresh Then PlayTimeRefreshEntryCacheNow()
            Dim Snapshot As New DstAchievements.PlaySnapshot
            Dim RunningGtnh As Boolean = False
            For Each Entry In PlayTimeGetAllCached()
                Snapshot.AddVersion(Entry.IsGtnh, Entry.LaunchCount, Entry.TotalWithRunning.TotalSeconds,
                                    Entry.Last.TotalSeconds, Entry.LongestRunning.TotalSeconds)
                If Entry.IsGtnh AndAlso Entry.HasRunning Then RunningGtnh = True
            Next
            If Snapshot.Apply() Then RunInUi(Sub() FrmMy?.RefreshAchievements())
            Return RunningGtnh
        Catch ex As Exception
            Logger.Warn(ex, "检查游玩时长成就失败")
            Return False
        End Try
    End Function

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
    ''' <param name="ClearCloud">是否强制把空统计上传到云端（仅在同步开启且服务可用时生效）。</param>
    ''' </summary>
    Public Sub PlayTimeClearAll(Optional ClearCloud As Boolean = False)
        Try
            SyncLock StatsLock
                FileUtils.Delete(PlayTimeStatsPathGlobal())
                EntryCacheGate.Invalidate()
            End SyncLock
            Dim HasRunning As Boolean
            SyncLock RunningLock
                HasRunning = Sessions.Count > 0
                If Not HasRunning Then FileUtils.Delete(PlayTimeRunningPath())
            End SyncLock
            '还有会话在跑的话，保留运行中记录，避免启动器重启后丢掉这一局
            If HasRunning Then PlayTimeSaveRunning()
            Logger.Info("已清空全部游玩时长统计")
            If ClearCloud Then
                PlayTimeRequestCloudSync(Force:=True)
            Else
                PlayTimeRequestCloudSync()
            End If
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
        Return DstPlayTimeMigration.LoadStats(PlayTimeStatsPathGlobal())
    End Function

    Private Sub PlayTimeSaveStats(Stats As JObject)
        DstPlayTimeMigration.SaveStats(PlayTimeStatsPathGlobal(), Stats)
        EntryCacheGate.Invalidate()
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
        ' 云端只给累计值时，可确认的每日明细单独保存，差值放在这里，绝不伪造日期。
        Total += PlayTimeGetDouble(Entry("AdjustmentSeconds"), 0)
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

    Private Function PlayTimeLegacyStatsPath(VersionPath As String) As String
        Return DstPlayTimeMigration.GetLegacyPath(VersionPath)
    End Function

    ''' <summary>
    ''' 取得某个版本的记录，没有则新建；必要时把旧版按版本存放的记录读进总表。
    ''' 本函数不会删除旧文件，只有总表成功落盘并回读确认后才允许清理。
    ''' </summary>
    Private Function PlayTimeEnsureEntry(Stats As JObject, VersionPath As String, ByRef LegacyPath As String) As JObject
        LegacyPath = ""
        Dim Versions As JObject = CType(Stats("Versions"), JObject)
        Dim Key As String = PlayTimeKey(VersionPath)
        Dim Entry As JObject = TryCast(Versions(Key), JObject)
        If Entry IsNot Nothing Then
            If PlayTimeGetBool(Entry("LegacyMigrated"), False) Then
                Dim Candidate As String = PlayTimeLegacyStatsPath(VersionPath)
                If Candidate <> "" AndAlso FileUtils.Exists(Candidate) Then LegacyPath = Candidate
            End If
            Return Entry
        End If
        Dim ImportedPath As String = ""
        Entry = PlayTimeImportLegacy(VersionPath, ImportedPath)
        If Entry IsNot Nothing Then
            LegacyPath = ImportedPath
        Else
            Entry = New JObject()
        End If
        If Entry("Name") Is Nothing Then Entry("Name") = PathUtils.GetLastPart(VersionPath)
        Entry("Path") = VersionPath
        Versions(Key) = Entry
        Return Entry
    End Function

    ''' <summary>
    ''' 从旧版版本文件夹中的 PCL\PlayTime.json 读取统计，不产生任何删除副作用。
    ''' 文件存在但读取/解析失败时抛出异常，绝不能把损坏旧记录当成“没有旧数据”。
    ''' </summary>
    Private Function PlayTimeImportLegacy(VersionPath As String, ByRef LegacyPath As String) As JObject
        Return DstPlayTimeMigration.ReadLegacyEntry(VersionPath, LegacyPath)
    End Function

    ''' <summary>总表已原子保存并验证包含迁移记录后，才允许删除对应旧文件。</summary>
    Private Function PlayTimeDeleteMigratedLegacy(LegacyPath As String, VersionKey As String) As Boolean
        If String.IsNullOrWhiteSpace(LegacyPath) OrElse Not FileUtils.Exists(LegacyPath) Then Return True
        If DstPlayTimeMigration.DeleteLegacyIfCommitted(LegacyPath, PlayTimeStatsPathGlobal(), VersionKey) Then
            Logger.Info($"已清理已经提交到总表的旧游玩时长记录：{LegacyPath}")
            Return True
        End If
        Logger.Warn($"清理旧游玩时长记录失败，已保留旧文件：{LegacyPath}")
        Return False
    End Function

    ''' <summary>
    ''' 扫描当前 Minecraft 文件夹下的所有版本，把旧版的按版本统计迁移到总表。
    ''' 先提交并回读确认总表，再清理旧文件；任一版本读取失败时不标记迁移完成。
    ''' </summary>
    Public Sub PlayTimeImportAllLegacy()
        If LegacyMigrationDone Then Return
        Try
            If String.IsNullOrEmpty(McFolderSelected) Then Return
            Dim VersionsFolder As String = McFolderSelected & "versions\"
            If Not DirectoryUtils.Exists(VersionsFolder) Then Return
            Dim Changed As Boolean = False
            Dim HadFailure As Boolean = False
            SyncLock StatsLock
                Dim Stats As JObject = PlayTimeLoadStats()
                Dim Versions As JObject = CType(Stats("Versions"), JObject)
                Dim PendingCleanup As New List(Of KeyValuePair(Of String, String))
                For Each Dir As String In Directory.GetDirectories(PathUtils.ForApi(VersionsFolder))
                    Dim VersionPath As String = PathUtils.AddSlashSuffix(PathUtils.RemoveExtendedPrefix(Dir))
                    Dim Key As String = PlayTimeKey(VersionPath)
                    Try
                        Dim LegacyPath As String = ""
                        If DstPlayTimeMigration.MergeLegacyVersion(Stats, VersionPath, Key,
                                                                    PathUtils.GetLastPart(VersionPath), LegacyPath) Then
                            Changed = True
                        End If
                        If LegacyPath <> "" Then
                            PendingCleanup.Add(New KeyValuePair(Of String, String)(Key, LegacyPath))
                        End If
                    Catch ex As Exception
                        HadFailure = True
                        Logger.Warn(ex, $"读取旧游玩时长记录失败，保留旧文件：{VersionPath}")
                    End Try
                Next
                ' 必须先成功写入并回读总表，后面的清理才安全。
                If Changed Then PlayTimeSaveStats(Stats)
                For Each Pair In PendingCleanup
                    If Not PlayTimeDeleteMigratedLegacy(Pair.Value, Pair.Key) Then HadFailure = True
                Next
            End SyncLock
            If Changed Then PlayTimeRequestCloudSync()
            If Not HadFailure Then LegacyMigrationDone = True
        Catch ex As Exception
            Logger.Warn(ex, "扫描旧游玩时长记录失败，已保留全部旧文件")
        End Try
    End Sub

    ''' <summary>
    ''' 让本地时长记录的 IsGtnh 跟随当前已安装版本的 GTNH 标记。
    ''' 新增或移除标记后都会纠正旧记录；版本已删除或路径缺失时沿用最后记录的类型。
    ''' </summary>
    Public Sub PlayTimeResolveLegacyGtnhTypes()
        Dim Changed As Boolean = False
        Try
            SyncLock StatsLock
                Dim Stats As JObject = PlayTimeLoadStats()
                For Each Pair As KeyValuePair(Of String, JToken) In CType(Stats("Versions"), JObject)
                    Dim Entry As JObject = TryCast(Pair.Value, JObject)
                    If Entry Is Nothing Then Continue For
                    Dim VersionPath As String = If(Entry("Path") Is Nothing, "", Entry("Path").ToString)
                    If String.IsNullOrEmpty(VersionPath) OrElse Not DirectoryUtils.Exists(VersionPath) Then Continue For
                    Dim MarkerNow As Boolean = IsGtnhRuntimeAtPath(VersionPath)
                    Dim WasGtnh As Boolean = PlayTimeGetBool(Entry("IsGtnh"), False)
                    If WasGtnh <> MarkerNow Then
                        Entry("IsGtnh") = MarkerNow
                        Changed = True
                    End If
                Next
                If Changed Then PlayTimeSaveStats(Stats)
            End SyncLock
            If Changed Then PlayTimeRequestCloudSync()
        Catch ex As Exception
        Logger.Warn(ex, "同步游玩时长记录的 GTNH 类型失败")
        End Try
    End Sub

    ''' <summary>
    ''' 打开游戏时就把启动次数加一，并保存版本类型与首次、最近一次启动时间。
    ''' </summary>
    Private Sub PlayTimeRegisterLaunch(VersionPath As String, Name As String, Logo As String, IsGtnh As Boolean, StartTime As Date)
        If StartTime = Date.MinValue Then StartTime = Date.Now
        SyncLock StatsLock
            Dim Stats As JObject = PlayTimeLoadStats()
            Dim LegacyPath As String = ""
            Dim Entry As JObject = PlayTimeEnsureEntry(Stats, VersionPath, LegacyPath)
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
            If LegacyPath <> "" AndAlso Not PlayTimeDeleteMigratedLegacy(LegacyPath, PlayTimeKey(VersionPath)) Then
                LegacyMigrationDone = False
            End If
        End SyncLock
    End Sub

    ''' <summary>结算一次游玩，返回该版本是否为 GTNH。</summary>
    Private Function PlayTimeAddSession(VersionPath As String, StartTime As Date, EndTime As Date) As Boolean
        Dim Seconds As Double = Math.Max(0, (EndTime - StartTime).TotalSeconds)
        Dim IsGtnh As Boolean
        SyncLock StatsLock
            Dim Stats As JObject = PlayTimeLoadStats()
            Dim LegacyPath As String = ""
            Dim Entry As JObject = PlayTimeEnsureEntry(Stats, VersionPath, LegacyPath)
            PlayTimeAddToDays(Entry, StartTime, EndTime)
            IsGtnh = PlayTimeGetBool(Entry("IsGtnh"), False)
            Entry("LastSeconds") = CLng(Math.Round(Seconds))
            Entry("LastEndTime") = PlayTimeToTimeString(EndTime)
            PlayTimeSaveStats(Stats)
            If LegacyPath <> "" AndAlso Not PlayTimeDeleteMigratedLegacy(LegacyPath, PlayTimeKey(VersionPath)) Then
                LegacyMigrationDone = False
            End If
        End SyncLock
        CheckPlayAchievements(Refresh:=True)
        Return IsGtnh
    End Function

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
        Return PlayTimeApplyRunning(PlayTimeReadEntriesFromDisk())
    End Function

    ''' <summary>统计页每秒刷新使用内存快照；磁盘总表只在数据变更后由后台重读。</summary>
    Public Function PlayTimeGetAllCached(Optional TriggerBackgroundRefresh As Boolean = True) As List(Of PlayTimeEntry)
        If TriggerBackgroundRefresh Then PlayTimeRequestEntryCacheRefresh()
        Dim Base As New List(Of PlayTimeEntry)
        SyncLock EntryCacheLock
            For Each Entry In CachedBaseEntries
                Base.Add(ClonePlayTimeEntry(Entry))
            Next
        End SyncLock
        Return PlayTimeApplyRunning(Base)
    End Function

    ''' <summary>页面重建时同步刷新一次缓存，之后每秒 Tick 不再解析总表。</summary>
    Public Sub PlayTimeRefreshEntryCacheNow()
        Dim VersionToCache As Long = EntryCacheGate.Version
        Dim Loaded As List(Of PlayTimeEntry) = PlayTimeReadEntriesFromDisk()
        SyncLock EntryCacheLock
            If VersionToCache >= CachedBaseVersion Then
                CachedBaseEntries = Loaded
                CachedBaseVersion = VersionToCache
            End If
        End SyncLock
        EntryCacheGate.MarkFresh(VersionToCache)
    End Sub

    Private Sub PlayTimeRequestEntryCacheRefresh()
        Dim VersionToLoad As Long = 0
        If Not EntryCacheGate.TryBeginRefresh(VersionToLoad) Then Return
        RunInThread(
        Sub()
            Try
                Dim Loaded As List(Of PlayTimeEntry) = PlayTimeReadEntriesFromDisk()
                SyncLock EntryCacheLock
                    If VersionToLoad >= CachedBaseVersion Then
                        CachedBaseEntries = Loaded
                        CachedBaseVersion = VersionToLoad
                    End If
                End SyncLock
            Catch ex As Exception
                Logger.Warn(ex, "后台刷新游玩时长缓存失败")
            Finally
                EntryCacheGate.EndRefresh(VersionToLoad)
            End Try
        End Sub)
    End Sub

    Private Function PlayTimeReadEntriesFromDisk() As List(Of PlayTimeEntry)
        Dim Result As New List(Of PlayTimeEntry)
        Try
            SyncLock StatsLock
                Dim Stats As JObject = PlayTimeLoadStats()
                For Each Pair As KeyValuePair(Of String, JToken) In CType(Stats("Versions"), JObject)
                    Dim Entry As JObject = TryCast(Pair.Value, JObject)
                    If Entry Is Nothing Then Continue For
                    Dim Item As New PlayTimeEntry With {
                        .VersionPath = If(Entry("Path") Is Nothing, "", Entry("Path").ToString),
                        .VersionKey = Pair.Key,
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
        Return Result
    End Function

    Private Function PlayTimeApplyRunning(Result As List(Of PlayTimeEntry)) As List(Of PlayTimeEntry)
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
                        .VersionKey = PlayTimeKey(Session.VersionPath),
                        .Name = PathUtils.GetLastPart(Session.VersionPath),
                        .Deleted = Not DirectoryUtils.Exists(Session.VersionPath)
                    }
                    Result.Add(Item)
                End If
                Item.HasRunning = True
                Dim Elapsed = Date.Now - Session.StartTime
                Item.Running += Elapsed
                If Elapsed > Item.LongestRunning Then Item.LongestRunning = Elapsed
            Next
        End SyncLock
        Return Result
    End Function

    Private Function ClonePlayTimeEntry(Source As PlayTimeEntry) As PlayTimeEntry
        Return New PlayTimeEntry With {
            .VersionPath = Source.VersionPath,
            .VersionKey = Source.VersionKey,
            .Name = Source.Name,
            .Logo = Source.Logo,
            .Total = Source.Total,
            .LaunchCount = Source.LaunchCount,
            .IsGtnh = Source.IsGtnh,
            .FirstLaunch = Source.FirstLaunch,
            .LastLaunch = Source.LastLaunch,
            .Last = Source.Last,
            .LastEnd = Source.LastEnd,
            .Deleted = Source.Deleted,
            .HasRunning = Source.HasRunning,
            .Running = Source.Running
        }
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
        Dim RemovedCount As Integer = 0
        Dim Changed As Boolean = False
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
                RemovedCount = RemovedKeys.Count
                Changed = RemovedCount > 0 OrElse RunningStarts.Count > 0
                If Changed Then PlayTimeSaveStats(Stats)
            End SyncLock
            If Changed Then PlayTimeRequestCloudSync()
            Return RemovedCount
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
        PlayTimeDeleteCore(PlayTimeKey(VersionPath), VersionPath)
    End Sub

    ''' <summary>按总表稳定键删除统计；没有本地路径的云端版本也必须能正确删除。</summary>
    Public Sub PlayTimeDeleteByKey(VersionKey As String, Optional VersionPath As String = "")
        PlayTimeDeleteCore(If(VersionKey, "").Trim(), If(VersionPath, ""))
    End Sub

    Private Sub PlayTimeDeleteCore(Key As String, VersionPath As String)
        If String.IsNullOrEmpty(Key) Then Return
        Dim RunningCount As Integer = 0
        Dim FirstRunning As Date = Date.MinValue
        Dim LastRunning As Date = Date.MinValue
        If Not String.IsNullOrEmpty(VersionPath) Then
            SyncLock RunningLock
                For Each Session In Sessions.Values
                    If Not PathUtils.IsSame(Session.VersionPath, VersionPath) Then Continue For
                    RunningCount += 1
                    If FirstRunning = Date.MinValue OrElse Session.StartTime < FirstRunning Then FirstRunning = Session.StartTime
                    If LastRunning = Date.MinValue OrElse Session.StartTime > LastRunning Then LastRunning = Session.StartTime
                Next
            End SyncLock
        End If
        Try
            SyncLock StatsLock
                Dim Stats As JObject = PlayTimeLoadStats()
                Dim Versions As JObject = CType(Stats("Versions"), JObject)
                Dim OldEntry As JObject = TryCast(Versions(Key), JObject)
                Dim EntryName As String = If(OldEntry IsNot Nothing AndAlso OldEntry("Name") IsNot Nothing,
                                             OldEntry("Name").ToString,
                                             If(VersionPath <> "", PathUtils.GetLastPart(VersionPath), Key))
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
            PlayTimeRequestCloudSync()
        Catch ex As Exception
            Logger.Warn(ex, $"删除版本游玩时长失败（{VersionPath}），原统计文件保持不变")
        End Try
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

#Region "云端同步"

    ''' <summary>是否开启游戏时长云同步。</summary>
    Public Property PlayTimeCloudSyncEnabled As Boolean
        Get
            Return Settings.Get(Of Boolean)("DstPlayTimeCloud")
        End Get
        Set(value As Boolean)
            Settings.Set("DstPlayTimeCloud", value)
        End Set
    End Property

    ''' <summary>读取当前同步状态快照，供“我的-统计”和设置页显示。</summary>
    Public Function GetPlayTimeCloudStatus() As PlayTimeCloudStatus
        PlayTimeEnsureCloudStateLoaded()
        SyncLock CloudStateLock
            Return New PlayTimeCloudStatus With {
                .State = CloudSyncStateValue,
                .LastSuccess = CloudLastSuccess,
                .ErrorText = CloudSyncError,
                .CloudTotalSeconds = CloudProtectedRemoteSeconds,
                .LocalTotalSeconds = CloudProtectedLocalSeconds
            }
        End SyncLock
    End Function

    Private Sub PlayTimeEnsureCloudStateLoaded()
        If CloudStateLoaded Then Return
        SyncLock CloudStateLock
            If CloudStateLoaded Then Return
            CloudStateLoaded = True
            Dim Context As DstBotCallContext = DstBot.CaptureCallContext()
            Dim ContextKey As String = ""
            If DstIdentityCore.AccountBoundToService(Context) Then
                ContextKey = Context.ServiceId & ":" & Context.AccountId
            End If
            Try
                Dim SavedTicks As Long = Settings.Get(Of Long)("DstPlayTimeCloudLastSuccess")
                Dim SavedContext As String = Settings.Get(Of String)("DstPlayTimeCloudLastContext").Trim()
                If SavedTicks > 0 AndAlso ContextKey <> "" AndAlso SavedContext = ContextKey Then
                    CloudLastSuccess = New Date(SavedTicks)
                Else
                    CloudLastSuccess = Date.MinValue
                End If
                CloudLastAttempt = Date.MinValue
            Catch ex As Exception
            End Try
        End SyncLock
    End Sub

    ''' <summary>服务或账号身份切换时立即丢弃旧账号的同步状态与待执行请求。</summary>
    Public Sub PlayTimeOnBotIdentityChanged()
        SyncLock CloudSyncLock
            CloudSyncRequested = False
            CloudForceRequested = False
        End SyncLock
        SyncLock CloudStateLock
            CloudSyncStateValue = PlayTimeCloudSyncState.Idle
            CloudSyncError = ""
            CloudLastSuccess = Date.MinValue
            CloudLastAttempt = Date.MinValue
            CloudProtectedRemoteSeconds = 0
            CloudProtectedLocalSeconds = 0
            CloudStateLoaded = False
        End SyncLock
    End Sub

    Private Function PlayTimeCloudAvailable() As Boolean
        Return DstIdentityCore.CanUseCloud(PlayTimeCloudSyncEnabled, DstBot.HasService, DstBot.IsOffline,
                                           DstBot.CaptureCallContext())
    End Function

    ''' <summary>
    ''' 请求把当前游戏时长统计上传到个人云变量 mcPlayTime。
    ''' 普通同步受数据保护约束；Force 用于手动“上传”按钮或清空后的强制覆盖。
    ''' </summary>
    Public Sub PlayTimeRequestCloudSync(Optional Force As Boolean = False)
        Try
            PlayTimeEnsureCloudStateLoaded()
            If Not PlayTimeCloudSyncEnabled OrElse Not PlayTimeCloudAvailable() Then Return
            SyncLock CloudSyncLock
                CloudSyncRequested = True
                If Force Then CloudForceRequested = True
                If CloudSyncWorkerRunning Then Return
                CloudSyncWorkerRunning = True
            End SyncLock
            RunInNewThread(AddressOf PlayTimeCloudSyncLoop, "PlayTime Cloud Sync", ThreadPriority.BelowNormal)
        Catch ex As Exception
            SyncLock CloudSyncLock
                CloudSyncWorkerRunning = False
                CloudSyncRequested = False
                CloudForceRequested = False
            End SyncLock
            Logger.Warn(ex, "启动游戏时长云同步失败")
        End Try
    End Sub

    ''' <summary>距离上次尝试超过 10 分钟时自动触发一次普通同步（仍受数据保护约束）。</summary>
    Public Sub PlayTimeCloudSyncIfDue()
        Try
            PlayTimeEnsureCloudStateLoaded()
            Dim Enabled As Boolean = PlayTimeCloudSyncEnabled
            Dim Available As Boolean = PlayTimeCloudAvailable()
            Dim WorkerRunning As Boolean
            Dim Queued As Boolean
            SyncLock CloudSyncLock
                WorkerRunning = CloudSyncWorkerRunning
                Queued = CloudSyncRequested
            End SyncLock
            Dim LastAttempt As Date = Date.MinValue
            Dim LastSuccess As Date = Date.MinValue
            SyncLock CloudStateLock
                LastAttempt = CloudLastAttempt
                LastSuccess = CloudLastSuccess
            End SyncLock
            If DstPlayTimeSyncScheduler.IsAutomaticSyncDue(
                Date.UtcNow, LastSuccess, LastAttempt, Enabled, Available, WorkerRunning, Queued) Then
                PlayTimeRequestCloudSync()
            End If
        Catch ex As Exception
            Logger.Warn(ex, "检查游戏时长定时云同步失败")
        End Try
    End Sub

    Private Sub PlayTimeEnsureCloudSyncTimer()
        SyncLock CloudSyncLock
            If CloudSyncTimer Is Nothing Then
                CloudSyncTimer = New Threading.Timer(AddressOf PlayTimeCloudTimerTick, Nothing, 60000, 60000)
            End If
        End SyncLock
    End Sub

    Private Sub PlayTimeCloudTimerTick(State As Object)
        PlayTimeCloudSyncIfDue()
    End Sub

    ''' <summary>
    ''' 串行上传循环：发送期间产生的新请求会被合并，
    ''' 等当前请求结束再基于最新本地数据重传，避免旧快照覆盖新快照。
    ''' </summary>
    Private Sub PlayTimeCloudSyncLoop()
        Do
            Dim Force As Boolean
            SyncLock CloudSyncLock
                If Not CloudSyncRequested Then
                    CloudSyncWorkerRunning = False
                    Return
                End If
                CloudSyncRequested = False
                Force = CloudForceRequested
                CloudForceRequested = False
            End SyncLock
            Try
                PlayTimeCloudSyncOnce(Force)
            Catch ex As Exception
                PlayTimeSetCloudFailed(DstBot.FriendlyError(ex.Message))
                Logger.Warn(ex, "同步游戏时长统计到云端失败")
            End Try
        Loop
    End Sub

    Private Sub PlayTimeCloudSyncOnce(Force As Boolean)
        If Not PlayTimeCloudSyncEnabled OrElse Not PlayTimeCloudAvailable() Then Return
        SyncLock CloudIOLock
            PlayTimeCloudSyncOnceLocked(Force)
        End SyncLock
    End Sub

    Private Sub PlayTimeCloudSyncOnceLocked(Force As Boolean)
        Dim Context As DstBotCallContext = DstBot.CaptureCallContext()
        If Not DstIdentityCore.AccountBoundToService(Context) OrElse Not DstBot.IsCallContextCurrent(Context) Then Return
        If Not PlayTimeStatsReadable() Then
            PlayTimeSetCloudFailed("本地统计无法解析")
            Logger.Warn("本地游戏时长统计无法解析，已跳过云端同步以避免覆盖云端数据")
            Return
        End If
        Dim Snapshot As JObject = PlayTimeCloudSnapshot()
        Dim LocalTotal As Long = Snapshot("totalSeconds").Value(Of Long)()
        PlayTimeSetCloudSyncing(LocalTotal)
        If Not Force Then
            Dim RemoteJson As String
            Try
                RemoteJson = DstBot.CloudReadInContext(Context, ModPlayTimeCloud.CloudVariableKey)
            Catch ex As Exception
                If Not DstBot.IsCallContextCurrent(Context) Then Return
                Dim ReadErr As String = DstBot.FriendlyError(ex.Message)
                PlayTimeSetCloudFailed(ReadErr)
                Logger.Warn("读取云端游戏时长数据失败：" & DstBot.SafeText(ReadErr))
                Return
            End Try
            If Not String.IsNullOrWhiteSpace(RemoteJson) Then
                Dim RemoteTotal As Long
                If Not ModPlayTimeCloud.TryReadTotalSeconds(RemoteJson, RemoteTotal) Then
                    PlayTimeSetCloudFailed("云端数据格式异常")
                    Logger.Warn("云端游戏时长数据格式异常，已停止自动上传")
                    Return
                End If
                If ModPlayTimeCloud.IsCloudSignificantlyHigher(RemoteTotal, LocalTotal) Then
                    PlayTimeSetCloudProtected(RemoteTotal, LocalTotal)
                    Logger.Info($"云端游戏时长高于本地，已触发数据保护（云端 {RemoteTotal} 秒，本地 {LocalTotal} 秒）")
                    Return
                End If
            End If
        End If
        If Not DstBot.IsCallContextCurrent(Context) OrElse Not DstIdentityCore.AccountBoundToService(Context) Then Return
        Dim Err As String = DstBot.CloudWriteInContext(Context, ModPlayTimeCloud.CloudVariableKey, Snapshot.ToString(Formatting.None))
        If Err IsNot Nothing Then
            If Not DstBot.IsCallContextCurrent(Context) Then Return
            Dim WriteErr As String = DstBot.FriendlyError(Err)
            PlayTimeSetCloudFailed(WriteErr)
            Logger.Warn("同步游戏时长统计到云端失败：" & DstBot.SafeText(WriteErr))
            Return
        End If
        PlayTimeSetCloudSuccess(Date.Now)
        Logger.Info($"已同步游戏时长统计到云端：{Snapshot("versionCount")} 个版本，共 {LocalTotal} 秒")
    End Sub

    Private Sub PlayTimeSetCloudSyncing(LocalTotal As Long)
        SyncLock CloudStateLock
            CloudSyncStateValue = PlayTimeCloudSyncState.Syncing
            CloudSyncError = ""
            CloudProtectedRemoteSeconds = 0
            CloudProtectedLocalSeconds = LocalTotal
            CloudLastAttempt = Date.UtcNow
        End SyncLock
    End Sub

    Private Sub PlayTimeSetCloudFailed(Reason As String)
        SyncLock CloudStateLock
            CloudSyncStateValue = PlayTimeCloudSyncState.Failed
            CloudSyncError = If(String.IsNullOrWhiteSpace(Reason), "未知错误", Reason)
            CloudProtectedRemoteSeconds = 0
            CloudLastAttempt = Date.UtcNow
        End SyncLock
    End Sub

    Private Sub PlayTimeSetCloudProtected(RemoteTotal As Long, LocalTotal As Long)
        SyncLock CloudStateLock
            CloudSyncStateValue = PlayTimeCloudSyncState.DataProtected
            CloudSyncError = ""
            CloudProtectedRemoteSeconds = RemoteTotal
            CloudProtectedLocalSeconds = LocalTotal
            CloudLastAttempt = Date.UtcNow
        End SyncLock
    End Sub

    Private Sub PlayTimeSetCloudSuccess(LocalTime As Date)
        PlayTimeEnsureCloudStateLoaded()
        Dim Context As DstBotCallContext = DstBot.CaptureCallContext()
        Dim ContextKey As String = ""
        If DstIdentityCore.AccountBoundToService(Context) Then
            ContextKey = Context.ServiceId & ":" & Context.AccountId
        End If
        SyncLock CloudStateLock
            CloudSyncStateValue = PlayTimeCloudSyncState.Success
            CloudSyncError = ""
            CloudLastSuccess = LocalTime
            CloudLastAttempt = Date.UtcNow
            CloudProtectedRemoteSeconds = 0
            CloudProtectedLocalSeconds = 0
        End SyncLock
        Try
            Settings.Set("DstPlayTimeCloudLastContext", ContextKey)
            Settings.Set("DstPlayTimeCloudLastSuccess", LocalTime.Ticks)
        Catch ex As Exception
            Logger.Warn(ex, "保存游戏时长最近同步时间失败")
        End Try
    End Sub

    ''' <summary>
    ''' 从云端读取 mcPlayTime 并用它覆盖本地游戏时长统计。必须在工作线程调用。
    ''' 成功返回 Nothing，失败返回可直接显示的错误文本。
    ''' </summary>
    Public Function PlayTimePullFromCloud() As String
        If Not DstBot.HasService OrElse Not DstBot.IsQqBound Then Return "需要先连接服务器并绑定 QQ"
        If DstBot.IsOffline Then Return "当前处于常规模式，请先退出常规模式"
        Dim Precheck As String = DstPlayTimeCloudRestore.ValidateRestoreAllowed(
            PlayTimeHasRunningSession(), PlayTimeStatsReadable())
        If Precheck <> "" Then Return Precheck
        Dim Context As DstBotCallContext = DstBot.CaptureCallContext()
        If Not DstIdentityCore.AccountBoundToService(Context) OrElse Not DstBot.IsCallContextCurrent(Context) Then
            Return "当前服务的绑定身份已失效，请重新绑定 QQ"
        End If
        SyncLock CloudIOLock
            Dim Json As String
            Try
                Json = DstBot.CloudReadInContext(Context, ModPlayTimeCloud.CloudVariableKey)
            Catch ex As Exception
                If Not DstBot.IsCallContextCurrent(Context) Then Return "服务或账号已切换，已丢弃过期云端响应"
                Return DstBot.FriendlyError(ex.Message)
            End Try
            If Not DstBot.IsCallContextCurrent(Context) Then Return "服务或账号已切换，已丢弃过期云端响应"
            Dim Snapshot As ModPlayTimeCloud.CloudSnapshot = Nothing
            Select Case ModPlayTimeCloud.ClassifySnapshot(Json, Snapshot)
                Case ModPlayTimeCloud.CloudSnapshotParseState.Missing
                    Return "云端还没有游戏时长数据"
                Case ModPlayTimeCloud.CloudSnapshotParseState.Invalid
                    Return "云端游戏时长数据格式不受支持或校验失败"
            End Select
            Try
                PlayTimeApplyCloudSnapshot(Snapshot, Context)
            Catch ex As Exception
                If Not DstBot.IsCallContextCurrent(Context) Then Return "服务或账号已切换，未覆盖本地时长"
                Logger.Warn(ex, "从云端同步游戏时长统计失败")
                Return DstBot.FriendlyError(ex.Message)
            End Try
            PlayTimeSetCloudSuccess(Date.Now)
            CheckPlayAchievements(Refresh:=True)
            Logger.Info($"已从云端同步游戏时长统计：{Snapshot.Versions.Count} 个版本，共 {Snapshot.TotalSeconds} 秒")
            Return Nothing
        End SyncLock
    End Function

    Private Function PlayTimeHasRunningSession() As Boolean
        SyncLock RunningLock
            Return Sessions.Count > 0
        End SyncLock
    End Function

    ''' <summary>
    ''' 先做唯一映射与总量复核、备份本地统计，再原子覆盖。只保留可确认的每日明细，
    ''' 云端累计与明细的差值单独记录，不伪造日期。
    ''' </summary>
    Private Sub PlayTimeApplyCloudSnapshot(Snapshot As ModPlayTimeCloud.CloudSnapshot, Context As DstBotCallContext)
        If Snapshot Is Nothing Then Throw New InvalidDataException("缺少云端快照")
        If Not DstBot.IsCallContextCurrent(Context) OrElse Not DstIdentityCore.AccountBoundToService(Context) Then
            Throw New OperationCanceledException("服务或账号已切换")
        End If
        Dim Installed As New List(Of DstCloudRestoreInstalled)
        Try
            If Not String.IsNullOrWhiteSpace(McFolderSelected) Then
                Dim VersionsFolder As String = McFolderSelected & "versions\"
                If DirectoryUtils.Exists(VersionsFolder) Then
                    For Each Dir As String In Directory.GetDirectories(PathUtils.ForApi(VersionsFolder))
                        Dim VersionPath As String = PathUtils.AddSlashSuffix(PathUtils.RemoveExtendedPrefix(Dir))
                        Dim Key As String = PlayTimeKey(VersionPath)
                        Installed.Add(New DstCloudRestoreInstalled With {
                            .Id = ModPlayTimeCloud.VersionId(Key),
                            .Name = PathUtils.GetLastPart(VersionPath),
                            .Key = Key,
                            .Path = VersionPath
                        })
                    Next
                End If
            End If
        Catch ex As Exception
            Logger.Warn(ex, "扫描已安装版本以导入云端统计失败")
        End Try

        SyncLock StatsLock
            Dim CommitGuard As String = DstPlayTimeCloudRestore.ValidateRestoreAllowed(
                PlayTimeHasRunningSession(), True)
            If CommitGuard <> "" Then Throw New InvalidOperationException(CommitGuard)
            Dim Stats As JObject = PlayTimeLoadStats()
            Dim NewVersions As JObject = DstPlayTimeCloudRestore.BuildRestoredVersions(Stats, Snapshot, Installed)

            ' 提交前最后复核一次：拉取网络数据期间启动的游戏也不能被这轮覆盖踩到。
            Dim FinalGuard As String = DstPlayTimeCloudRestore.ValidateRestoreAllowed(
                PlayTimeHasRunningSession(), True)
            If FinalGuard <> "" Then Throw New InvalidOperationException(FinalGuard)
            If Not DstBot.IsCallContextCurrent(Context) OrElse Not DstIdentityCore.AccountBoundToService(Context) Then
                Throw New OperationCanceledException("服务或账号已切换")
            End If

            Dim StatsPath As String = PlayTimeStatsPathGlobal()
            If FileUtils.Exists(StatsPath) Then
                Dim Dir As String = IO.Path.GetDirectoryName(StatsPath)
                Dim Backup As String = IO.Path.Combine(Dir,
                    "PlayTimeStats.cloud-restore-" & Date.UtcNow.ToString("yyyyMMddHHmmssfff") & "-" &
                    Guid.NewGuid().ToString("N").Substring(0, 8) & ".bak")
                FileUtils.Copy(StatsPath, Backup)
                If Not FileUtils.Exists(Backup) Then Throw New IO.IOException("覆盖前备份本地时长统计失败")
                Logger.Info($"已备份覆盖前的本地游戏时长统计：{Backup}")
            End If
            Stats("Versions") = NewVersions
            PlayTimeSaveStats(Stats)
        End SyncLock
    End Sub

    ''' <summary>本地统计文件存在但损坏时返回 False，避免用空快照覆盖云端。</summary>
    Private Function PlayTimeStatsReadable() As Boolean
        Dim FilePath As String = PlayTimeStatsPathGlobal()
        If Not FileUtils.Exists(FilePath) Then Return True
        Try
            Dim Root As JObject = TryCast(DstPlayTimeMigration.ParseTimeJson(FileUtils.ReadAsString(FilePath)), JObject)
            If Root Is Nothing Then Return False
            Return TryCast(Root("Versions"), JObject) IsNot Nothing
        Catch ex As Exception
            Return False
        End Try
    End Function

    Private Function PlayTimeCloudSnapshot() As JObject
        Dim Items As New List(Of ModPlayTimeCloud.PlayTimeCloudItem)
        For Each Entry In PlayTimeGetAll()
            Dim Key As String = If(Entry.VersionKey, "").Trim()
            If Key = "" AndAlso Not String.IsNullOrWhiteSpace(Entry.VersionPath) Then Key = PlayTimeKey(Entry.VersionPath)
            Items.Add(New ModPlayTimeCloud.PlayTimeCloudItem With {
                .VersionKey = Key,
                .Name = Entry.Name,
                .IsGtnh = Entry.IsGtnh,
                .TotalSeconds = Entry.TotalWithRunning.TotalSeconds,
                .LaunchCount = Entry.LaunchCount,
                .LastSeconds = Entry.Last.TotalSeconds,
                .FirstLaunch = Entry.FirstLaunch,
                .LastLaunch = Entry.LastLaunch
            })
        Next
        Return ModPlayTimeCloud.BuildSnapshot(Items, Date.UtcNow)
    End Function

#End Region

End Module
