Imports System.IO

''' <summary>一个待合并的下载分片。Length 是该分片实际有效的字节数。</summary>
Public Class DstDownloadSegment
    Public Property SourcePath As String = ""
    Public Property Length As Long

    Public Sub New(SourceFilePath As String, ValidLength As Long)
        SourcePath = SourceFilePath
        Length = ValidLength
    End Sub
End Class

''' <summary>
''' 下载文件安全合并器：固定缓冲区复制 -> 独立暂存文件 -> 校验通过后再原子替换目标。
''' 失败或取消时目标文件保持原样，暂存文件自动清理，也不会把整个分片读进内存。
''' </summary>
Public Module DstDownloadFileAssembler

    Public Const BufferSize As Integer = 81920

    ''' <summary>
    ''' 按顺序精确复制每个分片的有效字节数并校验，再原子替换目标。
    ''' 返回 Nothing 表示成功；校验失败返回错误文本；I/O 损坏或取消抛异常，目标保持不变。
    ''' </summary>
    Public Function AssembleSegments(TargetPath As String, Segments As IEnumerable(Of DstDownloadSegment),
                                     Validate As Func(Of String, String),
                                     Optional Canceled As Func(Of Boolean) = Nothing) As String
        If Segments Is Nothing Then Return "缺少分片列表"
        Return CommitValidated(TargetPath,
            Sub(Output As Stream)
                For Each Segment In Segments
                    If Canceled IsNot Nothing AndAlso Canceled() Then Throw New OperationCanceledException()
                    If Segment Is Nothing OrElse Segment.Length < 0 Then Throw New InvalidDataException("下载分片长度非法")
                    If Segment.Length = 0 Then Continue For
                    Using Input As New FileStream(Segment.SourcePath, FileMode.Open, FileAccess.Read, FileShare.Read)
                        CopyExactly(Input, Output, Segment.Length, Canceled)
                    End Using
                Next
            End Sub,
            Validate)
    End Function

    Public Function AssembleStream(TargetPath As String, Source As Stream, ExpectedLength As Long,
                                   Validate As Func(Of String, String),
                                   Optional Canceled As Func(Of Boolean) = Nothing) As String
        If Source Is Nothing Then Return "缺少下载数据流"
        Return CommitValidated(TargetPath,
            Sub(Output As Stream)
                If Source.CanSeek Then Source.Position = 0
                If ExpectedLength >= 0 Then
                    CopyExactly(Source, Output, ExpectedLength, Canceled)
                Else
                    CopyToEnd(Source, Output, Canceled)
                End If
            End Sub,
            Validate)
    End Function

    ''' <summary>严格复制指定字节数；源提前结束立即抛异常，绝不把短分片当完整分片写出。</summary>
    Public Sub CopyExactly(Input As Stream, Output As Stream, Count As Long,
                           Optional Canceled As Func(Of Boolean) = Nothing)
        If Count < 0 Then Throw New ArgumentOutOfRangeException(NameOf(Count))
        Dim Buffer(BufferSize - 1) As Byte
        Dim Remaining As Long = Count
        While Remaining > 0
            If Canceled IsNot Nothing AndAlso Canceled() Then Throw New OperationCanceledException()
            Dim Want As Integer = CInt(Math.Min(Remaining, Buffer.Length))
            Dim ReadCount As Integer = Input.Read(Buffer, 0, Want)
            If ReadCount <= 0 Then
                Throw New EndOfStreamException($"分片提前结束：还应读取 {Remaining} 字节")
            End If
            Output.Write(Buffer, 0, ReadCount)
            Remaining -= ReadCount
        End While
    End Sub

    Private Sub CopyToEnd(Input As Stream, Output As Stream, Canceled As Func(Of Boolean))
        Dim Buffer(BufferSize - 1) As Byte
        Do
            If Canceled IsNot Nothing AndAlso Canceled() Then Throw New OperationCanceledException()
            Dim ReadCount As Integer = Input.Read(Buffer, 0, Buffer.Length)
            If ReadCount <= 0 Then Exit Do
            Output.Write(Buffer, 0, ReadCount)
        Loop
    End Sub

    Private Function CommitValidated(TargetPath As String, WriteStaging As Action(Of Stream),
                                     Validate As Func(Of String, String)) As String
        If String.IsNullOrWhiteSpace(TargetPath) Then Throw New ArgumentException("目标文件路径为空", NameOf(TargetPath))
        Dim Parent As String = Path.GetDirectoryName(Path.GetFullPath(TargetPath))
        If String.IsNullOrWhiteSpace(Parent) Then Parent = "."
        Directory.CreateDirectory(Parent)
        Dim Staging As String = Path.Combine(Parent,
            "." & Path.GetFileName(TargetPath) & "." & Guid.NewGuid().ToString("N") & ".dst-merge.tmp")
        Dim Replaced As Boolean = False
        Try
            Using Output As New FileStream(Staging, FileMode.CreateNew, FileAccess.Write, FileShare.None)
                WriteStaging(Output)
                Output.Flush(True)
            End Using
            Dim ErrorText As String = If(Validate, Function(PathName) Nothing)(Staging)
            If Not String.IsNullOrEmpty(ErrorText) Then Return ErrorText
            If File.Exists(TargetPath) Then
                File.Replace(Staging, TargetPath, Nothing, True)
            Else
                File.Move(Staging, TargetPath)
            End If
            Replaced = True
            Return Nothing
        Finally
            If Not Replaced Then
                Try
                    If File.Exists(Staging) Then File.Delete(Staging)
                Catch
                End Try
            End If
        End Try
    End Function

End Module
