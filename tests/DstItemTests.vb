Imports System
Imports System.Collections.Generic

''' <summary>旧版 GTNH / 1.7.10 数值物品 NBT 与现代字符串物品的回归测试。</summary>
Module DstItemTests

    Sub Main()
        TestLegacyGtnhItem()
        TestUnsignedNotEnoughIdsShort()
        TestModernStringItem()
        TestLegacyNewSlot()
        TestLegacyDataRoot()
        Console.WriteLine("DstItemTests 全部通过")
    End Sub

    Private Sub TestLegacyGtnhItem()
        Dim Slot = SlotWith(
            New NbtTag With {.TagType = DstNbt.TypeShort, .TagName = "id", .TagValue = CShort(264)},
            New NbtTag With {.TagType = DstNbt.TypeByte, .TagName = "Count", .TagValue = CSByte(8)},
            New NbtTag With {.TagType = DstNbt.TypeShort, .TagName = "Damage", .TagValue = CShort(3)},
            New NbtTag With {.TagType = DstNbt.TypeByte, .TagName = "Slot", .TagValue = CSByte(17)})
        Dim Info = DstItem.Read(Slot)
        Check(Info IsNot Nothing, "数值 ID 物品应能读取")
        Check(Info.IsLegacyNumeric AndAlso Info.NumericId = 264, "应识别 1.7.10 数值 ID")
        Check(Info.Count = 8, "应读取 Byte 数量")
        Check(Info.Damage = 3, "应读取 Damage 元数据")
        Check(Info.DisplayName.Contains("264"), "显示名应包含旧版物品 ID")
        Check(DstItem.SlotIndexOf(Slot) = 17, "应读取 Byte 槽位")
    End Sub

    Private Sub TestUnsignedNotEnoughIdsShort()
        'GTNH 的 NotEnoughIDs 可能把无符号 65535 以 Short -1 存进 NBT。
        Dim Slot = SlotWith(
            New NbtTag With {.TagType = DstNbt.TypeShort, .TagName = "id", .TagValue = CShort(-1)},
            New NbtTag With {.TagType = DstNbt.TypeByte, .TagName = "Count", .TagValue = CSByte(1)})
        Dim Info = DstItem.Read(Slot)
        Check(Info IsNot Nothing AndAlso Info.NumericId = 65535, "负 Short 应按无符号 16 位 ID 读取")
    End Sub

    Private Sub TestModernStringItem()
        Dim Slot = SlotWith(
            New NbtTag With {.TagType = DstNbt.TypeString, .TagName = "id", .TagValue = "minecraft:diamond"},
            New NbtTag With {.TagType = DstNbt.TypeByte, .TagName = "Count", .TagValue = CSByte(12)})
        Dim Info = DstItem.Read(Slot)
        Check(Info IsNot Nothing AndAlso Not Info.IsLegacyNumeric, "现代字符串 ID 应继续支持")
        Check(Info.Id = "minecraft:diamond" AndAlso Info.Count = 12, "现代物品字段解析错误")
    End Sub

    Private Sub TestLegacyNewSlot()
        Dim Slot = DstItem.NewSlot("#264", 8, 2)
        Dim Id = DstNbt.CompoundGet(Slot, "id")
        Dim Count = DstNbt.CompoundGet(Slot, "Count")
        Check(Id IsNot Nothing AndAlso Id.TagType = DstNbt.TypeShort AndAlso CInt(Id.TagValue) = 264,
              "GTNH 数值 ID 新物品应写 Short")
        Check(Count IsNot Nothing AndAlso Count.TagType = DstNbt.TypeByte AndAlso CInt(Count.TagValue) = 8,
              "旧版数量应写 Byte")
        DstItem.SetIdAndCount(Slot, "minecraft:stone", 16)
        Id = DstNbt.CompoundGet(Slot, "id")
        Check(Id.TagType = DstNbt.TypeString AndAlso CStr(Id.TagValue) = "minecraft:stone",
              "编辑为字符串 ID 时应同步修改 NBT 类型")
    End Sub

    Private Sub TestLegacyDataRoot()
        Dim Inventory = New NbtTag With {.TagType = DstNbt.TypeList, .TagName = "Inventory", .TagValue = New List(Of NbtTag)}
        Dim Data = SlotWith(Inventory)
        Data.TagName = "Data"
        Dim Root = SlotWith(Data)
        Dim Steps As New List(Of NbtPathStep)
        Dim Found = DstItem.ResolveContainerRoot(Root, "Inventory", Steps)
        Check(Object.ReferenceEquals(Found, Data), "GTNH / 旧版 Data 包裹的 Inventory 应定位到 Data")
        Check(Steps.Count = 1 AndAlso Steps(0).Key = "Data", "应保留 Data 路径供原始编辑器使用")
    End Sub

    Private Function SlotWith(ParamArray Children() As NbtTag) As NbtTag
        Return New NbtTag With {
            .TagType = DstNbt.TypeCompound,
            .TagName = "",
            .TagValue = New List(Of NbtTag)(Children)
        }
    End Function

    Private Sub Check(Condition As Boolean, Message As String)
        If Not Condition Then Throw New Exception("断言失败：" & Message)
    End Sub

End Module
