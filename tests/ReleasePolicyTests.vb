' 发布标签与自动更新决策的本地回归测试（不访问 GitHub）。

Imports System

Module ReleasePolicyTests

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
        Console.WriteLine("=== 发布标签与更新策略 ===")
        TestReleaseTagSamples()
        TestReleaseJsonParsing()
        TestVersionOrdering()
        TestDownloadDecisions()

        Console.WriteLine()
        Console.WriteLine($"通过 {Passed}，失败 {Failed}")
        Environment.ExitCode = If(Failed = 0, 0, 1)
    End Sub

    Private Sub TestReleaseTagSamples()
        Dim Tag = DstReleasePolicy.ParseTag("1.3.2", "1.3.2")
        Check(Tag.Valid AndAlso Tag.Kind = DstReleaseTagKind.Formal AndAlso Tag.CoreVersion = "1.3.2",
              "纯版本号识别为正式标签")
        Tag = DstReleasePolicy.ParseTag("v1.3.2", "1.3.2")
        Check(Tag.Valid AndAlso Tag.Kind = DstReleaseTagKind.Formal, "v 前缀正式标签")
        Tag = DstReleasePolicy.ParseTag("1.3.2-preview.1", "1.3.2")
        Check(Tag.Valid AndAlso Tag.Kind = DstReleaseTagKind.Preview AndAlso Tag.CoreVersion = "1.3.2",
              "preview 标签识别为预览版")
        Tag = DstReleasePolicy.ParseTag("1.3.2-rc.1", "1.3.2")
        Check(Tag.Valid AndAlso Tag.Kind = DstReleaseTagKind.Preview, "rc 标签识别为预览版")
        Tag = DstReleasePolicy.ParseTag("1.3.2-rc1", "1.3.2")
        Check(Tag.Valid AndAlso Tag.Kind = DstReleaseTagKind.Preview AndAlso Tag.CoreVersion = "1.3.2",
              "rc1 紧凑预览标签识别为预览版")

        For Each BadTag In {"latest", "1.3", "1.3.2-beta.1", "v1.3.2-preview", "1.3.2.4", "release-1.3.2"}
            Tag = DstReleasePolicy.ParseTag(BadTag, "1.3.2")
            Check(Not Tag.Valid AndAlso Tag.Kind = DstReleaseTagKind.Unknown,
                  "未知标签拒绝发布：" & BadTag)
        Next

        Tag = DstReleasePolicy.ParseTag("1.3.2", "1.3.1")
        Check(Not Tag.Valid AndAlso Tag.ErrorMessage.Contains("VersionBaseName"),
              "发布标签必须与源码版本一致")
        Tag = DstReleasePolicy.ParseTag("1.3.2-preview.1", "1.3.1")
        Check(Not Tag.Valid, "预览标签同样校验源码版本")
    End Sub

    Private Sub TestReleaseJsonParsing()
        Dim Hash As String = New String("a"c, 64)
        Dim StableJson =
            "{""tag_name"":""v1.3.2"",""draft"":false,""prerelease"":false,""body"":""更新说明"",""assets"":[" &
            "{""name"":""notes.txt"",""browser_download_url"":""https://example.invalid/notes"",""digest"":""sha256:" & Hash & """}," &
            "{""name"":""DST.Plain.Craft.Launcher.exe"",""browser_download_url"":""https://example.invalid/app.exe"",""digest"":""sha256:" & Hash.ToUpperInvariant() & """}]}"
        Dim R = DstReleasePolicy.ParseReleaseJson(StableJson, ".exe", Nothing, True)
        Check(R.Ok AndAlso R.Version = "1.3.2" AndAlso R.AssetName = "DST.Plain.Craft.Launcher.exe",
              "本地模拟稳定 Release 可解析并选对 .exe 附件", R.Err)
        Check(R.AssetSha256 = Hash.ToLowerInvariant(), "SHA-256 摘要规范为小写")

        Dim NoDigest = DstReleasePolicy.ParseReleaseJson(
            "{""tag_name"":""1.3.2"",""prerelease"":false,""assets"":[{""name"":""app.exe"",""browser_download_url"":""https://example.invalid/app.exe""}]}",
            ".exe", Nothing, True)
        Check(NoDigest.Ok AndAlso NoDigest.AssetSha256 = "", "缺少摘要时保留空摘要供下载阶段拒绝")

        Dim BadDigest = DstReleasePolicy.ParseReleaseJson(
            "{""tag_name"":""1.3.2"",""prerelease"":false,""assets"":[{""name"":""app.exe"",""browser_download_url"":""https://example.invalid/app.exe"",""digest"":""sha256:abc""}]}",
            ".exe", Nothing, True)
        Check(BadDigest.Ok AndAlso BadDigest.AssetSha256 = "", "非法摘要格式不当成有效摘要")

        Dim PrereleaseOnStable = DstReleasePolicy.ParseReleaseJson(
            "{""tag_name"":""1.3.3-preview.1"",""prerelease"":true,""assets"":[]}", ".exe", Nothing, True)
        Check(Not PrereleaseOnStable.Ok, "稳定通道收到预览 Release 时必须拒绝")

        Dim OnlyVersion = DstReleasePolicy.ParseReleaseJson(
            "{""tag_name"":""1.3.2"",""prerelease"":false,""assets"":[]}", ".exe", Nothing, True)
        Check(OnlyVersion.Ok AndAlso Not OnlyVersion.CanDownload, "仅有版本号时只能提示手动下载")

        Dim ListJson =
            "[{""tag_name"":""draft"",""draft"":true,""assets"":[]}," &
            "{""tag_name"":""v1.3.2"",""draft"":false,""assets"":[{""name"":""tool.zip"",""browser_download_url"":""https://example.invalid/tool.zip""}]}]"
        Dim Listed = DstReleasePolicy.ParseReleaseJson(ListJson, ".zip", Nothing, False)
        Check(Listed.Ok AndAlso Listed.Version = "1.3.2" AndAlso Listed.AssetName = "tool.zip",
              "列表通道跳过草稿并选中匹配附件")
    End Sub

    Private Sub TestVersionOrdering()
        Check(DstReleasePolicy.CompareVersions("1.3.2", "1.3.1") > 0, "核心版本按数字递增")
        Check(DstReleasePolicy.CompareVersions("1.3.2", "1.3.2-preview.1") > 0,
              "同核心正式版高于预览版，避免尝鲜通道重复安装")
        Check(DstReleasePolicy.CompareVersions("1.3.2-preview.2", "1.3.2-preview.1") > 0,
              "预览序号递增")
        Check(DstReleasePolicy.CompareVersions("1.3.2-rc.1", "1.3.2-preview.9") > 0,
              "rc 高于 preview")
        Check(DstReleasePolicy.CompareVersions("1.3.2-rc.2", "1.3.2-rc1") > 0,
              "rc 数字序号按数值比较")
        Check(DstReleasePolicy.CompareVersions("1.3.2", "1.3.2-rc1") > 0,
              "正式版高于紧凑写法的同核心 rc")
        Check(DstReleasePolicy.CompareVersions("v1.3.2-preview.1", "1.3.2-preview.1") = 0,
              "v 前缀不影响版本相等判断")
        Check(DstReleasePolicy.CompareVersions("2.99.0.0", "2.99.0") = 0,
              "四段与三段核心版本兼容比较")
    End Sub

    Private Sub TestDownloadDecisions()
        Dim GoodHash As String = New String("b"c, 64)
        Check(DstReleasePolicy.ValidateDownloadDecision("1.3.2", "1.3.2", "1.3.1", GoodHash) = "",
              "版本未漂移、高于当前且摘要有效时允许下载")
        Check(DstReleasePolicy.ValidateDownloadDecision("1.3.2", "1.3.2", "1.3.2-preview.1", GoodHash) = "",
              "正式版可以覆盖同核心已安装的尝鲜预览版")
        Check(DstReleasePolicy.ValidateDownloadDecision("1.3.2", "1.3.3", "1.3.1", GoodHash).Contains("版本已从"),
              "下载时版本发生变化必须拒绝")
        Check(DstReleasePolicy.ValidateDownloadDecision("1.3.2", "1.3.2", "1.3.2", GoodHash).Contains("并不高于"),
              "下载到不高于当前版本时拒绝")
        Check(DstReleasePolicy.ValidateDownloadDecision("1.3.2", "1.3.2", "1.3.1", "").Contains("SHA-256"),
              "缺少摘要时拒绝自动安装")
        Check(DstReleasePolicy.ValidateDownloadDecision("1.3.2", "1.3.2", "1.3.1", "short").Contains("SHA-256"),
              "摘要格式错误时拒绝自动安装")
        Check(Not DstReleasePolicy.IsValidSha256(Guid.NewGuid().ToString("N")),
              "32 位 GUID 不会被误当成 SHA-256")
        Check(DstReleasePolicy.IsValidSha256(Guid.NewGuid().ToString("N") & Guid.NewGuid().ToString("N")),
              "64 位十六进制摘要通过格式校验")
    End Sub

End Module
