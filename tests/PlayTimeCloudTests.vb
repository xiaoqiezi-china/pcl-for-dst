Imports System
Imports System.Collections.Generic
Imports Newtonsoft.Json.Linq

Module PlayTimeCloudTests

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
        Console.WriteLine("=== 游戏时长云端快照 ===")
        TestEmpty()
        TestSnapshot()
        TestSanitize()
        TestProtection()
        TestSnapshotParser()
        TestInvalidSnapshots()
        Console.WriteLine()
        Console.WriteLine($"通过 {Passed}，失败 {Failed}")
        Environment.ExitCode = If(Failed = 0, 0, 1)
    End Sub

    Private Sub TestEmpty()
        Dim Updated = New Date(2026, 12, 27, 7, 30, 0, DateTimeKind.Utc)
        Dim Snap = ModPlayTimeCloud.BuildSnapshot(Nothing, Updated)
        Check(ModPlayTimeCloud.CloudVariableKey = "mcPlayTime", "云变量名固定为 mcPlayTime")
        Check(Snap("schema").Value(Of Integer)() = 1, "schema 版本为 1")
        Check(Snap("updatedAt").Value(Of String)() = "2026-12-27T07:30:00Z", "updatedAt 使用 UTC ISO 8601")
        Check(Snap("totalSeconds").Value(Of Long)() = 0, "空数据总时长为 0")
        Check(Snap("launchCount").Value(Of Integer)() = 0, "空数据启动次数为 0")
        Check(Snap("versionCount").Value(Of Integer)() = 0, "空数据版本数为 0")
        Check(CType(Snap("versions"), JArray).Count = 0, "空数据 versions 为空数组")
        Dim Gtnh = CType(Snap("gtnh"), JObject)
        Check(Gtnh("totalSeconds").Value(Of Long)() = 0, "空数据 GTNH 总时长为 0")
        Check(Gtnh("versionCount").Value(Of Integer)() = 0, "空数据 GTNH 版本数为 0")
        Check(Gtnh("firstLaunchAt").Type = JTokenType.Null, "空数据 GTNH 首次启动为 null")
        Check(Gtnh("lastLaunchAt").Type = JTokenType.Null, "空数据 GTNH 最近启动为 null")
    End Sub

    Private Sub TestSnapshot()
        Dim Items As New List(Of ModPlayTimeCloud.PlayTimeCloudItem) From {
            New ModPlayTimeCloud.PlayTimeCloudItem With {
                .VersionKey = "c:\mc\versions\1.20.1-forge",
                .Name = "1.20.1-Forge",
                .IsGtnh = False,
                .TotalSeconds = 433444.4,
                .LaunchCount = 201,
                .LastSeconds = 1200.2,
                .FirstLaunch = Date.MinValue,
                .LastLaunch = New Date(2026, 12, 26, 13, 20, 0, DateTimeKind.Utc)
            },
            New ModPlayTimeCloud.PlayTimeCloudItem With {
                .VersionKey = "c:\mc\versions\gtnh-2.9.3",
                .Name = "GTNH 2.9.3",
                .IsGtnh = True,
                .TotalSeconds = 600123.5,
                .LaunchCount = 120,
                .LastSeconds = 3600,
                .FirstLaunch = New Date(2025, 2, 1, 12, 0, 0, DateTimeKind.Utc),
                .LastLaunch = New Date(2026, 12, 27, 6, 55, 0, DateTimeKind.Utc)
            },
            New ModPlayTimeCloud.PlayTimeCloudItem With {
                .VersionKey = "c:\mc\versions\gtnh-old",
                .Name = "GTNH Old",
                .IsGtnh = True,
                .TotalSeconds = 1000,
                .LaunchCount = 3,
                .LastSeconds = 0,
                .FirstLaunch = New Date(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                .LastLaunch = Date.MinValue
            }
        }
        Dim Updated = New Date(2026, 12, 27, 7, 30, 0, DateTimeKind.Utc)
        Dim Snap = ModPlayTimeCloud.BuildSnapshot(Items, Updated)

        Check(Snap("schema").Value(Of Integer)() = 1, "非空快照 schema 为 1")
        Check(Snap("updatedAt").Value(Of String)() = "2026-12-27T07:30:00Z", "非空快照 updatedAt 正确")
        Check(Snap("totalSeconds").Value(Of Long)() = 1034568, "总时长为各版本四舍五入后之和")
        Check(Snap("launchCount").Value(Of Integer)() = 324, "总启动次数正确")
        Check(Snap("versionCount").Value(Of Integer)() = 3, "版本数正确")

        Dim Gtnh = CType(Snap("gtnh"), JObject)
        Check(Gtnh("totalSeconds").Value(Of Long)() = 601124, "GTNH 总时长正确")
        Check(Gtnh("launchCount").Value(Of Integer)() = 123, "GTNH 启动次数正确")
        Check(Gtnh("versionCount").Value(Of Integer)() = 2, "GTNH 版本数正确")
        Check(Gtnh("firstLaunchAt").Value(Of String)() = "2024-01-01T00:00:00Z", "GTNH 首次启动取最早时间")
        Check(Gtnh("lastLaunchAt").Value(Of String)() = "2026-12-27T06:55:00Z", "GTNH 最近启动取最晚时间")

        Dim Versions = CType(Snap("versions"), JArray)
        Check(Versions.Count = 3, "versions 数量正确")
        Dim First = CType(Versions(0), JObject)
        Dim Second = CType(Versions(1), JObject)
        Dim Third = CType(Versions(2), JObject)
        Check(First("name").Value(Of String)() = "GTNH 2.9.3", "versions 按累计时长降序")
        Check(Second("name").Value(Of String)() = "1.20.1-Forge", "第二项排序正确")
        Check(Third("name").Value(Of String)() = "GTNH Old", "第三项排序正确")
        Check(First("isGtnh").Value(Of Boolean)(), "isGtnh 字段正确")
        Check(First("totalSeconds").Value(Of Long)() = 600124, "500 毫秒按 AwayFromZero 进位")
        Check(Second("firstLaunchAt").Type = JTokenType.Null, "缺失首次启动写 null")
        Check(Third("lastLaunchAt").Type = JTokenType.Null, "缺失最近启动写 null")
        Check(First("lastSeconds").Value(Of Long)() = 3600, "lastSeconds 正确")
        Check(Second("launchCount").Value(Of Integer)() = 201, "launchCount 正确")

        Dim FirstId = First("id").Value(Of String)()
        Check(FirstId = ModPlayTimeCloud.VersionId("c:\mc\versions\gtnh-2.9.3"), "版本 ID 与来源稳定对应")
        Check(FirstId.Length = 16 AndAlso FirstId.ToLowerInvariant() = FirstId, "版本 ID 为 16 位小写十六进制")
        Check(ModPlayTimeCloud.VersionId("a") <> ModPlayTimeCloud.VersionId("b"), "不同来源生成不同 ID")
        Check(ModPlayTimeCloud.VersionId("same") = ModPlayTimeCloud.VersionId("same"), "相同来源生成相同 ID")
        Check(Not First.ToString().Contains("c:\mc"), "快照不包含本机路径")
    End Sub

    Private Sub TestSanitize()
        Dim Items As New List(Of ModPlayTimeCloud.PlayTimeCloudItem) From {
            New ModPlayTimeCloud.PlayTimeCloudItem With {
                .VersionKey = "bad",
                .Name = "异常数据",
                .TotalSeconds = Double.NaN,
                .LaunchCount = -5,
                .LastSeconds = -10
            }
        }
        Dim Snap = ModPlayTimeCloud.BuildSnapshot(Items, New Date(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc))
        Dim Row = CType(CType(Snap("versions"), JArray)(0), JObject)
        Check(Row("totalSeconds").Value(Of Long)() = 0, "NaN 时长归零")
        Check(Row("lastSeconds").Value(Of Long)() = 0, "负数时长归零")
        Check(Row("launchCount").Value(Of Integer)() = 0, "负数启动次数归零")
    End Sub

    Private Sub TestProtection()
        Check(Not ModPlayTimeCloud.IsCloudSignificantlyHigher(100, 100), "云端不高于本地时不触发保护")
        Check(Not ModPlayTimeCloud.IsCloudSignificantlyHigher(50, 100), "云端低于本地时不触发保护")
        Check(Not ModPlayTimeCloud.IsCloudSignificantlyHigher(160, 100), "刚好高出容差 60 秒不触发保护")
        Check(ModPlayTimeCloud.IsCloudSignificantlyHigher(161, 100), "高出超过 60 秒触发数据保护")
        Check(ModPlayTimeCloud.IsCloudSignificantlyHigher(61, 0), "本地为空且云端超过 60 秒触发保护")
    End Sub

    Private Sub TestSnapshotParser()
        Dim ValidRoot As JObject = BuildValidCloudRoot()
        Dim Json As String = ValidRoot.ToString(Newtonsoft.Json.Formatting.None)
        Dim Snapshot As ModPlayTimeCloud.CloudSnapshot = Nothing
        Check(ModPlayTimeCloud.TryParseSnapshot(Json, Snapshot), "合法快照可以解析")
        Check(Snapshot IsNot Nothing AndAlso Snapshot.TotalSeconds = 1234, "解析根 totalSeconds")
        Check(Snapshot.Versions.Count = 2, "解析版本数组数量")
        Check(Snapshot.Versions(0).Name = "GTNH" AndAlso Snapshot.Versions(0).IsGtnh, "解析 GTNH 字段")
        Check(Snapshot.Versions(0).LaunchCount = 5 AndAlso Snapshot.Versions(0).LastSeconds = 60, "解析启动次数和上次时长")
        Check(Snapshot.Versions(0).FirstLaunch <> Date.MinValue, "解析首次启动时间")
        Check(Snapshot.Versions(1).FirstLaunch = Date.MinValue, "null 时间解析为 MinValue")
        Dim Total As Long = 0
        Check(ModPlayTimeCloud.TryReadTotalSeconds(Json, Total) AndAlso Total = 1234, "只读总时长")

        Dim EmptySnapshot = ModPlayTimeCloud.BuildSnapshot(Nothing, New Date(2026, 12, 27, 7, 30, 0, DateTimeKind.Utc))
        Dim EmptyParsed As ModPlayTimeCloud.CloudSnapshot = Nothing
        Check(ModPlayTimeCloud.ClassifySnapshot("", EmptyParsed) = ModPlayTimeCloud.CloudSnapshotParseState.Missing,
              "空字符串区分成云端不存在")
        Check(ModPlayTimeCloud.ClassifySnapshot(EmptySnapshot.ToString(Newtonsoft.Json.Formatting.None), EmptyParsed) =
              ModPlayTimeCloud.CloudSnapshotParseState.Valid AndAlso EmptyParsed.Versions.Count = 0,
              "合法空快照可被识别")
        Check(ModPlayTimeCloud.TryReadTotalSeconds(EmptySnapshot.ToString(Newtonsoft.Json.Formatting.None), Total) AndAlso Total = 0,
              "合法空快照只读总量为 0")
        Check(Not ModPlayTimeCloud.TryParseSnapshot("不是 JSON", Snapshot), "非法 JSON 解析失败")

        Dim NoRootTotal As String =
            "{""versions"":[{""id"":""a"",""name"":""A"",""totalSeconds"":10},{""id"":""b"",""name"":""B"",""totalSeconds"":20.6}]}"
        Check(ModPlayTimeCloud.TryReadTotalSeconds(NoRootTotal, Total) AndAlso Total = 31, "根缺少 totalSeconds 时用版本之和")
        Check(Not ModPlayTimeCloud.TryReadTotalSeconds("{""foo"":1}", Total), "缺少时长字段时解析失败")
        Check(Not ModPlayTimeCloud.TryReadTotalSeconds("{""schema"":2,""totalSeconds"":123}", Total),
              "未知 schema 不参与总量保护")
        Check(Not ModPlayTimeCloud.TryReadTotalSeconds("{""schema"":1,""totalSeconds"":""invalid""}", Total),
              "schema 1 的字符串总量视为非法")
    End Sub

    Private Function BuildValidCloudRoot() As JObject
        Return JObject.Parse(
            "{""schema"":1,""updatedAt"":""2026-12-27T07:30:00Z"",""totalSeconds"":1234,""launchCount"":7,""versionCount"":2," &
            """gtnh"":{""totalSeconds"":1000,""launchCount"":5,""versionCount"":1,""firstLaunchAt"":""2025-01-01T00:00:00Z"",""lastLaunchAt"":""2026-12-27T06:00:00Z""}," &
            """versions"":[" &
            "{""id"":""aaaaaaaaaaaaaaaa"",""name"":""GTNH"",""isGtnh"":true,""totalSeconds"":1000,""launchCount"":5,""lastSeconds"":60,""firstLaunchAt"":""2025-01-01T00:00:00Z"",""lastLaunchAt"":""2026-12-27T06:00:00Z""}," &
            "{""id"":""bbbbbbbbbbbbbbbb"",""name"":""普通版本"",""isGtnh"":false,""totalSeconds"":234,""launchCount"":2,""lastSeconds"":30,""firstLaunchAt"":null,""lastLaunchAt"":null}]}")
    End Function

    Private Sub CheckRejected(Mutated As JObject, Name As String)
        Dim Snapshot As ModPlayTimeCloud.CloudSnapshot = Nothing
        Check(ModPlayTimeCloud.ClassifySnapshot(Mutated.ToString(Newtonsoft.Json.Formatting.None), Snapshot) <>
              ModPlayTimeCloud.CloudSnapshotParseState.Valid, Name)
    End Sub

    Private Sub TestInvalidSnapshots()
        ' 任务书给出的三份原生负向样本
        Dim Snapshot As ModPlayTimeCloud.CloudSnapshot = Nothing
        Check(Not ModPlayTimeCloud.TryParseSnapshot(
            "[{""schema"":1,""totalSeconds"":7200,""versionCount"":2,""versions"":[{""id"":""a"",""name"":""A"",""totalSeconds"":3600}]}]", Snapshot),
            "版本数与数组长度不一致被拒绝")
        Check(Not ModPlayTimeCloud.TryParseSnapshot(
            "{""schema"":2,""totalSeconds"":7200,""versions"":[{""id"":""b"",""name"":""B"",""totalSeconds"":7200}]}", Snapshot),
            "未知 schema 快照被拒绝")
        Check(Not ModPlayTimeCloud.TryParseSnapshot(
            "{""schema"":1,""totalSeconds"":7200,""versions"":[{""id"":""a"",""name"":""A"",""totalSeconds"":""invalid""}]}", Snapshot),
            "版本时长不是数字被拒绝")

        ' 在完整合法快照上每次只改一个字段，确认每个关键约束都独立生效。
        Dim Sample As JObject
        Sample = CType(BuildValidCloudRoot().DeepClone(), JObject)
        Sample("versionCount") = 3
        CheckRejected(Sample, "versionCount 与 versions 数量不一致被拒绝")

        Sample = CType(BuildValidCloudRoot().DeepClone(), JObject)
        Sample("schema") = 2
        CheckRejected(Sample, "schema 被改成未来版本时被拒绝")

        Sample = CType(BuildValidCloudRoot().DeepClone(), JObject)
        Sample("schema") = "1"
        CheckRejected(Sample, "schema 不是整数时被拒绝")

        Sample = CType(BuildValidCloudRoot().DeepClone(), JObject)
        Sample.Remove("totalSeconds")
        CheckRejected(Sample, "缺少根 totalSeconds 被拒绝")

        Sample = CType(BuildValidCloudRoot().DeepClone(), JObject)
        Sample("totalSeconds") = 1235
        CheckRejected(Sample, "根总时长与版本之和不一致被拒绝")

        Sample = CType(BuildValidCloudRoot().DeepClone(), JObject)
        Sample("launchCount") = 8
        CheckRejected(Sample, "根启动次数与版本之和不一致被拒绝")

        Sample = CType(BuildValidCloudRoot().DeepClone(), JObject)
        Dim Rows = CType(Sample("versions"), JArray)
        CType(Rows(1), JObject)("id") = CType(Rows(0), JObject)("id")
        CheckRejected(Sample, "重复版本 ID 被拒绝")

        Sample = CType(BuildValidCloudRoot().DeepClone(), JObject)
        Rows = CType(Sample("versions"), JArray)
        CType(Rows(0), JObject).Remove("id")
        CheckRejected(Sample, "缺少版本 ID 被拒绝")

        Sample = CType(BuildValidCloudRoot().DeepClone(), JObject)
        Rows = CType(Sample("versions"), JArray)
        CType(Rows(0), JObject)("id") = "not-a-stable-id"
        CheckRejected(Sample, "非规范版本 ID 被拒绝")

        Sample = CType(BuildValidCloudRoot().DeepClone(), JObject)
        Rows = CType(Sample("versions"), JArray)
        CType(Rows(0), JObject)("totalSeconds") = "invalid"
        CheckRejected(Sample, "单版本时长为字符串时被拒绝")

        Sample = CType(BuildValidCloudRoot().DeepClone(), JObject)
        Rows = CType(Sample("versions"), JArray)
        CType(Rows(0), JObject)("totalSeconds") = -1
        CheckRejected(Sample, "负数时长被拒绝")

        Sample = CType(BuildValidCloudRoot().DeepClone(), JObject)
        Rows = CType(Sample("versions"), JArray)
        CType(Rows(0), JObject)("isGtnh") = "true"
        CheckRejected(Sample, "isGtnh 不是布尔值时被拒绝")

        Sample = CType(BuildValidCloudRoot().DeepClone(), JObject)
        Rows = CType(Sample("versions"), JArray)
        CType(Rows(0), JObject)("firstLaunchAt") = "not-time"
        CheckRejected(Sample, "非法时间字符串被拒绝")

        Sample = CType(BuildValidCloudRoot().DeepClone(), JObject)
        CType(Sample("gtnh"), JObject)("versionCount") = 2
        CheckRejected(Sample, "GTNH 聚合数量与版本不一致被拒绝")

        Sample = CType(BuildValidCloudRoot().DeepClone(), JObject)
        Sample.Remove("gtnh")
        CheckRejected(Sample, "缺少 GTNH 聚合块被拒绝")
    End Sub

End Module
