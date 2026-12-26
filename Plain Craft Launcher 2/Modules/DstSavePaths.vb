''' <summary>
''' 存档目录结构的路径解析。
''' 26.1（snapshot 6）之后 Mojang 重排了世界目录：
'''   旧：world\region\            world\DIM-1\region\        world\DIM1\region\
'''   新：world\dimensions\minecraft\overworld\region\        …\the_nether\region\   …\the_end\region\
'''   旧：world\playerdata\        world\advancements\        world\stats\
'''   新：world\players\data\      world\players\advancements\ world\players\stats\
''' 这里统一判断，新旧存档都能用。
''' </summary>
Public Module DstSavePaths

    ''' <summary>26.1 之后的维度目录名前缀。</summary>
    Private Const NewRoot As String = "dimensions\minecraft\"

    ''' <summary>旧版整合包（如 GTNH）自定义维度的规范键前缀，后缀是游戏内的数字维度 ID。</summary>
    Private Const LegacyDimensionPrefix As String = "legacy:dim_"

    ''' <summary>
    ''' 某个维度的区域文件夹（以反斜杠结尾）。优先返回实际存在的那个。
    ''' 支持 "overworld" / "nether" / "end" 及其规范键，也支持 "legacy:dim_数字"（GTNH 的 DIM7、DIM_SPACESTATION3、PERSONAL_DIM_181 等）。
    ''' </summary>
    Public Function RegionFolder(SaveDir As String, Dimension As String) As String
        Dim Base As String = PathUtils.AddSlashSuffix(SaveDir)
        For Each Candidate In RegionFolderCandidates(Base, Dimension)
            If DirectoryUtils.Exists(Candidate) Then Return Candidate
        Next
        '都不存在时返回新结构路径，调用方据此判断「这个维度还没生成」
        Return RegionFolderCandidates(Base, Dimension)(0)
    End Function

    ''' <summary>规范键 "legacy:dim_数字" → 数字维度 ID。</summary>
    Public Function LegacyDimensionIdOfKey(Dimension As String, ByRef Id As Integer) As Boolean
        Id = 0
        If String.IsNullOrEmpty(Dimension) OrElse Not Dimension.StartsWith(LegacyDimensionPrefix, StringComparison.OrdinalIgnoreCase) Then Return False
        Return Integer.TryParse(Dimension.Substring(LegacyDimensionPrefix.Length), Globalization.NumberStyles.Integer, Globalization.CultureInfo.InvariantCulture, Id)
    End Function

    ''' <summary>从 GTNH 的维度文件夹名还原数字维度 ID：DIM7、DIM-1、DIM_MOTHERSHIP5、PERSONAL_DIM_181 等。</summary>
    Public Function LegacyDimensionIdOfFolderName(FolderName As String, ByRef Id As Integer) As Boolean
        Id = 0
        If String.IsNullOrEmpty(FolderName) Then Return False
        Dim Name As String = FolderName.Trim()
        If Name.StartsWith("DIM_", StringComparison.OrdinalIgnoreCase) OrElse Name.StartsWith("PERSONAL_DIM_", StringComparison.OrdinalIgnoreCase) Then
            '命名维度的数字后缀就是游戏内维度 ID；前面必须有实际名称，不接受只有下划线。
            Dim FirstDigit As Integer = Name.Length
            Do While FirstDigit > 0 AndAlso Char.IsDigit(Name(FirstDigit - 1))
                FirstDigit -= 1
            Loop
            If FirstDigit >= Name.Length Then Return False
            Return Integer.TryParse(Name.Substring(FirstDigit), Globalization.NumberStyles.None, Globalization.CultureInfo.InvariantCulture, Id)
        End If
        If Name.StartsWith("DIM", StringComparison.OrdinalIgnoreCase) Then
            Dim Tail As String = Name.Substring(3)
            If Tail.Length = 0 Then Return False
            Return Integer.TryParse(Tail, Globalization.NumberStyles.Integer, Globalization.CultureInfo.InvariantCulture, Id)
        End If
        Return False
    End Function

    ''' <summary>
    ''' 扫描存档根目录下的旧版自定义维度（DIM* / PERSONAL_DIM_* 的直接子目录且含 region）。
    ''' 返回规范键 → 实际区域目录；不把普通同名文件夹当成维度，也不读取 world 之外的目录。
    ''' </summary>
    Public Function LegacyDimensionFolders(SaveDir As String) As List(Of KeyValuePair(Of String, String))
        Dim Result As New List(Of KeyValuePair(Of String, String))
        Dim Base As String = PathUtils.AddSlashSuffix(SaveDir)
        Dim Seen As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
        Try
            For Each DimDir In DirectoryUtils.EnumerateDirectories(Base, False)
                Dim FolderName As String = PathUtils.GetLastPart(DimDir)
                Dim DimensionId As Integer
                If Not LegacyDimensionIdOfFolderName(FolderName, DimensionId) Then Continue For
                Dim RegionDir As String = PathUtils.AddSlashSuffix(DimDir) & "region\"
                If Not DirectoryUtils.Exists(RegionDir) Then Continue For
                Dim Key As String = LegacyDimensionPrefix & DimensionId.ToString(Globalization.CultureInfo.InvariantCulture)
                If Not Seen.Add(Key) Then Continue For
                Result.Add(New KeyValuePair(Of String, String)(Key, RegionDir))
            Next
        Catch ex As Exception
            Logger.Warn(ex, "扫描旧版自定义维度目录失败")
        End Try
        Return Result
    End Function

    ''' <summary>某个维度的区域文件夹的所有可能位置，按优先级排列。</summary>
    Public Function RegionFolderCandidates(Base As String, Dimension As String) As List(Of String)
        Dim Result As New List(Of String)
        Dim LegacyId As Integer
        If LegacyDimensionIdOfKey(Dimension, LegacyId) Then
            For Each Item In LegacyDimensionFolders(Base)
                If String.Equals(Item.Key, Dimension, StringComparison.OrdinalIgnoreCase) Then Result.Add(Item.Value)
            Next
            '发现不到时给出该数字 ID 的常规目录，调用方仍可按存在性判断未生成。
            Result.Add(Base & "DIM" & LegacyId.ToString(Globalization.CultureInfo.InvariantCulture) & "\region\")
            Return Result
        End If
        Select Case Dimension.ToLowerInvariant()
            Case "nether", "minecraft:the_nether"
                Result.Add(Base & NewRoot & "the_nether\region\")
                Result.Add(Base & "DIM-1\region\")
                '极少数整合包把下界放在自定义命名空间
                Result.Add(Base & "dimensions\minecraft\the_nether\region\")
            Case "end", "minecraft:the_end"
                Result.Add(Base & NewRoot & "the_end\region\")
                Result.Add(Base & "DIM1\region\")
            Case Else
                Result.Add(Base & NewRoot & "overworld\region\")
                Result.Add(Base & "region\")
        End Select
        Return Result
    End Function

    ''' <summary>所有维度实际存在的区域文件夹（用于「区域文件」页列出全部）。</summary>
    Public Function AllRegionFolders(SaveDir As String) As List(Of String)
        Dim Base As String = PathUtils.AddSlashSuffix(SaveDir)
        Dim Result As New List(Of String)
        For Each DimKey In {"overworld", "nether", "end"}
            Dim Folder As String = RegionFolder(Base, DimKey)
            If DirectoryUtils.Exists(Folder) AndAlso Not Result.Contains(Folder) Then Result.Add(Folder)
        Next
        '自定义维度：dimensions\<命名空间>\<维度名>\region\
        Try
            Dim DimRoot As String = Base & "dimensions\"
            If DirectoryUtils.Exists(DimRoot) Then
                For Each Ns In DirectoryUtils.EnumerateDirectories(DimRoot, False)
                    For Each DimDir In DirectoryUtils.EnumerateDirectories(Ns, False)
                        Dim RegionDir As String = PathUtils.AddSlashSuffix(DimDir) & "region\"
                        If DirectoryUtils.Exists(RegionDir) AndAlso Not Result.Contains(RegionDir) Then Result.Add(RegionDir)
                    Next
                Next
            End If
        Catch ex As Exception
            Logger.Warn(ex, "扫描自定义维度失败")
        End Try
        '旧版整合包（GTNH 等）：存档根目录下直接含 region 的 DIM* / PERSONAL_DIM_* 文件夹。
        For Each Item In LegacyDimensionFolders(Base)
            If Not Result.Exists(Function(Existing) String.Equals(Existing, Item.Value, StringComparison.OrdinalIgnoreCase)) Then Result.Add(Item.Value)
        Next
        Return Result
    End Function

    ''' <summary>由区域文件夹反推维度名（用于界面显示）。</summary>
    Public Function DimensionNameOfFolder(Folder As String) As String
        If String.IsNullOrEmpty(Folder) Then Return "主世界"
        '现代自定义维度：取 dimensions 后面那一段
        Dim Idx As Integer = Folder.IndexOf("dimensions\", StringComparison.OrdinalIgnoreCase)
        If Idx >= 0 Then
            Dim Rest As String = Folder.Substring(Idx + 11)
            Dim ModernParts As String() = Rest.Split("\"c)
            If ModernParts.Length >= 2 Then Return DstMapDimensions.FriendlyName(ModernParts(0) & ":" & ModernParts(1))
        End If
        '区域目录的父文件夹名：region / DIM-1 / DIM1 / DIM7 / DIM_SPACESTATION3 / PERSONAL_DIM_181。
        '以 region 结尾，因此取倒数第二段；根目录 ...\World\region 的父目录只是存档名，仍是主世界。
        Dim Parts As String() = Folder.Split({ "\"c, "/"c }, StringSplitOptions.RemoveEmptyEntries)
        If Parts.Length = 0 Then Return "主世界"
        Dim Name As String = Parts(Parts.Length - 1)
        If Name.Equals("region", StringComparison.OrdinalIgnoreCase) Then
            If Parts.Length < 2 Then Return "主世界"
            Name = Parts(Parts.Length - 2)
        End If
        If Name.Equals("overworld", StringComparison.OrdinalIgnoreCase) Then Return "主世界"
        If Name.Equals("DIM-1", StringComparison.OrdinalIgnoreCase) Then Return "下界"
        If Name.Equals("DIM1", StringComparison.OrdinalIgnoreCase) Then Return "末地"
        Dim LegacyId As Integer
        If LegacyDimensionIdOfFolderName(Name, LegacyId) Then Return DstMapDimensions.FriendlyName(LegacyDimensionPrefix & LegacyId.ToString(Globalization.CultureInfo.InvariantCulture))
        Return "主世界"
    End Function

    ''' <summary>
    ''' 玩家数据文件夹（以反斜杠结尾）。26.1 是 players\data\，之前是 playerdata\。
    ''' 都不存在时返回新结构路径。
    ''' </summary>
    Public Function PlayerFolder(SaveDir As String) As String
        Dim Base As String = PathUtils.AddSlashSuffix(SaveDir)
        Dim NewPath As String = Base & "players\data\"
        If DirectoryUtils.Exists(NewPath) Then Return NewPath
        Dim OldPath As String = Base & "playerdata\"
        If DirectoryUtils.Exists(OldPath) Then Return OldPath
        Return NewPath
    End Function

    ''' <summary>玩家数据文件的扩展名过滤：26.1 会留下 .dat_old 备份，要排除。</summary>
    Public Function IsPlayerDataFile(FilePath As String) As Boolean
        Return FilePath.EndsWith(".dat", StringComparison.OrdinalIgnoreCase)
    End Function

    ''' <summary>
    ''' 存档是不是 26.1 之后的新结构。
    ''' </summary>
    Public Function IsNewLayout(SaveDir As String) As Boolean
        Dim Base As String = PathUtils.AddSlashSuffix(SaveDir)
        Return DirectoryUtils.Exists(Base & "dimensions\") OrElse DirectoryUtils.Exists(Base & "players\")
    End Function

    ''' <summary>
    ''' level.dat 里主玩家的 UUID。
    ''' 26.1 用 singleplayer_uuid（IntArray）；之前是 Player.UUID（嵌套 compound）。
    ''' </summary>
    Public Function OwnerUuid(LevelRoot As NbtTag) As String
        If LevelRoot Is Nothing Then Return ""
        '新结构
        Dim NewTag As NbtTag = DstNbt.GetByPath(LevelRoot, "Data.singleplayer_uuid")
        If NewTag IsNot Nothing Then
            Dim Ints As Integer() = TryCast(NewTag.TagValue, Integer())
            If Ints IsNot Nothing Then Return DstMapPlayers.UuidFromInts(Ints)
        End If
        '旧结构
        Dim OldTag As NbtTag = DstNbt.GetByPath(LevelRoot, "Data.Player.UUID")
        If OldTag IsNot Nothing Then
            Dim Ints2 As Integer() = TryCast(OldTag.TagValue, Integer())
            If Ints2 IsNot Nothing Then Return DstMapPlayers.UuidFromInts(Ints2)
        End If
        Return ""
    End Function

    ''' <summary>
    ''' 难度的可读名。
    ''' 26.1 是 difficulty_settings.difficulty 字符串；之前是 Data.Difficulty 数字。
    ''' </summary>
    Public Function DifficultyOptions(LevelRoot As NbtTag) As List(Of KeyValuePair(Of String, String))
        Dim Result As New List(Of KeyValuePair(Of String, String))
        If DstNbt.GetByPath(LevelRoot, "Data.Difficulty") IsNot Nothing Then
            Result.Add(New KeyValuePair(Of String, String)("和平", "0"))
            Result.Add(New KeyValuePair(Of String, String)("简单", "1"))
            Result.Add(New KeyValuePair(Of String, String)("普通", "2"))
            Result.Add(New KeyValuePair(Of String, String)("困难", "3"))
        Else
            Result.Add(New KeyValuePair(Of String, String)("和平", "peaceful"))
            Result.Add(New KeyValuePair(Of String, String)("简单", "easy"))
            Result.Add(New KeyValuePair(Of String, String)("普通", "normal"))
            Result.Add(New KeyValuePair(Of String, String)("困难", "hard"))
        End If
        Return Result
    End Function

End Module
