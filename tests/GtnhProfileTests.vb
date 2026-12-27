Imports System
Imports System.Collections.Generic
Imports System.IO
Imports System.IO.Compression
Imports System.Linq
Imports System.Runtime.CompilerServices
Imports System.Text
Imports Newtonsoft.Json.Linq

''' <summary>仅本测试使用的宿主依赖桩，覆盖 ModGtnh 编译和 MMC 解析路径。</summary>
Friend Module Logger
    Public Sub Info(Message As String)
    End Sub
    Public Sub Warn(Message As String)
    End Sub
    Public Sub Warn(ex As Exception, Message As String)
    End Sub
End Module

Friend Module PathUtils
    Public Function GetFileNameWithoutExtension(Path As String) As String
        Return IO.Path.GetFileNameWithoutExtension(Path)
    End Function
    Public Function GetLastPart(Path As String) As String
        Return IO.Path.GetFileName(Path.TrimEnd("/"c, "\"c))
    End Function
    Public Function IsParentOf(Parent As String, Child As String) As Boolean
        Return True
    End Function
    Public Function AddSlashSuffix(Path As String) As String
        Return Path.TrimEnd("/"c, "\"c) & "\"
    End Function
    Public Function RemoveLastPart(Path As String) As String
        Return IO.Path.GetDirectoryName(Path) & "\"
    End Function
    Public Function ForCompare(Path As String) As String
        Return Path
    End Function
    Public Function ForApi(Path As String) As String
        Return Path
    End Function
    Public Function RemoveExtendedPrefix(Path As String) As String
        Return Path
    End Function
End Module

Friend Module DirectoryUtils
    Public Function Exists(Path As String) As Boolean
        Return False
    End Function
    Public Function EnumerateFiles(Path As String, Optional Recursive As Boolean = False,
                                   Optional SearchPattern As String = "*") As IEnumerable(Of String)
        Return Enumerable.Empty(Of String)()
    End Function
    Public Sub Create(Path As String)
    End Sub
End Module

Friend Module FileUtils
    Public Function Exists(Path As String) As Boolean
        Return False
    End Function
    Public Function ReadAsJson(Path As String) As JToken
        Return Nothing
    End Function
    Public Function ReadAsJson(Of T As JToken)(Path As String) As T
        Return Nothing
    End Function
    Public Sub Write(Path As String, Content As Byte())
    End Sub
    Public Sub Write(Path As String, Content As String)
    End Sub
End Module

Friend Module CryptographyUtils
    Public Enum HashMethod
        Sha1
    End Enum
    Public Function ComputeFileHash(Path As String, Method As HashMethod) As String
        Return ""
    End Function
End Module

Friend Module HostStubs
    Public PathImage As String = ""
    Public McFolderSelected As String = ""
    Public Function McLibGet(Name As String, Optional WithHead As Boolean = True) As String
        Dim Parts = Name.Split(":"c)
        Dim Relative = String.Join("/", Parts.Take(3).SelectMany(Function(P, Index) If(Index = 0, P.Split("."c), {P}))) & "/" &
                       Parts(1) & "-" & Parts(2) & If(Parts.Length > 3, "-" & Parts(3), "") & ".jar"
        Return If(WithHead, "libraries/", "") & Relative
    End Function
    Public Function McJsonRuleCheck(Token As JToken) As Boolean
        Return True
    End Function
End Module

Friend Module JsonStubs
    <Extension>
    Public Function DeserializeJson(Of T)(Text As String) As T
        Return CType(CType(JToken.Parse(Text), Object), T)
    End Function
    <Extension>
    Public Function StartsWithF(Text As String, Value As String, Optional IgnoreCase As Boolean = False) As Boolean
        Return Text.StartsWith(Value, If(IgnoreCase, StringComparison.OrdinalIgnoreCase, StringComparison.Ordinal))
    End Function
    <Extension>
    Public Function EndsWithF(Text As String, Value As String, Optional IgnoreCase As Boolean = False) As Boolean
        Return Text.EndsWith(Value, If(IgnoreCase, StringComparison.OrdinalIgnoreCase, StringComparison.Ordinal))
    End Function
    <Extension>
    Public Function Join(Source As IEnumerable(Of String), Separator As String) As String
        Return String.Join(Separator, Source)
    End Function
End Module

''' <summary>GTNH MMC 组件清单与补丁解析回归；传入真实整合包路径时也用它做现场验收。</summary>
Module GtnhProfileTests

    Sub Main(Args As String())
        If Args.Length > 0 Then
            Using Archive = ZipFile.OpenRead(Args(0))
                Validate(Archive, "GT New Horizons 2.9.3/", "name=GTNH 2.9.3")
            End Using
        Else
            Using Stream As New MemoryStream()
                Using Archive As New ZipArchive(Stream, ZipArchiveMode.Create, True)
                    BuildSyntheticPack(Archive)
                End Using
                Stream.Position = 0
                Using Archive As New ZipArchive(Stream, ZipArchiveMode.Read)
                    Validate(Archive, "GT New Horizons 2.9.3/", "name=GTNH 2.9.3")
                End Using
            End Using
            ValidateOrdinaryMmcWithoutPatches()
        End If
        ValidateLegacyLwjglRemoval()
        Console.WriteLine("GtnhProfileTests 全部通过")
    End Sub

    Private Sub Validate(Archive As ZipArchive, BaseFolder As String, InstanceConfig As String)
        Dim PackJson = ReadJson(Archive, BaseFolder & "mmc-pack.json")
        Dim Profile = ReadGtnhProfileFromMmc(Archive, BaseFolder, PackJson, InstanceConfig)
        Assert(Profile IsNot Nothing, "MMC GTNH 配置没有识别出来")
        Assert(Profile.PackVersion = "2.9.3", "整合包版本解析错误：" & Profile.PackVersion)
        Assert(Profile.JavaVersion = 17, "最低 Java 版本应解析为 17：" & Profile.JavaVersion)
        Assert(Profile.MainClass.Contains("retrofuturabootstrap"), "GTNH 主类未识别")
        Assert(Profile.JvmArgs.Count >= 3, "JVM 参数未解析")
        Assert(Profile.RuntimeLibraries.Count >= 1, "LWJGL3 运行库未解析")
        Assert(Profile.BundledLibraries.Count = 1, "随包 lwjgl3ify 库未识别")
    End Sub

    Private Sub ValidateOrdinaryMmcWithoutPatches()
        Using Stream As New MemoryStream()
            Using Archive As New ZipArchive(Stream, ZipArchiveMode.Create, True)
                Dim Pack As New JObject From {
                    {"components", New JArray(New JObject From {
                        {"uid", "net.minecraft"}, {"version", "1.20.1"}
                    })}
                }
                WriteText(Archive, "Normal Pack/mmc-pack.json", Pack)
            End Using
            Stream.Position = 0
            Using Archive As New ZipArchive(Stream, ZipArchiveMode.Read)
                Dim Pack = ReadJson(Archive, "Normal Pack/mmc-pack.json")
                Dim Profile = ReadGtnhProfileFromMmc(Archive, "Normal Pack/", Pack, "name=Normal Pack 1.0.0")
                Assert(Profile Is Nothing, "普通 MMC 包被误识别为 GTNH")
            End Using
        End Using
    End Sub

    Private Sub ValidateLegacyLwjglRemoval()
        Dim Json As New JObject From {
            {"libraries", New JArray(
                New JObject From {{"name", "org.lwjgl.lwjgl:lwjgl:2.9.1"}},
                New JObject From {{"name", "org.lwjgl.lwjgl:lwjgl_util:2.9.1"}},
                New JObject From {{"name", "org.lwjgl.lwjgl:lwjgl-platform:2.9.1"}},
                New JObject From {{"name", "org.lwjgl:lwjgl:3.4.3"}}
            )}
        }
        Dim Profile As New GtnhRuntimeProfile With {
            .PackVersion = "2.9.3",
            .MainClass = "com.gtnewhorizons.retrofuturabootstrap.MainStartOnFirstThread",
            .JavaVersion = 17
        }
        ApplyGtnhRuntimeProfile(Json, Profile)
        Dim Names = CType(Json("libraries"), JArray).Select(Function(item) item("name").ToString()).ToList()
        Assert(Names.Contains("org.lwjgl:lwjgl:3.4.3"), "LWJGL3 支持库被误删")
        Assert(Not Names.Any(Function(name) name.StartsWith("org.lwjgl.lwjgl:", StringComparison.OrdinalIgnoreCase)),
               "旧 LWJGL2 支持库未移除")
    End Sub

    Private Function ReadJson(Archive As ZipArchive, Path As String) As JObject
        Using Reader As New StreamReader(Archive.GetEntry(Path).Open(), Encoding.UTF8, True)
            Return JObject.Parse(Reader.ReadToEnd())
        End Using
    End Function

    Private Sub BuildSyntheticPack(Archive As ZipArchive)
        Dim Root = "GT New Horizons 2.9.3/"
        Dim Components As New JArray
        For Each Uid In {"net.minecraft", "net.minecraftforge", "me.eigenraven.lwjgl3ify.forgepatches",
                         "me.eigenraven.lwjgl3ify.launchargs", "org.lwjgl3"}
            Components.Add(New JObject From {{"uid", Uid}, {"version", If(Uid = "net.minecraft", "1.7.10", "3.1.0")}})
        Next
        WriteText(Archive, Root & "mmc-pack.json", New JObject From {{"components", Components}})
        WriteText(Archive, Root & "patches/net.minecraft.json", New JObject From {
            {"version", "1.7.10"}, {"compatibleJavaMajors", New JArray(17, 21, 25, 26)},
            {"libraries", New JArray(
                LibraryWithArtifact("com.example:normal:1.0"),
                LibraryWithClassifier("tv.twitch:twitch-platform:5.16"))}
        })
        WriteText(Archive, Root & "patches/net.minecraftforge.json", New JObject From {
            {"version", "10.13.4.1614"}, {"libraries", New JArray}
        })
        WriteText(Archive, Root & "patches/me.eigenraven.lwjgl3ify.forgepatches.json", New JObject From {
            {"+jvmArgs", New JArray(
                "-Dfile.encoding=UTF-8",
                "-Djava.system.class.loader=com.gtnewhorizons.retrofuturabootstrap.RfbSystemClassLoader",
                "--enable-native-access")},
            {"libraries", New JArray(New JObject From {{"name", "com.github.GTNewHorizons:lwjgl3ify:3.1.0:forgePatches"}})}
        })
        WriteText(Archive, Root & "patches/me.eigenraven.lwjgl3ify.launchargs.json", New JObject From {
            {"mainClass", "com.gtnewhorizons.retrofuturabootstrap.MainStartOnFirstThread"}
        })
        WriteText(Archive, Root & "patches/org.lwjgl3.json", New JObject From {
            {"version", "3.4.3"}, {"libraries", New JArray(LibraryWithArtifact("org.lwjgl:lwjgl:3.4.3"))}
        })
        WriteBytes(Archive, Root & "libraries/lwjgl3ify-3.1.0-forgePatches.jar", {1, 2, 3, 4})
    End Sub

    Private Function LibraryWithArtifact(Name As String) As JObject
        Return New JObject From {
            {"name", Name},
            {"downloads", New JObject From {
                {"artifact", New JObject From {{"url", "https://example.invalid/library.jar"}}}
            }}
        }
    End Function

    Private Function LibraryWithClassifier(Name As String) As JObject
        Return New JObject From {
            {"name", Name},
            {"downloads", New JObject From {
                {"classifiers", New JObject From {
                    {"natives-windows", New JObject From {{"url", "https://example.invalid/native.jar"}}}
                }}
            }}
        }
    End Function

    Private Sub WriteText(Archive As ZipArchive, Path As String, Json As JObject)
        WriteBytes(Archive, Path, Encoding.UTF8.GetBytes(Json.ToString()))
    End Sub

    Private Sub WriteBytes(Archive As ZipArchive, Path As String, Bytes As Byte())
        Using Stream = Archive.CreateEntry(Path).Open()
            Stream.Write(Bytes, 0, Bytes.Length)
        End Using
    End Sub

    Private Sub Assert(Condition As Boolean, Message As String)
        If Not Condition Then Throw New Exception("断言失败：" & Message)
    End Sub

End Module
