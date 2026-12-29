Imports System.IO
Imports System.Linq
Imports System.Text
Imports Newtonsoft.Json

''' <summary>整合包切换事务当前处于哪个阶段。</summary>
Public Enum DstPackUpdatePhase
    Uncommitted = 0
    Committing = 1
    Committed = 2
    RolledBack = 3
    RollbackIncomplete = 4
End Enum

''' <summary>可跨重启保存的整合包切换恢复记录。</summary>
Public Class DstPackUpdateJournalState
    Public Property SchemaVersion As Integer = 1
    Public Property Phase As DstPackUpdatePhase = DstPackUpdatePhase.Uncommitted
    Public Property VersionJsonRelativePath As String = ""
    Public Property VersionJsonExisted As Boolean = False
    Public Property ConfigFileExisted As Boolean = False
    Public Property SetupIniExisted As Boolean = False
    Public Property HadOriginalMods As Boolean = False
    Public Property NewModsApplied As Boolean = False
    Public Property VersionJsonTouched As Boolean = False
    Public Property ConfigTouched As Boolean = False
    Public Property SetupIniTouched As Boolean = False
    Public Property BackedUpOverrides As New Dictionary(Of String, Boolean)(StringComparer.OrdinalIgnoreCase)
    Public Property AppliedOverrides As New List(Of String)()
    Public Property LastFailures As New List(Of String)()
    Public Property UpdatedAtUtc As DateTime = DateTime.UtcNow
End Class

