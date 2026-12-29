''' <summary>
''' 配置迁移版本门控。更新版本号与展示版本号变化不会重跑旧迁移；
''' 只有配置迁移修订号提高且上次未完成时才执行，失败不会前进完成版本。
''' </summary>
Public Module DstMigrationPolicy

    Public Function ShouldRun(CompletedVersion As Integer, CurrentVersion As Integer) As Boolean
        Return CompletedVersion < CurrentVersion
    End Function

    Public Function NextCompletedVersion(CompletedVersion As Integer, CurrentVersion As Integer,
                                         AllStepsSucceeded As Boolean) As Integer
        If Not AllStepsSucceeded Then Return CompletedVersion
        Return Math.Max(CompletedVersion, CurrentVersion)
    End Function

End Module
