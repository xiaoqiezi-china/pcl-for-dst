Imports System.IO.Compression
Imports System.Security.Cryptography
Imports System.Text.RegularExpressions
Imports Newtonsoft.Json.Linq

''' <summary>
''' GTNH 官方整合包自带的运行配置（CurseForge / MMC 分发结构）。
''' 只由安装流程在识别到指定的 GTNH 包后读取，不作为通用整合包补丁接口使用。
''' </summary>
Public Class GtnhRuntimeProfile
    Public PackVersion As String = ""
    Public MainClass As String = ""
    Public JavaVersion As Integer
    Public RecommendedRam As Integer
    Public JvmArgs As New List(Of String)
    Public MinecraftPatch As New GtnhLibraryPatch
    Public ForgePatch As New GtnhLibraryPatch
    Public StartupLibraries As New JArray
    Public RuntimeLibraries As New JArray
    Public BundledLibraries As New List(Of GtnhBundledLibrary)
End Class

''' <summary>针对某一种基础组件的库增删项。Remove 中的名称不含版本号与分类器。</summary>
Public Class GtnhLibraryPatch
    Public Remove As New List(Of String)
    Public Add As New JArray
End Class

''' <summary>包内随附、由安装器直接写入全局 Maven 仓库的运行库。内容在归档关闭前读入，不依赖实例覆写文件是否已解压。</summary>
Public Class GtnhBundledLibrary
    Public Name As String = ""
    Public MavenRelative As String = ""
    Public Content As Byte()
    Public Sha1 As String = ""
End Class