''' <summary>恢复或事务结束操作的结果。</summary>
Public Class DstPackUpdateRecoveryResult
    Public ReadOnly Property Success As Boolean
    Public ReadOnly Property ErrorMessage As String
    Public ReadOnly Property RecoveryDirectory As String
    Public ReadOnly Property DidRollback As Boolean

    Public Sub New(Ok As Boolean, Message As String, RecoveryDir As String, RolledBack As Boolean)
        Success = Ok
        ErrorMessage = If(Message, "")
        RecoveryDirectory = If(RecoveryDir, "")
        DidRollback = RolledBack
    End Sub
End Class

''' <summary>
''' 整合包更新的持久化事务记录。
'''
''' 真正改动游戏文件前，先备份版本 JSON、PCL 配置、Setup.ini 和将被覆盖的配置；
''' 每个不可逆阶段都先写日志再操作。正常回滚会清理恢复目录，回滚不完整则把
''' 文件与日志留在版本目录的 PCL\ModpackRecovery\active 下，供重启后自动续做
''' 或由用户按提示手动恢复。
''' </summary>
Public Module DstPackUpdateRecovery

    Private Const SchemaVersion As Integer = 1
    Private Const RecoveryRelative As String = "PCL\ModpackRecovery\active"
    Private Const JournalFileName As String = "journal.json"
    Private Const VersionJsonBackupName As String = "version.json.old"
    Private Const ConfigBackupName As String = "config.json.old"
    Private Const SetupIniBackupName As String = "setup.ini.old"

    Public Function GetRecoveryDirectory(VersionFolder As String) As String
        Return Path.Combine(NormalizeVersionRoot(VersionFolder), RecoveryRelative)
    End Function

    Public Function GetOverridesBackupDirectory(VersionFolder As String) As String
        Return Path.Combine(GetRecoveryDirectory(VersionFolder), "overrides")
    End Function

    ''' <summary>
    ''' 新更新开始前检查上次遗留状态：可自动完成的先恢复，恢复材料不确定时拒绝继续。
    ''' </summary>
    Public Function PrepareForNewUpdate(VersionFolder As String) As DstPackUpdateRecoveryResult
        Dim VersionRoot As String = NormalizeVersionRoot(VersionFolder)
        Dim RecoveryDir As String = GetRecoveryDirectory(VersionRoot)
        Dim JournalPath As String = Path.Combine(RecoveryDir, JournalFileName)
        Dim ModsOld As String = Path.Combine(VersionRoot, "mods.old")

        If File.Exists(JournalPath) Then
            Dim Journal As DstPackUpdateJournalState = Nothing
            Dim LoadError As String = ""
            If Not TryLoadJournal(JournalPath, Journal, LoadError) Then
                Return New DstPackUpdateRecoveryResult(False,
                    "上次整合包更新的恢复记录损坏，无法确认哪些文件已改动：" & LoadError,
                    RecoveryDir, False)
            End If

            Select Case Journal.Phase
                Case DstPackUpdatePhase.Uncommitted
                    If Directory.Exists(ModsOld) Then
                        Return New DstPackUpdateRecoveryResult(False,
                            "恢复记录显示上次更新尚未开始，但发现无法确认来源的 mods.old",
                            RecoveryDir, False)
                    End If
                    TryDeleteDirectory(RecoveryDir)
                    Return New DstPackUpdateRecoveryResult(True, "", RecoveryDir, False)

                Case DstPackUpdatePhase.Committing, DstPackUpdatePhase.RollbackIncomplete
                    Dim RollbackResult As DstPackUpdateRecoveryResult = Rollback(VersionRoot, Journal)
                    If RollbackResult.Success Then
                        Return New DstPackUpdateRecoveryResult(True, "", RecoveryDir, True)
                    End If
                    Return New DstPackUpdateRecoveryResult(False,
                        "上次整合包更新仍未能完整回滚，恢复材料保存在：" & RecoveryDir &
                        "；原因：" & RollbackResult.ErrorMessage,
                        RecoveryDir, False)

                Case DstPackUpdatePhase.Committed
                    Dim CleanResult As DstPackUpdateRecoveryResult = CleanupCommitted(VersionRoot, Journal)
                    If CleanResult.Success Then Return CleanResult
                    Return New DstPackUpdateRecoveryResult(False,
                        "上次整合包更新已完成，但旧文件尚未清理；请关闭占用文件的程序后重试。恢复材料：" &
                        RecoveryDir & "；原因：" & CleanResult.ErrorMessage,
                        RecoveryDir, False)

                Case DstPackUpdatePhase.RolledBack
                    TryDeleteDirectory(RecoveryDir)
                    Return New DstPackUpdateRecoveryResult(True, "", RecoveryDir, True)

                Case Else
                    Return New DstPackUpdateRecoveryResult(False,
                        "恢复记录包含未知阶段，已拒绝继续更新", RecoveryDir, False)
            End Select
        End If

        '没有日志但残留恢复目录时，它还没有开始写日志，不会包含提交后的备份；直接清掉即可。
        If Directory.Exists(RecoveryDir) Then TryDeleteDirectory(RecoveryDir)

        '没有日志的 mods.old 来源不明，绝不能当垃圾删掉。
        If Directory.Exists(ModsOld) Then
            Return New DstPackUpdateRecoveryResult(False,
                "发现来源不明的 mods.old，无法确认它是否属于上次未完成的更新。已保留该目录，请手动检查或改名后再更新。",
                RecoveryDir, False)
        End If
        Return New DstPackUpdateRecoveryResult(True, "", RecoveryDir, False)
    End Function

    ''' <summary>在游戏文件尚未改动前创建恢复快照和未提交日志。</summary>
    Public Function Begin(VersionFolder As String, VersionJsonRelativePath As String) As DstPackUpdateJournalState
        Dim VersionRoot As String = NormalizeVersionRoot(VersionFolder)
        Dim RecoveryDir As String = GetRecoveryDirectory(VersionRoot)
        If Directory.Exists(RecoveryDir) OrElse File.Exists(Path.Combine(RecoveryDir, JournalFileName)) Then
            Throw New InvalidOperationException("仍有未清理的整合包更新恢复材料：" & RecoveryDir)
        End If
        Dim RelativeJson As String = NormalizeRelativePath(VersionJsonRelativePath)
        If RelativeJson = "" OrElse Not IsValidRelativePath(RelativeJson) Then
            Throw New ArgumentException("版本 JSON 路径无效", NameOf(VersionJsonRelativePath))
        End If

        Dim Journal As New DstPackUpdateJournalState With {
            .SchemaVersion = SchemaVersion,
            .Phase = DstPackUpdatePhase.Uncommitted,
            .VersionJsonRelativePath = RelativeJson,
            .HadOriginalMods = Directory.Exists(Path.Combine(VersionRoot, "mods")),
            .UpdatedAtUtc = DateTime.UtcNow
        }

        Try
            Directory.CreateDirectory(RecoveryDir)
            Directory.CreateDirectory(GetOverridesBackupDirectory(VersionRoot))

            Dim VersionJsonPath As String = ResolveChild(VersionRoot, RelativeJson)
            If VersionJsonPath Is Nothing Then Throw New InvalidOperationException("版本 JSON 路径越界")
            If File.Exists(VersionJsonPath) Then
                File.Copy(VersionJsonPath, Path.Combine(RecoveryDir, VersionJsonBackupName), True)
                Journal.VersionJsonExisted = True
            End If

            Dim ConfigPath As String = ResolveChild(VersionRoot, "PCL\config.json")
            If File.Exists(ConfigPath) Then
                File.Copy(ConfigPath, Path.Combine(RecoveryDir, ConfigBackupName), True)
                Journal.ConfigFileExisted = True
            End If

            Dim SetupIniPath As String = ResolveChild(VersionRoot, "PCL\Setup.ini")
            If File.Exists(SetupIniPath) Then
                File.Copy(SetupIniPath, Path.Combine(RecoveryDir, SetupIniBackupName), True)
                Journal.SetupIniExisted = True
            End If

            Save(VersionRoot, Journal)
            Return Journal
        Catch
            TryDeleteDirectory(RecoveryDir)
            Throw
        End Try
    End Function

    ''' <summary>把日志原子写回磁盘；调用方通常在修改对应字段后、执行不可逆操作前调用。</summary>
    Public Sub Save(VersionFolder As String, Journal As DstPackUpdateJournalState)
        If Journal Is Nothing Then Throw New ArgumentNullException(NameOf(Journal))
        Dim VersionRoot As String = NormalizeVersionRoot(VersionFolder)
        Dim RecoveryDir As String = GetRecoveryDirectory(VersionRoot)
        Directory.CreateDirectory(RecoveryDir)
        Dim JournalPath As String = Path.Combine(RecoveryDir, JournalFileName)
        Journal.UpdatedAtUtc = DateTime.UtcNow
        Dim Json As String = JsonConvert.SerializeObject(Journal, Formatting.Indented)
        WriteTextAtomic(JournalPath, Json)
    End Sub

    Public Sub MarkCommitting(VersionFolder As String, Journal As DstPackUpdateJournalState)
        Journal.Phase = DstPackUpdatePhase.Committing
        Save(VersionFolder, Journal)
    End Sub

    ''' <summary>标记提交成功，并尽量清理旧模组；清理被占用时保留已提交日志供下次续做。</summary>
    Public Function MarkCommitted(VersionFolder As String, Journal As DstPackUpdateJournalState) As DstPackUpdateRecoveryResult
        Dim VersionRoot As String = NormalizeVersionRoot(VersionFolder)
        Dim PreviousPhase As DstPackUpdatePhase = Journal.Phase
        Journal.Phase = DstPackUpdatePhase.Committed
        Try
            Save(VersionRoot, Journal)
        Catch ex As Exception
            Journal.Phase = PreviousPhase
            Return New DstPackUpdateRecoveryResult(False, "写入已提交记录失败：" & ex.Message,
                                                   GetRecoveryDirectory(VersionRoot), False)
        End Try
        Return CleanupCommitted(VersionRoot, Journal)
    End Function

    ''' <summary>未进入提交阶段前失败时直接清理快照，不碰任何游戏文件。</summary>
    Public Sub AbandonUncommitted(VersionFolder As String, Journal As DstPackUpdateJournalState)
        Dim VersionRoot As String = NormalizeVersionRoot(VersionFolder)
        If Journal IsNot Nothing AndAlso Journal.Phase <> DstPackUpdatePhase.Uncommitted Then Return
        TryDeleteDirectory(GetRecoveryDirectory(VersionRoot))
    End Sub

    ''' <summary>
    ''' 根据持久化日志把 mods、配置覆盖、版本 JSON、PCL 配置和 Setup.ini 退回去。
    ''' 成功后保留 RolledBack 日志直到清理；失败则标记 RollbackIncomplete 并保留全部恢复材料。
    ''' </summary>
    Public Function Rollback(VersionFolder As String, Journal As DstPackUpdateJournalState) As DstPackUpdateRecoveryResult
        Dim VersionRoot As String = NormalizeVersionRoot(VersionFolder)
        Dim RecoveryDir As String = GetRecoveryDirectory(VersionRoot)
        Dim Failures As New List(Of String)
        If Journal Is Nothing Then
            Return New DstPackUpdateRecoveryResult(False, "缺少回滚记录", RecoveryDir, False)
        End If

        RestoreMods(VersionRoot, Journal, Failures)
        RestoreOverrides(VersionRoot, Journal, Failures)

        If Journal.VersionJsonTouched Then
            RestoreVersionFile(VersionRoot, Journal.VersionJsonRelativePath,
                Path.Combine(RecoveryDir, VersionJsonBackupName), Journal.VersionJsonExisted,
                "版本 JSON", Failures)
        End If
        If Journal.ConfigTouched Then
            RestoreVersionFile(VersionRoot, "PCL\config.json",
                Path.Combine(RecoveryDir, ConfigBackupName), Journal.ConfigFileExisted,
                "PCL 配置", Failures)
        End If
        If Journal.SetupIniTouched Then
            RestoreVersionFile(VersionRoot, "PCL\Setup.ini",
                Path.Combine(RecoveryDir, SetupIniBackupName), Journal.SetupIniExisted,
                "版本 Setup.ini", Failures)
        End If

        Journal.LastFailures = New List(Of String)(Failures)
        If Failures.Count = 0 Then
            Journal.Phase = DstPackUpdatePhase.RolledBack
            Try
                Save(VersionRoot, Journal)
            Catch ex As Exception
                Return New DstPackUpdateRecoveryResult(False, "回滚已完成但写入恢复记录失败：" & ex.Message,
                                                       RecoveryDir, False)
            End Try
            TryDeleteDirectory(RecoveryDir)
            Return New DstPackUpdateRecoveryResult(True, "", RecoveryDir, True)
        End If

        Journal.Phase = DstPackUpdatePhase.RollbackIncomplete
        Try
            Save(VersionRoot, Journal)
        Catch ex As Exception
            Failures.Add("写入恢复记录：" & ex.Message)
        End Try
        Return New DstPackUpdateRecoveryResult(False, String.Join("、", Failures), RecoveryDir, False)
    End Function

    Public Function TryReadJournal(VersionFolder As String) As DstPackUpdateJournalState
        Dim PathName As String = Path.Combine(GetRecoveryDirectory(VersionFolder), JournalFileName)
        Dim Journal As DstPackUpdateJournalState = Nothing
        If Not File.Exists(PathName) Then Return Nothing
        If Not TryLoadJournal(PathName, Journal, "") Then Return Nothing
        Return Journal
    End Function

    Private Function CleanupCommitted(VersionRoot As String, Journal As DstPackUpdateJournalState) As DstPackUpdateRecoveryResult
        Dim RecoveryDir As String = GetRecoveryDirectory(VersionRoot)
        Dim Failures As New List(Of String)
        TryDeleteCommittedDirectory(Path.Combine(VersionRoot, "mods.old"), "旧模组目录 mods.old", Failures)
        TryDeleteCommittedDirectory(Path.Combine(VersionRoot, "mods.new"), "临时目录 mods.new", Failures)
        If Failures.Count > 0 Then
            Return New DstPackUpdateRecoveryResult(False, String.Join("、", Failures), RecoveryDir, False)
        End If
        TryDeleteDirectory(RecoveryDir)
        Return New DstPackUpdateRecoveryResult(True, "", RecoveryDir, False)
    End Function

    Private Sub TryDeleteCommittedDirectory(Target As String, Label As String, Failures As List(Of String))
        If Not Directory.Exists(Target) Then Return
        Try
            Directory.Delete(Target, True)
        Catch ex As Exception
            Failures.Add(Label & "：" & ex.Message)
        End Try
    End Sub

    Private Sub RestoreMods(VersionRoot As String, Journal As DstPackUpdateJournalState, Failures As List(Of String))
        Dim Mods As String = Path.Combine(VersionRoot, "mods")
        Dim OldMods As String = Path.Combine(VersionRoot, "mods.old")
        If Journal.HadOriginalMods Then
            If Directory.Exists(OldMods) Then
                Try
                    If Directory.Exists(Mods) Then Directory.Delete(Mods, True)
                    Directory.Move(OldMods, Mods)
                    Journal.NewModsApplied = False
                Catch ex As Exception
                    Failures.Add("模组（" & ex.Message & "）")
                End Try
            ElseIf Journal.NewModsApplied Then
                Failures.Add("模组（找不到可恢复的 mods.old）")
            End If
        ElseIf Journal.NewModsApplied Then
            If Directory.Exists(Mods) Then
                Try
                    Directory.Delete(Mods, True)
                    Journal.NewModsApplied = False
                Catch ex As Exception
                    Failures.Add("模组（" & ex.Message & "）")
                End Try
            Else
                Journal.NewModsApplied = False
            End If
        End If
    End Sub

    Private Sub RestoreOverrides(VersionRoot As String, Journal As DstPackUpdateJournalState, Failures As List(Of String))
        Dim Remaining As New List(Of String)
        For Each Relative In Journal.AppliedOverrides.Distinct(StringComparer.OrdinalIgnoreCase).ToList()
            Dim Existed As Boolean
            If Not Journal.BackedUpOverrides.TryGetValue(Relative, Existed) Then
                Failures.Add("配置（缺少提交前状态：" & Relative & "）")
                Remaining.Add(Relative)
                Continue For
            End If
            Dim BackupFile As String = ResolveChild(GetOverridesBackupDirectory(VersionRoot), Relative)
            Dim Restored As Boolean = RestoreVersionFile(VersionRoot, Relative, BackupFile, Existed,
                                                         "配置 " & Relative, Failures)
            If Not Restored Then Remaining.Add(Relative)
        Next
        Journal.AppliedOverrides = Remaining
    End Sub

    Private Function RestoreVersionFile(VersionRoot As String, RelativePath As String,
                                        BackupPath As String, Existed As Boolean,
                                        Label As String, Failures As List(Of String)) As Boolean
        Dim Target As String = ResolveChild(VersionRoot, RelativePath)
        If Target Is Nothing Then
            Failures.Add(Label & "（目标路径越界）")
            Return False
        End If
        Try
            If Existed Then
                If Not File.Exists(BackupPath) Then
                    Failures.Add(Label & "（缺少备份文件）")
                    Return False
                End If
                AtomicCopy(BackupPath, Target)
            ElseIf File.Exists(Target) Then
                File.SetAttributes(Target, FileAttributes.Normal)
                File.Delete(Target)
            End If
            Return True
        Catch ex As Exception
            Failures.Add(Label & "（" & ex.Message & "）")
            Return False
        End Try
    End Function

    Private Function TryLoadJournal(PathName As String, ByRef Journal As DstPackUpdateJournalState,
                                    ByRef ErrorMessage As String) As Boolean
        Journal = Nothing
        ErrorMessage = ""
        Try
            Dim Text As String = File.ReadAllText(PathName, Encoding.UTF8)
            Dim Loaded As DstPackUpdateJournalState =
                JsonConvert.DeserializeObject(Of DstPackUpdateJournalState)(Text)
            If Loaded Is Nothing Then Throw New InvalidDataException("内容为空")
            If Loaded.SchemaVersion <> SchemaVersion Then
                Throw New InvalidDataException("不支持的恢复记录版本：" & Loaded.SchemaVersion)
            End If
            If [Enum].IsDefined(GetType(DstPackUpdatePhase), Loaded.Phase) = False Then
                Throw New InvalidDataException("未知阶段")
            End If
            If String.IsNullOrWhiteSpace(Loaded.VersionJsonRelativePath) OrElse
               Not IsValidRelativePath(Loaded.VersionJsonRelativePath) Then
                Throw New InvalidDataException("版本 JSON 路径无效")
            End If
            Loaded.BackedUpOverrides = CopyDictionaryIgnoreCase(Loaded.BackedUpOverrides)
            Loaded.AppliedOverrides = If(Loaded.AppliedOverrides, New List(Of String)())
            Loaded.LastFailures = If(Loaded.LastFailures, New List(Of String)())
            For Each Relative In Loaded.BackedUpOverrides.Keys
                If Not IsValidRelativePath(Relative) Then Throw New InvalidDataException("配置备份路径无效")
            Next
            For Each Relative In Loaded.AppliedOverrides
                If Not IsValidRelativePath(Relative) Then Throw New InvalidDataException("配置恢复路径无效")
            Next
            Journal = Loaded
            Return True
        Catch ex As Exception
            ErrorMessage = ex.Message
            Return False
        End Try
    End Function

    Private Function CopyDictionaryIgnoreCase(Source As Dictionary(Of String, Boolean)) As Dictionary(Of String, Boolean)
        Dim Result As New Dictionary(Of String, Boolean)(StringComparer.OrdinalIgnoreCase)
        If Source Is Nothing Then Return Result
        For Each Pair In Source
            Result(Pair.Key) = Pair.Value
        Next
        Return Result
    End Function

    Private Sub AtomicCopy(Source As String, Target As String)
        Dim Parent As String = Path.GetDirectoryName(Target)
        If Not String.IsNullOrWhiteSpace(Parent) Then Directory.CreateDirectory(Parent)
        Dim Temp As String = Path.Combine(If(String.IsNullOrWhiteSpace(Parent), ".", Parent),
            "." & Path.GetFileName(Target) & "." & Guid.NewGuid().ToString("N") & ".tmp")
        Try
            File.Copy(Source, Temp, True)
            If File.Exists(Target) Then
                File.Replace(Temp, Target, Nothing, True)
            Else
                File.Move(Temp, Target)
            End If
        Finally
            Try
                If File.Exists(Temp) Then File.Delete(Temp)
            Catch
            End Try
        End Try
    End Sub

    Private Sub WriteTextAtomic(Target As String, Text As String)
        Dim Parent As String = Path.GetDirectoryName(Target)
        If Not String.IsNullOrWhiteSpace(Parent) Then Directory.CreateDirectory(Parent)
        Dim Temp As String = Path.Combine(If(String.IsNullOrWhiteSpace(Parent), ".", Parent),
            "." & Path.GetFileName(Target) & "." & Guid.NewGuid().ToString("N") & ".tmp")
        Try
            File.WriteAllText(Temp, Text, New UTF8Encoding(False))
            If File.Exists(Target) Then
                File.Replace(Temp, Target, Nothing, True)
            Else
                File.Move(Temp, Target)
            End If
        Finally
            Try
                If File.Exists(Temp) Then File.Delete(Temp)
            Catch
            End Try
        End Try
    End Sub

    Private Function ResolveChild(Root As String, RelativePath As String) As String
        Try
            Dim RootFull As String = NormalizeVersionRoot(Root) & Path.DirectorySeparatorChar
            Dim Clean As String = NormalizeRelativePath(RelativePath).TrimStart("/"c)
            If Clean = "" Then Return Nothing
            Dim Candidate As String = Path.GetFullPath(Path.Combine(RootFull, Clean.Replace("/"c, Path.DirectorySeparatorChar)))
            If Not Candidate.StartsWith(RootFull, StringComparison.OrdinalIgnoreCase) Then Return Nothing
            Return Candidate
        Catch
            Return Nothing
        End Try
    End Function

    Private Function IsValidRelativePath(Value As String) As Boolean
        If String.IsNullOrWhiteSpace(Value) Then Return False
        Dim Clean As String = NormalizeRelativePath(Value)
        If Clean = "" OrElse Path.IsPathRooted(Clean) OrElse Clean.Contains(":") Then Return False
        Dim Dummy As String = ResolveChild(Path.GetTempPath(), Clean)
        Return Dummy IsNot Nothing
    End Function

    Private Function NormalizeRelativePath(Value As String) As String
        Return If(Value, "").Replace("\"c, "/"c).Trim()
    End Function

    Private Function NormalizeVersionRoot(VersionFolder As String) As String
        Return Path.GetFullPath(VersionFolder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
    End Function

    Private Sub TryDeleteDirectory(Target As String)
        Try
            If Directory.Exists(Target) Then Directory.Delete(Target, True)
        Catch
        End Try
    End Sub

End Module
