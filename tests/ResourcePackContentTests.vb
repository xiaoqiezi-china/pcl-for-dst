Imports System
Imports System.IO
Imports System.IO.Compression
Imports System.Text

Module ResourcePackContentTests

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
        Console.WriteLine("=== 资源包内容读取 ===")
        TestFolderPack()
        TestZipPack()
        TestMissingAndNames()
        TestPackAssetSession()
        Console.WriteLine()
        Console.WriteLine($"通过 {Passed}，失败 {Failed}")
        Environment.ExitCode = If(Failed = 0, 0, 1)
    End Sub

    Private Sub TestFolderPack()
        Dim Root As String = Path.Combine(Path.GetTempPath(), "ResourcePackContentTests-" & Guid.NewGuid().ToString("N"))
        Dim PackDir As String = Path.Combine(Root, "Demo Pack")
        Directory.CreateDirectory(Path.Combine(PackDir, "assets", "minecraft", "textures", "block"))
        Directory.CreateDirectory(Path.Combine(PackDir, "assets", "sample", "lang"))
        Directory.CreateDirectory(Path.Combine(PackDir, "textures", "legacy"))
        Try
            File.WriteAllText(Path.Combine(PackDir, "pack.mcmeta"),
                "{""pack"":{""pack_format"":15,""description"":""测试资源包""}}")
            WritePng(Path.Combine(PackDir, "assets", "minecraft", "textures", "block", "stone.png"), 32, 16)
            WritePng(Path.Combine(PackDir, "textures", "legacy", "old.png"), 8, 8)
            File.WriteAllText(Path.Combine(PackDir, "assets", "minecraft", "textures", "block", "stone.png.mcmeta"), "{}")
            File.WriteAllText(Path.Combine(PackDir, "assets", "sample", "lang", "zh_cn.json"),
                "{""item.demo.name"":""演示物品"",""block.demo.name"":""演示方块""}")
            File.WriteAllText(Path.Combine(PackDir, "assets", "sample", "lang", "en_us.lang"),
                "# comment" & vbCrLf & "item.demo.name=Demo Item" & vbCrLf & "block.demo.name=Demo Block")
            File.WriteAllText(Path.Combine(PackDir, "assets", "sample", "lang", "notes.txt"), "ignored")

            Dim Snap As ModResourcePackContent.PackSnapshot = ModResourcePackContent.InspectPack(PackDir)
            Check(Snap.Exists AndAlso Snap.IsFolder, "文件夹资源包被识别")
            Check(Snap.Format = 15 AndAlso Snap.Description = "测试资源包", "读取 pack.mcmeta", Snap.Description)
            Check(Snap.Textures.Count = 2, "只收录材质图片并忽略 mcmeta", $"实际 {Snap.Textures.Count}")
            Check(Snap.Languages.Count = 2, "只收录 json/lang 语言文件", $"实际 {Snap.Languages.Count}")

            Dim Modern As ModResourcePackContent.PackAsset = Snap.Textures.Find(
                Function(A) A.EntryName.EndsWith("stone.png", StringComparison.OrdinalIgnoreCase))
            Check(Modern IsNot Nothing AndAlso Modern.Namespace = "minecraft", "解析 assets 命名空间")
            Check(Modern IsNot Nothing AndAlso Modern.Width = 32 AndAlso Modern.Height = 16, "读取 PNG 尺寸")
            Check(Modern IsNot Nothing AndAlso Modern.CanPreview, "PNG 可预览")

            Dim Legacy As ModResourcePackContent.PackAsset = Snap.Textures.Find(
                Function(A) A.RelativePath = "legacy/old.png")
            Check(Legacy IsNot Nothing AndAlso Legacy.Namespace = "minecraft", "兼容旧版根目录 textures")

            Dim Zh As ModResourcePackContent.PackAsset = Snap.Languages.Find(Function(A) A.Locale = "zh_cn")
            Check(Zh IsNot Nothing AndAlso Zh.KeyCount = 2, "统计 JSON 语言键数量")
            Check(ModResourcePackContent.GetLanguageDisplayName("zh_cn") = "简体中文", "语言代码中文名")

            Dim Entries As List(Of ModResourcePackContent.TranslationEntry) =
                ModResourcePackContent.ReadLanguageEntries(PackDir, Zh.EntryName)
            Check(Entries.Count = 2, "读取 JSON 语言条目")
            Check(Entries.Count > 0 AndAlso Entries(0).Key = "item.demo.name" AndAlso
                  Entries(0).Value = "演示物品", "语言条目内容正确")

            Dim En As ModResourcePackContent.PackAsset = Snap.Languages.Find(Function(A) A.Locale = "en_us")
            Check(En IsNot Nothing AndAlso En.KeyCount = 2, "统计旧版 .lang 键数量")
            Dim LegacyEntries As List(Of ModResourcePackContent.TranslationEntry) =
                ModResourcePackContent.ReadLanguageEntries(PackDir, If(En IsNot Nothing, En.EntryName, ""))
            Check(LegacyEntries.Count = 2 AndAlso LegacyEntries(1).Key = "block.demo.name" AndAlso
                  LegacyEntries(1).Value = "Demo Block", "读取旧版 .lang 条目")

            Dim DiskPath As String = ModResourcePackContent.GetAssetDiskPath(PackDir, Modern.EntryName)
            Check(DiskPath <> "" AndAlso File.Exists(DiskPath), "文件夹资源包获取磁盘路径")
            Check(ModResourcePackContent.GetAssetDiskPath(PackDir, "../pack.mcmeta") = "", "拒绝目录穿越路径")

            Dim ExportPath As String = Path.Combine(Root, "export", "stone.png")
            Check(ModResourcePackContent.ExtractAssetToFile(PackDir, Modern.EntryName, ExportPath), "导出材质文件")
            Check(File.Exists(ExportPath) AndAlso New FileInfo(ExportPath).Length = 24, "导出文件内容完整")
        Finally
            Try
                Directory.Delete(Root, True)
            Catch
            End Try
        End Try
    End Sub

    Private Sub TestZipPack()
        Dim Root As String = Path.Combine(Path.GetTempPath(), "ResourcePackContentTests-" & Guid.NewGuid().ToString("N"))
        Dim Source As String = Path.Combine(Root, "source")
        Dim ZipPath As String = Path.Combine(Root, "Zip Pack.zip")
        Directory.CreateDirectory(Path.Combine(Source, "assets", "zipns", "textures", "item"))
        Directory.CreateDirectory(Path.Combine(Source, "assets", "zipns", "lang"))
        Try
            File.WriteAllText(Path.Combine(Source, "pack.mcmeta"),
                "{""pack"":{""min_format"":[65,0],""max_format"":[84,0],""description"":""Zip Pack""}}")
            WritePng(Path.Combine(Source, "assets", "zipns", "textures", "item", "gear.png"), 16, 16)
            File.WriteAllText(Path.Combine(Source, "assets", "zipns", "lang", "zh_cn.json"),
                "{""zip.title"":""压缩包""}")
            ZipFile.CreateFromDirectory(Source, ZipPath)

            Dim Snap As ModResourcePackContent.PackSnapshot = ModResourcePackContent.InspectPack(ZipPath)
            Check(Snap.Exists AndAlso Not Snap.IsFolder, "ZIP 资源包被识别")
            Check(Snap.FormatText = "65–84" AndAlso Snap.Description = "Zip Pack",
                  "读取新版 min/max 资源包格式", Snap.FormatText)
            Check(Snap.Textures.Count = 1 AndAlso Snap.Textures(0).Width = 16, "读取 ZIP 内材质")
            Check(Snap.Languages.Count = 1 AndAlso Snap.Languages(0).KeyCount = 1, "读取 ZIP 内语言文件")
            Check(ModResourcePackContent.GetAssetDiskPath(ZipPath, Snap.Textures(0).EntryName) = "",
                  "ZIP 内文件不暴露磁盘路径")

            Dim Bytes As Byte() = ModResourcePackContent.ReadAssetBytes(ZipPath, Snap.Textures(0).EntryName)
            Check(Bytes IsNot Nothing AndAlso Bytes.Length = 24, "读取 ZIP 条目字节")
            Dim ExportPath As String = Path.Combine(Root, "gear.png")
            Check(ModResourcePackContent.ExtractAssetToFile(ZipPath, Snap.Textures(0).EntryName, ExportPath),
                  "导出 ZIP 内材质")
            Check(File.Exists(ExportPath), "ZIP 材质已写入目标文件")

            Dim DisabledPath As String = ZipPath & ".disabled"
            File.Move(ZipPath, DisabledPath)
            Dim DisabledSnap As ModResourcePackContent.PackSnapshot = ModResourcePackContent.InspectPack(DisabledPath)
            Check(DisabledSnap.Exists AndAlso DisabledSnap.Textures.Count = 1, "兼容停用后缀的 ZIP")
        Finally
            Try
                Directory.Delete(Root, True)
            Catch
            End Try
        End Try
    End Sub

    Private Sub TestMissingAndNames()
        Dim Missing As ModResourcePackContent.PackSnapshot =
            ModResourcePackContent.InspectPack(Path.Combine(Path.GetTempPath(), "not-exists-" & Guid.NewGuid().ToString("N")))
        Check(Not Missing.Exists AndAlso Missing.ErrorMessage <> "", "不存在的资源包返回错误")
        Check(ModResourcePackContent.GetPackDisplayName("C:\packs\Demo.zip.disabled") = "Demo", "还原停用包显示名")
        Check(ModResourcePackContent.GetPackDisplayName("C:\packs\Demo.zip") = "Demo", "还原启用包显示名")
        Check(ModResourcePackContent.GetLanguageDisplayName("xx_yy") = "xx_yy", "未知语言代码原样返回")
    End Sub

    Private Sub TestPackAssetSession()
        Dim Root As String = Path.Combine(Path.GetTempPath(), "ResourcePackSessionTests-" & Guid.NewGuid().ToString("N"))
        Dim Source As String = Path.Combine(Root, "source")
        Dim ZipPath As String = Path.Combine(Root, "Many.zip")
        Dim FolderPath As String = Path.Combine(Root, "Folder")
        Directory.CreateDirectory(Path.Combine(Source, "assets", "minecraft", "textures", "block"))
        Directory.CreateDirectory(Path.Combine(FolderPath, "assets", "minecraft", "textures", "block"))
        Try
            For i = 0 To 79
                Dim Name As String = $"t{i:00}.png"
                WritePng(Path.Combine(Source, "assets", "minecraft", "textures", "block", Name), 8, 8)
            Next
            File.WriteAllBytes(Path.Combine(Source, "assets", "minecraft", "textures", "block", "bad.png"),
                               New Byte() {1, 2, 3, 4})
            ZipFile.CreateFromDirectory(Source, ZipPath)
            WritePng(Path.Combine(FolderPath, "assets", "minecraft", "textures", "block", "solo.png"), 8, 8)

            Dim BeforeOpens As Long = ModResourcePackContent.PackAssetSession.ArchiveOpenCount
            Dim Session As ModResourcePackContent.PackAssetSession =
                ModResourcePackContent.PackAssetSession.Open(ZipPath)
            Check(Session.IsArchiveOpen AndAlso Session.IndexedEntryCount >= 81, "ZIP 会话打开一次并建立完整索引")
            Dim ReadCount As Integer = 0
            For i = 0 To 79
                Dim Bytes = Session.ReadBytes($"assets/minecraft/textures/block/t{i:00}.png")
                If Bytes IsNot Nothing AndAlso Bytes.Length = 24 Then ReadCount += 1
            Next
            Check(ReadCount = 80, "同一会话可连续读取 80 张冷缓存贴图")
            Check(ModResourcePackContent.PackAssetSession.ArchiveOpenCount - BeforeOpens = 1,
                  "80 张缩略图只打开一次 ZIP")
            Check(Session.ReadBytes("assets/minecraft/textures/block/bad.png") IsNot Nothing,
                  "坏图条目读取不抛异常，由 UI 保留占位")
            Session.Dispose()
            Check(Not Session.IsArchiveOpen, "会话 Dispose 后释放 ZIP 句柄")
            Check(Session.ReadBytes("assets/minecraft/textures/block/t00.png") Is Nothing,
                  "释放后的会话拒绝继续读取")

            Dim Disabled As String = ZipPath & ".disabled"
            File.Move(ZipPath, Disabled)
            Using DisabledSession As ModResourcePackContent.PackAssetSession =
                ModResourcePackContent.PackAssetSession.Open(Disabled)
                Check(DisabledSession.IsArchiveOpen AndAlso
                      DisabledSession.ReadBytes("assets/minecraft/textures/block/t00.png") IsNot Nothing,
                      ".zip.disabled 会话可正常打开读取")
            End Using

            Using FolderSession As ModResourcePackContent.PackAssetSession =
                ModResourcePackContent.PackAssetSession.Open(FolderPath)
                Check(FolderSession.IsFolder AndAlso Not FolderSession.IsArchiveOpen, "文件夹包不创建 ZIP 句柄")
                Dim DiskPath As String = FolderSession.GetFolderDiskPath("assets/minecraft/textures/block/solo.png")
                Check(DiskPath <> "" AndAlso File.Exists(DiskPath) AndAlso
                      FolderSession.ReadBytes("assets/minecraft/textures/block/solo.png") IsNot Nothing,
                      "文件夹包会话按安全路径读取")
            End Using

            Dim BrokenZip As String = Path.Combine(Root, "broken.zip")
            File.WriteAllText(BrokenZip, "not a zip")
            Using BrokenSession As ModResourcePackContent.PackAssetSession =
                ModResourcePackContent.PackAssetSession.Open(BrokenZip)
                Check(Not BrokenSession.IsArchiveOpen AndAlso
                      BrokenSession.ReadBytes("assets/minecraft/textures/block/t00.png") Is Nothing,
                      "损坏 ZIP 返回不可读会话而不崩溃")
            End Using
        Finally
            Try
                Directory.Delete(Root, True)
            Catch
            End Try
        End Try
    End Sub

    Private Sub WritePng(Path As String, Width As UInteger, Height As UInteger)
        Dim Bytes(23) As Byte
        Bytes(0) = &H89
        Bytes(1) = &H50
        Bytes(2) = &H4E
        Bytes(3) = &H47
        Bytes(4) = &HD
        Bytes(5) = &HA
        Bytes(6) = &H1A
        Bytes(7) = &HA
        WriteUInt32BE(Bytes, 16, Width)
        WriteUInt32BE(Bytes, 20, Height)
        File.WriteAllBytes(Path, Bytes)
    End Sub

    Private Sub WriteUInt32BE(Buffer As Byte(), Offset As Integer, Value As UInteger)
        Buffer(Offset) = CByte((Value >> 24) And &HFFUI)
        Buffer(Offset + 1) = CByte((Value >> 16) And &HFFUI)
        Buffer(Offset + 2) = CByte((Value >> 8) And &HFFUI)
        Buffer(Offset + 3) = CByte(Value And &HFFUI)
    End Sub

End Module
