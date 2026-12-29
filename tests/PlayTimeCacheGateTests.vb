' 统计页缓存版本门控回归测试：静止 30 次 Tick 不重复加载，脏后只刷新一次。

Module PlayTimeCacheGateTests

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
        Console.WriteLine("=== 统计缓存版本门控 ===")
        Dim Gate As New DstPlayTimeSnapshotGate()
        Dim Loaded As Long
        Check(Gate.TryBeginRefresh(Loaded) AndAlso Loaded = 0, "首次访问触发一次加载")
        Gate.EndRefresh(Loaded)
        Dim LoadCount As Integer = 0
        For Tick = 1 To 30
            If Gate.TryBeginRefresh(Loaded) Then LoadCount += 1
        Next
        Check(LoadCount = 0 AndAlso Gate.IsSnapshotCurrent(), "静止时连续 30 次 Tick 不重复加载")

        Gate.Invalidate()
        Gate.Invalidate()
        Check(Gate.Version = 2 AndAlso Gate.TryBeginRefresh(Loaded) AndAlso Loaded = 2,
              "多次变更合并为一次后台加载")
        Dim DuringLoadCount As Integer = 0
        For Tick = 1 To 30
            If Gate.TryBeginRefresh(Loaded) Then DuringLoadCount += 1
        Next
        Check(DuringLoadCount = 0 AndAlso Not Gate.IsSnapshotCurrent(), "后台刷新期间不启动重复任务")
        Gate.EndRefresh(2)
        Check(Gate.IsSnapshotCurrent(), "后台刷新提交后快照为最新")

        Gate.Invalidate()
        Gate.TryBeginRefresh(Loaded)
        Dim InFlightVersion As Long = Loaded
        Gate.Invalidate() ' 加载途中又发生删除/标记更新
        Gate.EndRefresh(InFlightVersion)
        Check(Not Gate.IsSnapshotCurrent(), "加载途中再次变脏不会被旧快照误标为干净")
        Check(Gate.TryBeginRefresh(Loaded) AndAlso Loaded = Gate.Version, "下一次 Tick 会补刷最新版本")
        Gate.EndRefresh(Loaded)
        Check(Gate.IsSnapshotCurrent(), "补刷后恢复一致")

        Gate.Invalidate()
        Gate.MarkFresh(Gate.Version)
        Check(Gate.IsSnapshotCurrent(), "同步强制刷新立即可用")

        Console.WriteLine()
        Console.WriteLine($"通过 {Passed}，失败 {Failed}")
        Environment.ExitCode = If(Failed = 0, 0, 1)
    End Sub

End Module
