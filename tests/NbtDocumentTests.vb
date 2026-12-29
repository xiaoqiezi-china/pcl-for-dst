' NBT 文档与 level.dat 的原件保护、备份和失败恢复回归测试。

Imports System.IO

' 被测源码只使用日志接口；在纯逻辑测试里不需要真正的启动器日志器。
Public Module Logger
    Public Sub Warn(ExceptionInfo As Exception, Optional Message As String = Nothing)
    End Sub

    Public Sub [Error](ExceptionInfo As Exception, Optional Message As String = Nothing)
    End Sub
End Module

Module NbtDocumentTests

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
        Console.WriteLine("=== NBT 文档安全保存 ===")
        TestPlayerInventoryAndEnderItemsRoundTrip()
        TestLevelDatRoundTrip()
        TestWriteFailureKeepsOriginalAndBackup()
        TestReadbackFailureKeepsOriginalAndBackup()
        TestBackupFailureKeepsOriginalAndOldBackup()
        TestBackupDestinationFailureKeepsOriginal()
        TestReplaceFailureKeepsOriginalAndValidBackup()
        TestLevelDatMissingNameIsRejected()

        Console.WriteLine()
        Console.WriteLine($"通过 {Passed}，失败 {Failed}")
        Environment.ExitCode = If(Failed = 0, 0, 1)
    End Sub

    '---- 构造辅助 ----

    Private Function IntTag(Name As String, Value As Integer) As NbtTag
        Return New NbtTag With {.TagType = DstNbt.TypeInt, .TagName = Name, .TagValue = Value}
    End Function

    Private Function ByteTag(Name As String, Value As Integer) As NbtTag
        Return New NbtTag With {.TagType = DstNbt.TypeByte, .TagName = Name, .TagValue = CSByte(Value)}
    End Function

    Private Function StringTag(Name As String, Value As String) As NbtTag
        Return New NbtTag With {.TagType = DstNbt.TypeString, .TagName = Name, .TagValue = Value}
    End Function

    Private Function Compound(Name As String, ParamArray Children As NbtTag()) As NbtTag
        Return New NbtTag With {
            .TagType = DstNbt.TypeCompound,
            .TagName = Name,
            .TagValue = New List(Of NbtTag)(Children)
        }
    End Function

    Private Function ItemList(Name As String, ItemIds As String(), Optional Extra As NbtTag = Nothing) As NbtTag
        Dim Items As New List(Of NbtTag)
        For i = 0 To ItemIds.Length - 1
            Dim Children As New List(Of NbtTag) From {
                SlotTag(i),
                StringTag("id", ItemIds(i)),
                ByteTag("Count", 1)
            }
            If Extra IsNot Nothing Then
                Children.Add(Compound("tag", CloneTag(Extra)))
            End If
            Items.Add(Compound("", Children.ToArray()))
        Next
        Return New NbtTag With {.TagType = DstNbt.TypeList, .TagName = Name, .TagValue = Items}
    End Function

    Private Function SlotTag(Slot As Integer) As NbtTag
        Return ByteTag("Slot", Slot)
    End Function

    Private Function CloneTag(Source As NbtTag) As NbtTag
        Return New NbtTag With {
            .TagType = Source.TagType,
            .TagName = Source.TagName,
            .TagValue = Source.TagValue
        }
    End Function

    Private Function PlayerRoot(Optional Inventory As String() = Nothing,
                                Optional EnderItems As String() = Nothing) As NbtTag
        If Inventory Is Nothing Then Inventory = New String() {"minecraft:stone"}
        If EnderItems Is Nothing Then EnderItems = New String() {"minecraft:ender_pearl"}
        Dim GtnhTag As NbtTag = Compound("tag",
            StringTag("GT.Bus", "gtceu:item_pipe"),
            IntTag("GT.Circuit", 24))
        Return Compound("",
            IntTag("DataVersion", 3465),
            ItemList("Inventory", Inventory, GtnhTag),
            ItemList("EnderItems", EnderItems, GtnhTag))
    End Function

    Private Function LevelRoot(Name As String) As NbtTag
        Return Compound("",
            Compound("Data",
                StringTag("LevelName", Name),
                IntTag("GameType", 0),
                IntTag("DayTime", 1000)))
    End Function

    Private Function NewWorkDir() As String
        Dim Dir As String = Path.Combine(Path.GetTempPath(), "dst_nbt_doc_" & Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(Dir)
        Return Dir
    End Function

    Private Sub Cleanup(Dir As String)
        Try
            If Directory.Exists(Dir) Then Directory.Delete(Dir, True)
        Catch
        End Try
    End Sub

    Private Function BytesEqual(A As Byte(), B As Byte()) As Boolean
        If A Is Nothing OrElse B Is Nothing OrElse A.Length <> B.Length Then Return False
        For i = 0 To A.Length - 1
            If A(i) <> B(i) Then Return False
        Next
        Return True
    End Function

    Private Function LeftoverTemp(dir As String) As String()
        Return Directory.GetFiles(dir, "*.tmp", SearchOption.TopDirectoryOnly)
    End Function

    Private Function ItemIdsAt(Root As NbtTag, ListName As String) As List(Of String)
        Dim Result As New List(Of String)
        Dim ListTag As NbtTag = DstNbt.CompoundGet(Root, ListName)
        If ListTag Is Nothing Then Return Result
        For Each Item In DstNbt.Children(ListTag)
            Result.Add(DstNbt.CompoundString(Item, "id"))
        Next
        Return Result
    End Function

    Private Sub PrepareOriginal(FilePath As String, Original As NbtTag)
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath))
        DstNbt.WriteFile(FilePath, Original, True)
    End Sub

    '---- 正常保存 ----

    Private Sub TestPlayerInventoryAndEnderItemsRoundTrip()
        Dim Dir = NewWorkDir()
        Try
            Dim FilePath As String = Path.Combine(Dir, "playerdata", "player.dat")
            PrepareOriginal(FilePath, PlayerRoot({"minecraft:old_inventory"}, {"minecraft:old_ender"}))
            Dim OriginalBytes As Byte() = File.ReadAllBytes(FilePath)

            Dim NewRoot = PlayerRoot(
                {"minecraft:diamond_sword", "gtceu:lv_circuit"},
                {"minecraft:shulker_box", "gtceu:ender_fluid"})
            Dim Doc As New DstNbtDocument(FilePath, NewRoot)
            Check(Doc.Save(), "GTNH 玩家物品栏和末影箱可保存")

            Dim Saved As NbtTag = DstNbt.ReadFile(FilePath)
            CheckEqualIds(ItemIdsAt(Saved, "Inventory"), {"minecraft:diamond_sword", "gtceu:lv_circuit"},
                          "保存后物品栏条目一致")
            CheckEqualIds(ItemIdsAt(Saved, "EnderItems"), {"minecraft:shulker_box", "gtceu:ender_fluid"},
                          "保存后末影箱条目一致")
            Check(BytesEqual(File.ReadAllBytes(FilePath & ".bak"), OriginalBytes),
                  "正常保存后的 .bak 与原文件逐字节一致")
            Check(LeftoverTemp(Dir).Length = 0, "正常保存不遗留临时文件")
        Finally
            Cleanup(Dir)
        End Try
    End Sub

    Private Sub TestLevelDatRoundTrip()
        Dim Dir = NewWorkDir()
        Try
            Dim LevelDat As String = Path.Combine(Dir, "level.dat")
            PrepareOriginal(LevelDat, LevelRoot("旧世界"))
            Dim OldBytes As Byte() = File.ReadAllBytes(LevelDat)

            Dim Err As String = ""
            Check(DstLevelDatFile.Save(Dir, LevelRoot("新世界"), Err), "level.dat 正常保存", Err)
            Dim Saved As NbtTag = DstNbt.ReadFile(LevelDat)
            Check(DstNbt.CompoundString(DstNbt.GetByPath(Saved, "Data"), "LevelName") = "新世界",
                  "level.dat 新名称已写入")
            Check(BytesEqual(File.ReadAllBytes(LevelDat & ".bak"), OldBytes),
                  "level.dat 备份保留旧内容")
            Check(LeftoverTemp(Dir).Length = 0, "level.dat 保存不遗留临时文件")
        Finally
            Cleanup(Dir)
        End Try
    End Sub

    '---- 写入与校验失败 ----

    Private Sub TestWriteFailureKeepsOriginalAndBackup()
        Dim Dir = NewWorkDir()
        Try
            Dim FilePath As String = Path.Combine(Dir, "player.dat")
            PrepareOriginal(FilePath, PlayerRoot())
            Dim OriginalBytes As Byte() = File.ReadAllBytes(FilePath)
            File.WriteAllBytes(FilePath & ".bak", OriginalBytes)

            Dim BadRoot As New NbtTag With {.TagType = 99, .TagName = "", .TagValue = Nothing}
            Dim Doc As New DstNbtDocument(FilePath, BadRoot)
            Check(Not Doc.Save(), "序列化写入失败时 Save 返回 False")
            Check(Doc.LastError.StartsWith("写入临时文件失败"), "写入失败错误信息准确", Doc.LastError)
            Check(BytesEqual(File.ReadAllBytes(FilePath), OriginalBytes), "写入失败时原件不变")
            Check(BytesEqual(File.ReadAllBytes(FilePath & ".bak"), OriginalBytes), "写入失败时旧备份不变")
            Check(LeftoverTemp(Dir).Length = 0, "写入失败不遗留临时文件")
        Finally
            Cleanup(Dir)
        End Try
    End Sub

    Private Sub TestReadbackFailureKeepsOriginalAndBackup()
        Dim Dir = NewWorkDir()
        Try
            Dim FilePath As String = Path.Combine(Dir, "player.dat")
            PrepareOriginal(FilePath, PlayerRoot())
            Dim OriginalBytes As Byte() = File.ReadAllBytes(FilePath)
            File.WriteAllBytes(FilePath & ".bak", OriginalBytes)

            Dim EmptyRoot As NbtTag = Compound("")
            Dim Doc As New DstNbtDocument(FilePath, EmptyRoot)
            Check(Not Doc.Save(), "回读校验失败时 Save 返回 False")
            Check(Doc.LastError.StartsWith("回读校验失败"), "回读失败错误信息准确", Doc.LastError)
            Check(BytesEqual(File.ReadAllBytes(FilePath), OriginalBytes), "回读失败时原件不变")
            Check(BytesEqual(File.ReadAllBytes(FilePath & ".bak"), OriginalBytes), "回读失败时旧备份不变")
            Check(LeftoverTemp(Dir).Length = 0, "回读失败不遗留临时文件")
        Finally
            Cleanup(Dir)
        End Try
    End Sub

    '---- 备份与替换失败 ----

    Private Sub TestBackupFailureKeepsOriginalAndOldBackup()
        Dim Dir = NewWorkDir()
        Try
            Dim FilePath As String = Path.Combine(Dir, "player.dat")
            PrepareOriginal(FilePath, PlayerRoot())
            Dim OriginalBytes As Byte() = File.ReadAllBytes(FilePath)
            File.WriteAllBytes(FilePath & ".bak", OriginalBytes)

            Dim Doc As New DstNbtDocument(FilePath, PlayerRoot({"minecraft:apple"}, {"minecraft:chest"}))
            Dim Saved As Boolean
            ' 独占锁定原件：新内容仍能写进独立临时文件，但读取原件制作备份会失败。
            Using Lock As New FileStream(FilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None)
                Saved = Doc.Save()
            End Using

            Check(Not Saved, "备份创建失败时 Save 返回 False")
            Check(Doc.LastError.StartsWith("备份原文件失败"), "备份失败错误信息准确", Doc.LastError)
            Check(BytesEqual(File.ReadAllBytes(FilePath), OriginalBytes), "备份失败时原件不变")
            Check(BytesEqual(File.ReadAllBytes(FilePath & ".bak"), OriginalBytes), "备份失败时旧备份不被删除")
            Check(LeftoverTemp(Dir).Length = 0, "备份失败不遗留临时文件")
        Finally
            Cleanup(Dir)
        End Try
    End Sub

    Private Sub TestBackupDestinationFailureKeepsOriginal()
        Dim Dir = NewWorkDir()
        Try
            Dim FilePath As String = Path.Combine(Dir, "player.dat")
            PrepareOriginal(FilePath, PlayerRoot())
            Dim OriginalBytes As Byte() = File.ReadAllBytes(FilePath)
            Directory.CreateDirectory(FilePath & ".bak")

            Dim Doc As New DstNbtDocument(FilePath, PlayerRoot({"minecraft:apple"}))
            Check(Not Doc.Save(), "备份目标无法写入时 Save 返回 False")
            Check(Doc.LastError.StartsWith("备份原文件失败"), "备份目标失败错误信息准确", Doc.LastError)
            Check(BytesEqual(File.ReadAllBytes(FilePath), OriginalBytes), "备份目标失败时原件不变")
            Check(Directory.Exists(FilePath & ".bak"), "备份目标目录保持原样")
            Check(LeftoverTemp(Dir).Length = 0, "备份目标失败不遗留临时文件")
        Finally
            Cleanup(Dir)
        End Try
    End Sub

    Private Sub TestReplaceFailureKeepsOriginalAndValidBackup()
        Dim Dir = NewWorkDir()
        Try
            Dim FilePath As String = Path.Combine(Dir, "player.dat")
            PrepareOriginal(FilePath, PlayerRoot())
            Dim OriginalBytes As Byte() = File.ReadAllBytes(FilePath)
            File.WriteAllBytes(FilePath & ".bak", OriginalBytes)

            Dim Doc As New DstNbtDocument(FilePath, PlayerRoot({"minecraft:apple"}))
            Dim Saved As Boolean
            ' 允许其他程序读取原件制作备份，但禁止替换（缺少 Delete 共享权限）。
            Using Lock As New FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.Read)
                Saved = Doc.Save()
            End Using

            Check(Not Saved, "原子替换失败时 Save 返回 False")
            Check(Doc.LastError.StartsWith("替换原文件失败"), "替换失败错误信息准确", Doc.LastError)
            Check(BytesEqual(File.ReadAllBytes(FilePath), OriginalBytes), "替换失败时原件逐字节不变")
            Check(BytesEqual(File.ReadAllBytes(FilePath & ".bak"), OriginalBytes), "替换失败后仍有有效的旧原件备份")
            Dim Backup As NbtTag = DstNbt.ReadFile(FilePath & ".bak")
            Check(Backup IsNot Nothing AndAlso DstNbt.Children(Backup).Count > 0, "替换失败后的备份仍可解析")
            Check(LeftoverTemp(Dir).Length = 0, "替换失败不遗留临时文件")
        Finally
            Cleanup(Dir)
        End Try
    End Sub

    Private Sub TestLevelDatMissingNameIsRejected()
        Dim Dir = NewWorkDir()
        Try
            Dim LevelDat As String = Path.Combine(Dir, "level.dat")
            PrepareOriginal(LevelDat, LevelRoot("世界"))
            Dim OriginalBytes As Byte() = File.ReadAllBytes(LevelDat)
            Dim Err As String = ""
            Dim Broken As NbtTag = Compound("", Compound("Data", IntTag("DayTime", 10)))
            Check(Not DstLevelDatFile.Save(Dir, Broken, Err), "缺少 LevelName 的 level.dat 被拒绝")
            Check(Err <> "", "拒绝时给出原因")
            Check(BytesEqual(File.ReadAllBytes(LevelDat), OriginalBytes), "业务校验失败时原件不变")
            Check(LeftoverTemp(Dir).Length = 0, "业务校验失败不遗留临时文件")
        Finally
            Cleanup(Dir)
        End Try
    End Sub

    Private Sub CheckEqualIds(Actual As List(Of String), Expected As String(), Name As String)
        If Actual.Count <> Expected.Length Then
            Check(False, Name, $"期望 {Expected.Length} 项，实际 {Actual.Count} 项")
            Return
        End If
        For i = 0 To Expected.Length - 1
            If Actual(i) <> Expected(i) Then
                Check(False, Name, $"第 {i} 项期望 {Expected(i)}，实际 {Actual(i)}")
                Return
            End If
        Next
        Check(True, Name)
    End Sub

End Module
