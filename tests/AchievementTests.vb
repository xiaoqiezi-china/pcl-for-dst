Imports System.Threading.Tasks

'模拟集中配置，避免测试进程领取真实的首启成就。
Module Configs
    Public ReadOnly AchievementUnlocks As New TestConfig

    Public Class TestConfig
        Public Saved As New Dictionary(Of String, Long)
        Public Writes As Integer
        Public FailWrite As Boolean
        Public Function [Get]() As Dictionary(Of String, Long)
            Return Saved
        End Function
        Public Sub [Set](Value As Dictionary(Of String, Long))
            If FailWrite Then Throw New IOException()
            Writes += 1
            Saved = Value
        End Sub
    End Class
End Module

Module Settings
    Public Launches As Integer
    Public FailWrite As Boolean
    Public Function [Get](Of T)(Key As String) As T
        If Key <> "SystemLaunchCount" Then Throw New ArgumentException(Key)
        Return CType(CObj(Launches), T)
    End Function
    Public Function TrySet(Key As String, Count As Integer) As Boolean
        If Key <> "SystemLaunchCount" Then Throw New ArgumentException(Key)
        If FailWrite Then Return False
        Launches = Count
        Return True
    End Function
End Module

Module AchievementTests
    Private Sub Check(Condition As Boolean, Name As String)
        If Not Condition Then Throw New Exception("成就：" & Name)
    End Sub

    Sub Main()
        Dim Record = Configs.AchievementUnlocks
        Dim Item = DstAchievements.FirstLaunch
        Dim Notice As Achievement = Nothing
        Check(Item.Title = "DPCL!" AndAlso Item.Description = "第一次启动DPCL", "首次启动文案")
        Check(Not GetProgress()(0).IsUnlocked, "初始状态")
        Record.Saved("future") = 123
        Record.FailWrite = True
        Try
            Unlock(Item)
        Catch ex As IOException
        End Try
        Check(Not GetProgress()(0).IsUnlocked AndAlso Not TryTakeNotification(Notice), "写入失败不污染缓存或发送提示")

        Record.FailWrite = False
        Parallel.For(0, 20, Sub(I As Integer)
                                Unlock(Item)
                            End Sub)
        Check(Record.Writes = 1 AndAlso Record.Saved("future") = 123, "并发只写一次，保留未知记录")
        Check(HasPendingNotification AndAlso TryTakeNotification(Notice) AndAlso Notice Is Item AndAlso Not HasPendingNotification, "提示只出现一次")
        Dim Time = GetProgress()(0).UnlockedAt
        Record.Saved = New Dictionary(Of String, Long)(Record.Saved)
        Check(Time.HasValue AndAlso Not Unlock(Item) AndAlso Not TryTakeNotification(Notice), "重启后不重复领取")
        Check(Time.Value = GetProgress()(0).UnlockedAt.Value AndAlso Record.Writes = 1, "保留首次解锁时间")
        Record.Saved(Item.Id) = Long.MaxValue
        Check(Not GetProgress()(0).IsUnlocked AndAlso Unlock(Item), "异常时间可重新解锁")
        Dim Other As New Achievement("second", "Test", "Test", AchievementKind.Challenge, Item.Icon)
        Unlock(Other)
        Check(TryTakeNotification(Notice) AndAlso Notice Is Item AndAlso TryTakeNotification(Notice) AndAlso Notice Is Other, "多个提示按顺序展示")
        Check(Notice.Announcement = "挑战已完成！" AndAlso Item.Announcement = "目标已达成！", "目标与挑战文案")
        Check(GetProgress().Count = 41 AndAlso Not IsAdmin, "初始成就与调试状态")
        For Each Invalid In {"", "/ad", "/ad admin extra", "/bootcount", "/bootcount 1.5", "/bootcount -1", "/bootcount 2147483648", "/bootcount 1 2", "/other"}
            Check(DebugCommandError(Invalid) <> "", "拒绝无效命令 " & Invalid)
        Next
        Dim Thresholds = {1, 10, 100, 1000, 10000}
        For Index As Integer = 1 To Thresholds.Length
            Dim Threshold = Thresholds(Index - 1)
            ExecuteDebugCommand(" /bootcount  " & (Threshold - 1) & " ")
            Check(BootCount = Threshold - 1 AndAlso Not GetProgress()(Index).IsUnlocked, "门槛前 " & Threshold)
            RecordBoot()
            Check(BootCount = Threshold AndAlso GetProgress()(Index).IsUnlocked, "实际启动达标 " & Threshold)
            Check(TryTakeNotification(Notice) AndAlso Notice Is GetProgress()(Index).Item AndAlso Not HasPendingNotification, "每档只提示一次")
        Next
        Check(Notice.Kind = AchievementKind.Challenge AndAlso Notice.Title = "万次", "第一万次解锁挑战")
        RecordBoot()
        Check(BootCount = 10001 AndAlso Not HasPendingNotification, "第一万零一次不重复解锁")
        ExecuteDebugCommand("/bootcount 0")
        Check(GetProgress()(5).IsUnlocked AndAlso Not ToggleForDebug(Notice), "降次数不清成就，普通模式不能点")
        ExecuteDebugCommand("/ad admin")
        Check(IsAdmin AndAlso ToggleForDebug(Notice) AndAlso Not GetProgress()(5).IsUnlocked, "手动取消")
        Check(ToggleForDebug(Notice) AndAlso GetProgress()(5).IsUnlocked, "手动解锁")
        Check(ToggleForDebug(Notice) AndAlso Not HasPendingNotification, "取消待显示的提示")
        ExecuteDebugCommand("/bootcount 10000")
        Check(GetProgress()(5).IsUnlocked AndAlso TryTakeNotification(Notice), "调试次数跨过门槛")
        ToggleForDebug(Notice)
        DstAchievements.Initialize()
        Check(Not GetProgress()(5).IsUnlocked, "重启不覆盖手动取消")
        ExecuteDebugCommand("/AD ADMIN")
        Check(Not IsAdmin AndAlso Not ToggleForDebug(Notice), "再次输入退出调试")
        Record.Saved.Clear()
        Settings.Launches = 100
        DstAchievements.Initialize()
        Check(GetProgress().FindAll(Function(E) E.IsUnlocked).Count = 4 AndAlso BootCount = 100, "升级后按真实历史补领")
        Settings.FailWrite = True
        Try
            ExecuteDebugCommand("/bootcount 10000")
            Throw New Exception("未报告写入失败")
        Catch ex As IOException
        End Try
        Check(BootCount = 100 AndAlso Not GetProgress()(5).IsUnlocked, "写入失败不触发成就")
        Settings.FailWrite = False
        Parallel.For(0, 20, Sub(I As Integer)
                                RecordBoot()
                            End Sub)
        Check(BootCount = 120, "并发启动计数")
        ExecuteDebugCommand("/bootcount 2147483647")
        RecordBoot()
        Check(BootCount = Integer.MaxValue, "计数不溢出")
        Check(GetProgress().FindAll(Function(E) E.IsUnlocked).Count = 6, "启动次数不能解锁时长、电压")
        Check(GetProgress().FindAll(Function(E) E.Item.IsGtnh).Count = 25, "GTNH、电压与星门共用一页")
        Dim Ids As New HashSet(Of String)
        For Each E In GetProgress()
            Check(Ids.Add(E.Item.Id), "ID 唯一：" & E.Item.Id)
        Next
        Dim Play As New PlaySnapshot()
        Play.AddVersion(False, 1, 599, 0, 599)
        Check(Not Play.Apply(), "十分钟前")
        Play.AddVersion(False, 1, 1, 1, 0)
        Check(Play.Apply() AndAlso Earned("mc_time_10m"), "跨版本累计十分钟")
        Play.AddVersion(False, 2, 6000, 0, 3000)
        Check(Play.Apply() AndAlso Earned("mc_time_1h") AndAlso Not Earned("mc_run_1h"), "多开只累计总时长")
        Play.AddVersion(False, 1, 20000 * 3600, 36 * 3600, 0)
        Check(Play.Apply() AndAlso Earned("mc_time_20000h") AndAlso Earned("mc_run_36h"), "总时长与单局分别补领")
        Check(Not Earned("gtnh_first") AndAlso Not Earned("gtnh_time_24h"), "普通版本不算 GTNH")
        Play.AddVersion(True, 1, 0, 0, 0)
        Check(Play.Apply() AndAlso Earned("gtnh_first"), "GTNH 首次启动")
        Play.AddVersion(True, 1, 24 * 3600, 0, 8 * 3600)
        Check(Play.Apply() AndAlso Earned("gtnh_time_24h") AndAlso Earned("gtnh_run_8h") AndAlso Not Earned("gtnh_run_24h"), "GTNH 累计与单局")
        Play.AddVersion(True, 1, 9976 * 3600, 0, 144 * 3600)
        Check(Play.Apply() AndAlso Not Play.Apply(), "同一快照不重复领取")
        Check(GetProgress().FindAll(Function(E) E.IsUnlocked).Count = 26, "全时长不会解锁电压")
        Check(Not RecordGtnhQuests({"", "Steam", "Unknown"}, False), "无电压时不能算 ULV")
        Check(RecordGtnhQuests({"ULV"}, False) AndAlso Earned("gtnh_voltage_ulv") AndAlso Not Earned("gtnh_voltage_lv"), "ULV")
        Check(RecordGtnhQuests({"HV", "luv", "LV"}, False) AndAlso Earned("gtnh_voltage_iv") AndAlso Not Earned("gtnh_voltage_zpm"), "最高电压补领前置级别")
        Check(RecordGtnhQuests({"UMV"}, False) AndAlso Not Earned("gtnh_voltage_uxv"), "UMV 不能提前解锁 Finally")
        Check(RecordGtnhQuests({"UXV"}, False) AndAlso Not RecordGtnhQuests({"MAX"}, False), "UXV 与最高等级")
        Check(Not Earned("gtnh_stargate"), "最高电压不能代替星门任务")
        Check(RecordGtnhQuests({}, True) AndAlso Not RecordGtnhQuests({}, True), "星门任务独立判定且不重复解锁")
        Check(GetProgress().TrueForAll(Function(E) E.IsUnlocked), "全部 41 个成就")
        Dim Gate = GetProgress().Find(Function(E) E.Item.Id = "gtnh_stargate").Item
        Check(Gate.Title = "通往星空" AndAlso Gate.Kind = AchievementKind.Challenge, "星门挑战")
        Check(GetProgress()(39).Item.Title = "Finally" AndAlso GetProgress()(39).Item.Kind = AchievementKind.Challenge, "UXV 挑战")
        ExecuteDebugCommand("/ad admin")
        ToggleForDebug(GetProgress()(39).Item)
        ToggleForDebug(Gate)
        Check(Not RecordGtnhQuests({"UXV"}, True) AndAlso Not Earned("gtnh_voltage_uxv") AndAlso Not Earned("gtnh_stargate"), "重扫不覆盖调试取消")
        Console.WriteLine("成就测试通过")
    End Sub

    Private Function Earned(Id As String) As Boolean
        Return GetProgress().Find(Function(Entry) Entry.Item.Id = Id).IsUnlocked
    End Function
End Module
