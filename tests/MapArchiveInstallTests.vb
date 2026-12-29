' 收藏夹地图安装的隔离回归测试：不覆盖、不合并、不留下半成品。

Imports System.IO
Imports System.IO.Compression
Imports System.Linq
Imports System.Threading

Module MapArchiveInstallTests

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
        Console.WriteLine("=== 地图压缩包安全安装 ===")
        TestExistingWorldUntouchedAndRepeatInstall()
        TestTwoZipsWithSameWorldName()
        TestTopLevelLevelDat()
        TestNestedWrapper()
        TestNoValidWorld()
        TestInvalidLevelDat()
        TestMultipleWorldsRejected()
        TestZipSlipRejected()
        TestCorruptArchive()
        TestCancellationCleansUp()

        Console.WriteLine()
        Console.WriteLine($"通过 {Passed}，失败 {Failed}")
        Environment.ExitCode = If(Failed = 0, 0, 1)
    End Sub

    '---- 构造辅助 ----

    Private Function NewWorkDir() As String
        Dim Dir As String = Path.Combine(Path.GetTempPath(), "dst_map_install_" & Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(Dir)
        Return Dir
    End Function

    Private Sub Cleanup(Dir As String)
        Try
            If Directory.Exists(Dir) Then Directory.Delete(Dir, True)
        Catch
        End Try
    End Sub

    Private Function LevelBytes(Name As String) As Byte()
        Dim Root As New NbtTag With {
            .TagType = DstNbt.TypeCompound,
            .TagName = "",
            .TagValue = New List(Of NbtTag) From {
                New NbtTag With {
                    .TagType = DstNbt.TypeCompound,
                    .TagName = "Data",
                    .TagValue = New List(Of NbtTag) From {
                        New NbtTag With {
                            .TagType = DstNbt.TypeString,
                            .TagName = "LevelName",
                            .TagValue = Name
                        },
                        New NbtTag With {
                            .TagType = DstNbt.TypeInt,
                            .TagName = "DataVersion",
                            .TagValue = 3465
                        }
                    }
                }
            }
        }
        Return DstNbt.WriteTag(Root)
    End Function

    Private Sub AddZipBytes(Zip As ZipArchive, EntryName As String, Content As Byte())
        Dim Entry = Zip.CreateEntry(EntryName)
        Using S = Entry.Open()
            S.Write(Content, 0, Content.Length)
        End Using
    End Sub

    Private Sub AddZipText(Zip As ZipArchive, EntryName As String, Text As String)
        AddZipBytes(Zip, EntryName, System.Text.Encoding.UTF8.GetBytes(Text))
    End Sub

    Private Sub AddWorld(Zip As ZipArchive, Prefix As String, LevelName As String, Marker As String)
        If Prefix <> "" AndAlso Not Prefix.EndsWith("/") Then Prefix &= "/"
        AddZipBytes(Zip, Prefix & "level.dat", LevelBytes(LevelName))
        AddZipText(Zip, Prefix & "marker.txt", Marker)
        AddZipText(Zip, Prefix & "region/r.0.0.mca", "region-" & Marker)
    End Sub

    Private Function CreateArchive(Folder As String, FileName As String, Builder As Action(Of ZipArchive)) As String
        Directory.CreateDirectory(Folder)
        Dim PathName As String = Path.Combine(Folder, FileName)
        Using Zip As ZipArchive = ZipFile.Open(PathName, ZipArchiveMode.Create)
            Builder(Zip)
        End Using
        Return PathName
    End Function

    Private Function ReadLevelName(PathName As String) As String
        Try
            Dim Root As NbtTag = DstNbt.ReadFile(PathName)
            Return DstNbt.CompoundString(DstNbt.GetByPath(Root, "Data"), "LevelName")
        Catch
            Return ""
        End Try
    End Function

    Private Function HasStagingDir(SavesDir As String) As Boolean
        For Each StagingPath In Directory.GetDirectories(SavesDir, ".dst-map-install-*", SearchOption.TopDirectoryOnly)
            Return True
        Next
        Return False
    End Function

    '---- 测试 ----

    Private Sub TestExistingWorldUntouchedAndRepeatInstall()
        Dim Root = NewWorkDir()
        Try
            Dim Saves As String = Path.Combine(Root, "saves")
            Dim Existing As String = Path.Combine(Saves, "World")
            Directory.CreateDirectory(Existing)
            File.WriteAllBytes(Path.Combine(Existing, "level.dat"), LevelBytes("原世界"))
            File.WriteAllText(Path.Combine(Existing, "keep.txt"), "绝对不能改")
            Dim OldLevel As Byte() = File.ReadAllBytes(Path.Combine(Existing, "level.dat"))
            Dim OldKeep As Byte() = File.ReadAllBytes(Path.Combine(Existing, "keep.txt"))

            Dim Archive As String = CreateArchive(Path.Combine(Root, "archives"), "Map.zip",
                Sub(Z) AddWorld(Z, "World", "地图世界", "archive-one"))

            Dim First = DstMapArchiveInstall.Install(Archive, Saves)
            Check(First.Success, "首次安装同名世界成功", First.ErrorMessage)
            Check(First.InstalledDirectory <> Existing, "绝不直接安装进已有世界")
            Check(Path.GetFileName(First.InstalledDirectory) <> "World", "撞名时生成独立新目录名")
            Check(File.ReadAllBytes(Path.Combine(Existing, "level.dat")).SequenceEqual(OldLevel),
                  "已有世界 level.dat 逐字节不变")
            Check(File.ReadAllBytes(Path.Combine(Existing, "keep.txt")).SequenceEqual(OldKeep),
                  "已有世界其他文件不被覆盖或合并")
            Check(File.ReadAllText(Path.Combine(First.InstalledDirectory, "marker.txt")) = "archive-one",
                  "新目录包含导入世界")

            Dim Second = DstMapArchiveInstall.Install(Archive, Saves)
            Check(Second.Success, "同一地图安装第二次也成功", Second.ErrorMessage)
            Check(Second.InstalledDirectory <> First.InstalledDirectory AndAlso
                  Second.InstalledDirectory <> Existing, "第二次安装使用另一个独立目录")
            Check(Not HasStagingDir(Saves), "安装完成后暂存目录已清理")
        Finally
            Cleanup(Root)
        End Try
    End Sub

    Private Sub TestTwoZipsWithSameWorldName()
        Dim Root = NewWorkDir()
        Try
            Dim Saves As String = Path.Combine(Root, "saves")
            Dim Archives As String = Path.Combine(Root, "archives")
            Dim ZipA As String = CreateArchive(Archives, "A.zip",
                Sub(Z) AddWorld(Z, "SameWorld", "A", "from-a"))
            Dim ZipB As String = CreateArchive(Archives, "B.zip",
                Sub(Z) AddWorld(Z, "SameWorld", "B", "from-b"))

            Dim A = DstMapArchiveInstall.Install(ZipA, Saves)
            Dim B = DstMapArchiveInstall.Install(ZipB, Saves)
            Check(A.Success AndAlso B.Success, "两个同名世界压缩包都能安装",
                  A.ErrorMessage & " / " & B.ErrorMessage)
            Check(A.InstalledDirectory <> B.InstalledDirectory, "两个压缩包得到不同存档目录")
            Check(File.ReadAllText(Path.Combine(A.InstalledDirectory, "marker.txt")) = "from-a",
                  "第一个世界内容没有串到第二个")
            Check(File.ReadAllText(Path.Combine(B.InstalledDirectory, "marker.txt")) = "from-b",
                  "第二个世界内容没有覆盖第一个")
            Check(ReadLevelName(Path.Combine(A.InstalledDirectory, "level.dat")) = "A" AndAlso
                  ReadLevelName(Path.Combine(B.InstalledDirectory, "level.dat")) = "B",
                  "两个 level.dat 均保持各自内容")
        Finally
            Cleanup(Root)
        End Try
    End Sub

    Private Sub TestTopLevelLevelDat()
        Dim Root = NewWorkDir()
        Try
            Dim Saves As String = Path.Combine(Root, "saves")
            Dim Archive As String = CreateArchive(Path.Combine(Root, "archives"), "TopWorld.zip",
                Sub(Z) AddWorld(Z, "", "顶层世界", "top"))
            Dim Result = DstMapArchiveInstall.Install(Archive, Saves)
            Check(Result.Success, "顶层直接放 level.dat 也能识别", Result.ErrorMessage)
            Check(Path.GetFileName(Result.InstalledDirectory) = "TopWorld", "顶层世界用压缩包名建目录")
            Check(File.Exists(Path.Combine(Result.InstalledDirectory, "level.dat")), "level.dat 已移至目标目录")
        Finally
            Cleanup(Root)
        End Try
    End Sub

    Private Sub TestNestedWrapper()
        Dim Root = NewWorkDir()
        Try
            Dim Saves As String = Path.Combine(Root, "saves")
            Dim Archive As String = CreateArchive(Path.Combine(Root, "archives"), "Nested.zip",
                Sub(Z)
                    AddWorld(Z, "outer/inner/MyWorld", "嵌套世界", "nested")
                    AddZipText(Z, "outer/readme.txt", "不应安装到世界目录")
                End Sub)
            Dim Result = DstMapArchiveInstall.Install(Archive, Saves)
            Check(Result.Success, "多层包裹的世界可以安装", Result.ErrorMessage)
            Check(Path.GetFileName(Result.InstalledDirectory) = "MyWorld", "只移动真正的世界根目录")
            Check(File.Exists(Path.Combine(Result.InstalledDirectory, "level.dat")), "新目录有 level.dat")
            Check(Not File.Exists(Path.Combine(Result.InstalledDirectory, "readme.txt")),
                  "世界目录外的包装文件不会混入存档")
        Finally
            Cleanup(Root)
        End Try
    End Sub

    Private Sub TestNoValidWorld()
        Dim Root = NewWorkDir()
        Try
            Dim Saves As String = Path.Combine(Root, "saves")
            Dim Archive As String = CreateArchive(Path.Combine(Root, "archives"), "Empty.zip",
                Sub(Z) AddZipText(Z, "readme.txt", "没有世界"))
            Dim Result = DstMapArchiveInstall.Install(Archive, Saves)
            Check(Not Result.Success, "没有世界时安装失败")
            Check(Result.ErrorMessage.Contains("level.dat"), "无世界时给出明确提示", Result.ErrorMessage)
            Check(Directory.GetDirectories(Saves).Length = 0, "失败后不产生可玩存档目录")
        Finally
            Cleanup(Root)
        End Try
    End Sub

    Private Sub TestInvalidLevelDat()
        Dim Root = NewWorkDir()
        Try
            Dim Saves As String = Path.Combine(Root, "saves")
            Dim Archive As String = CreateArchive(Path.Combine(Root, "archives"), "BrokenLevel.zip",
                Sub(Z)
                    AddZipText(Z, "BadWorld/level.dat", "这不是 NBT")
                    AddZipText(Z, "BadWorld/marker.txt", "bad")
                End Sub)
            Dim Result = DstMapArchiveInstall.Install(Archive, Saves)
            Check(Not Result.Success, "损坏的 level.dat 被完整校验拦截")
            Check(Not Directory.Exists(Path.Combine(Saves, "BadWorld")), "损坏世界不会出现在 saves")
            Check(Not HasStagingDir(Saves), "校验失败后清理暂存")
        Finally
            Cleanup(Root)
        End Try
    End Sub

    Private Sub TestMultipleWorldsRejected()
        Dim Root = NewWorkDir()
        Try
            Dim Saves As String = Path.Combine(Root, "saves")
            Dim Archive As String = CreateArchive(Path.Combine(Root, "archives"), "Many.zip",
                Sub(Z)
                    AddWorld(Z, "A", "世界 A", "a")
                    AddWorld(Z, "B", "世界 B", "b")
                End Sub)
            Dim Result = DstMapArchiveInstall.Install(Archive, Saves)
            Check(Not Result.Success, "包含多个有效世界时拒绝自动猜测")
            Check(Result.ErrorMessage.Contains("多个有效世界"), "多世界错误明确", Result.ErrorMessage)
            Check(Directory.GetDirectories(Saves).Length = 0, "多世界歧义时不安装任何目录")
        Finally
            Cleanup(Root)
        End Try
    End Sub

    Private Sub TestZipSlipRejected()
        Dim Root = NewWorkDir()
        Try
            Dim Saves As String = Path.Combine(Root, "saves")
            Dim Archive As String = CreateArchive(Path.Combine(Root, "archives"), "Evil.zip",
                Sub(Z)
                    AddWorld(Z, "World", "正常世界", "ok")
                    AddZipText(Z, "../outside.txt", "逃逸文件")
                End Sub)
            Dim Result = DstMapArchiveInstall.Install(Archive, Saves)
            Check(Not Result.Success, "越界 ZIP 条目被拒绝")
            Check(Not File.Exists(Path.Combine(Root, "outside.txt")), "越界文件没有写出去")
            Check(Not Directory.Exists(Path.Combine(Saves, "World")), "含越界条目的地图不会安装")
            Check(Not HasStagingDir(Saves), "越界失败后清理暂存")
        Finally
            Cleanup(Root)
        End Try
    End Sub

    Private Sub TestCorruptArchive()
        Dim Root = NewWorkDir()
        Try
            Dim Saves As String = Path.Combine(Root, "saves")
            Dim Archives As String = Path.Combine(Root, "archives")
            Directory.CreateDirectory(Archives)
            Dim Archive As String = Path.Combine(Archives, "NotZip.zip")
            File.WriteAllText(Archive, "not a zip archive")
            Dim Result = DstMapArchiveInstall.Install(Archive, Saves)
            Check(Not Result.Success, "损坏或非 ZIP 压缩包被拒绝")
            Check(Result.ErrorMessage <> "", "损坏压缩包有错误说明")
            Check(Not HasStagingDir(Saves), "损坏压缩包不遗留暂存目录")
        Finally
            Cleanup(Root)
        End Try
    End Sub

    Private Sub TestCancellationCleansUp()
        Dim Root = NewWorkDir()
        Try
            Dim Saves As String = Path.Combine(Root, "saves")
            Dim Archive As String = CreateArchive(Path.Combine(Root, "archives"), "Cancel.zip",
                Sub(Z) AddWorld(Z, "CancelWorld", "取消测试", "cancel"))
            Dim Cts As New CancellationTokenSource()
            Cts.Cancel()
            Dim Canceled As Boolean = False
            Try
                DstMapArchiveInstall.Install(Archive, Saves, Cts.Token)
            Catch ex As OperationCanceledException
                Canceled = True
            End Try
            Check(Canceled, "取消令牌在提取前中止安装")
            Check(Not Directory.Exists(Path.Combine(Saves, "CancelWorld")), "取消后不产生存档")
            Check(Not HasStagingDir(Saves), "取消后清理暂存")
        Finally
            Cleanup(Root)
        End Try
    End Sub

End Module
