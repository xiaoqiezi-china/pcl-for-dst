' 配置迁移版本门控回归测试。

Module MigrationPolicyTests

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
        Console.WriteLine("=== 配置迁移版本门控 ===")
        Check(Not DstMigrationPolicy.ShouldRun(2, 2), "展示/更新版本变化但迁移版本未变时不重跑")
        Check(DstMigrationPolicy.ShouldRun(1, 2), "迁移修订号提高时执行一次")
        Check(DstMigrationPolicy.NextCompletedVersion(1, 2, False) = 1, "迁移失败不前进完成版本")
        Check(DstMigrationPolicy.ShouldRun(DstMigrationPolicy.NextCompletedVersion(1, 2, False), 2),
              "失败后下次启动重试")
        Check(DstMigrationPolicy.NextCompletedVersion(1, 2, True) = 2, "全部成功后才记录新迁移版本")
        Check(Not DstMigrationPolicy.ShouldRun(2, 2), "成功后降级再升级不会重复执行")
        Check(DstMigrationPolicy.NextCompletedVersion(3, 2, True) = 3, "记录版本不会被较低修订号回退")
        Console.WriteLine()
        Console.WriteLine($"通过 {Passed}，失败 {Failed}")
        Environment.ExitCode = If(Failed = 0, 0, 1)
    End Sub

End Module
