' 下载分片安全合并回归测试：固定缓冲、分片边界、校验后替换、取消与重试。

Imports System.IO
Imports System.Linq

Module DownloadAssemblerTests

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
        Console.OutputEncoding = Text.Encoding.UTF8
        Console.WriteLine("=== 下载合并内存与安全 ===")
        TestSegmentBoundariesAndAtomicReplace()
        TestShortSegmentKeepsTarget()
        TestValidationFailureAndRetry()
        TestCancellationKeepsTarget()
        TestFixedBufferForLargeAndUnknownLength()

        Console.WriteLine()
        Console.WriteLine($"通过 {Passed}，失败 {Failed}")
        Environment.ExitCode = If(Failed = 0, 0, 1)
    End Sub

    Private Function NewRoot() As String
        Dim Root As String = Path.Combine(Path.GetTempPath(), "dst_download_merge_" & Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(Root)
        Return Root
    End Function

    Private Sub Cleanup(Root As String)
        Try
            If Directory.Exists(Root) Then Directory.Delete(Root, True)
        Catch
        End Try
    End Sub

    Private Function WriteSegment(Root As String, Name As String, Content As Byte()) As String
        Dim PathName As String = Path.Combine(Root, Name)
        File.WriteAllBytes(PathName, Content)
        Return PathName
    End Function

    Private Function HasStaging(Target As String) As Boolean
        Dim Parent As String = Path.GetDirectoryName(Target)
        Return Directory.GetFiles(Parent, ".dst-merge-*.dst-merge.tmp").Length > 0 OrElse
               Directory.GetFiles(Parent, ".*.dst-merge.tmp").Length > 0
    End Function

    Private Sub TestSegmentBoundariesAndAtomicReplace()
        Dim Root = NewRoot()
        Try
            Dim Part1 = WriteSegment(Root, "p1", New Byte() {1, 2, 3, 4, 5})
            Dim Part2 = WriteSegment(Root, "p2", New Byte() {6, 7, 8})
            Dim Part3 = WriteSegment(Root, "p3", New Byte() {9})
            Dim Target = Path.Combine(Root, "out.bin")
            File.WriteAllBytes(Target, New Byte() {99, 99})
            Dim Segments = {
                New DstDownloadSegment(Part1, 3),
                New DstDownloadSegment(Part2, 3),
                New DstDownloadSegment(Part3, 1)
            }
            Dim Result = DstDownloadFileAssembler.AssembleSegments(
                Target, Segments, Function(PathName) Nothing)
            Check(Result Is Nothing, "合法分片合并成功", If(Result, ""))
            Check(File.ReadAllBytes(Target).SequenceEqual(New Byte() {1, 2, 3, 6, 7, 8, 9}),
                  "严格按每个分片的有效字节数合并，不越过边界")
            Check(Not HasStaging(Target), "成功后不残留暂存文件")
        Finally
            Cleanup(Root)
        End Try
    End Sub

    Private Sub TestShortSegmentKeepsTarget()
        Dim Root = NewRoot()
        Try
            Dim Part = WriteSegment(Root, "short", New Byte() {1, 2})
            Dim Target = Path.Combine(Root, "out.bin")
            File.WriteAllBytes(Target, New Byte() {42, 43})
            Dim Threw As Boolean = False
            Try
                DstDownloadFileAssembler.AssembleSegments(
                    Target, {New DstDownloadSegment(Part, 10)}, Function(PathName) Nothing)
            Catch ex As EndOfStreamException
                Threw = True
            End Try
            Check(Threw, "分片短于登记字节数时立即失败")
            Check(File.ReadAllBytes(Target).SequenceEqual(New Byte() {42, 43}), "短分片失败不替换原目标")
            Check(Not HasStaging(Target), "短分片失败清理暂存")
        Finally
            Cleanup(Root)
        End Try
    End Sub

    Private Sub TestValidationFailureAndRetry()
        Dim Root = NewRoot()
        Try
            Dim Part = WriteSegment(Root, "p", New Byte() {1, 2, 3, 4})
            Dim Target = Path.Combine(Root, "out.bin")
            File.WriteAllBytes(Target, New Byte() {88, 89})
            Dim Fail = DstDownloadFileAssembler.AssembleSegments(
                Target, {New DstDownloadSegment(Part, 4)},
                Function(PathName) "故意校验失败")
            Check(Fail = "故意校验失败", "校验回调失败时返回错误")
            Check(File.ReadAllBytes(Target).SequenceEqual(New Byte() {88, 89}), "校验失败不替换旧目标")
            Check(Not HasStaging(Target), "校验失败清理暂存")

            Dim Retry = DstDownloadFileAssembler.AssembleSegments(
                Target, {New DstDownloadSegment(Part, 4)},
                Function(PathName) Nothing)
            Check(Retry Is Nothing AndAlso File.ReadAllBytes(Target).SequenceEqual(New Byte() {1, 2, 3, 4}),
                  "修正后可直接重试并替换目标")
        Finally
            Cleanup(Root)
        End Try
    End Sub

    Private Sub TestCancellationKeepsTarget()
        Dim Root = NewRoot()
        Try
            Dim Part = WriteSegment(Root, "cancel", New Byte() {1, 2, 3, 4})
            Dim Target = Path.Combine(Root, "out.bin")
            File.WriteAllBytes(Target, New Byte() {77, 78})
            Dim Canceled As Boolean = False
            Try
                DstDownloadFileAssembler.AssembleSegments(
                    Target, {New DstDownloadSegment(Part, 4)},
                    Function(PathName) Nothing,
                    Function()
                        Canceled = True
                        Return True
                    End Function)
            Catch ex As OperationCanceledException
                '预期
            End Try
            Check(Canceled, "取消检查确实触发")
            Check(File.ReadAllBytes(Target).SequenceEqual(New Byte() {77, 78}), "取消时旧目标保持不变")
            Check(Not HasStaging(Target), "取消时清理暂存")
        Finally
            Cleanup(Root)
        End Try
    End Sub

    Private Sub TestFixedBufferForLargeAndUnknownLength()
        Dim Root = NewRoot()
        Try
            Dim Big(2 * 1024 * 1024 - 1) As Byte
            For i = 0 To Big.Length - 1
                Big(i) = CByte(i And 255)
            Next
            Dim Target = Path.Combine(Root, "big.bin")
            Using Tracking As New TrackingStream(Big)
                Dim Result = DstDownloadFileAssembler.AssembleStream(
                    Target, Tracking, -1, Function(PathName) Nothing)
                Check(Result Is Nothing, "未知长度流可直接流式落盘")
                Check(Tracking.MaxRequested <= DstDownloadFileAssembler.BufferSize,
                      "读取请求不超过固定 80 KB 缓冲区", $"最大请求 {Tracking.MaxRequested}")
            End Using
            Check(File.ReadAllBytes(Target).SequenceEqual(Big), "大文件流式合并后内容逐字节一致")
            Check(Not HasStaging(Target), "流式落盘不残留暂存")
        Finally
            Cleanup(Root)
        End Try
    End Sub

    Private Class TrackingStream
        Inherits MemoryStream
        Public Property MaxRequested As Integer = 0

        Public Sub New(Content As Byte())
            MyBase.New(Content, False)
        End Sub

        Public Overrides Function Read(Buffer As Byte(), Offset As Integer, Count As Integer) As Integer
            If Count > MaxRequested Then MaxRequested = Count
            Return MyBase.Read(Buffer, Offset, Count)
        End Function
    End Class

End Module
