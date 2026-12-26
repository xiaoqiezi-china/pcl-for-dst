Imports Newtonsoft.Json.Linq

''' <summary>
''' 物品堆叠（ItemStack）的读写工具。
''' 只处理数据，不做任何渲染：一次物品在 NBT 里就是一个带 id / Count / tag 的复合标签。
''' </summary>
Public Module DstItem

    ''' <summary>
    ''' 找到玩家物品字段实际所在的复合标签。现代玩家数据通常在根上；
    ''' 部分旧版 / GTNH 文件会把 Inventory、EnderItems 包在 Data 下。
    ''' Steps 会写成从根到返回复合标签的路径，供原始 NBT 编辑器定位。
    ''' </summary>
    Public Function ResolveContainerRoot(Root As NbtTag, Field As String, Steps As List(Of NbtPathStep)) As NbtTag
        If Steps IsNot Nothing Then Steps.Clear()
        If Root Is Nothing Then Return Nothing
        If DstNbt.CompoundGet(Root, Field) IsNot Nothing Then Return Root
        Dim Data As NbtTag = DstNbt.CompoundGet(Root, "Data")
        If Data IsNot Nothing AndAlso Data.TagType = DstNbt.TypeCompound Then
            If Steps IsNot Nothing Then Steps.Add(NbtPathStep.ByKey("Data"))
            Return Data
        End If
        Return Root
    End Function

    ''' <summary>一格物品的完整信息，界面直接用这个。</summary>
    Public Class ItemInfo
        ''' <summary>物品 ID，例如 minecraft:diamond_sword。</summary>
        Public Id As String = ""
        ''' <summary>1.7.10 / GTNH 的数值物品 ID；现代字符串 ID 为 -1。</summary>
        Public NumericId As Integer = -1
        ''' <summary>1.7.10 物品的 Damage/元数据值；字段不存在为 -1。</summary>
        Public Damage As Integer = -1
        Public ReadOnly Property IsLegacyNumeric As Boolean
            Get
                Return NumericId >= 0
            End Get
        End Property
        ''' <summary>数量。</summary>
        Public Count As Integer = 1
        ''' <summary>那一格的复合标签（Slot、id、Count、tag）。为空格子时为 Nothing。</summary>
        Public Tag As NbtTag = Nothing
        ''' <summary>显示名称：优先用自定义名，其次用物品 ID。</summary>
        Public DisplayName As String = ""
        ''' <summary>自定义名称（item.tag.display.Name）。</summary>
        Public CustomName As String = ""
        ''' <summary>附魔数量，0 表示没有附魔。</summary>
        Public EnchantCount As Integer = 0
        ''' <summary>是否有自定义 Lore。</summary>
        Public HasLore As Boolean = False
    End Class

    ''' <summary>读取一格物品。空槽位返回 Nothing。</summary>
    Public Function Read(Tag As NbtTag) As ItemInfo
        If Tag Is Nothing Then Return Nothing
        Dim Id As String = ""
        Dim NumericId As Integer = -1
        Dim Count As Integer = 1
        If Tag.TagType = DstNbt.TypeCompound Then
            Dim IdTag As NbtTag = DstNbt.CompoundGet(Tag, "id")
            If IdTag IsNot Nothing Then
                If IdTag.TagType = DstNbt.TypeString Then
                    Id = DirectCast(IdTag.TagValue, String)
                Else
                    Dim LegacyId As Integer? = NumericValue(IdTag)
                    If LegacyId.HasValue Then
                        Dim NormalizedId As Integer = LegacyId.Value
                        'NotEnoughIDs 可能把 32768..65535 的无符号 ID 存进有符号 Short。
                        If IdTag.TagType = DstNbt.TypeShort AndAlso NormalizedId < 0 Then NormalizedId = NormalizedId And &HFFFF
                        If NormalizedId < 0 OrElse NormalizedId > UShort.MaxValue Then Return Nothing
                        NumericId = NormalizedId
                        Id = "#" & NumericId
                    End If
                End If
            End If
            Dim CountTag As NbtTag = DstNbt.CompoundGet(Tag, "Count")
            Dim ParsedCount As Integer? = NumericValue(CountTag)
            If ParsedCount.HasValue AndAlso ParsedCount.Value > 0 Then Count = ParsedCount.Value
        ElseIf Tag.TagType = DstNbt.TypeString Then
            '1.20.5 之后玩家背包有时用 "minecraft:stone" 这种纯字符串表示
            Id = DirectCast(Tag.TagValue, String)
        End If
        If Id = "" Then Return Nothing
        Dim Damage As Integer = -1
        If NumericId >= 0 Then
            Dim DamageTag As NbtTag = DstNbt.CompoundGet(Tag, "Damage")
            Dim ParsedDamage As Integer? = NumericValue(DamageTag)
            If ParsedDamage.HasValue Then Damage = ParsedDamage.Value
        End If
        Dim Info As New ItemInfo With {.Id = Id, .NumericId = NumericId, .Damage = Damage, .Count = Count, .Tag = Tag}
        Dim Custom As String = CustomNameOf(Tag)
        Info.CustomName = Custom
        Dim BaseName As String
        If NumericId >= 0 Then
            BaseName = "旧版 #" & NumericId & If(Damage >= 0, ":" & Damage, "")
        Else
            BaseName = DstNbt.StripNamespace(Id)
        End If
        Info.DisplayName = If(Custom <> "", Custom & "（" & BaseName & "）", BaseName)
        Dim Ench As NbtTag = EnchantmentsOf(Tag)
        If Ench IsNot Nothing Then
            Dim Items As List(Of NbtTag) = DstNbt.Children(Ench)
            Info.EnchantCount = Items.Count
        End If
        Dim Lore As NbtTag = DstNbt.GetByPath(Tag, "tag.display.Lore")
        Info.HasLore = Lore IsNot Nothing AndAlso DstNbt.Children(Lore).Count > 0
        Return Info
    End Function

    ''' <summary>读取 NBT 的整数类标量（1.7.10 的 id/Damage/Count/Slot 都可能不是现代常见的类型）。</summary>
    Private Function NumericValue(Tag As NbtTag) As Integer?
        If Tag Is Nothing Then Return Nothing
        Select Case Tag.TagType
            Case DstNbt.TypeByte, DstNbt.TypeShort, DstNbt.TypeInt, DstNbt.TypeLong
                Try
                    Dim Value As Long = CLng(Tag.TagValue)
                    If Value >= Integer.MinValue AndAlso Value <= Integer.MaxValue Then Return CInt(Value)
                Catch
                End Try
        End Select
        Return Nothing
    End Function

    ''' <summary>取 item.tag 这个复合标签，没有就建一个。</summary>
    Public Function EnsureTag(Slot As NbtTag) As NbtTag
        If Slot Is Nothing Then Return Nothing
        Dim Inner As NbtTag = DstNbt.CompoundGet(Slot, "tag")
        If Inner IsNot Nothing AndAlso Inner.TagType = DstNbt.TypeCompound Then Return Inner
        Inner = New NbtTag With {.TagType = DstNbt.TypeCompound, .TagName = "tag", .TagValue = New List(Of NbtTag)}
        DstNbt.AddChild(Slot, DstNbtPath.OfSteps(), Inner)
        Return Inner
    End Function

    ''' <summary>自定义名称（display.Name），没有返回空串。</summary>
    Public Function CustomNameOf(Slot As NbtTag) As String
        If Slot Is Nothing Then Return ""
        Dim Tag As NbtTag = DstNbt.GetByPath(Slot, "tag.display.Name")
        If Tag Is Nothing Then Return ""
        Dim Text As String = DstNbt.Describe(Tag)
        'JSON 文本里最常见的写法是 {"text":"名字"}
        If Text.Contains("""text""") Then
            Try
                Dim Obj As JObject = JObject.Parse(Text)
                If Obj("text") IsNot Nothing Then Return Obj("text").ToString()
                Return Text
            Catch
                Return Text
            End Try
        End If
        If Text.StartsWith("""") AndAlso Text.EndsWith("""") AndAlso Text.Length >= 2 Then Return Text.Substring(1, Text.Length - 2)
        Return Text
    End Function

    ''' <summary>附魔列表标签（tag.ench 或 tag.Enchantments），没有返回 Nothing。</summary>
    Public Function EnchantmentsOf(Slot As NbtTag) As NbtTag
        If Slot Is Nothing Then Return Nothing
        Dim Tag As NbtTag = DstNbt.GetByPath(Slot, "tag.ench")
        If Tag IsNot Nothing Then Return Tag
        Return DstNbt.GetByPath(Slot, "tag.Enchantments")
    End Function

    ''' <summary>槽位编号。没有 Slot 字段（比如末影箱按数组下标存）时返回 -1。</summary>
    Public Function SlotIndexOf(Slot As NbtTag) As Integer
        If Slot Is Nothing Then Return -1
        Dim Tag As NbtTag = DstNbt.CompoundGet(Slot, "Slot")
        If Tag Is Nothing Then Return -1
        Dim Value As Integer? = NumericValue(Tag)
        Return If(Value.HasValue, Value.Value, -1)
    End Function

    ''' <summary>新建一格物品。</summary>
    Public Function NewSlot(Id As String, Count As Integer, Optional SlotIndex As Integer = -1) As NbtTag
        Dim Items As New List(Of NbtTag)
        If SlotIndex >= 0 Then
            Items.Add(New NbtTag With {.TagType = DstNbt.TypeByte, .TagName = "Slot", .TagValue = CSByte(SlotIndex And &HFF)})
        End If
        Dim LegacyId As Integer
        If TryParseLegacyId(Id, LegacyId) Then
            Items.Add(New NbtTag With {.TagType = DstNbt.TypeShort, .TagName = "id", .TagValue = ToLegacyShort(LegacyId)})
        Else
            Items.Add(New NbtTag With {.TagType = DstNbt.TypeString, .TagName = "id", .TagValue = If(Id = "", "minecraft:stone", Id)})
        End If
        Items.Add(New NbtTag With {.TagType = DstNbt.TypeByte, .TagName = "Count", .TagValue = CSByte(Math.Max(1, Math.Min(127, Count)))})
        Return New NbtTag With {.TagType = DstNbt.TypeCompound, .TagName = "", .TagValue = Items}
    End Function

    ''' <summary>修改一格物品的 ID 与数量。</summary>
    Public Sub SetIdAndCount(Slot As NbtTag, Id As String, Count As Integer)
        If Slot Is Nothing OrElse Slot.TagType <> DstNbt.TypeCompound Then Return
        Dim IdTag As NbtTag = DstNbt.CompoundGet(Slot, "id")
        If IdTag Is Nothing Then
            IdTag = New NbtTag With {.TagName = "id"}
            DstNbt.AddChild(Slot, DstNbtPath.OfSteps(), IdTag)
        End If
        Dim LegacyId As Integer
        If TryParseLegacyId(Id, LegacyId) Then
            IdTag.TagType = DstNbt.TypeShort
            IdTag.TagValue = ToLegacyShort(LegacyId)
        Else
            IdTag.TagType = DstNbt.TypeString
            IdTag.TagValue = If(Id = "", "minecraft:stone", Id)
        End If
        Dim CountTag As NbtTag = DstNbt.CompoundGet(Slot, "Count")
        If CountTag Is Nothing Then
            CountTag = New NbtTag With {.TagType = DstNbt.TypeByte, .TagName = "Count"}
            DstNbt.AddChild(Slot, DstNbtPath.OfSteps(), CountTag)
        End If
        CountTag.TagType = DstNbt.TypeByte
        CountTag.TagValue = CSByte(Math.Max(1, Math.Min(127, Count)))
    End Sub

    ''' <summary>界面使用 #264 表示 1.7.10 数值 ID；返回其整数值。</summary>
    Public Function TryParseLegacyId(Id As String, ByRef NumericId As Integer) As Boolean
        Dim Text As String = If(Id, "").Trim()
        If Not Text.StartsWith("#") Then Return False
        Return Integer.TryParse(Text.Substring(1), NumericId) AndAlso NumericId >= 0 AndAlso NumericId <= UShort.MaxValue
    End Function

    Private Function ToLegacyShort(Value As Integer) As Short
        Dim Unsigned As Integer = Value And &HFFFF
        Return If(Unsigned <= Short.MaxValue, CShort(Unsigned), CShort(Unsigned - 65536))
    End Function

    ''' <summary>
    ''' 背包的槽位布局。
    ''' 左边是背包主区（槽位 9–35）与快捷栏（槽位 0–8），右边单独一块是护甲（36–39）与副手（40）。
    ''' 全部按 Minecraft 的真实槽位号排，物品的 Slot 字段与格子位置严格一一对应。
    ''' </summary>
    Public Class SlotCell
        ''' <summary>列表里的下标；-1 表示这一格没有对应的元素（空格子）。</summary>
        Public ListIndex As Integer = -1
        ''' <summary>格子下方的标题，比如「护甲·头」「快捷栏 1」。</summary>
        Public Caption As String = ""
        ''' <summary>这一格属于哪个字段（Inventory / EnderItems）。</summary>
        Public Field As String = ""
        ''' <summary>槽位编号（物品里的 Slot 字段）。</summary>
        Public SlotIndex As Integer = -1
        ''' <summary>属于哪一块：True 是右侧的装备区，False 是左侧的背包区。</summary>
        Public IsEquip As Boolean = False
    End Class

    ''' <summary>
    ''' 左侧背包区：4 行 × 9 列 = 36 格。第 1–3 行是背包主区（槽位 9–35），第 4 行是快捷栏（槽位 0–8）。
    ''' </summary>
    Public Function BuildGrid(ListTag As NbtTag, Field As String) As List(Of SlotCell)
        Dim Cells As New List(Of SlotCell)
        For Row As Integer = 0 To 3
            For Col As Integer = 0 To 8
                Dim SlotIndex As Integer
                Dim Caption As String
                If Row < 3 Then
                    '背包主区：槽位 9 + 行*9 + 列
                    SlotIndex = 9 + Row * 9 + Col
                    Caption = "背包 " & (Row * 9 + Col + 1)
                Else
                    '快捷栏：槽位 0..8
                    SlotIndex = Col
                    Caption = "快捷栏 " & (Col + 1)
                End If
                Cells.Add(New SlotCell With {
                    .Field = Field, .SlotIndex = SlotIndex, .Caption = Caption, .IsEquip = False
                })
            Next
        Next
        PlaceItems(Cells, DstNbt.Children(ListTag))
        Return Cells
    End Function

    ''' <summary>右侧装备区：护甲 36–39 与副手 40，一列五格。</summary>
    Public Function BuildEquipGrid(ListTag As NbtTag, Field As String) As List(Of SlotCell)
        Dim Cells As New List(Of SlotCell)
        Dim Captions As String() = {"护甲·头", "护甲·胸", "护甲·腿", "护甲·脚", "副手"}
        For i = 0 To 4
            Cells.Add(New SlotCell With {
                .Field = Field, .SlotIndex = 36 + i, .Caption = Captions(i), .IsEquip = True
            })
        Next
        PlaceItems(Cells, DstNbt.Children(ListTag))
        Return Cells
    End Function

    ''' <summary>
    ''' 把物品放到对应槽位的格子上。
    ''' 先认物品自带的 Slot 字段；没有 Slot 字段的，按顺序填进还没被占的背包区格子。
    ''' </summary>
    Private Sub PlaceItems(Cells As List(Of SlotCell), Items As List(Of NbtTag))
        Dim IndexOfSlot As New Dictionary(Of Integer, Integer)
        For i = 0 To Cells.Count - 1
            IndexOfSlot(Cells(i).SlotIndex) = i
        Next
        For i = 0 To Items.Count - 1
            Dim SlotIndex As Integer = SlotIndexOf(Items(i))
            If SlotIndex >= 0 Then
                Dim CellPos As Integer = 0
                If IndexOfSlot.TryGetValue(SlotIndex, CellPos) Then
                    Cells(CellPos).ListIndex = i
                End If
            End If
        Next
        '没认出来的按顺序塞进空格子
        For i = 0 To Items.Count - 1
            Dim SlotIndex As Integer = SlotIndexOf(Items(i))
            If SlotIndex >= 0 Then Continue For
            For Each Cell In Cells
                If Cell.ListIndex < 0 Then
                    Cell.ListIndex = i
                    Exit For
                End If
            Next
        Next
    End Sub

    ''' <summary>末影箱的布局：27 格，三行九列。</summary>
    Public Function BuildEnderGrid(ListTag As NbtTag) As List(Of SlotCell)
        Dim Cells As New List(Of SlotCell)
        Dim Items As List(Of NbtTag) = DstNbt.Children(ListTag)
        For i = 0 To 26
            Cells.Add(New SlotCell With {
                .Field = "EnderItems",
                .SlotIndex = i,
                .Caption = (i \ 9 + 1) & "-" & (i Mod 9 + 1)
            })
        Next
        For i = 0 To Items.Count - 1
            Dim SlotIndex As Integer = SlotIndexOf(Items(i))
            Dim Pos As Integer = If(SlotIndex >= 0, SlotIndex, i)
            If Pos < 0 OrElse Pos > 26 Then Continue For
            Dim Guard As Integer = 0
            While Cells(Pos).ListIndex >= 0 AndAlso Guard < 27
                Pos = (Pos + 1) Mod 27
                Guard += 1
            End While
            Cells(Pos).ListIndex = i
        Next
        Return Cells
    End Function

End Module
