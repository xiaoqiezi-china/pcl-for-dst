' 游玩时长总表损坏保护与旧记录迁移回归测试。

Imports System.IO
Imports System.Linq
Imports System.Text
Imports Newtonsoft.Json.Linq

Module PlayTimeMigrationTests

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
        Console.WriteLine("=== 游戏时长旧记录迁移 ===")
        RunTest("不存在总表", AddressOf TestMissingStats)
        RunTest("启动和退出时间回读", AddressOf TestSessionTimes)
        RunTest("损坏总表保护", AddressOf TestCorruptStatsPreservesOriginalAndBackup)
        RunTest("Versions 类型错误", AddressOf TestWrongVersionsTypeIsCorrupt)
        RunTest("旧记录只读", AddressOf TestLegacyReadIsSideEffectFree)
        RunTest("提交后清理与重复启动", AddressOf TestCommitBeforeCleanupAndDuplicateStartup)
        RunTest("保存失败保留旧记录", AddressOf TestSaveFailureKeepsLegacy)
        RunTest("第二版本失败", AddressOf TestSecondVersionFailureKeepsBothCopies)

        Console.WriteLine()
        Console.WriteLine($"通过 {Passed}，失败 {Failed}")
        Environment.ExitCode = If(Failed = 0, 0, 1)
    End Sub

    Private Sub RunTest(Name As String, Work As Action)
        Try
            Work()
        Catch ex As Exception
            Failed += 1
            Console.WriteLine("  [异常] " & Name & "：" & ex.GetType().FullName & "：" & ex.Message)
            Console.WriteLine(ex.StackTrace)
        End Try
    End Sub

    Private Function NewRoot() As String
        Dim Root As String = Path.Combine(Path.GetTempPath(), "dst_playtime_migrate_" & Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(Root)
        Return Root
    End Function

    Private Sub Cleanup(Root As String)
        Try
            If Directory.Exists(Root) Then Directory.Delete(Root, True)
        Catch
        End Try
    End Sub

    Private Function LegacyPath(VersionPath As String) As String
        Return DstPlayTimeMigration.GetLegacyPath(VersionPath)
    End Function

    Private Sub WriteLegacy(VersionPath As String, TotalSeconds As Double, LaunchCount As Integer)
        Dim PathName As String = LegacyPath(VersionPath)
        Directory.CreateDirectory(Path.GetDirectoryName(PathName))
        Dim Json As New JObject From {
            {"TotalSeconds", TotalSeconds},
            {"LaunchCount", LaunchCount},
            {"LastSeconds", 42},
            {"LastEndTime", "2026-01-02T03:04:05.0000000+08:00"}
        }
        File.WriteAllText(PathName, Json.ToString(), New UTF8Encoding(False))
    End Sub

    Private Function EntryTotal(Stats As JObject, Key As String) As Double
        Dim Entry As JObject = TryCast(CType(Stats("Versions"), JObject)(Key), JObject)
        If Entry Is Nothing Then Return 0
        Dim Days As JObject = TryCast(Entry("Days"), JObject)
        Dim Total As Double = 0
        If Days IsNot Nothing Then
            For Each Pair In Days
                Total += Pair.Value.Value(Of Double)()
            Next
        End If
        Return Total
    End Function

    Private Sub TestMissingStats()
        Dim Root = NewRoot()
        Try
            Dim Stats = DstPlayTimeMigration.LoadStats(Path.Combine(Root, "PlayTimeStats.json"))
            Check(Stats IsNot Nothing AndAlso TryCast(Stats("Versions"), JObject) IsNot Nothing,
                  "不存在总表时返回合法空表")
        Finally
            Cleanup(Root)
        End Try
    End Sub

    Private Sub TestSessionTimes()
        Dim Root = NewRoot()
        Try
            Dim StatsPath = Path.Combine(Root, "PlayTimeStats.json")
            Dim Stats = DstPlayTimeMigration.LoadStats(StatsPath)
            Dim Row As New JObject From {
                {"FirstLaunchTime", "2027-01-01T11:59:45.0000000+08:00"},
                {"LastLaunchTime", "2027-01-01T20:43:58.0817130+08:00"},
                {"LaunchCount", 4}}
            Stats("Versions")("test") = Row
            DstPlayTimeMigration.SaveStats(StatsPath, Stats)
            Dim Saved = DstPlayTimeMigration.LoadStats(StatsPath)
            Check(JToken.DeepEquals(Stats, Saved), "启动时的时区与小数秒保持不变")
            Saved("Versions")("test")("LastEndTime") = "2027-01-01T12:54:55.0817130Z"
            Saved("Versions")("test")("LastSeconds") = 657
            DstPlayTimeMigration.SaveStats(StatsPath, Saved)
            Check(JToken.DeepEquals(Saved, DstPlayTimeMigration.LoadStats(StatsPath)), "退出时的 UTC 时间保持不变")
            Check(JToken.DeepEquals(Stats, DstPlayTimeMigration.LoadStats(StatsPath & ".bak")), "保留上次已验证的总表")
            Dim Running = DstPlayTimeMigration.ParseTimeJson("[{""Start"":""2027-01-01T20:43:58.0817130+08:00""}]")
            Check(Running(0)("Start").Type = JTokenType.String AndAlso
                  Running(0)("Start").ToString() = "2027-01-01T20:43:58.0817130+08:00", "接续会话保留原始时间和时区")
            Dim Rejected As Boolean = False
            Try
                DstPlayTimeMigration.ParseTimeJson("{""Versions"":{}}{}")
            Catch ex As Newtonsoft.Json.JsonException
                Rejected = True
            End Try
            Check(Rejected, "拒绝总表后的多余 JSON")
        Finally
            Cleanup(Root)
        End Try
    End Sub

    Private Sub TestCorruptStatsPreservesOriginalAndBackup()
        Dim Root = NewRoot()
        Try
            Dim StatsPath As String = Path.Combine(Root, "PlayTimeStats.json")
            Dim Broken As String = "{""Versions"": 这不是 JSON"
            File.WriteAllText(StatsPath, Broken, New UTF8Encoding(False))
            Dim Caught As Boolean = False
            Try
                DstPlayTimeMigration.LoadStats(StatsPath)
            Catch ex As InvalidDataException
                Caught = True
            End Try
            Check(Caught, "损坏总表抛出可识别异常")
            Check(File.ReadAllText(StatsPath, Encoding.UTF8) = Broken, "损坏总表原文件保持不变")
            Dim Backups = Directory.GetFiles(Root, "PlayTimeStats.corrupt-*.bak", SearchOption.TopDirectoryOnly)
            Check(Backups.Length = 1, "损坏总表生成一份恢复副本")
            If Backups.Length > 0 Then
                Check(File.ReadAllText(Backups(0), Encoding.UTF8) = Broken, "恢复副本内容与原损坏文件一致")
            End If
        Finally
            Cleanup(Root)
        End Try
    End Sub

    Private Sub TestWrongVersionsTypeIsCorrupt()
        Dim Root = NewRoot()
        Try
            Dim StatsPath As String = Path.Combine(Root, "PlayTimeStats.json")
            Dim Broken As String = "{""Versions"":[]}"
            File.WriteAllText(StatsPath, Broken, New UTF8Encoding(False))
            Dim Caught As Boolean = False
            Try
                DstPlayTimeMigration.LoadStats(StatsPath)
            Catch ex As InvalidDataException
                Caught = True
            End Try
            Check(Caught, "Versions 类型错误被当作损坏总表")
            Check(File.ReadAllText(StatsPath, Encoding.UTF8) = Broken, "Versions 类型错误不覆盖原文件")
            Check(Directory.GetFiles(Root, "PlayTimeStats.corrupt-*.bak").Length = 1,
                  "Versions 类型错误也保留恢复副本")
        Finally
            Cleanup(Root)
        End Try
    End Sub

    Private Sub TestLegacyReadIsSideEffectFree()
        Dim Root = NewRoot()
        Try
            Dim Version = Path.Combine(Root, "versions", "GTNH")
            WriteLegacy(Version, 1234.5, 7)
            Dim LegacyPath As String = ""
            Dim Entry = DstPlayTimeMigration.ReadLegacyEntry(Version, LegacyPath)
            Check(Entry IsNot Nothing, "可读取旧版 PlayTime.json")
            Check(File.Exists(LegacyPath), "读取旧记录不会删除原文件")
            Check(Entry.Value(Of Boolean)("LegacyMigrated"), "读取结果带迁移标记")
            Check(Entry.Value(Of Integer)("LaunchCount") = 7, "读取旧启动次数")
            Check(Entry.Value(Of String)("LastEndTime") = "2026-01-02T03:04:05.0000000+08:00", "旧记录时间不被转成本地日期格式")
            Dim Days = CType(Entry("Days"), JObject)
            Check(Days.Count = 1 AndAlso
                  Math.Abs(Days.Properties()(0).Value.Value(Of Double)() - 1234.5) < 0.001, "读取旧总时长")
        Finally
            Cleanup(Root)
        End Try
    End Sub

    Private Sub TestCommitBeforeCleanupAndDuplicateStartup()
        Dim Root = NewRoot()
        Try
            Dim StatsPath As String = Path.Combine(Root, "PlayTimeStats.json")
            Dim Version = Path.Combine(Root, "versions", "PackA")
            WriteLegacy(Version, 3600, 3)
            Dim Key As String = "packa"
            Dim Stats = DstPlayTimeMigration.LoadStats(StatsPath)
            Dim LegacyPath As String = ""
            Check(DstPlayTimeMigration.MergeLegacyVersion(Stats, Version, Key, "PackA", LegacyPath),
                  "首次迁移把旧记录并入内存总表")
            DstPlayTimeMigration.SaveStats(StatsPath, Stats)
            Check(File.Exists(StatsPath), "总表提交成功")
            Check(File.Exists(LegacyPath), "提交总表本身不删除旧文件")

            ' 模拟提交后清理前退出：重启后旧文件仍在，总表已有标记。
            Dim Reloaded = DstPlayTimeMigration.LoadStats(StatsPath)
            Dim RetryLegacy As String = ""
            Dim AddedAgain = DstPlayTimeMigration.MergeLegacyVersion(Reloaded, Version, Key, "PackA", RetryLegacy)
            Check(Not AddedAgain, "重启后不会重复累加已迁移记录")
            Check(Math.Abs(EntryTotal(Reloaded, Key) - 3600) < 0.001, "重复启动后总时长没有翻倍")
            Check(RetryLegacy <> "" AndAlso File.Exists(RetryLegacy), "重启后识别待清理旧文件")

            Using Lock As New FileStream(RetryLegacy, FileMode.Open, FileAccess.Read, FileShare.Read)
                Check(Not DstPlayTimeMigration.DeleteLegacyIfCommitted(RetryLegacy, StatsPath, Key),
                      "旧文件被占用时清理失败并保留")
            End Using
            Check(File.Exists(RetryLegacy), "清理失败后旧文件仍在")
            Check(DstPlayTimeMigration.DeleteLegacyIfCommitted(RetryLegacy, StatsPath, Key),
                  "解除占用后清理成功")
            Check(Not File.Exists(RetryLegacy), "清理成功后才删除旧文件")

            Dim After = DstPlayTimeMigration.LoadStats(StatsPath)
            Dim EmptyLegacy As String = ""
            Check(Not DstPlayTimeMigration.MergeLegacyVersion(After, Version, Key, "PackA", EmptyLegacy),
                  "重复启动扫描仍不重复累加")
            Check(Math.Abs(EntryTotal(After, Key) - 3600) < 0.001, "重复扫描不会翻倍")
        Finally
            Cleanup(Root)
        End Try
    End Sub

    Private Sub TestSaveFailureKeepsLegacy()
        Dim Root = NewRoot()
        Try
            Dim StatsPath As String = Path.Combine(Root, "PlayTimeStats.json")
            File.WriteAllText(StatsPath, "{""Versions"":{}}", New UTF8Encoding(False))
            Dim OldBytes As Byte() = File.ReadAllBytes(StatsPath)
            Dim Version = Path.Combine(Root, "versions", "PackB")
            WriteLegacy(Version, 1200, 2)
            Dim Stats = DstPlayTimeMigration.LoadStats(StatsPath)
            Dim LegacyPath As String = ""
            DstPlayTimeMigration.MergeLegacyVersion(Stats, Version, "packb", "PackB", LegacyPath)

            Dim Failed As Boolean = False
            Using Lock As New FileStream(StatsPath, FileMode.Open, FileAccess.Read, FileShare.None)
                Try
                    DstPlayTimeMigration.SaveStats(StatsPath, Stats)
                Catch ex As IOException
                    Failed = True
                End Try
            End Using
            Check(Failed, "总表保存失败时向上报错")
            Check(File.ReadAllBytes(StatsPath).SequenceEqual(OldBytes), "保存失败后总表原件不变")
            Check(File.Exists(LegacyPath), "保存失败时旧记录保持完整")
        Finally
            Cleanup(Root)
        End Try
    End Sub

    Private Sub TestSecondVersionFailureKeepsBothCopies()
        Dim Root = NewRoot()
        Try
            Dim StatsPath As String = Path.Combine(Root, "PlayTimeStats.json")
            Dim GoodVersion = Path.Combine(Root, "versions", "Good")
            Dim BadVersion = Path.Combine(Root, "versions", "Bad")
            WriteLegacy(GoodVersion, 300, 1)
            Dim BadLegacy As String = LegacyPath(BadVersion)
            Directory.CreateDirectory(Path.GetDirectoryName(BadLegacy))
            File.WriteAllText(BadLegacy, "{ 坏文件", New UTF8Encoding(False))

            Dim Stats = DstPlayTimeMigration.LoadStats(StatsPath)
            Dim GoodLegacy As String = ""
            Check(DstPlayTimeMigration.MergeLegacyVersion(Stats, GoodVersion, "good", "Good", GoodLegacy),
                  "第一个版本正常加入总表")
            Dim BadFailed As Boolean = False
            Dim BadOutPath As String = ""
            Try
                DstPlayTimeMigration.MergeLegacyVersion(Stats, BadVersion, "bad", "Bad", BadOutPath)
            Catch ex As InvalidDataException
                BadFailed = True
            End Try
            Check(BadFailed, "第二个旧记录损坏时单独报错，不清空已处理内容")
            DstPlayTimeMigration.SaveStats(StatsPath, Stats)
            Check(File.Exists(GoodLegacy), "批量未收尾前不删除第一条旧记录")
            Check(File.Exists(BadLegacy), "损坏的第二条旧记录完整保留")
            Check(DstPlayTimeMigration.DeleteLegacyIfCommitted(GoodLegacy, StatsPath, "good"),
                  "成功提交的旧记录可单独清理")
            Check(File.Exists(BadLegacy), "清理成功记录不碰失败记录")
            Dim Reloaded = DstPlayTimeMigration.LoadStats(StatsPath)
            Check(Reloaded("Versions")("good") IsNot Nothing, "已迁移数据留在总表")
            Check(Reloaded("Versions")("bad") Is Nothing, "失败版本不会写入空或假数据")
        Finally
            Cleanup(Root)
        End Try
    End Sub

End Module
