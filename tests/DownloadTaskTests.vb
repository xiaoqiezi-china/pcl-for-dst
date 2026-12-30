Imports System
Imports System.Collections.Generic
Imports System.IO
Imports System.Text

Module DownloadTaskTests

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
        Console.WriteLine("=== 下载任务配置 ===")
        TestGuessAndSanitize()
        TestValidateFileName()
        TestAvailableFileName()
        TestHeaders()
        TestSpeedLimit()
        TestThreadCount()
        TestGitHubDownloadDetection()
        Console.WriteLine()
        Console.WriteLine($"通过 {Passed}，失败 {Failed}")
        Environment.ExitCode = If(Failed = 0, 0, 1)
    End Sub

    Private Sub TestGuessAndSanitize()
        Check(DstDownloadTask.GuessFileName("https://example.com/files/test%20file.zip?token=1") = "test file.zip", "提取 URL 文件名并解码查询串")
        Check(DstDownloadTask.GuessFileName("https://example.com/download?id=1") = "download.bin", "无路径文件名时回退")
        Check(DstDownloadTask.GuessFileName("https://example.com/file?a=1#part") = "file.bin", "无扩展名时补 .bin")
        Check(DstDownloadTask.SanitizeFileName("a:b*c?.txt") = "a_b_c_.txt", "清理非法文件名字符")
        Check(DstDownloadTask.SanitizeFileName("name. ") = "name", "清理尾部空格与句点")
    End Sub

    Private Sub TestValidateFileName()
        Check(DstDownloadTask.ValidateFileName("") <> "", "空文件名被拒绝")
        Check(DstDownloadTask.ValidateFileName("normal file.zip") = "", "普通文件名通过")
        Check(DstDownloadTask.ValidateFileName("a:b.txt") <> "", "冒号文件名被拒绝")
        Check(DstDownloadTask.ValidateFileName("CON") <> "", "Windows 保留名被拒绝")
        Check(DstDownloadTask.ValidateFileName("CON.txt") <> "", "带扩展名的保留名被拒绝")
        Check(DstDownloadTask.ValidateFileName("trail.") <> "", "句点结尾被拒绝")
    End Sub

    Private Sub TestAvailableFileName()
        Dim Folder As String = Path.Combine(Path.GetTempPath(), "DstDownloadTaskTests-" & Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(Folder)
        Try
            File.WriteAllText(Path.Combine(Folder, "demo.zip"), "x")
            File.WriteAllText(Path.Combine(Folder, "demo (1).zip"), "x")
            Dim Name As String = DstDownloadTask.GetAvailableFileName(Folder, "demo.zip")
            Check(Name = "demo (2).zip", "同名文件不覆盖并递增序号", Name)
            Check(DstDownloadTask.GetAvailableFileName(Folder, "fresh.bin") = "fresh.bin", "不存在同名文件时保留原名")
        Finally
            Try
                Directory.Delete(Folder, True)
            Catch
            End Try
        End Try
    End Sub

    Private Sub TestHeaders()
        Dim Headers As Dictionary(Of String, String) = Nothing
        Dim ErrText As String = ""
        Dim Text As String = "# 注释" & vbCrLf &
                             "Referer: https://example.com/" & vbCrLf &
                             "Authorization: Bearer token" & vbCrLf &
                             "referer: https://override.example/" & vbCrLf & vbCrLf
        Check(DstDownloadTask.ParseHeaders(Text, Headers, ErrText), "合法请求头解析成功", ErrText)
        Check(Headers.Count = 2, "重复名称按忽略大小写合并")
        Check(Headers("Referer") = "https://override.example/", "后出现的同名请求头覆盖旧值")
        Check(Headers("authorization") = "Bearer token", "请求头名称不区分大小写")

        Check(Not DstDownloadTask.ParseHeaders("NoColonLine", Headers, ErrText) AndAlso ErrText.Contains("缺少冒号"), "缺少冒号时报告错误")
        Check(Not DstDownloadTask.ParseHeaders("Bad Name: value", Headers, ErrText) AndAlso ErrText.Contains("不合法"), "非法头名称被拒绝")
        Check(Not DstDownloadTask.ParseHeaders("Range: bytes=0-10", Headers, ErrText) AndAlso ErrText.Contains("下载引擎管理"), "由引擎管理的分段头被拒绝")
        Check(Not DstDownloadTask.ParseHeaders("Accept-Encoding: gzip", Headers, ErrText), "Accept-Encoding 被拒绝")
    End Sub

    Private Sub TestSpeedLimit()
        Dim Bytes As Long = -1
        Dim ErrText As String = ""
        Check(DstDownloadTask.ParseSpeedLimitKb("", Bytes, ErrText) AndAlso Bytes = 0, "空白限速表示跟随全局")
        Check(DstDownloadTask.ParseSpeedLimitKb("512", Bytes, ErrText) AndAlso Bytes = 512L * 1024, "整数 KB/s 换算正确")
        Check(DstDownloadTask.ParseSpeedLimitKb("1.5", Bytes, ErrText) AndAlso Bytes = 1536L, "小数 KB/s 换算正确")
        Check(Not DstDownloadTask.ParseSpeedLimitKb("0", Bytes, ErrText), "零限速被拒绝")
        Check(Not DstDownloadTask.ParseSpeedLimitKb("0.5", Bytes, ErrText), "低于 1 KB/s 的限速被拒绝")
        Check(Not DstDownloadTask.ParseSpeedLimitKb("-8", Bytes, ErrText), "负限速被拒绝")
        Check(Not DstDownloadTask.ParseSpeedLimitKb("abc", Bytes, ErrText), "非数字限速被拒绝")
    End Sub

    Private Sub TestThreadCount()
        Dim Count As Integer = -1
        Dim ErrText As String = ""
        Check(DstDownloadTask.ParseThreadCount("", Count, ErrText) AndAlso Count = 0, "空白线程数跟随全局")
        Check(DstDownloadTask.ParseThreadCount("64", Count, ErrText) AndAlso Count = 64, "正常线程数解析成功")
        Check(DstDownloadTask.ParseThreadCount("1", Count, ErrText) AndAlso Count = 1, "最小线程数通过")
        Check(DstDownloadTask.ParseThreadCount("256", Count, ErrText) AndAlso Count = 256, "最大线程数通过")
        Check(Not DstDownloadTask.ParseThreadCount("0", Count, ErrText), "零线程被拒绝")
        Check(Not DstDownloadTask.ParseThreadCount("257", Count, ErrText), "超过上限的线程数被拒绝")
        Check(Not DstDownloadTask.ParseThreadCount("8.5", Count, ErrText), "小数线程数被拒绝")
    End Sub

    Private Sub TestGitHubDownloadDetection()
        Check(DstDownloadTask.IsGitHubDownloadUrl("https://github.com/owner/repo/releases/download/v1/app.exe"),
              "GitHub Release 下载识别为可多线程")
        Check(DstDownloadTask.IsGitHubDownloadUrl("https://ghfast.top/https://github.com/owner/repo/releases/download/v1/app.exe"),
              "前置 GitHub 地址的加速镜像同样识别为可多线程")
        Check(DstDownloadTask.IsGitHubDownloadUrl("https://raw.githubusercontent.com/owner/repo/main/file.txt"),
              "githubusercontent 下载识别为可多线程")
        Check(Not DstDownloadTask.IsGitHubDownloadUrl("https://example.com/files/app.exe"),
              "普通下载源不误判为 GitHub")
        Check(Not DstDownloadTask.IsGitHubDownloadUrl(""), "空地址不识别为 GitHub")
    End Sub

End Module
