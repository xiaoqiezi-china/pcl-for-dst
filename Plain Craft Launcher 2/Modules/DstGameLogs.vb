Imports System.Text.RegularExpressions
Imports System.Threading
Imports System.Linq

''' <summary>按版本的实际游戏目录枚举日志。读取的是快照，不占用游戏的写入或轮转锁。</summary>
Public Module DstGameLogs
    Public Class LogEntry
        Public ReadOnly FullPath As String
        Public ReadOnly Name As String
        Public ReadOnly IsCrash As Boolean
        Public ReadOnly Size As Long
        Public ReadOnly Modified As Date

        Friend Sub New(Info As FileInfo, Crash As Boolean)
            FullPath = Info.FullName
            Name = Info.Name
            IsCrash = Crash
            Size = Info.Length
            Modified = Info.LastWriteTime
        End Sub
    End Class

    Public Function Scan(Root As String, Token As CancellationToken) As List(Of LogEntry)
        Dim Entries As New List(Of LogEntry)
        For Each Folder In {"logs", "crash-reports", ""}
            Token.ThrowIfCancellationRequested()
            Dim Dir As New DirectoryInfo(Path.Combine(Root, Folder))
            If Not Dir.Exists Then Continue For
            For Each Info In Dir.EnumerateFiles()
                Token.ThrowIfCancellationRequested()
                Dim Name = Info.Name.ToLowerInvariant()
                Dim Crash = Folder = "crash-reports" OrElse Name.StartsWith("hs_err_pid") OrElse Name.StartsWith("crash-")
                If Not (Name.EndsWith(".log") OrElse Name.EndsWith(".log.gz") OrElse
                        (Name.EndsWith(".txt") AndAlso (Crash OrElse Folder = "logs"))) Then Continue For
                Try
                    If (Info.Attributes And FileAttributes.ReparsePoint) = 0 Then Entries.Add(New LogEntry(Info, Crash))
                Catch ex As FileNotFoundException
                    '游戏轮转了刚枚举到的日志。
                End Try
            Next
        Next
        Return Entries.OrderByDescending(Function(Entry) Entry.Modified).ThenBy(Function(Entry) Entry.Name).ToList()
    End Function

    Public Class Snapshot
        Public Text As String
        Public Charset As String
        Public Truncated As Boolean
        Public CanLoadFull As Boolean
    End Class

    'WPF 文本框只装载末尾 2 MiB。归档流使用环形缓冲区，限制解压工作量。
    Friend Const PreviewBytes As Integer = 2 * 1024 * 1024
    Private Const FullTextLimit As Integer = 16 * 1024 * 1024
    Private Const MaxExpanded As Integer = 128 * 1024 * 1024
    Private Function OpenShared(Source As String) As FileStream
        Return New FileStream(Source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite Or FileShare.Delete)
    End Function

    Public Function ReadSnapshot(Source As String, Token As CancellationToken, Optional LoadFull As Boolean = False) As Snapshot
        Token.ThrowIfCancellationRequested()
        Dim Buffer As Byte()
        Dim Count As Integer = 0
        Dim Result As New Snapshot
        Dim Limit = If(LoadFull, FullTextLimit, PreviewBytes)
        Using Raw = OpenShared(Source)
            Dim Compressed = Source.EndsWith(".gz", StringComparison.OrdinalIgnoreCase)
            Dim FileLength = Raw.Length
            If Not Compressed Then
                Result.Truncated = FileLength > Limit
                Result.CanLoadFull = Result.Truncated AndAlso FileLength <= FullTextLimit
                If Result.Truncated Then Raw.Position = FileLength - Limit
            ElseIf Raw.ReadByte() <> &H1F OrElse Raw.ReadByte() <> &H8B Then
                Throw New InvalidDataException("不是有效的 GZip 日志。")
            Else
                Raw.Position = 0
            End If
            Dim Capacity = If(Compressed, Limit, CInt(Math.Min(Limit, FileLength)))
            Buffer = New Byte(Capacity - 1) {}
            Using Input As Stream = If(Compressed, DirectCast(New GZipStream(Raw, CompressionMode.Decompress), Stream), Raw)
                While Compressed OrElse Count < Capacity
                    Token.ThrowIfCancellationRequested()
                    Dim Offset = Count Mod Capacity
                    Dim N = Input.Read(Buffer, Offset, Math.Min(65536, Capacity - Offset))
                    If N = 0 Then Exit While
                    Count += N
                    If Count > MaxExpanded Then Throw New InvalidDataException("日志解压后超过 128 MiB，请另存原文件后查看。")
                End While
            End Using
        End Using
        If Count > Limit Then
            Result.Truncated = True
            Result.CanLoadFull = Count <= FullTextLimit
            Dim Start = Count Mod Limit
            Dim Ordered(Limit - 1) As Byte
            Array.Copy(Buffer, Start, Ordered, 0, Limit - Start)
            Array.Copy(Buffer, 0, Ordered, Limit - Start, Start)
            Buffer = Ordered
            Count = Limit
        End If
        Dim First As Integer = 0
        If Result.Truncated Then
            '去掉残缺的首行，避免从半个汉字开始导致整份文件误判编码。
            Dim BreakAt = Array.IndexOf(Buffer, CByte(10), 0, Count)
            If BreakAt >= 0 AndAlso BreakAt < Count - 1 Then First = BreakAt + 1
        End If
        Dim Codec As Encoding = New UTF8Encoding(False, True)
        If Count >= 3 AndAlso Buffer(0) = &HEF AndAlso Buffer(1) = &HBB AndAlso Buffer(2) = &HBF Then
            First = 3
            Codec = Encoding.UTF8
        ElseIf Count >= 2 AndAlso Buffer(0) = &HFF AndAlso Buffer(1) = &HFE Then
            First = 2
            Codec = Encoding.Unicode
        End If
        Try
            Result.Text = Codec.GetString(Buffer, First, Count - First)
        Catch ex As DecoderFallbackException
            Codec = Encoding.GetEncoding(936)
            Result.Text = Codec.GetString(Buffer, First, Count - First)
        End Try
        Result.Charset = Codec.WebName.ToUpperInvariant()
        Return Result
    End Function

    '原文件另存为时不解压、不裁剪。先写同目录临时文件，避免读取失败留下半份文件。
    Public Sub Export(Source As String, Target As String, Optional Edited As String = Nothing)
        If String.Equals(Path.GetFullPath(Source), Path.GetFullPath(Target), StringComparison.OrdinalIgnoreCase) Then
            Throw New IOException("请选择其他文件名，不能覆盖原日志。")
        End If
        Dim Temp = Path.Combine(Path.GetDirectoryName(Target), Guid.NewGuid().ToString("N") & ".tmp")
        Try
            Using Output As New FileStream(Temp, FileMode.CreateNew, FileAccess.Write)
                If Edited Is Nothing Then
                    Using Input = OpenShared(Source)
                        Input.CopyTo(Output)
                    End Using
                Else
                    Using Writer As New StreamWriter(Output, New UTF8Encoding(False))
                        Writer.Write(Edited)
                    End Using
                End If
            End Using
            If File.Exists(Target) Then
                File.Replace(Temp, Target, Nothing)
            Else
                File.Move(Temp, Target)
            End If
        Finally
            If File.Exists(Temp) Then File.Delete(Temp)
        End Try
    End Sub

    '只分析屏幕上可见的行；捕获组名决定着色，不把日志内容当成标记语言。
    Friend ReadOnly Tokens As New Regex(
        "(?<Time>\b\d\d:\d\d:\d\d(?:[.,]\d{3})?\b)|" &
        "(?<Error>\b(?:ERROR|FATAL|SEVERE|Caused by|Suppressed|[a-zA-Z_$][\w$]*(?:Exception|Error)|Exception)\b)|" &
        "(?<Warn>\b(?:WARN|WARNING)\b)|(?<Info>\b(?:INFO|DEBUG|TRACE|STDOUT|STDERR)\b)|" &
        "(?<Code>\b(?:at|throw|throws|class|public|private|static|final|void|return|new|null|true|false|Unknown Source|Native Method)\b|\b[\w$]+\.java:\d+)",
        RegexOptions.Compiled Or RegexOptions.CultureInvariant)

    Public Function FindAll(Text As String, Word As String, Token As CancellationToken) As List(Of Integer)
        Dim Found As New List(Of Integer)
        If String.IsNullOrEmpty(Word) Then Return Found
        Dim Pos As Integer = 0
        While Pos < Text.Length
            Token.ThrowIfCancellationRequested()
            Pos = Text.IndexOf(Word, Pos, StringComparison.OrdinalIgnoreCase)
            If Pos < 0 Then Exit While
            Found.Add(Pos)
            Pos += Word.Length
        End While
        Return Found
    End Function
End Module
