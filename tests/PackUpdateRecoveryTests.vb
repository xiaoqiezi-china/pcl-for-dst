' 整合包更新事务与跨重启恢复测试。

Imports System.IO
Imports System.Text

Module PackUpdateRecoveryTests

    Private Failed As Integer = 0
    Private Passed As Integer = 0

    Private Sub Check(Ok As Boolean, Name As String, Optional Detail As String = "")
        If Ok Then
            Passed += 1
        Else
            Failed += 1
            Console.WriteLine("  [失败] " & Name & If(Detail = "", "", "  <- " & Detail))
        End If
    End Sub

    Sub Main()
        Console.OutputEncoding = Encoding.UTF8
        Console.WriteLine("=== 整合包更新恢复事务 ===")
        TestUncommittedAbandonDoesNotTouchGameFiles()
        TestFullRollbackRestoresAllAndCleansRecovery()
        TestLockedModsKeepsRecoveryAndResumesAfterRestart()
        TestCommittedCleanupResumesAfterLockReleased()
        TestUnknownModsOldIsNeverDeleted()
        TestCorruptJournalIsRefused()

        Console.WriteLine()
        Console.WriteLine($"通过 {Passed}，失败 {Failed}")
        Environment.ExitCode = If(Failed = 0, 0, 1)
    End Sub

    '---- 构造辅助 ----

    Private Function NewVersion() As String
        Dim Root As String = Path.Combine(Path.GetTempPath(), "dst_pack_recovery_" & Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(Root)
        Return Root
    End Function

    Private Sub Cleanup(Root As String)
        Try
            If Directory.Exists(Root) Then Directory.Delete(Root, True)
        Catch
        End Try
    End Sub

    Private Sub WriteText(PathName As String, Text As String)
        Directory.CreateDirectory(Path.GetDirectoryName(PathName))
        File.WriteAllText(PathName, Text, New UTF8Encoding(False))
    End Sub

    Private Function ReadText(PathName As String) As String
        Return File.ReadAllText(PathName, Encoding.UTF8)
    End Function

    Private Function PrepareVersion() As String
        Dim VersionRoot = NewVersion()
        WriteText(Path.Combine(VersionRoot, "1.20.1-Fabric.json"), "{""old"":true}")
        WriteText(Path.Combine(VersionRoot, "PCL\config.json"), "{""source"":""old""}")
        WriteText(Path.Combine(VersionRoot, "PCL\Setup.ini"), "VersionArgumentIndie: False")
        WriteText(Path.Combine(VersionRoot, "mods\old.jar"), "old-mod")
        WriteText(Path.Combine(VersionRoot, "config\old.toml"), "old-config")
        Return VersionRoot
    End Function

    Private Sub PrepareJournalOverrides(VersionRoot As String, Journal As DstPackUpdateJournalState)
        Dim OverridesBackup As String = DstPackUpdateRecovery.GetOverridesBackupDirectory(VersionRoot)
        Directory.CreateDirectory(Path.Combine(OverridesBackup, "config"))
        File.Copy(Path.Combine(VersionRoot, "config\old.toml"),
                  Path.Combine(OverridesBackup, "config\old.toml"), True)
        Journal.BackedUpOverrides("config/old.toml") = True
        Journal.BackedUpOverrides("config/new.toml") = False
        DstPackUpdateRecovery.Save(VersionRoot, Journal)
    End Sub

    Private Sub ApplyAllMutations(VersionRoot As String, Journal As DstPackUpdateJournalState)
        DstPackUpdateRecovery.Save(VersionRoot, Journal) '先持久化 BackedUpOverrides
        DstPackUpdateRecovery.MarkCommitting(VersionRoot, Journal)
        Journal.VersionJsonTouched = True
        Journal.ConfigTouched = True
        Journal.SetupIniTouched = True
        DstPackUpdateRecovery.Save(VersionRoot, Journal)

        WriteText(Path.Combine(VersionRoot, "1.20.1-Fabric.json"), "{""new"":true}")
        WriteText(Path.Combine(VersionRoot, "PCL\config.json"), "{""source"":""new""}")
        WriteText(Path.Combine(VersionRoot, "PCL\Setup.ini"), "VersionArgumentIndie: True")

        Directory.Move(Path.Combine(VersionRoot, "mods"), Path.Combine(VersionRoot, "mods.old"))
        WriteText(Path.Combine(VersionRoot, "mods\new.jar"), "new-mod")
        Journal.NewModsApplied = True
        DstPackUpdateRecovery.Save(VersionRoot, Journal)

        Journal.AppliedOverrides.Add("config/old.toml")
        Journal.AppliedOverrides.Add("config/new.toml")
        DstPackUpdateRecovery.Save(VersionRoot, Journal)
        WriteText(Path.Combine(VersionRoot, "config\old.toml"), "new-config")
        WriteText(Path.Combine(VersionRoot, "config\new.toml"), "half-written")
    End Sub

    '---- 测试 ----

    Private Sub TestUncommittedAbandonDoesNotTouchGameFiles()
        Dim VersionRoot = PrepareVersion()
        Try
            Dim JsonBefore As String = ReadText(Path.Combine(VersionRoot, "1.20.1-Fabric.json"))
            Dim Journal = DstPackUpdateRecovery.Begin(VersionRoot, "1.20.1-Fabric.json")
            Check(Journal.Phase = DstPackUpdatePhase.Uncommitted, "新事务从未提交阶段开始")
            DstPackUpdateRecovery.AbandonUncommitted(VersionRoot, Journal)
            Check(Not Directory.Exists(DstPackUpdateRecovery.GetRecoveryDirectory(VersionRoot)),
                  "未提交失败后清理恢复目录")
            Check(ReadText(Path.Combine(VersionRoot, "1.20.1-Fabric.json")) = JsonBefore,
                  "未提交失败不修改版本 JSON")
            Check(File.Exists(Path.Combine(VersionRoot, "mods\old.jar")), "未提交失败不修改模组")
        Finally
            Cleanup(VersionRoot)
        End Try
    End Sub

    Private Sub TestFullRollbackRestoresAllAndCleansRecovery()
        Dim VersionRoot = PrepareVersion()
        Try
            Dim Journal = DstPackUpdateRecovery.Begin(VersionRoot, "1.20.1-Fabric.json")
            PrepareJournalOverrides(VersionRoot, Journal)
            ApplyAllMutations(VersionRoot, Journal)

            Dim Result = DstPackUpdateRecovery.Rollback(VersionRoot, Journal)
            Check(Result.Success, "完整回滚成功", Result.ErrorMessage)
            Check(ReadText(Path.Combine(VersionRoot, "1.20.1-Fabric.json")) = "{""old"":true}",
                  "版本 JSON 恢复旧内容")
            Check(ReadText(Path.Combine(VersionRoot, "PCL\config.json")) = "{""source"":""old""}",
                  "PCL 配置恢复旧内容")
            Check(ReadText(Path.Combine(VersionRoot, "PCL\Setup.ini")) = "VersionArgumentIndie: False",
                  "Setup.ini 恢复旧内容")
            Check(File.Exists(Path.Combine(VersionRoot, "mods\old.jar")) AndAlso
                  Not File.Exists(Path.Combine(VersionRoot, "mods\new.jar")) AndAlso
                  Not Directory.Exists(Path.Combine(VersionRoot, "mods.old")),
                  "旧模组恢复、新模组清除")
            Check(ReadText(Path.Combine(VersionRoot, "config\old.toml")) = "old-config",
                  "被覆盖配置恢复旧内容")
            Check(Not File.Exists(Path.Combine(VersionRoot, "config\new.toml")),
                  "原本不存在的配置删除")
            Check(Not Directory.Exists(DstPackUpdateRecovery.GetRecoveryDirectory(VersionRoot)),
                  "完整回滚后清理恢复材料")
        Finally
            Cleanup(VersionRoot)
        End Try
    End Sub

    Private Sub TestLockedModsKeepsRecoveryAndResumesAfterRestart()
        Dim VersionRoot = PrepareVersion()
        Try
            Dim Journal = DstPackUpdateRecovery.Begin(VersionRoot, "1.20.1-Fabric.json")
            PrepareJournalOverrides(VersionRoot, Journal)
            ApplyAllMutations(VersionRoot, Journal)

            Dim Result As DstPackUpdateRecoveryResult
            Using Lock As New FileStream(Path.Combine(VersionRoot, "mods\new.jar"),
                                         FileMode.Open, FileAccess.Read, FileShare.Read)
                Result = DstPackUpdateRecovery.Rollback(VersionRoot, Journal)
                Check(Not Result.Success, "新模组被占用时回滚报告失败")
                Check(Directory.Exists(Path.Combine(VersionRoot, "mods.old")),
                      "回滚不完整时保留 mods.old")
                Check(File.Exists(Path.Combine(VersionRoot,
                      "PCL\ModpackRecovery\active\overrides\config\old.toml")),
                      "回滚不完整时保留配置备份")
            End Using

            Dim Saved = DstPackUpdateRecovery.TryReadJournal(VersionRoot)
            Check(Saved IsNot Nothing AndAlso Saved.Phase = DstPackUpdatePhase.RollbackIncomplete,
                  "失败状态已持久化为回滚不完整")
            Check(File.Exists(Path.Combine(VersionRoot, "mods.old\old.jar")),
                  "解除占用前旧模组一直保留")

            ' 模拟重启后再次开始更新：先自动续做上次未完成的回滚。
            Dim Prepared = DstPackUpdateRecovery.PrepareForNewUpdate(VersionRoot)
            Check(Prepared.Success AndAlso Prepared.DidRollback, "重启后识别并完成遗留回滚",
                  Prepared.ErrorMessage)
            Check(File.Exists(Path.Combine(VersionRoot, "mods\old.jar")) AndAlso
                  Not File.Exists(Path.Combine(VersionRoot, "mods\new.jar")) AndAlso
                  Not Directory.Exists(Path.Combine(VersionRoot, "mods.old")),
                  "续做回滚恢复旧模组")
            Check(ReadText(Path.Combine(VersionRoot, "config\old.toml")) = "old-config" AndAlso
                  Not File.Exists(Path.Combine(VersionRoot, "config\new.toml")),
                  "续做回滚恢复配置")
            Check(Not Directory.Exists(DstPackUpdateRecovery.GetRecoveryDirectory(VersionRoot)),
                  "续做成功后清理恢复目录")
        Finally
            Cleanup(VersionRoot)
        End Try
    End Sub

    Private Sub TestCommittedCleanupResumesAfterLockReleased()
        Dim VersionRoot = PrepareVersion()
        Try
            Dim Journal = DstPackUpdateRecovery.Begin(VersionRoot, "1.20.1-Fabric.json")
            PrepareJournalOverrides(VersionRoot, Journal)
            DstPackUpdateRecovery.MarkCommitting(VersionRoot, Journal)
            Directory.Move(Path.Combine(VersionRoot, "mods"), Path.Combine(VersionRoot, "mods.old"))
            WriteText(Path.Combine(VersionRoot, "mods\new.jar"), "new-mod")
            Journal.NewModsApplied = True
            DstPackUpdateRecovery.Save(VersionRoot, Journal)

            Dim MarkResult As DstPackUpdateRecoveryResult
            Using Lock As New FileStream(Path.Combine(VersionRoot, "mods.old\old.jar"),
                                         FileMode.Open, FileAccess.Read, FileShare.Read)
                MarkResult = DstPackUpdateRecovery.MarkCommitted(VersionRoot, Journal)
                Check(Not MarkResult.Success, "旧模组占用时保留已提交日志")
                Check(Directory.Exists(Path.Combine(VersionRoot, "mods.old")),
                      "已提交后清理失败仍保留 mods.old 供续清理")
            End Using

            Dim Saved = DstPackUpdateRecovery.TryReadJournal(VersionRoot)
            Check(Saved IsNot Nothing AndAlso Saved.Phase = DstPackUpdatePhase.Committed,
                  "阶段已持久化为提交成功")
            Dim Prepared = DstPackUpdateRecovery.PrepareForNewUpdate(VersionRoot)
            Check(Prepared.Success, "重启后完成提交收尾", Prepared.ErrorMessage)
            Check(Not Directory.Exists(Path.Combine(VersionRoot, "mods.old")),
                  "已提交日志确认后清理 mods.old")
            Check(File.Exists(Path.Combine(VersionRoot, "mods\new.jar")),
                  "提交收尾不误删新模组")
            Check(Not Directory.Exists(DstPackUpdateRecovery.GetRecoveryDirectory(VersionRoot)),
                  "提交收尾后清理恢复目录")
        Finally
            Cleanup(VersionRoot)
        End Try
    End Sub

    Private Sub TestUnknownModsOldIsNeverDeleted()
        Dim VersionRoot = PrepareVersion()
        Try
            Directory.Move(Path.Combine(VersionRoot, "mods"), Path.Combine(VersionRoot, "mods.old"))
            Dim Prepared = DstPackUpdateRecovery.PrepareForNewUpdate(VersionRoot)
            Check(Not Prepared.Success, "无日志的 mods.old 会阻止新更新")
            Check(Prepared.ErrorMessage.Contains("mods.old"), "提示明确包含 mods.old")
            Check(File.Exists(Path.Combine(VersionRoot, "mods.old\old.jar")),
                  "来源不明的 mods.old 完全保留")
        Finally
            Cleanup(VersionRoot)
        End Try
    End Sub

    Private Sub TestCorruptJournalIsRefused()
        Dim VersionRoot = PrepareVersion()
        Try
            Dim RecoveryDir = DstPackUpdateRecovery.GetRecoveryDirectory(VersionRoot)
            WriteText(Path.Combine(RecoveryDir, "journal.json"), "{ 这不是合法 JSON")
            Directory.Move(Path.Combine(VersionRoot, "mods"), Path.Combine(VersionRoot, "mods.old"))
            Dim Prepared = DstPackUpdateRecovery.PrepareForNewUpdate(VersionRoot)
            Check(Not Prepared.Success, "损坏的恢复记录阻止更新")
            Check(Directory.Exists(RecoveryDir), "损坏记录不被自动删除")
            Check(File.Exists(Path.Combine(VersionRoot, "mods.old\old.jar")),
                  "恢复记录损坏时不猜测 mods.old 的去留")
        Finally
            Cleanup(VersionRoot)
        End Try
    End Sub

End Module
