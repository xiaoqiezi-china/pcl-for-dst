Imports System.IO

''' <summary>原子保存失败的阶段，便于调用方记录日志和界面提示。</summary>
Public Enum DstAtomicSaveStage
    None = 0
    Write = 1
    Validate = 2
    Backup = 3
    Replace = 4
End Enum

''' <summary>一次原子保存的结果。</summary>
Public Structure DstAtomicSaveResult
    Public ReadOnly Success As Boolean
    Public ReadOnly Stage As DstAtomicSaveStage
    Public ReadOnly ErrorMessage As String

    Private Sub New(Ok As Boolean, FailureStage As DstAtomicSaveStage, Message As String)
        Success = Ok
        Stage = FailureStage
        ErrorMessage = If(Message, "")
    End Sub

    Public Shared Function Ok() As DstAtomicSaveResult
        Return New DstAtomicSaveResult(True, DstAtomicSaveStage.None, "")
    End Function

    Public Shared Function Fail(FailureStage As DstAtomicSaveStage, Message As String) As DstAtomicSaveResult
        Return New DstAtomicSaveResult(False, FailureStage, Message)
    End Function
End Structure

''' <summary>
''' 带有效备份的原子文件保存。
'''
''' 所有临时文件都和目标文件处于同一目录。新内容先写完并校验，旧内容再被复制和校验为
''' 新备份，最后通过 File.Replace 原子替换目标。任何阶段失败都保留目标原件和上一份
''' 可用备份，不会出现“先删除原件再移动临时文件”的危险窗口。
''' </summary>
Public Module DstAtomicFile

    Public Function SaveWithBackup(
        FilePath As String,
        BackupPath As String,
        WriteTemp As Action(Of String),
        ValidateNew As Func(Of String, Boolean),
        Optional ValidateBackup As Func(Of String, Boolean) = Nothing) As DstAtomicSaveResult

        If String.IsNullOrWhiteSpace(FilePath) Then
            Return DstAtomicSaveResult.Fail(DstAtomicSaveStage.Write, "目标文件路径为空")
        End If
        If WriteTemp Is Nothing Then
            Return DstAtomicSaveResult.Fail(DstAtomicSaveStage.Write, "缺少写入方法")
        End If
        If ValidateNew Is Nothing Then
            Return DstAtomicSaveResult.Fail(DstAtomicSaveStage.Validate, "缺少校验方法")
        End If
        If ValidateBackup Is Nothing Then ValidateBackup = ValidateNew

        Dim Parent As String = Path.GetDirectoryName(FilePath)
        If String.IsNullOrWhiteSpace(Parent) Then Parent = "."
        Dim TempPath As String = Path.Combine(Parent, "." & Path.GetFileName(FilePath) & "." &
                                              Guid.NewGuid().ToString("N") & ".tmp")
        Dim BackupCandidate As String = ""
        If Not String.IsNullOrWhiteSpace(BackupPath) Then
            Dim BackupParent As String = Path.GetDirectoryName(BackupPath)
            If String.IsNullOrWhiteSpace(BackupParent) Then BackupParent = "."
            BackupCandidate = Path.Combine(BackupParent, "." & Path.GetFileName(BackupPath) & "." &
                                           Guid.NewGuid().ToString("N") & ".tmp")
        End If

        Try
            Try
                Directory.CreateDirectory(Parent)
                WriteTemp(TempPath)
            Catch ex As Exception
                Return DstAtomicSaveResult.Fail(DstAtomicSaveStage.Write, ex.Message)
            End Try
            If Not File.Exists(TempPath) Then
                Return DstAtomicSaveResult.Fail(DstAtomicSaveStage.Write, "写入后未找到临时文件")
            End If

            Try
                If Not ValidateNew(TempPath) Then
                    Return DstAtomicSaveResult.Fail(DstAtomicSaveStage.Validate, "回读校验未通过")
                End If
            Catch ex As Exception
                Return DstAtomicSaveResult.Fail(DstAtomicSaveStage.Validate, ex.Message)
            End Try

            If File.Exists(FilePath) Then
                If String.IsNullOrWhiteSpace(BackupPath) OrElse String.IsNullOrWhiteSpace(BackupCandidate) Then
                    Return DstAtomicSaveResult.Fail(DstAtomicSaveStage.Backup, "缺少备份路径")
                End If
                If Directory.Exists(BackupPath) Then
                    Return DstAtomicSaveResult.Fail(DstAtomicSaveStage.Backup, "备份路径被文件夹占用")
                End If

                Try
                    Dim BackupParent As String = Path.GetDirectoryName(BackupPath)
                    If Not String.IsNullOrWhiteSpace(BackupParent) Then Directory.CreateDirectory(BackupParent)
                    File.Copy(FilePath, BackupCandidate, False)
                Catch ex As Exception
                    Return DstAtomicSaveResult.Fail(DstAtomicSaveStage.Backup, ex.Message)
                End Try

                Try
                    If Not ValidateBackup(BackupCandidate) Then
                        Return DstAtomicSaveResult.Fail(DstAtomicSaveStage.Backup, "备份回读校验未通过")
                    End If
                Catch ex As Exception
                    Return DstAtomicSaveResult.Fail(DstAtomicSaveStage.Backup, ex.Message)
                End Try

                Try
                    If File.Exists(BackupPath) Then
                        File.Replace(BackupCandidate, BackupPath, Nothing, True)
                    Else
                        File.Move(BackupCandidate, BackupPath)
                    End If
                Catch ex As Exception
                    Return DstAtomicSaveResult.Fail(DstAtomicSaveStage.Backup, ex.Message)
                End Try
            End If

            Try
                If File.Exists(FilePath) Then
                    File.Replace(TempPath, FilePath, Nothing, True)
                Else
                    File.Move(TempPath, FilePath)
                End If
            Catch ex As Exception
                Return DstAtomicSaveResult.Fail(DstAtomicSaveStage.Replace, ex.Message)
            End Try

            Return DstAtomicSaveResult.Ok()
        Finally
            TryDelete(TempPath)
            If BackupCandidate <> "" Then TryDelete(BackupCandidate)
        End Try
    End Function

    Private Sub TryDelete(Target As String)
        Try
            If File.Exists(Target) Then File.Delete(Target)
        Catch
            '残留的唯一临时文件不影响原件；下次保存也不会复用这个文件名。
        End Try
    End Sub

End Module