''' <summary>
''' GTNH 的 Java 17+ 版本使用 RetroFuturaBootstrap 与 LWJGL3ify，不能按普通 Forge 1.7.10 处理。
''' 这里固定读取官方包内与运行相关的五种补丁，并将结果写入最终版本 JSON；不解析其他整合包或任意 MultiMC 补丁。
''' </summary>
Public Module ModGtnh
    Private Const ProfileKey As String = "dpclGtnhProfile"
    Private Const ProfileBackupKey As String = "dpclGtnhProfileDisabled"
    Private Const RfbMainClassPrefix As String = "com.gtnewhorizons.retrofuturabootstrap."
    Private Const RfbClassLoaderProperty As String = "-Djava.system.class.loader=com.gtnewhorizons.retrofuturabootstrap.RfbSystemClassLoader"

    Private ReadOnly RequiredPatchIds As String() = {
        "net.minecraft",
        "net.minecraftforge",
        "me.eigenraven.lwjgl3ify.forgepatches",
        "me.eigenraven.lwjgl3ify.launchargs",
        "org.lwjgl3"
    }

    ''' <summary>百科首页站点图标；版本列表标签与统计卡片共用这一张内嵌资源。</summary>
    Public Const GtnhIconResource As String = "Icons/Gtnh.png"

    ''' <summary>取得 GTNH 百科站点图标的 WPF 资源地址。</summary>
    Public Function GetGtnhIconPath() As String
        Return PathImage & GtnhIconResource
    End Function

    ''' <summary>版本 JSON 是否由 GTNH 专用安装流程生成。</summary>
    Public Function IsGtnhRuntime(JsonObject As JObject) As Boolean
        Return JsonObject IsNot Nothing AndAlso TypeOf JsonObject(ProfileKey) Is JObject
    End Function

    ''' <summary>
    ''' 修改版本 JSON 中真正参与 GTNH 判定的 dpclGtnhProfile 字段。
    ''' 开启时保留现有运行配置；原本没有有效配置就写入空对象。关闭时写 false，
    ''' 既不再满足 GTNH 判定，也能阻止该版本从继承链重新获得 GTNH 标识。
    ''' </summary>
    Friend Sub SetGtnhRuntimeMarker(JsonObject As JObject, Enabled As Boolean)
        If JsonObject Is Nothing Then Throw New ArgumentNullException(NameOf(JsonObject))
        If Enabled Then
            If TypeOf JsonObject(ProfileKey) IsNot JObject Then
                Dim Backup = TryCast(JsonObject(ProfileBackupKey), JObject)
                JsonObject(ProfileKey) = If(Backup IsNot Nothing, Backup.DeepClone(), New JObject)
                JsonObject.Remove(ProfileBackupKey)
            End If
        Else
            Dim Current = TryCast(JsonObject(ProfileKey), JObject)
            If Current IsNot Nothing Then JsonObject(ProfileBackupKey) = Current.DeepClone()
            JsonObject(ProfileKey) = False
        End If
    End Sub

    ''' <summary>
    ''' 读取已安装版本的 JSON，确认它是否带有 GTNH 专用标记。只用于统计分类，不加载整合包补丁或额外运行参数。
    ''' 与 McInstance.JsonObject 一样会沿 inheritsFrom 取得继承的标记，保证与版本列表的 GTNH 标签一致。
    ''' </summary>
    Public Function IsGtnhRuntimeAtPath(VersionPath As String) As Boolean
        Try
            If String.IsNullOrWhiteSpace(VersionPath) Then Return False
            Dim Root As String = PathUtils.AddSlashSuffix(VersionPath)
            If Not DirectoryUtils.Exists(Root) Then Return False
            Return IsGtnhRuntimeAtRoot(Root, New HashSet(Of String)(StringComparer.OrdinalIgnoreCase))
        Catch ex As Exception
            Logger.Warn(ex, $"读取 GTNH 版本标记失败（{VersionPath}）")
        End Try
        Return False
    End Function

    ''' <summary>沿版本继承链查找实际生效的标记；子版本显式写了自己的标记（即使不是对象）时不再取父版本。</summary>
    Private Function IsGtnhRuntimeAtRoot(Root As String, Visited As HashSet(Of String)) As Boolean
        If Not Visited.Add(PathUtils.ForCompare(Root)) Then Return False
        Dim Json As JObject = ReadVersionJsonAtRoot(Root)
        If Json Is Nothing Then Return False
        If Json.ContainsKey(ProfileKey) Then Return IsGtnhRuntime(Json)
        Dim InheritName As String = If(Json("inheritsFrom")?.Type = JTokenType.String, Json("inheritsFrom").ToString().Trim(), "")
        If InheritName = "" OrElse InheritName = "." OrElse InheritName = ".." OrElse InheritName.IndexOfAny({"/"c, "\"c}) >= 0 Then Return False
        Dim ParentRoot As String = PathUtils.AddSlashSuffix(Path.Combine(PathUtils.RemoveLastPart(Root), InheritName))
        If Not DirectoryUtils.Exists(ParentRoot) Then Return False
        Return IsGtnhRuntimeAtRoot(ParentRoot, Visited)
    End Function

    ''' <summary>找到版本自己的 JSON（没有同名文件时与版本列表一样选择带核心字段的候选文件）。</summary>
    Private Function ReadVersionJsonAtRoot(Root As String) As JObject
        Dim MainJson As String = Root & PathUtils.GetLastPart(Root) & ".json"
        If FileUtils.Exists(MainJson) Then Return TryCast(FileUtils.ReadAsJson(MainJson), JObject)
        For Each Candidate As String In DirectoryUtils.EnumerateFiles(Root, searchPattern:="*.json")
            Try
                Dim Json As JObject = TryCast(FileUtils.ReadAsJson(Candidate), JObject)
                If Json Is Nothing OrElse Not Json.ContainsKey("mainClass") OrElse Not Json.ContainsKey("type") OrElse Not Json.ContainsKey("id") Then Continue For
                Return Json
            Catch
                Continue For
            End Try
        Next
        Return Nothing
    End Function

    ''' <summary>当前 Minecraft 目录下是否至少有一个带 GTNH 标记的版本，用于决定统计卡片是否显示（无需启动过游戏）。</summary>
    Public Function HasInstalledGtnhRuntime() As Boolean
        Try
            If String.IsNullOrEmpty(McFolderSelected) Then Return False
            Dim VersionsRoot As String = McFolderSelected & "versions\"
            If Not DirectoryUtils.Exists(VersionsRoot) Then Return False
            For Each Folder As String In Directory.GetDirectories(PathUtils.ForApi(VersionsRoot))
                If IsGtnhRuntimeAtPath(PathUtils.RemoveExtendedPrefix(Folder)) Then Return True
            Next
        Catch ex As Exception
            Logger.Warn(ex, "扫描已安装的 GTNH 版本失败")
        End Try
        Return False
    End Function

    ''' <summary>读取 GTNH 安装后写入版本 JSON 的 JVM 参数；非 GTNH 版本返回空列表。</summary>
    Public Function GetGtnhJvmArgs(JsonObject As JObject) As List(Of String)
        Dim Result As New List(Of String)
        If Not IsGtnhRuntime(JsonObject) Then Return Result
        Dim Args = TryCast(JsonObject(ProfileKey)("jvmArgs"), JArray)
        If Args Is Nothing Then Return Result
        For Each Arg In Args
            If Arg.Type = JTokenType.String AndAlso Arg.ToString.Trim() <> "" Then Result.Add(Arg.ToString.Trim())
        Next
        Return Result
    End Function

    ''' <summary>
    ''' 如果这是 GTNH 官方的 CurseForge 包，则解析并校验其运行配置并返回；普通整合包或旧版 GTNH 返回 Nothing。
    ''' </summary>
    Public Function ReadGtnhProfile(Archive As ZipArchive, ArchiveBaseFolder As String, OverrideHome As String, Manifest As JObject) As GtnhRuntimeProfile
        If Archive Is Nothing OrElse Manifest Is Nothing Then Return Nothing
        Dim PackName As String = If(Manifest("name")?.ToString(), "").Trim()
        If Not PackName.Equals("GT New Horizons", StringComparison.OrdinalIgnoreCase) Then Return Nothing
        Dim Minecraft = TryCast(Manifest("minecraft"), JObject)
        If Minecraft Is Nothing OrElse Minecraft("version")?.ToString() <> "1.7.10" Then Return Nothing
        Dim ListedPatches = TryCast(Minecraft("patches"), JArray)
        If ListedPatches Is Nothing Then Return Nothing '旧版 GTNH 或普通 CurseForge 包
        Dim ListedNames = ListedPatches.Select(Function(token) PathUtils.GetFileNameWithoutExtension(token.ToString().Replace("\"c, "/"c).Trim())).ToList()
        If Not ListedNames.Any(Function(name) RequiredPatchIds.Contains(name, StringComparer.OrdinalIgnoreCase)) Then Return Nothing

        Dim PatchPaths As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)
        For Each Listed In ListedPatches
            Dim Relative As String = Listed.ToString().Replace("\"c, "/"c).TrimStart("/"c)
            If Not Relative.StartsWithF("patches/", True) OrElse Relative.Split("/"c).Any(Function(part) part = ".." OrElse part = ".") Then
                Throw New Exception("GTNH 整合包的运行补丁路径无效：" & Relative)
            End If
            Dim PatchName As String = PathUtils.GetFileNameWithoutExtension(Relative)
            PatchPaths(PatchName) = Relative
        Next
        For Each RequiredId In RequiredPatchIds
            If Not PatchPaths.ContainsKey(RequiredId) Then Throw New Exception("GTNH 整合包缺少运行补丁：" & RequiredId)
        Next
        Dim RecommendedRamToken = Minecraft("recommendedRam")
        Return ReadGtnhProfileCore(Archive, ArchiveBaseFolder, OverrideHome, PatchPaths,
                                   If(Manifest("version")?.ToString(), ""),
                                   Minecraft("javaVersion")?.ToObject(Of Integer)(),
                                   If(RecommendedRamToken Is Nothing, 0, RecommendedRamToken.ToObject(Of Integer)()),
                                   MmcFormat:=False)
    End Function

    ''' <summary>
    ''' 识别新版官方 GTNH 的 MMC/Prism 分发结构。组件清单与 patches 文件齐全时，
    ''' 与 CurseForge 包共用同一套运行配置校验和应用逻辑。
    ''' </summary>
    Public Function ReadGtnhProfileFromMmc(Archive As ZipArchive, ArchiveBaseFolder As String,
                                           PackJson As JObject, InstanceConfig As String) As GtnhRuntimeProfile
        If Archive Is Nothing OrElse PackJson Is Nothing Then Return Nothing
        Dim Components = TryCast(PackJson("components"), JArray)
        If Components Is Nothing Then Return Nothing
        Dim MinecraftVersion As String = ""
        Dim HasForgePatches As Boolean = False
        Dim HasLaunchArgs As Boolean = False
        Dim PatchPaths As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)
        For Each Token In Components
            Dim Component = TryCast(Token, JObject)
            If Component Is Nothing Then Continue For
            Dim Uid As String = If(Component("uid"), "").ToString().Trim()
            If Not RequiredPatchIds.Contains(Uid, StringComparer.OrdinalIgnoreCase) Then Continue For
            If Uid.Equals("net.minecraft", StringComparison.OrdinalIgnoreCase) Then
                MinecraftVersion = If(Component("version"), "").ToString().Trim()
            ElseIf Uid.Equals("me.eigenraven.lwjgl3ify.forgepatches", StringComparison.OrdinalIgnoreCase) Then
                HasForgePatches = True
            ElseIf Uid.Equals("me.eigenraven.lwjgl3ify.launchargs", StringComparison.OrdinalIgnoreCase) Then
                HasLaunchArgs = True
            End If
            PatchPaths(Uid) = "patches/" & Uid & ".json"
        Next
        ' 普通 MMC/Prism 包也可能含 net.minecraft 组件，但不能因此读取 GTNH 专用补丁。
        If Not MinecraftVersion.Equals("1.7.10", StringComparison.OrdinalIgnoreCase) OrElse
           Not HasForgePatches OrElse Not HasLaunchArgs Then Return Nothing
        For Each RequiredId In RequiredPatchIds
            If Not PatchPaths.ContainsKey(RequiredId) Then Return Nothing
        Next
        Dim MinecraftJson = ReadPatch(Archive, ArchiveBaseFolder & PatchPaths("net.minecraft"))
        Dim JavaVersion As Integer = 0
        Dim Majors = TryCast(MinecraftJson("compatibleJavaMajors"), JArray)
        If Majors IsNot Nothing Then
            Dim Versions = Majors.Select(Function(v) Val(v.ToString())).Where(Function(v) v > 0).ToList()
            If Versions.Any() Then JavaVersion = Versions.Min()
        End If
        Dim PackVersion As String = Regex.Match(InstanceConfig, "(?im)^name=.*?(\d+(?:\.\d+)+)").Groups(1).Value
        If PackVersion = "" Then
            PackVersion = Regex.Match(ArchiveBaseFolder.TrimEnd("/"c), "(\d+(?:\.\d+)+)").Groups(1).Value
        End If
        Return ReadGtnhProfileCore(Archive, ArchiveBaseFolder, "", PatchPaths, PackVersion, JavaVersion, 0, MmcFormat:=True)
    End Function

    Private Function ReadGtnhProfileCore(Archive As ZipArchive, ArchiveBaseFolder As String, OverrideHome As String,
                                         PatchPaths As Dictionary(Of String, String), PackVersion As String,
                                         JavaVersion As Integer, RecommendedRam As Integer, MmcFormat As Boolean) As GtnhRuntimeProfile
        Dim OverrideNormalized As String = If(OverrideHome, "").Replace("\"c, "/"c).Trim("/"c)
        Dim OverrideRoot As String = ArchiveBaseFolder & If(OverrideNormalized = "" OrElse OverrideNormalized = ".", "", OverrideNormalized & "/")
        Dim Profile As New GtnhRuntimeProfile With {
            .PackVersion = PackVersion,
            .JavaVersion = JavaVersion,
            .RecommendedRam = RecommendedRam
        }
        If Profile.JavaVersion < 17 Then Throw New Exception("GTNH 整合包的运行配置缺少受支持的 Java 版本要求")

        Dim MinecraftJson = ReadPatch(Archive, OverrideRoot & PatchPaths("net.minecraft"))
        If MmcFormat Then
            Profile.MinecraftPatch.Add = ReadPatchLibraries(MinecraftJson("libraries"), Archive, OverrideRoot & "libraries/", Profile, "Minecraft")
        Else
            ExpectPatchKeys(MinecraftJson, "net.minecraft", {"-libraries", "+libraries"})
            Profile.MinecraftPatch.Remove.AddRange(ReadStringList(MinecraftJson("-libraries")))
            Profile.MinecraftPatch.Add = ReadPatchLibraries(MinecraftJson("+libraries"), Archive, OverrideRoot & "libraries/", Profile, "Minecraft")
        End If

        Dim ForgeJson = ReadPatch(Archive, OverrideRoot & PatchPaths("net.minecraftforge"))
        If Not MmcFormat Then
            ExpectPatchKeys(ForgeJson, "net.minecraftforge", {"-libraries"})
            Profile.ForgePatch.Remove.AddRange(ReadStringList(ForgeJson("-libraries")))
        End If

        Dim ForgePatchesJson = ReadPatch(Archive, OverrideRoot & PatchPaths("me.eigenraven.lwjgl3ify.forgepatches"))
        If Not MmcFormat Then ExpectPatchKeys(ForgePatchesJson, "lwjgl3ify.forgepatches", {"+jvmArgs", "+libraries"})
        ReadPatchArguments(ForgePatchesJson("+jvmArgs"), Profile.JvmArgs)
        If Not Profile.JvmArgs.Contains(RfbClassLoaderProperty) Then
            Throw New Exception("GTNH 的 LWJGL3ify 运行补丁缺少系统类加载器设置")
        End If
        Profile.StartupLibraries = ReadPatchLibraries(
            ForgePatchesJson(If(MmcFormat, "libraries", "+libraries")),
            Archive, OverrideRoot & "libraries/", Profile, "lwjgl3ify")

        Dim LaunchArgsJson = ReadPatch(Archive, OverrideRoot & PatchPaths("me.eigenraven.lwjgl3ify.launchargs"))
        If Not MmcFormat Then ExpectPatchKeys(LaunchArgsJson, "lwjgl3ify.launchargs", {"mainClass"})
        Profile.MainClass = If(LaunchArgsJson("mainClass")?.ToString(), "").Trim()
        If Not Profile.MainClass.StartsWithF(RfbMainClassPrefix, True) Then
            Throw New Exception("GTNH 的 LWJGL3ify 启动补丁指定了不受支持的入口类：" & Profile.MainClass)
        End If

        Dim LwjglJson = ReadPatch(Archive, OverrideRoot & PatchPaths("org.lwjgl3"))
        If Not MmcFormat Then ExpectPatchKeys(LwjglJson, "org.lwjgl3", {"+libraries"})
        Profile.RuntimeLibraries = ReadPatchLibraries(
            LwjglJson(If(MmcFormat, "libraries", "+libraries")),
            Archive, OverrideRoot & "libraries/", Profile, "LWJGL3")
        If Not Profile.BundledLibraries.Any(Function(item) item.Name.Contains("lwjgl3ify") AndAlso item.Name.EndsWithF(":forgePatches", True)) Then
            Throw New Exception("GTNH 的 LWJGL3ify 启动库未随包提供")
        End If
        Return Profile
    End Function

    Private Function ReadPatch(Archive As ZipArchive, EntryPath As String) As JObject
        Dim Entry = Archive.GetEntry(EntryPath)
        If Entry Is Nothing Then
            Entry = Archive.Entries.FirstOrDefault(Function(item) item.FullName.Equals(EntryPath, StringComparison.OrdinalIgnoreCase))
        End If
        If Entry Is Nothing Then Throw New Exception("GTNH 整合包缺少运行补丁文件：" & EntryPath)
        Try
            Using Reader As New StreamReader(Entry.Open(), Encoding.UTF8, True)
                Return Reader.ReadToEnd().DeserializeJson(Of JObject)()
            End Using
        Catch ex As Exception
            Throw New Exception("读取 GTNH 运行补丁失败：" & EntryPath, ex)
        End Try
    End Function

    ''' <summary>升级包若加入新的运行指令，在这里直接停止，避免只应用一部分后生成看似正常的版本。</summary>
    Private Sub ExpectPatchKeys(Patch As JObject, PatchName As String, AllowedKeys As String())
        For Each [Property] In Patch.Properties()
            If Not AllowedKeys.Contains([Property].Name, StringComparer.OrdinalIgnoreCase) Then
                Throw New Exception($"GTNH 运行补丁 {PatchName} 含有当前 DPCL 尚未适配的项：{[Property].Name}")
            End If
        Next
    End Sub

    Private Function ReadStringList(Token As JToken) As List(Of String)
        Dim Result As New List(Of String)
        If Token Is Nothing Then Return Result
        Dim Array = TryCast(Token, JArray)
        If Array Is Nothing Then Throw New Exception("GTNH 运行补丁的库列表格式无效")
        For Each Item In Array
            Dim Value As String = If(Item?.ToString(), "").Trim()
            If Value = "" Then Throw New Exception("GTNH 运行补丁包含空的库名称")
            Result.Add(Value)
        Next
        Return Result
    End Function

    Private Sub ReadPatchArguments(Token As JToken, Result As List(Of String))
        Dim Array = TryCast(Token, JArray)
        If Array Is Nothing Then Throw New Exception("GTNH 运行补丁的 JVM 参数格式无效")
        For Each Item In Array
            If Item.Type = JTokenType.String Then
                Dim Value As String = Item.ToString().Trim()
                If Value <> "" Then Result.Add(Value)
            ElseIf Item.Type = JTokenType.Object Then
                Dim RuleArg = CType(Item, JObject)
                If RuleArg.ContainsKey("rules") AndAlso Not McJsonRuleCheck(RuleArg("rules")) Then Continue For
                Dim Values = RuleArg("value")
                If Values Is Nothing Then Continue For
                If Values.Type = JTokenType.String Then
                    Dim Value As String = Values.ToString().Trim()
                    If Value <> "" Then Result.Add(Value)
                Else
                    For Each ValueToken In Values
                        Dim Value As String = ValueToken.ToString().Trim()
                        If Value <> "" Then Result.Add(Value)
                    Next
                End If
            End If
        Next
    End Sub

    ''' <summary>读取某一组件的 +libraries。没有下载地址的项必须命中包内 libraries 目录中的随附文件。</summary>
    Private Function ReadPatchLibraries(Token As JToken, Archive As ZipArchive, ArchiveLibrariesRoot As String, Profile As GtnhRuntimeProfile, PatchName As String) As JArray
        Dim Result As New JArray
        If Token Is Nothing Then Return Result
        Dim Array = TryCast(Token, JArray)
        If Array Is Nothing Then Throw New Exception("GTNH 运行补丁的库列表格式无效：" & PatchName)
        For Each Item In Array
            Dim Library = TryCast(Item, JObject)
            If Library Is Nothing OrElse String.IsNullOrWhiteSpace(Library("name")?.ToString()) Then Throw New Exception("GTNH 运行补丁包含无效的库项：" & PatchName)
            Dim Name As String = Library("name").ToString().Trim()
            Dim Downloads = TryCast(Library("downloads"), JObject)
            Dim Artifact = TryCast(Downloads?("artifact"), JObject)
            Dim HasDownloadUrl As Boolean = Artifact IsNot Nothing AndAlso Not String.IsNullOrWhiteSpace(Artifact("url")?.ToString())
            If Not HasDownloadUrl Then
                Dim Classifiers = TryCast(Downloads?("classifiers"), JObject)
                If Classifiers IsNot Nothing Then
                    HasDownloadUrl = Classifiers.Properties().Any(
                        Function(classifier) Not String.IsNullOrWhiteSpace(classifier.Value?("url")?.ToString()))
                End If
            End If
            If Not HasDownloadUrl Then
                Dim MavenRelative As String = McLibGet(Name, WithHead:=False).Replace("\"c, "/"c)
                ValidateMavenRelative(MavenRelative)
                Dim FileName As String = PathUtils.GetLastPart(MavenRelative)
                Dim EntryPath As String = ArchiveLibrariesRoot & FileName
                Dim Entry = Archive.GetEntry(EntryPath)
                If Entry Is Nothing Then Entry = Archive.Entries.FirstOrDefault(Function(candidate) candidate.FullName.Equals(EntryPath, StringComparison.OrdinalIgnoreCase))
                If Entry Is Nothing OrElse Entry.Length <= 0 Then Throw New Exception("GTNH 随包运行库缺失：" & EntryPath)
                If Profile.BundledLibraries.Any(Function(existing) existing.Name.Equals(Name, StringComparison.OrdinalIgnoreCase)) Then Continue For
                Dim Content As Byte()
                Using Stream = Entry.Open(), Buffer As New MemoryStream()
                    Stream.CopyTo(Buffer)
                    Content = Buffer.ToArray()
                End Using
                If Content.Length = 0 Then Throw New Exception("GTNH 随包运行库为空：" & EntryPath)
                Dim Digest As String
                Using Algorithm = SHA1.Create()
                    Digest = BitConverter.ToString(Algorithm.ComputeHash(Content)).Replace("-", "").ToLowerInvariant()
                End Using
                Profile.BundledLibraries.Add(New GtnhBundledLibrary With {.Name = Name, .MavenRelative = MavenRelative, .Content = Content, .Sha1 = Digest})
            End If
            Result.Add(Library.DeepClone())
        Next
        Return Result
    End Function

    Private Sub ValidateMavenRelative(Relative As String)
        If String.IsNullOrWhiteSpace(Relative) OrElse Relative.StartsWithF("/") OrElse Relative.Contains(":") OrElse
           Relative.Split("/"c).Any(Function(part) part = "" OrElse part = "." OrElse part = "..") Then
            Throw New Exception("GTNH 随包运行库的 Maven 路径无效：" & Relative)
        End If
    End Sub

    Private Function LibraryNameWithoutVersion(Name As String) As String
        Dim Parts As New List(Of String)(Name.Split(":"c))
        If Parts.Count < 3 Then Return Name
        Parts.RemoveAt(2)
        Return Parts.Join(":"c)
    End Function

    ''' <summary>在合并版本前，把补丁限定应用在对应的基础组件（Minecraft / Forge）上。</summary>
    Public Sub ApplyGtnhComponentPatch(ComponentName As String, ComponentJson As JObject, Profile As GtnhRuntimeProfile)
        If Profile Is Nothing OrElse ComponentJson Is Nothing Then Return
        Dim Patch As GtnhLibraryPatch = Nothing
        If ComponentName = "Minecraft" Then Patch = Profile.MinecraftPatch
        If ComponentName = "Forge" Then Patch = Profile.ForgePatch
        If Patch Is Nothing Then Return
        Dim LibrariesToken = ComponentJson("libraries")
        Dim Libraries = TryCast(LibrariesToken, JArray)
        If Libraries Is Nothing Then Throw New Exception("GTNH 安装时找不到基础组件的支持库列表：" & ComponentName)
        ' +libraries 中同名的新版本会替换基础组件原有的旧版本（例如 gson 与 log4j）
        Dim AddedNames As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
        For Each Library In Patch.Add
            AddedNames.Add(LibraryNameWithoutVersion(Library("name").ToString()))
        Next
        Dim RemovedCount As Integer = 0
        For i = Libraries.Count - 1 To 0 Step -1
            Dim Name As String = If(Libraries(i)?("name")?.ToString(), "")
            If Name = "" Then Continue For
            Dim LibraryName As String = LibraryNameWithoutVersion(Name)
            If Patch.Remove.Any(Function(prefix) prefix.Equals(LibraryName, StringComparison.OrdinalIgnoreCase)) OrElse AddedNames.Contains(LibraryName) Then
                Libraries.RemoveAt(i)
                RemovedCount += 1
            End If
        Next
        For Each Library In Patch.Add
            Libraries.Add(Library.DeepClone())
        Next
        Logger.Info($"GTNH 补丁已应用于 {ComponentName}：移除 {RemovedCount} 个库，添加 {Patch.Add.Count} 个库")
    End Sub

    ''' <summary>
    ''' 合并游戏版本后写入 GTNH 的独立启动链：由安装器落盘随包运行库，再写入 LWJGL3 库、主类、JVM 参数与 Java 要求。
    ''' </summary>
    Public Sub ApplyGtnhRuntimeProfile(Json As JObject, Profile As GtnhRuntimeProfile)
        If Profile Is Nothing Then Return
        Dim Libraries = TryCast(Json("libraries"), JArray)
        If Libraries Is Nothing Then Throw New Exception("GTNH 安装后缺少支持库列表，无法配置运行环境")

        ' CurseForge 的 GTNH 包用定制启动链读取运行库；解压覆写文件与游戏安装并行，运行库不能等那里的副本。
        ' 安装器在解析清单时已从归档读出内容，这里直接校验并写入全局 Maven 目录，再补全版本 JSON 的元数据。
        Dim BundledByName As New Dictionary(Of String, GtnhBundledLibrary)(StringComparer.OrdinalIgnoreCase)
        Dim LibraryRoot As String = McFolderSelected & "libraries\"
        For Each Bundled In Profile.BundledLibraries
            If Bundled.Content Is Nothing OrElse Bundled.Content.Length = 0 OrElse Bundled.Sha1 = "" Then Throw New Exception("GTNH 随包运行库内容无效：" & Bundled.Name)
            Dim TargetPath As String = LibraryRoot & Bundled.MavenRelative.Replace("/"c, "\"c)
            If Not PathUtils.IsParentOf(LibraryRoot, TargetPath) Then Throw New Exception("GTNH 随包运行库的目标路径无效：" & Bundled.MavenRelative)
            DirectoryUtils.Create(PathUtils.RemoveLastPart(TargetPath))
            Dim NeedsWrite As Boolean = True
            If FileUtils.Exists(TargetPath) AndAlso CryptographyUtils.ComputeFileHash(TargetPath, CryptographyUtils.HashMethod.Sha1).ToLowerInvariant() = Bundled.Sha1 Then NeedsWrite = False
            If NeedsWrite Then
                FileUtils.Write(TargetPath, Bundled.Content)
                Logger.Info($"GTNH 安装器已写入运行库：{Bundled.Name} → {TargetPath}（SHA-1 {Bundled.Sha1}）")
            End If
            BundledByName(Bundled.Name) = Bundled
        Next

        ' RetroFuturaBootstrap 的系统类加载器必须能从 classpath 最前面找到，forgePatches 要先于普通库。
        For i = Profile.StartupLibraries.Count - 1 To 0 Step -1
            Libraries.Insert(0, Profile.StartupLibraries(i).DeepClone())
        Next
        For Each Library In Profile.RuntimeLibraries
            Libraries.Add(Library.DeepClone())
        Next
        ' MMC 的 org.lwjgl3 与隐式 org.lwjgl 冲突。LWJGL2 的 org.lwjgl.PointerBuffer 若先进入 classpath，
        ' 会与 LWJGL3 的 CustomBuffer 冲突并在 LibFFI 初始化时触发 VerifyError。
        Dim RemovedLegacyLwjgl As Integer = 0
        For i = Libraries.Count - 1 To 0 Step -1
            Dim Library = TryCast(Libraries(i), JObject)
            Dim Name As String = ""
            If Library IsNot Nothing Then Name = If(Library("name"), "").ToString().Trim()
            If Name.StartsWithF("org.lwjgl.lwjgl:", True) Then
                Libraries.RemoveAt(i)
                RemovedLegacyLwjgl += 1
            End If
        Next
        If RemovedLegacyLwjgl > 0 Then Logger.Info($"GTNH 兼容处理：移除 {RemovedLegacyLwjgl} 个旧 LWJGL2 支持库")

        For Each LibraryToken In Libraries
            Dim Library = TryCast(LibraryToken, JObject)
            If Library Is Nothing Then Continue For
            Dim Bundled As GtnhBundledLibrary = Nothing
            If Not BundledByName.TryGetValue(If(Library("name")?.ToString(), ""), Bundled) Then Continue For
            Dim Downloads = TryCast(Library("downloads"), JObject)
            If Downloads Is Nothing Then
                Downloads = New JObject
                Library("downloads") = Downloads
            End If
            Dim Artifact = TryCast(Downloads("artifact"), JObject)
            If Artifact Is Nothing Then
                Artifact = New JObject
                Downloads("artifact") = Artifact
            End If
            Artifact("path") = Bundled.MavenRelative
            Artifact("sha1") = Bundled.Sha1
            Artifact("size") = CLng(Bundled.Content.LongLength)
        Next

        Json("mainClass") = Profile.MainClass
        Json("javaVersion") = New JObject(New JProperty("majorVersion", Profile.JavaVersion))
        Dim Runtime As New JObject
        Runtime("format") = 1
        Runtime("name") = "GT New Horizons"
        Runtime("version") = Profile.PackVersion
        Runtime("javaVersion") = Profile.JavaVersion
        Runtime("recommendedRam") = Profile.RecommendedRam
        Runtime("jvmArgs") = JArray.FromObject(Profile.JvmArgs)
        Json(ProfileKey) = Runtime
        Logger.Info($"已配置 GTNH 专用运行环境：主类 {Profile.MainClass}，Java {Profile.JavaVersion}，JVM 参数 {Profile.JvmArgs.Count} 项，随包运行库 {Profile.BundledLibraries.Count} 个")
    End Sub

End Module
