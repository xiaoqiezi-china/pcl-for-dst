''' <summary>游戏时长自动上传的到期判断（使用注入时间，便于纯逻辑测试）。</summary>
Public Module DstPlayTimeSyncScheduler

    Public Const AutoSyncIntervalMinutes As Integer = 10

    ''' <summary>
    ''' 只有开启同步、服务可用、没有正在运行/排队的上传，并且距最近一次尝试或成功已满
    ''' 10 分钟时才触发自动上传。持久化的成功时间在重启后同样参与判断。
    ''' </summary>
    Public Function IsAutomaticSyncDue(NowUtc As Date, LastSuccessLocal As Date, LastAttemptUtc As Date,
                                       SyncEnabled As Boolean, ServiceAvailable As Boolean,
                                       WorkerRunning As Boolean, RequestQueued As Boolean) As Boolean
        If Not SyncEnabled OrElse Not ServiceAvailable OrElse WorkerRunning OrElse RequestQueued Then Return False
        Dim LastActivity As Date = LastAttemptUtc
        If LastSuccessLocal <> Date.MinValue Then
            Dim SuccessUtc As Date = LastSuccessLocal.ToUniversalTime()
            If LastActivity = Date.MinValue OrElse SuccessUtc > LastActivity Then LastActivity = SuccessUtc
        End If
        If LastActivity = Date.MinValue Then Return True
        Dim Elapsed As TimeSpan = NowUtc - LastActivity
        If Elapsed < TimeSpan.Zero Then Return False
        Return Elapsed >= TimeSpan.FromMinutes(AutoSyncIntervalMinutes)
    End Function

End Module
