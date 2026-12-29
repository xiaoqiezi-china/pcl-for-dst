' 游戏时长自动同步调度回归测试（使用假时钟，不访问网络）。

Module PlayTimeSyncSchedulerTests

    Private Failed As Integer = 0
    Private Passed As Integer = 0

    Private Sub Check(Ok As Boolean, Name As String)
        If Ok Then
            Passed += 1
        Else
            Failed += 1
            Console.WriteLine("  [失败] " & Name)
        End If
    End Sub

    Sub Main()
        Console.OutputEncoding = Text.Encoding.UTF8
        Console.WriteLine("=== 游戏时长同步调度 ===")
        Dim NowUtc As New Date(2026, 12, 27, 8, 0, 0, DateTimeKind.Utc)
        Dim SuccessLocal As Date = NowUtc.AddMinutes(-9).ToLocalTime()
        Dim SuccessOld As Date = NowUtc.AddMinutes(-11).ToLocalTime()

        Check(DstPlayTimeSyncScheduler.IsAutomaticSyncDue(NowUtc, Date.MinValue, Date.MinValue,
                                                         True, True, False, False),
              "首次启动无历史记录时应同步")
        Check(Not DstPlayTimeSyncScheduler.IsAutomaticSyncDue(NowUtc, SuccessLocal, Date.MinValue,
                                                             True, True, False, False),
              "距上次成功 9 分钟时不重复同步")
        Check(DstPlayTimeSyncScheduler.IsAutomaticSyncDue(NowUtc, SuccessOld, Date.MinValue,
                                                         True, True, False, False),
              "距上次成功超过 10 分钟时触发同步")
        Check(Not DstPlayTimeSyncScheduler.IsAutomaticSyncDue(NowUtc, SuccessOld, NowUtc.AddMinutes(-2),
                                                             True, True, False, False),
              "失败后 10 分钟内不频繁重试")
        Check(Not DstPlayTimeSyncScheduler.IsAutomaticSyncDue(NowUtc, SuccessOld, Date.MinValue,
                                                             False, True, False, False),
              "关闭同步时不自动上传")
        Check(Not DstPlayTimeSyncScheduler.IsAutomaticSyncDue(NowUtc, SuccessOld, Date.MinValue,
                                                             True, False, False, False),
              "离线或未登录时不自动上传")
        Check(Not DstPlayTimeSyncScheduler.IsAutomaticSyncDue(NowUtc, SuccessOld, Date.MinValue,
                                                             True, True, True, False),
              "已有上传线程时不启动第二个")
        Check(Not DstPlayTimeSyncScheduler.IsAutomaticSyncDue(NowUtc, SuccessOld, Date.MinValue,
                                                             True, True, False, True),
              "已有排队请求时不重复排队")
        Check(Not DstPlayTimeSyncScheduler.IsAutomaticSyncDue(NowUtc.AddMinutes(-1), NowUtc.ToLocalTime(), Date.MinValue,
                                                             True, True, False, False),
              "时钟回拨时不误触发")
        ' 同一冷启动状态重复检查不会改变结果，也不会产生额外请求。
        Dim First = DstPlayTimeSyncScheduler.IsAutomaticSyncDue(NowUtc, SuccessLocal, Date.MinValue,
                                                               True, True, False, False)
        Dim Second = DstPlayTimeSyncScheduler.IsAutomaticSyncDue(NowUtc, SuccessLocal, Date.MinValue,
                                                                True, True, False, False)
        Check(First = Second AndAlso Not First, "重复初始化/检查结果稳定")

        Console.WriteLine()
        Console.WriteLine($"通过 {Passed}，失败 {Failed}")
        Environment.ExitCode = If(Failed = 0, 0, 1)
    End Sub

End Module
