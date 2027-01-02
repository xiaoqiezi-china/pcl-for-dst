''' <summary>启动器本地成就，游戏启动次数复用已有的全局 SystemLaunchCount。</summary>
Public Module DstAchievements

    Public Enum AchievementKind
        Task
        Goal
        Challenge
    End Enum

    Public Enum AchievementTrack
        Boots
        McTotal
        McSession
        GtnhBoot
        GtnhTotal
        GtnhSession
        Voltage
        Stargate
    End Enum

    Public NotInheritable Class Achievement
        Public ReadOnly Property Id As String
        Public ReadOnly Property Title As String
        Public ReadOnly Property Description As String
        Public ReadOnly Property Kind As AchievementKind
        Public ReadOnly Property Icon As String
        Public ReadOnly Property Threshold As Integer
        Public ReadOnly Property Track As AchievementTrack
        Public ReadOnly Property IsGtnh As Boolean
            Get
                Return Track >= AchievementTrack.GtnhBoot
            End Get
        End Property
        Public ReadOnly Property Announcement As String
            Get
                Select Case Kind
                    Case AchievementKind.Challenge : Return "挑战已完成！"
                    Case AchievementKind.Goal : Return "目标已达成！"
                    Case Else : Return "进度已达成！"
                End Select
            End Get
        End Property

        Friend Sub New(Id As String, Title As String, Description As String, Kind As AchievementKind, Icon As String,
                       Optional Threshold As Integer = 0, Optional Track As AchievementTrack = AchievementTrack.Boots)
            Me.Id = Id
            Me.Title = Title
            Me.Description = Description
            Me.Kind = Kind
            Me.Icon = Icon
            Me.Threshold = Threshold
            Me.Track = Track
        End Sub
    End Class

    Public ReadOnly FirstLaunch As New Achievement("first_launch", "DPCL!", "第一次启动DPCL",
                                                  AchievementKind.Goal, "pack://application:,,,/Images/icon.ico")
    Private Const Art As String = "pack://application:,,,/Images/Achievements/"
    Private ReadOnly VoltageNames As String() = {"ULV", "LV", "MV", "HV", "EV", "IV", "LuV", "ZPM", "UV", "UHV", "UEV", "UIV", "UMV", "UXV"}
    Private ReadOnly Catalog As Achievement() = BuildCatalog()

    Private Function Timed(Id As String, Title As String, Description As String, Icon As String,
                           Track As AchievementTrack, Seconds As Integer, Optional Challenge As Boolean = False) As Achievement
        Return New Achievement(Id, Title, Description, If(Challenge, AchievementKind.Challenge, AchievementKind.Task),
                               Art & Icon & ".png", Seconds, Track)
    End Function

    Private Function BuildCatalog() As Achievement()
        Const Hour As Integer = 3600
        Dim Items As New List(Of Achievement) From {
        FirstLaunch,
        New Achievement("mc_first", "我的世界", "首次启动我的世界", AchievementKind.Task, "pack://application:,,,/Images/Blocks/Grass.png", 1),
        New Achievement("mc_10", "十次", "启动十次我的世界", AchievementKind.Task, Art & "stone_pickaxe.png", 10),
        New Achievement("mc_100", "百次", "启动一百次我的世界", AchievementKind.Task, Art & "iron_pickaxe.png", 100),
        New Achievement("mc_1000", "千次", "启动一千次我的世界", AchievementKind.Task, Art & "diamond_pickaxe.png", 1000),
        New Achievement("mc_10000", "万次", "启动一万次我的世界!", AchievementKind.Challenge, Art & "netherite_pickaxe.png", 10000),
        Timed("mc_time_10m", "看看时间", "游玩超过十分钟我的世界", "clock_00", AchievementTrack.McTotal, 600),
        Timed("mc_time_1h", "有些好玩", "游玩超过一小时我的世界", "cookie", AchievementTrack.McTotal, Hour),
        Timed("mc_time_100h", "好久", "游玩超过100小时我的世界", "experience_bottle", AchievementTrack.McTotal, 100 * Hour),
        Timed("mc_time_1000h", "与MC的日子", "游玩超过1000小时我的世界", "written_book", AchievementTrack.McTotal, 1000 * Hour, True),
        Timed("mc_time_10000h", "方块树上方块果", "游玩超过10000小时我的世界", "apple", AchievementTrack.McTotal, 10000 * Hour, True),
        Timed("mc_time_20000h", "MINECRAFT", "游玩超过20000小时我的世界", "nether_star", AchievementTrack.McTotal, 20000 * Hour, True),
        Timed("mc_run_1h", "我才刚开始", "单次游玩一小时我的世界", "clock_32", AchievementTrack.McSession, Hour),
        Timed("mc_run_6h", "伸个懒腰", "单次游玩超过6小时我的世界", "feather", AchievementTrack.McSession, 6 * Hour),
        Timed("mc_run_24h", "次日", "单次游玩24小时", "compass_16", AchievementTrack.McSession, 24 * Hour, True),
        Timed("mc_run_36h", "身体更重要", "单次游玩超过36小时我的世界", "golden_apple", AchievementTrack.McSession, 36 * Hour, True),
        New Achievement("gtnh_first", "GTNH", "首次启动GTNH", AchievementKind.Task, "pack://application:,,,/Images/Icons/Gtnh.png", 1, AchievementTrack.GtnhBoot),
        Timed("gtnh_time_24h", "新员工", "游玩GTNH超过24小时", "name_tag", AchievementTrack.GtnhTotal, 24 * Hour),
        Timed("gtnh_time_100h", "勤勤恳恳", "游玩GTNH超过100小时", "iron_ingot", AchievementTrack.GtnhTotal, 100 * Hour),
        Timed("gtnh_time_1000h", "该到哪了？", "游玩GTNH超过一千小时", "diamond", AchievementTrack.GtnhTotal, 1000 * Hour),
        Timed("gtnh_time_5000h", "我已启动", "游玩GTNH超过5000小时", "emerald", AchievementTrack.GtnhTotal, 5000 * Hour, True),
        Timed("gtnh_time_10000h", "员工", "游玩GTNH超过10000小时", "netherite_ingot", AchievementTrack.GtnhTotal, 10000 * Hour, True),
        Timed("gtnh_run_8h", "员工不应在上班时间游玩地球OL", "单次游玩GTNH超过8小时", "filled_map", AchievementTrack.GtnhSession, 8 * Hour),
        Timed("gtnh_run_24h", "热爱工作", "单次游玩GTNH超过24小时", "honey_bottle", AchievementTrack.GtnhSession, 24 * Hour, True),
        Timed("gtnh_run_72h", "AFK", "单次游玩GTNH超过72小时(请通过挂机完成此成就，注意您的身体健康)", "totem_of_undying", AchievementTrack.GtnhSession, 72 * Hour, True),
        Timed("gtnh_run_144h", "Greg Server", "单次游玩GTNH超过144小时(请通过挂机完成此成就，注意您的身体健康)", "ender_eye", AchievementTrack.GtnhSession, 144 * Hour, True)
        }
        For Index = 0 To VoltageNames.Length - 1
            Dim Name = VoltageNames(Index)
            Dim Final = Name = "UXV"
            Dim Extension = If(Name = "MV" OrElse Name = "HV" OrElse Name = "EV", ".png", ".gif")
            Items.Add(New Achievement("gtnh_voltage_" & Name.ToLowerInvariant(), If(Final, "Finally", Name),
                                      If(Final, "达到GTNH最高电压等级", "达到" & Name),
                                      If(Final, AchievementKind.Challenge, AchievementKind.Task),
                                      Art & "circuit_" & Name & Extension, Index + 1, AchievementTrack.Voltage))
        Next
        Items.Add(New Achievement("gtnh_stargate", "通往星空", "在GTNH中完成最终任务星门",
                                  AchievementKind.Challenge, Art & "sgIrisUpgrade.png", 1, AchievementTrack.Stargate))
        Return Items.ToArray()
    End Function
    Private ReadOnly RecordLock As New Object()
    Private ReadOnly Notifications As New List(Of Achievement)
    Private Const Revoked As Long = -1
    Private AdminEnabled As Boolean

    Public ReadOnly Property IsAdmin As Boolean
        Get
            Return AdminEnabled
        End Get
    End Property

    Public ReadOnly Property BootCount As Integer
        Get
            Return Math.Max(0, Settings.Get(Of Integer)("SystemLaunchCount"))
        End Get
    End Property

    Public ReadOnly Property HasPendingNotification As Boolean
        Get
            SyncLock RecordLock
                Return Notifications.Count > 0
            End SyncLock
        End Get
    End Property

    ''' <summary>补领历史成就。手动取消的成就只在再次跨过对应门槛时自动解锁。</summary>
    Public Sub Initialize()
        SyncLock RecordLock
            GrantEligible(New Dictionary(Of AchievementTrack, Double) From {{AchievementTrack.Boots, BootCount}})
        End SyncLock
    End Sub

    '同一次快照补领多个成就只写一次，失败时不发出任何提示。
    Private Function GrantEligible(Values As Dictionary(Of AchievementTrack, Double), Optional PreviousBoots As Integer = Integer.MaxValue) As Boolean
        SyncLock RecordLock
            Dim Saved = Configs.AchievementUnlocks.Get()
            Dim Granted As New List(Of Achievement)
            For Each Item In Catalog
                Dim Value As Double
                If Not Values.TryGetValue(Item.Track, Value) OrElse Not (Value >= Item.Threshold) Then Continue For
                Dim Time As Long
                If Saved IsNot Nothing AndAlso Saved.TryGetValue(Item.Id, Time) Then
                    If Time >= 0 AndAlso Time <= DateTimeOffset.MaxValue.ToUnixTimeSeconds() Then Continue For
                    If Time = Revoked AndAlso (Item.Track <> AchievementTrack.Boots OrElse PreviousBoots >= Item.Threshold) Then Continue For
                End If
                Granted.Add(Item)
            Next
            If Granted.Count = 0 Then Return False
            SaveUnlocks(Saved, Granted)
            Return True
        End SyncLock
    End Function

    Public NotInheritable Class PlaySnapshot
        Private Total, Longest, GtnhTotal, GtnhLongest As Double
        Private PlayedGtnh As Boolean

        '总时长包含各进程正在进行的时间，单次只取单个进程，不能把多开相加。
        Public Sub AddVersion(IsGtnh As Boolean, Launches As Integer, TotalSeconds As Double, LastSeconds As Double, LongestRunning As Double)
            Dim Session = Math.Max(LastSeconds, LongestRunning)
            Total += Math.Max(0, TotalSeconds)
            Longest = Math.Max(Longest, Session)
            If Not IsGtnh Then Return
            PlayedGtnh = PlayedGtnh OrElse Launches > 0 OrElse TotalSeconds > 0 OrElse Session > 0
            GtnhTotal += Math.Max(0, TotalSeconds)
            GtnhLongest = Math.Max(GtnhLongest, Session)
        End Sub

        Public Function Apply() As Boolean
            Return GrantEligible(New Dictionary(Of AchievementTrack, Double) From {
                {AchievementTrack.McTotal, Total}, {AchievementTrack.McSession, Longest},
                {AchievementTrack.GtnhBoot, If(PlayedGtnh, 1, 0)},
                {AchievementTrack.GtnhTotal, GtnhTotal}, {AchievementTrack.GtnhSession, GtnhLongest}})
        End Function
    End Class

    '按任务书中的缩写识别，不能把默认数字 0（无电压）误作 ULV。
    Public Function RecordGtnhQuests(Names As IEnumerable(Of String), StargateCompleted As Boolean) As Boolean
        Dim Highest As Integer = 0
        For Each Name In Names
            If String.IsNullOrWhiteSpace(Name) Then Continue For
            Dim Rank = Array.FindIndex(VoltageNames, Function(Tier) String.Equals(Tier, Name.Trim(), StringComparison.OrdinalIgnoreCase)) + 1
            If String.Equals(Name.Trim(), "MAX", StringComparison.OrdinalIgnoreCase) Then Rank = VoltageNames.Length
            Highest = Math.Max(Highest, Rank)
        Next
        If Highest = 0 AndAlso Not StargateCompleted Then Return False
        Return GrantEligible(New Dictionary(Of AchievementTrack, Double) From {
            {AchievementTrack.Voltage, Highest}, {AchievementTrack.Stargate, If(StargateCompleted, 1, 0)}})
    End Function

    ''' <summary>成功启动与调试修改共用同一把锁，防止读改写互相覆盖。</summary>
    Public Sub RecordBoot(Optional OverrideCount As Integer? = Nothing)
        SyncLock RecordLock
            Dim Previous = BootCount
            Dim Count = If(OverrideCount, CInt(Math.Min(CLng(Previous) + 1, Integer.MaxValue)))
            If Count < 0 Then Throw New ArgumentOutOfRangeException(NameOf(OverrideCount))
            If Not Settings.TrySet("SystemLaunchCount", Count) Then Throw New IOException("无法保存游戏启动次数")
            GrantEligible(New Dictionary(Of AchievementTrack, Double) From {{AchievementTrack.Boots, Count}}, Previous)
        End SyncLock
    End Sub

    Public Function DebugCommandError(Command As String) As String
        Dim Parts = If(Command, "").Split(CType(Nothing, Char()), StringSplitOptions.RemoveEmptyEntries)
        If Parts.Length = 2 AndAlso String.Equals(Parts(0), "/ad", StringComparison.OrdinalIgnoreCase) AndAlso
           String.Equals(Parts(1), "admin", StringComparison.OrdinalIgnoreCase) Then Return ""
        If Parts.Length > 0 AndAlso String.Equals(Parts(0), "/bootcount", StringComparison.OrdinalIgnoreCase) Then
            Dim Count As Integer
            If Parts.Length = 2 AndAlso Integer.TryParse(Parts(1), Globalization.NumberStyles.None, Globalization.CultureInfo.InvariantCulture, Count) Then Return ""
            Return "用法：/bootcount [次数]，请输入 0 至 2147483647 的整数"
        End If
        Return "未知命令，请使用 /ad admin 或 /bootcount [次数]"
    End Function

    Public Function ExecuteDebugCommand(Command As String) As String
        Dim Problem = DebugCommandError(Command)
        If Problem <> "" Then Throw New ArgumentException(Problem)
        Dim Parts = Command.Split(CType(Nothing, Char()), StringSplitOptions.RemoveEmptyEntries)
        If String.Equals(Parts(0), "/ad", StringComparison.OrdinalIgnoreCase) Then
            AdminEnabled = Not AdminEnabled
            Return If(AdminEnabled, "成就调试已开启，点击成就可解锁或取消", "成就调试已关闭")
        End If
        Dim Count = Integer.Parse(Parts(1), Globalization.CultureInfo.InvariantCulture)
        RecordBoot(Count)
        Return $"Minecraft 启动次数已设为 {Count}"
    End Function

    Public Function ToggleForDebug(Item As Achievement) As Boolean
        SyncLock RecordLock
            If Not IsAdmin OrElse Not Array.Exists(Catalog, Function(Entry) Entry Is Item) Then Return False
            If Unlock(Item) Then Return True
            Dim Updated As New Dictionary(Of String, Long)(Configs.AchievementUnlocks.Get())
            Updated(Item.Id) = Revoked
            Configs.AchievementUnlocks.Set(Updated)
            Notifications.Remove(Item)
            Return True
        End SyncLock
    End Function

    Friend Function Unlock(Item As Achievement) As Boolean
        SyncLock RecordLock
            Dim Saved = Configs.AchievementUnlocks.Get()
            If New AchievementProgress(Item, Saved).IsUnlocked Then Return False
            SaveUnlocks(Saved, {Item})
            Return True
        End SyncLock
    End Function

    Private Sub SaveUnlocks(Saved As Dictionary(Of String, Long), Granted As IEnumerable(Of Achievement))
        Dim Updated As New Dictionary(Of String, Long)(If(Saved, New Dictionary(Of String, Long)))
        Dim Now = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
        For Each Item In Granted
            Updated(Item.Id) = Now
        Next
        Configs.AchievementUnlocks.Set(Updated)
        Notifications.AddRange(Granted)
    End Sub

    Public Function TryTakeNotification(ByRef Item As Achievement) As Boolean
        SyncLock RecordLock
            If Notifications.Count = 0 Then Return False
            Item = Notifications(0)
            Notifications.RemoveAt(0)
            Return True
        End SyncLock
    End Function

    Public NotInheritable Class AchievementProgress
        Public ReadOnly Property Item As Achievement
        Public ReadOnly Property UnlockedAt As DateTime?
        Public ReadOnly Property IsUnlocked As Boolean
            Get
                Return UnlockedAt.HasValue
            End Get
        End Property
        Public ReadOnly Property Frame As String
            Get
                Dim State = If(IsUnlocked, "obtained", "unobtained")
                Return $"pack://application:,,,/Images/Achievements/{Item.Kind.ToString().ToLowerInvariant()}_frame_{State}.png"
            End Get
        End Property

        Friend Sub New(Item As Achievement, Saved As Dictionary(Of String, Long))
            Me.Item = Item
            Dim Timestamp As Long
            If Saved IsNot Nothing AndAlso Saved.TryGetValue(Item.Id, Timestamp) AndAlso
               Timestamp >= 0 AndAlso Timestamp <= DateTimeOffset.MaxValue.ToUnixTimeSeconds() Then
                UnlockedAt = DateTimeOffset.FromUnixTimeSeconds(Timestamp).LocalDateTime
            End If
        End Sub
    End Class

    Public Function GetProgress() As List(Of AchievementProgress)
        Dim Result As New List(Of AchievementProgress)
        SyncLock RecordLock
            Dim Saved = Configs.AchievementUnlocks.Get()
            For Each Item In Catalog
                Result.Add(New AchievementProgress(Item, Saved))
            Next
        End SyncLock
        Return Result
    End Function
End Module
