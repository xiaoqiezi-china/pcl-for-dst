Imports System.Threading

Module GameLogTests
    Private Sub Check(Condition As Boolean, Name As String)
        If Not Condition Then Throw New Exception("日志管理：" & Name)
    End Sub

    Sub Main()
        Dim Root = Path.Combine(Path.GetTempPath(), "dpcl-logs-" & Guid.NewGuid().ToString("N"))
        Dim Logs = Directory.CreateDirectory(Path.Combine(Root, "logs")).FullName
        Dim Reports = Directory.CreateDirectory(Path.Combine(Root, "crash-reports")).FullName
        Dim Latest = Path.Combine(Logs, "latest.log")
        Dim Archive = Path.Combine(Logs, "2026-12-31-1.log.gz")
        Dim Text = "[10:12:44] [main/ERROR]: 测试" & vbLf & "Caused by: java.lang.IllegalStateException" &
                   vbCrLf & "    at render(Main.java:16)"
        Dim Token = CancellationToken.None
        Try
            File.WriteAllText(Latest, Text, Encoding.UTF8)
            File.WriteAllText(Path.Combine(Logs, "debug.log"), "", New UTF8Encoding(False))
            File.WriteAllText(Path.Combine(Logs, "ignore.json"), "{}")
            File.WriteAllText(Path.Combine(Root, "hs_err_pid1234.log"), "JVM")
            File.WriteAllText(Path.Combine(Root, "options.txt"), "ignore")
            File.WriteAllText(Path.Combine(Reports, "crash-1.txt"), Text, Encoding.GetEncoding(936))
            Dim Entries = DstGameLogs.Scan(Root, Token)
            Check(Entries.Count = 4 AndAlso Entries.FindAll(Function(E) E.IsCrash).Count = 2, "分类和无关文件")
            Check(DstGameLogs.ReadSnapshot(Path.Combine(Logs, "debug.log"), Token).Text = "", "空文件")
            Check(DstGameLogs.ReadSnapshot(Path.Combine(Reports, "crash-1.txt"), Token).Text = Text, "GBK")
            Using Locked = New FileStream(Latest, FileMode.Open, FileAccess.Write, FileShare.Read)
                Check(DstGameLogs.ReadSnapshot(Latest, Token).Text = Text, "游戏仍在写入的 UTF-8 文件")
            End Using
            Dim Big = New String("X"c, DstGameLogs.PreviewBytes + 97) & vbLf & Text
            File.WriteAllText(Latest, Big)
            Using Zip As New GZipStream(File.Create(Archive), CompressionMode.Compress)
                Dim Data = Encoding.UTF8.GetBytes(Big)
                Zip.Write(Data, 0, Data.Length)
            End Using
            For Each Source In {Latest, Archive}
                Dim Snapshot = DstGameLogs.ReadSnapshot(Source, Token)
                Check(Snapshot.Truncated AndAlso Snapshot.CanLoadFull AndAlso Snapshot.Text = Text, "超长日志尾部：" & Source)
                Check(DstGameLogs.ReadSnapshot(Source, Token, True).Text = Big, "手动载入全文：" & Source)
            Next
            Dim Target = Path.Combine(Root, "copy.log.gz")
            DstGameLogs.Export(Archive, Target)
            Check(Convert.ToBase64String(File.ReadAllBytes(Archive)) = Convert.ToBase64String(File.ReadAllBytes(Target)), "原件复制")
            Dim Edited = Path.Combine(Root, "edited.log")
            DstGameLogs.Export(Latest, Edited, Text)
            Check(File.ReadAllText(Edited) = Text AndAlso File.ReadAllText(Latest) = Big, "另存文本保留原件")
            Try
                DstGameLogs.Export(Latest, Latest, "overwrite")
                Throw New Exception("未拒绝覆盖原件")
            Catch ex As IOException
            End Try
            Check(DstGameLogs.FindAll("a.B a.b aab", "a.b", Token).ToArray()(1) = 4, "忽略大小写的字面量搜索")
            Check(DstGameLogs.FindAll(Text, "", Token).Count = 0, "空搜索")
            Check(DstGameLogs.Tokens.Matches(Text).Count = 6, "时间、日志级别、异常与堆栈")
            Try
                DstGameLogs.ReadSnapshot(Latest, New CancellationToken(True))
                Throw New Exception("已取消仍继续读取")
            Catch ex As OperationCanceledException
            End Try
            Console.WriteLine("GameLogTests 全部通过")
        Finally
            Directory.Delete(Root, True)
        End Try
    End Sub
End Module
