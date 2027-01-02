' 云端游戏时长恢复到本地的映射与保护回归测试。

Imports System.IO
Imports System.Linq
Imports System.Text
Imports Newtonsoft.Json.Linq

Module PlayTimeRestoreTests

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
        Console.WriteLine("=== 云端时长恢复映射 ===")
        RunTest("覆盖前检查", AddressOf TestRestorePreconditions)
        RunTest("含启动时间的云端快照落盘和回读", AddressOf TestRestoreRoundTrip)
        RunTest("稳定 ID 与未安装版本", AddressOf TestStableIdAndUninstalledFallback)
        RunTest("保留每日明细", AddressOf TestPreservesDailyDetailWithoutFakeDate)
        RunTest("同名不同 ID", AddressOf TestSameNameDifferentIdsDoNotOverwrite)
        RunTest("无路径版本稳定键", AddressOf TestNoPathVersionsUseStableKeys)
        RunTest("唯一名称兜底", AddressOf TestUniqueNameFallbackOnlyWhenUnoccupied)
        RunTest("总量不一致", AddressOf TestTotalMismatchRejected)
        RunTest("合法空快照", AddressOf TestLegalEmptySnapshot)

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

    Private Function BuildSnapshot(ParamArray Items() As ModPlayTimeCloud.PlayTimeCloudItem) As ModPlayTimeCloud.CloudSnapshot
        Dim Snapshot As ModPlayTimeCloud.CloudSnapshot = Nothing
        Dim Json = ModPlayTimeCloud.BuildSnapshot(Items, New Date(2026, 12, 27, 7, 30, 0, DateTimeKind.Utc))
        If Not ModPlayTimeCloud.TryParseSnapshot(Json.ToString(), Snapshot) Then Throw New Exception("测试快照无法解析")
        Return Snapshot
    End Function

    Private Function Item(Key As String, Name As String, Seconds As Long) As ModPlayTimeCloud.PlayTimeCloudItem
        Return New ModPlayTimeCloud.PlayTimeCloudItem With {
            .VersionKey = Key,
            .Name = Name,
            .TotalSeconds = Seconds,
            .LaunchCount = 2
        }
    End Function

    Private Function Existing(ParamArray Rows() As JProperty) As JObject
        Return New JObject From {{"Versions", New JObject(Rows)}}
    End Function

    Private Function Entry(Name As String, Path As String, Days As JObject) As JObject
        Return New JObject From {
            {"Name", Name},
            {"Path", Path},
            {"Days", Days}
        }
    End Function

    Private Sub TestRestorePreconditions()
        Check(DstPlayTimeCloudRestore.ValidateRestoreAllowed(True, True).Contains("正在运行"),
              "游戏运行中拒绝覆盖")
        Check(DstPlayTimeCloudRestore.ValidateRestoreAllowed(False, False).Contains("损坏"),
              "本地统计不可读时拒绝覆盖")
        Check(DstPlayTimeCloudRestore.ValidateRestoreAllowed(False, True) = "",
              "无运行会话且本地可读时允许恢复")
    End Sub

    Private Sub TestRestoreRoundTrip()
        Dim Root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "dpcl-restore-" & Guid.NewGuid().ToString("N")))
        Try
            Dim StatsPath = Path.Combine(Root.FullName, "PlayTimeStats.json")
            Dim Key = "c:\mc\versions\Test"
            Dim Stats = Existing(New JProperty(Key, Entry("Test", Key, New JObject())))
            DstPlayTimeMigration.SaveStats(StatsPath, Stats)
            Dim Cloud = Item(Key, "Test", 657)
            Cloud.FirstLaunch = New Date(2027, 1, 1, 11, 59, 45, DateTimeKind.Local)
            Cloud.LastLaunch = New Date(2027, 1, 1, 20, 43, 58, DateTimeKind.Local)
            Dim Snapshot = BuildSnapshot(Cloud)
            For i = 1 To 2
                Stats("Versions") = DstPlayTimeCloudRestore.BuildRestoredVersions(Stats, Snapshot, Nothing)
                DstPlayTimeMigration.SaveStats(StatsPath, Stats)
                Dim Saved = DstPlayTimeMigration.LoadStats(StatsPath)
                Check(JToken.DeepEquals(Stats, Saved), "恢复后总表逐字段一致")
                Check(Saved("Versions")(Key)("AdjustmentSeconds").Value(Of Double)() = 657, "重复恢复时总时长保持不变")
                Check(Saved("Versions")(Key)("FirstLaunchTime").Type = JTokenType.String AndAlso
                      Saved("Versions")(Key)("LastLaunchTime").Type = JTokenType.String, "首次和最后启动时间保持字符串")
                Stats = Saved
            Next
        Finally
            Root.Delete(True)
        End Try
    End Sub

    Private Sub TestStableIdAndUninstalledFallback()
        Dim LocalKey As String = "c:\mc\versions\PackA"
        Dim Snapshot = BuildSnapshot(
            Item(LocalKey, "PackA", 500),
            Item("c:\mc\versions\MissingPack", "MissingPack", 300))
        Dim Stats = Existing(New JProperty(LocalKey,
            Entry("PackA", LocalKey, New JObject From {{"2026-01-01", 500}})))
        Dim Installed = {New DstCloudRestoreInstalled With {
            .Id = ModPlayTimeCloud.VersionId(LocalKey),
            .Name = "PackA",
            .Key = LocalKey,
            .Path = LocalKey & "\"
        }}

        Dim Restored = DstPlayTimeCloudRestore.BuildRestoredVersions(Stats, Snapshot, Installed)
        Check(Restored.Count = 2, "恢复后条数与云端快照一致")
        Check(Restored(LocalKey) IsNot Nothing AndAlso Restored(LocalKey)("Path").ToString() = LocalKey & "\",
              "稳定 ID 命中本地条目并使用已安装路径")
        Dim UninstalledId As String = ModPlayTimeCloud.VersionId("c:\mc\versions\MissingPack")
        Dim UninstalledKey As String = "cloud:" & UninstalledId
        Check(Restored(UninstalledKey) IsNot Nothing, "未安装版本保留云端原 ID 作为稳定键")
        Check(Restored(UninstalledKey)("Path").ToString() = "", "未安装版本不伪造本机路径")
    End Sub

    Private Sub TestPreservesDailyDetailWithoutFakeDate()
        Dim LocalKey As String = "c:\mc\versions\Daily"
        Dim Snapshot = BuildSnapshot(Item(LocalKey, "Daily", 1500))
        Dim Stats = Existing(New JProperty(LocalKey,
            Entry("Daily", LocalKey, New JObject From {{"2026-01-01", 1000}})))
        Dim Restored = DstPlayTimeCloudRestore.BuildRestoredVersions(Stats, Snapshot, Nothing)
        Dim Row As JObject = CType(Restored(LocalKey), JObject)
        Check(CType(Row("Days"), JObject).Count = 1 AndAlso Row("Days")("2026-01-01").Value(Of Integer)() = 1000,
              "保留本地可确认的每日明细")
        Check(Math.Abs(Row.Value(Of Double)("AdjustmentSeconds") - 500) < 0.001,
              "累计差值单独记录，不伪造日期")
    End Sub

    Private Sub TestSameNameDifferentIdsDoNotOverwrite()
        Dim LocalKey As String = "c:\mc\versions\SameA"
        Dim Snapshot = BuildSnapshot(
            Item(LocalKey, "同名版本", 700),
            Item("c:\mc\versions\SameB", "同名版本", 400))
        Dim Stats = Existing(New JProperty(LocalKey,
            Entry("同名版本", LocalKey, New JObject From {{"2026-02-02", 700}})))
        Dim Restored = DstPlayTimeCloudRestore.BuildRestoredVersions(Stats, Snapshot, Nothing)
        Dim SecondKey As String = "cloud:" & ModPlayTimeCloud.VersionId("c:\mc\versions\SameB")
        Check(Restored.Count = 2, "同名不同 ID 的两个版本分别保留")
        Check(Restored(LocalKey) IsNot Nothing AndAlso Restored(SecondKey) IsNot Nothing,
              "稳定 ID 命中的本地条目不被同名条目覆盖")
        Check(Restored(LocalKey)("Name").ToString() = "同名版本" AndAlso
              Restored(SecondKey)("Name").ToString() = "同名版本",
              "两个同名版本均保留各自名称")
    End Sub

    Private Sub TestUniqueNameFallbackOnlyWhenUnoccupied()
        Dim LocalKey As String = "local-old-key"
        Dim Snapshot = BuildSnapshot(Item("remote-new-key", "唯一名称", 800))
        Dim Stats = Existing(New JProperty(LocalKey,
            Entry("唯一名称", LocalKey, New JObject From {{"2026-03-03", 800}})))
        Dim Restored = DstPlayTimeCloudRestore.BuildRestoredVersions(Stats, Snapshot, Nothing)
        Check(Restored(LocalKey) IsNot Nothing, "名称全局唯一且本地未占用时可兜底匹配")
        Check(Restored(LocalKey)("Days")("2026-03-03") IsNot Nothing, "名称兜底仍保留本地每日明细")
        Check(Restored("cloud:" & ModPlayTimeCloud.VersionId("remote-new-key")) Is Nothing,
              "名称兜底成功时不额外创建云端空条目")
    End Sub

    Private Sub TestNoPathVersionsUseStableKeys()
        Dim Snapshot = BuildSnapshot(
            Item("remote-a", "无路径 A", 10),
            Item("remote-b", "无路径 B", 20))
        Dim First = DstPlayTimeCloudRestore.BuildRestoredVersions(Existing(), Snapshot, Nothing)
        Dim Second = DstPlayTimeCloudRestore.BuildRestoredVersions(Existing(), Snapshot, Nothing)
        Dim Keys = First.Properties().Select(Function(P) P.Name).ToList()
        Check(Keys.Count = 2 AndAlso Keys.Distinct(StringComparer.OrdinalIgnoreCase).Count() = 2,
              "两个无路径版本使用不同稳定键")
        Check(Keys.All(Function(K) K.StartsWith("cloud:", StringComparison.Ordinal)) AndAlso
              Keys.All(Function(K) First(K)("Path").ToString() = ""),
              "无路径版本不生成空路径冲突项")
        Check(First.Properties().Select(Function(P) P.Name).SequenceEqual(
              Second.Properties().Select(Function(P) P.Name)),
              "重复恢复不会对同一条云端版本生成新键")
    End Sub

    Private Sub TestTotalMismatchRejected()
        Dim Snapshot = BuildSnapshot(Item("k", "N", 100))
        Snapshot.TotalSeconds = 101
        Dim Stats = Existing()
        Dim Threw As Boolean = False
        Try
            DstPlayTimeCloudRestore.BuildRestoredVersions(Stats, Snapshot, Nothing)
        Catch ex As InvalidDataException
            Threw = True
        End Try
        Check(Threw, "映射后总量与快照不一致时拒绝写入")
    End Sub

    Private Sub TestLegalEmptySnapshot()
        Dim Snapshot = BuildSnapshot()
        Dim Restored = DstPlayTimeCloudRestore.BuildRestoredVersions(Existing(), Snapshot, Nothing)
        Check(Restored.Count = 0, "合法空快照恢复为空统计表")
    End Sub

End Module
