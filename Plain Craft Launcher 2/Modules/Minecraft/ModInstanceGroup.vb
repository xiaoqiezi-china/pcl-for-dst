'版本自定义分组的持久化与排序规则，不依赖 WPF 界面，便于独立校验。
Public Module ModInstanceGroup

    ''' <summary>
    ''' 分组数据相对 Minecraft 根目录的存放位置。放在版本目录之外，整合包更新版本内的 PCL 文件夹时不会丢失。
    ''' </summary>
    Public Const StorageRelativePath As String = "PCL\InstanceGroups.json"
    Public Const MaxGroupNameLength As Integer = 24

    ''' <summary>移动菜单中把版本交回 PCL 自动分类的统一入口。</summary>
    Public Const DefaultChoiceTitle As String = "默认"

    ''' <summary>版本排序方式。</summary>
    Public Enum GroupSortModes
        Name = 0
        InstalledTime = 1
        ModLoader = 2
        GameVersion = 3
    End Enum

    ''' <summary>界面与校验都认得的默认分组种类，名称与 McInstanceCardType 一致。</summary>
    Public ReadOnly DefaultGroupKeys As String() = {"Star", "API", "OriginalLike", "Rubbish", "Fool", "Error", "Hidden"}

    ''' <summary>默认分组的固定名称，以及加载器卡片可能出现的动态名称。</summary>
    Public ReadOnly ReservedDefaultTitles As String() = {"收藏夹", "可安装 Mod", "Forge 版本", "NeoForge 版本", "LiteLoader 版本", "Fabric 版本", "常规版本", "不常用版本", "愚人节版本", "错误的版本", "隐藏的版本"}

    ''' <summary>一个用户创建的分组。</summary>
    Public Class InstanceGroupInfo
        Public Property Id As String = ""
        Public Property Name As String = ""
    End Class

    ''' <summary>一个 Minecraft 文件夹的全部分组状态。</summary>
    Public Class InstanceGroupState
        Public Property SortMode As GroupSortModes = GroupSortModes.Name
        Public Property Groups As New List(Of InstanceGroupInfo)
        ''' <summary>版本文件夹名到目标分组键的映射。没有映射表示按自动分类归组。</summary>
        Public Property Assignments As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)
        ''' <summary>默认分组键到自定义标题的映射，空标题表示使用默认标题。</summary>
        Public Property DefaultNames As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)
        ''' <summary>各版本第一次被记录时的安装时间（UTC）。之后刷新和复制目录都沿用此值。</summary>
        Public Property InstalledTimes As New Dictionary(Of String, DateTime)(StringComparer.OrdinalIgnoreCase)
    End Class

    ''' <summary>供排序和独立测试使用的版本摘要。</summary>
    Public Class InstanceSortEntry
        Public Property Key As String = ""
        Public Property Name As String = ""
        ''' <summary>版本文件夹的创建时间，UTC。</summary>
        Public Property InstalledAt As DateTime = DateTime.MinValue
        ''' <summary>加载器合并后的排序键，未安装加载器时为 Vanilla。</summary>
        Public Property LoaderKey As String = ""
        ''' <summary>可比较的 MC Drop 序数，无法识别时为 -1。</summary>
        Public Property GameDrop As Integer = -1
        Public Property GameVersion As System.Version = Nothing
        Public Property GameVersionName As String = ""
        ''' <summary>调用方附带的原始对象引用，排序不会修改它。</summary>
        Public Property Tag As Object = Nothing
        Private _NameSortKey As String = Nothing
        Friend ReadOnly Property NameSortKeyValue As String
            Get
                If _NameSortKey Is Nothing Then _NameSortKey = ModInstanceGroup.GetNameSortKey(Name)
                Return _NameSortKey
            End Get
        End Property
    End Class

    Private ReadOnly StoreLock As New Object
    Private ReadOnly StateCache As New Dictionary(Of String, InstanceGroupState)(StringComparer.OrdinalIgnoreCase)
    Private ReadOnly BrokenStores As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
    Private _LastStorageError As String = ""
    ''' <summary>最近一次读取分组文件失败的原因；成功读取后清空。</summary>
    Public ReadOnly Property LastStorageError As String
        Get
            Return _LastStorageError
        End Get
    End Property
    ''' <summary>取得可在锁外安全读取的分组状态副本；修改请仍通过本模块的持久化方法进行。</summary>
    Public Function CreateGroupStateSnapshot(Folder As String) As InstanceGroupState
        SyncLock StoreLock
            Return DeserializeState(SerializeState(GetGroupState(Folder)))
        End SyncLock
    End Function

    ''' <summary>清除内存缓存，下次读取重新从磁盘载入；用于磁盘数据被外部替换后的恢复。</summary>
    Public Sub InvalidateCache()
        SyncLock StoreLock
            StateCache.Clear()
            BrokenStores.Clear()
        End SyncLock
    End Sub

#Region "读取与保存"

    Private Function NormalizeFolder(Folder As String) As String
        If String.IsNullOrWhiteSpace(Folder) Then Throw New ArgumentException("Minecraft 文件夹路径不能为空。", NameOf(Folder))
        Return IO.Path.GetFullPath(Folder)
    End Function

    Private Function NormalizeName(Value As String) As String
        Return If(Value, "").Trim()
    End Function

    Public Function GetStorePath(Folder As String) As String
        Return IO.Path.Combine(NormalizeFolder(Folder), StorageRelativePath)
    End Function

    ''' <summary>读取（并缓存）指定 Minecraft 文件夹的分组状态。文件损坏时返回空状态。</summary>
    Public Function GetGroupState(Folder As String) As InstanceGroupState
        SyncLock StoreLock
            Dim Key As String = NormalizeFolder(Folder)
            Dim Result As InstanceGroupState = Nothing
            If StateCache.TryGetValue(Key, Result) Then Return Result
            Try
                Result = LoadStateFromDisk(Key)
                _LastStorageError = ""
            Catch ex As Exception
                _LastStorageError = ex.Message
                BrokenStores.Add(Key)
                Result = New InstanceGroupState
            End Try
            StateCache(Key) = Result
            Return Result
        End SyncLock
    End Function

    Private Function LoadStateFromDisk(Folder As String) As InstanceGroupState
        Dim FilePath As String = IO.Path.Combine(NormalizeFolder(Folder), StorageRelativePath)
        If Not IO.File.Exists(FilePath) Then Return New InstanceGroupState
        Return DeserializeState(IO.File.ReadAllText(FilePath, Text.Encoding.UTF8))
    End Function

    ''' <summary>把状态写成 UTF-8 无 BOM 的 JSON，先写临时文件再替换，写入失败时旧文件保持不变。</summary>
    Private Sub WriteStateToDisk(Folder As String, State As InstanceGroupState)
        Dim FilePath As String = GetStorePath(Folder)
        Dim Directory As String = IO.Path.GetDirectoryName(FilePath)
        If Not IO.Directory.Exists(Directory) Then IO.Directory.CreateDirectory(Directory)
        Dim TempPath As String = FilePath & "." & Guid.NewGuid().ToString("N") & ".tmp"
        Try
            IO.File.WriteAllText(TempPath, SerializeState(State), New Text.UTF8Encoding(False))
            If IO.File.Exists(FilePath) Then
                IO.File.Replace(TempPath, FilePath, Nothing)
            Else
                IO.File.Move(TempPath, FilePath)
            End If
        Finally
            Try
                If IO.File.Exists(TempPath) Then IO.File.Delete(TempPath)
            Catch
            End Try
        End Try
    End Sub

    Public Function SerializeState(State As InstanceGroupState) As String
        Dim Root As New Newtonsoft.Json.Linq.JObject
        Root("Version") = 1
        Root("SortMode") = State.SortMode.ToString()
        Dim GroupsArray As New Newtonsoft.Json.Linq.JArray
        For Each Item As InstanceGroupInfo In State.Groups
            Dim GroupObject As New Newtonsoft.Json.Linq.JObject
            GroupObject("Id") = Item.Id
            GroupObject("Name") = Item.Name
            GroupsArray.Add(GroupObject)
        Next
        Root("Groups") = GroupsArray
        Dim AssignmentObject As New Newtonsoft.Json.Linq.JObject
        For Each Pair As KeyValuePair(Of String, String) In State.Assignments
            AssignmentObject(Pair.Key) = Pair.Value
        Next
        Root("Assignments") = AssignmentObject
        Dim DefaultNamesObject As New Newtonsoft.Json.Linq.JObject
        For Each Pair As KeyValuePair(Of String, String) In State.DefaultNames
            DefaultNamesObject(Pair.Key) = Pair.Value
        Next
        Root("DefaultNames") = DefaultNamesObject
        Dim InstalledObject As New Newtonsoft.Json.Linq.JObject
        For Each Pair As KeyValuePair(Of String, DateTime) In State.InstalledTimes
            InstalledObject(Pair.Key) = Pair.Value.ToUniversalTime().Ticks
        Next
        Root("InstalledAtUtc") = InstalledObject
        Return Root.ToString(Newtonsoft.Json.Formatting.Indented)
    End Function

    Public Function DeserializeState(Json As String) As InstanceGroupState
        Dim Result As New InstanceGroupState
        If String.IsNullOrWhiteSpace(Json) Then Return Result
        Dim Root As Newtonsoft.Json.Linq.JObject = Newtonsoft.Json.Linq.JObject.Parse(Json)
        Select Case ReadText(Root, "SortMode", "Name")
            Case "InstalledTime" : Result.SortMode = GroupSortModes.InstalledTime
            Case "ModLoader" : Result.SortMode = GroupSortModes.ModLoader
            Case "GameVersion" : Result.SortMode = GroupSortModes.GameVersion
            Case Else : Result.SortMode = GroupSortModes.Name
        End Select
        Dim IdSet As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
        Dim NameSet As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
        Dim LegacyDefaultNames As New List(Of InstanceGroupInfo)
        Dim LoadedGroups As New List(Of InstanceGroupInfo)
        Dim GroupsArray = TryCast(Root("Groups"), Newtonsoft.Json.Linq.JArray)
        If GroupsArray IsNot Nothing Then
            For Each Token In GroupsArray
                Dim Item = TryCast(Token, Newtonsoft.Json.Linq.JObject)
                If Item Is Nothing Then Continue For
                Dim Id As String = NormalizeName(ReadText(Item, "Id", ""))
                Dim GroupName As String = NormalizeName(ReadText(Item, "Name", ""))
                If Id = "" OrElse GroupName = "" OrElse IsDefaultGroupKey(Id) Then Continue For
                If Not IdSet.Add(Id) Then Continue For
                Dim LoadedGroup As New InstanceGroupInfo With {.Id = Id, .Name = GroupName}
                If String.Equals(GroupName, DefaultChoiceTitle, StringComparison.OrdinalIgnoreCase) Then
                    '新菜单把“默认”用作统一入口。以前建过同名自定义组的，先记下待改名，不能因此丢成员。
                    LegacyDefaultNames.Add(LoadedGroup)
                    LoadedGroups.Add(LoadedGroup)
                    Continue For
                End If
                If ReservedDefaultTitles.Any(Function(n) String.Equals(n, GroupName, StringComparison.OrdinalIgnoreCase)) Then Continue For
                If Not NameSet.Add(GroupName) Then Continue For
                LoadedGroups.Add(LoadedGroup)
            Next
        End If
        For Each LegacyDefault As InstanceGroupInfo In LegacyDefaultNames
            '保留原创建次序、Id 与成员；先收集全部原名，再选不与现有名称冲突的迁移名。
            Dim NewName As String = DefaultChoiceTitle & " 2"
            Dim Suffix As Integer = 2
            Do While Not NameSet.Add(NewName)
                Suffix += 1
                NewName = DefaultChoiceTitle & " " & Suffix
            Loop
            LegacyDefault.Name = NewName
        Next
        Result.Groups.AddRange(LoadedGroups)
        Dim AssignmentObject = TryCast(Root("Assignments"), Newtonsoft.Json.Linq.JObject)
        If AssignmentObject IsNot Nothing Then
            For Each PropertyItem As Newtonsoft.Json.Linq.JProperty In AssignmentObject.Properties()
                If PropertyItem.Value.Type <> Newtonsoft.Json.Linq.JTokenType.String Then Continue For
                Dim VersionKey As String = PropertyItem.Name
                Dim Target As String = NormalizeName(CStr(PropertyItem.Value))
                If VersionKey = "" OrElse Target = "" Then Continue For
                Dim DefaultKey As String = ""
                If TryNormalizeDefaultKey(Target, DefaultKey) Then
                    Result.Assignments(VersionKey) = DefaultKey
                ElseIf IdSet.Contains(Target) Then
                    Result.Assignments(VersionKey) = Target
                End If
            Next
        End If
        Dim DefaultNamesObject = TryCast(Root("DefaultNames"), Newtonsoft.Json.Linq.JObject)
        If DefaultNamesObject IsNot Nothing Then
            For Each PropertyItem As Newtonsoft.Json.Linq.JProperty In DefaultNamesObject.Properties()
                If PropertyItem.Value.Type <> Newtonsoft.Json.Linq.JTokenType.String Then Continue For
                Dim DefaultKey As String = ""
                Dim GroupAlias As String = NormalizeName(CStr(PropertyItem.Value))
                If GroupAlias = "" OrElse Not TryNormalizeDefaultKey(PropertyItem.Name, DefaultKey) Then Continue For
                Result.DefaultNames(DefaultKey) = GroupAlias
            Next
        End If
        Dim InstalledObject = TryCast(Root("InstalledAtUtc"), Newtonsoft.Json.Linq.JObject)
        If InstalledObject IsNot Nothing Then
            For Each PropertyItem As Newtonsoft.Json.Linq.JProperty In InstalledObject.Properties()
                If PropertyItem.Value.Type <> Newtonsoft.Json.Linq.JTokenType.Integer Then Continue For
                Dim Ticks As Long
                Try
                    Ticks = CLng(PropertyItem.Value)
                Catch
                    Continue For
                End Try
                If PropertyItem.Name = "" OrElse Ticks <= DateTime.MinValue.Ticks OrElse Ticks > DateTime.MaxValue.Ticks Then Continue For '空时间不当作有效安装时间
                Result.InstalledTimes(PropertyItem.Name) = New DateTime(Ticks, DateTimeKind.Utc)
            Next
        End If
        Return Result
    End Function

    Private Function ReadText(Item As Newtonsoft.Json.Linq.JObject, Key As String, DefaultValue As String) As String
        Dim Token = Item(Key)
        If Token Is Nothing OrElse Token.Type <> Newtonsoft.Json.Linq.JTokenType.String Then Return DefaultValue
        Return CStr(Token)
    End Function

    ''' <summary>在锁内修改内存状态并原子保存；保存失败则还原内存状态并抛出异常。</summary>
    Private Function ModifyState(Of T)(Folder As String, Mutation As Func(Of InstanceGroupState, T)) As T
        SyncLock StoreLock
            Dim Key As String = NormalizeFolder(Folder)
            Dim State As InstanceGroupState = GetGroupState(Key)
            Dim Backup As InstanceGroupState = DeserializeState(SerializeState(State))
            Dim BeforeJson As String = SerializeState(State)
            Try
                Dim Result As T = Mutation(State)
                If SerializeState(State) <> BeforeJson Then
                    If BrokenStores.Contains(Key) Then
                        '损坏的原文件先改名留作恢复副本，再写入新状态，不能让空状态直接覆盖它。
                        Dim FilePath As String = GetStorePath(Key)
                        If IO.File.Exists(FilePath) Then
                            IO.File.Move(FilePath, FilePath & ".corrupt-" & Date.UtcNow.ToString("yyyyMMddHHmmssfff") & ".bak")
                        End If
                        BrokenStores.Remove(Key)
                        _LastStorageError = ""
                    End If
                    WriteStateToDisk(Key, State)
                End If
                Return Result
            Catch
                State.SortMode = Backup.SortMode
                State.Groups = Backup.Groups
                State.Assignments = Backup.Assignments
                State.DefaultNames = Backup.DefaultNames
                State.InstalledTimes = Backup.InstalledTimes
                Throw
            End Try
        End SyncLock
    End Function

#End Region

#Region "分组与归属"

    Public Function IsDefaultGroupKey(Key As String) As Boolean
        Return Not String.IsNullOrEmpty(Key) AndAlso DefaultGroupKeys.Contains(Key, StringComparer.OrdinalIgnoreCase)
    End Function

    Private Function TryNormalizeDefaultKey(Value As String, ByRef Key As String) As Boolean
        For Each Candidate As String In DefaultGroupKeys
            If String.Equals(Candidate, Value, StringComparison.OrdinalIgnoreCase) Then
                Key = Candidate
                Return True
            End If
        Next
        Return False
    End Function

    Private Function FindGroup(State As InstanceGroupState, Id As String) As InstanceGroupInfo
        If State Is Nothing OrElse String.IsNullOrEmpty(Id) Then Return Nothing
        Return State.Groups.FirstOrDefault(Function(g) String.Equals(g.Id, Id, StringComparison.OrdinalIgnoreCase))
    End Function

    ''' <summary>取得版本当前所在的分组键：人工指定优先，失效的指定回退到自动分类。</summary>
    Public Function GetEffectiveGroupKey(State As InstanceGroupState, VersionKey As String, AutoGroupKey As String) As String
        If State Is Nothing OrElse String.IsNullOrEmpty(VersionKey) Then Return AutoGroupKey
        Dim Target As String = ""
        If Not State.Assignments.TryGetValue(VersionKey, Target) OrElse Target = "" Then Return AutoGroupKey
        If String.Equals(Target, AutoGroupKey, StringComparison.OrdinalIgnoreCase) Then Return AutoGroupKey
        Dim DefaultKey As String = ""
        If TryNormalizeDefaultKey(Target, DefaultKey) Then Return DefaultKey
        Dim Group As InstanceGroupInfo = FindGroup(State, Target)
        If Group IsNot Nothing Then Return Group.Id
        Return AutoGroupKey
    End Function

    ''' <summary>取得默认分组当前显示的标题（自定义标题优先）。</summary>
    Public Function GetDefaultGroupDisplayTitle(State As InstanceGroupState, DefaultGroupKey As String) As String
        Dim GroupAlias As String = ""
        If State IsNot Nothing Then State.DefaultNames.TryGetValue(DefaultGroupKey, GroupAlias)
        If String.IsNullOrWhiteSpace(GroupAlias) Then Return GetDefaultGroupTitle(DefaultGroupKey)
        Return GroupAlias
    End Function

    ''' <summary>返回当前显示的默认分组列表：自定义标题保留，未改名的 API 分组由调用方传入的自动标题代替。</summary>
    Public Function GetDefaultGroupDisplayGroups(State As InstanceGroupState, ApiAutomaticTitle As String) As List(Of KeyValuePair(Of String, String))
        Dim Result As New List(Of KeyValuePair(Of String, String))
        For Each Key As String In DefaultGroupKeys
            Dim Display As String = GetDefaultGroupDisplayTitle(State, Key)
            If Key = "API" AndAlso Not (State IsNot Nothing AndAlso State.DefaultNames.ContainsKey(Key)) AndAlso Not String.IsNullOrWhiteSpace(ApiAutomaticTitle) Then Display = ApiAutomaticTitle
            Result.Add(New KeyValuePair(Of String, String)(Key, Display))
        Next
        Return Result
    End Function

    ''' <summary>返回移动菜单的可选目标：统一的“默认”入口，以及全部自定义分组（新建的在前）。
    ''' “默认”不作为人工归属键写入；选择它只需清除版本的人工归属，由 PCL 原有分类决定实际分组。</summary>
    Public Function GetMoveTargetGroups(State As InstanceGroupState) As List(Of KeyValuePair(Of String, String))
        Dim Result As New List(Of KeyValuePair(Of String, String)) From {New KeyValuePair(Of String, String)("", DefaultChoiceTitle)}
        If State IsNot Nothing Then
            For i = State.Groups.Count - 1 To 0 Step -1
                Dim Group As InstanceGroupInfo = State.Groups(i)
                Result.Add(New KeyValuePair(Of String, String)(Group.Id, Group.Name))
            Next
        End If
        Return Result
    End Function

    ''' <summary>返回当前分组状态下所有对用户可见的分组标题（不含计数）。</summary>
    Public Function GetExistingGroupNames(State As InstanceGroupState) As List(Of String)
        Dim Result As New List(Of String) From {DefaultChoiceTitle}
        For Each Key As String In ReservedDefaultTitles
            Result.Add(Key)
        Next
        If State IsNot Nothing Then
            For Each GroupAlias As String In State.DefaultNames.Values
                If Not String.IsNullOrWhiteSpace(GroupAlias) Then Result.Add(GroupAlias)
            Next
            For Each Group As InstanceGroupInfo In State.Groups
                Result.Add(Group.Name)
            Next
        End If
        Return Result.Distinct(StringComparer.OrdinalIgnoreCase).ToList()
    End Function

    ''' <summary>默认分组未重命名时展示的原名。</summary>
    Public Function GetDefaultGroupTitle(DefaultGroupKey As String) As String
        Select Case DefaultGroupKey
            Case "Star" : Return "收藏夹"
            Case "API" : Return "可安装 Mod"
            Case "OriginalLike" : Return "常规版本"
            Case "Rubbish" : Return "不常用版本"
            Case "Fool" : Return "愚人节版本"
            Case "Error" : Return "错误的版本"
            Case "Hidden" : Return "隐藏的版本"
            Case Else : Return ""
        End Select
    End Function

    ''' <summary>校验新建或重命名分组时的输入，通过时返回空字符串。</summary>
    ''' <param name="AllowedDefaultNames">重命名默认分组时，允许使用的该分组默认标题。</param>
    Public Function ValidateGroupName(Input As String, OtherNames As IEnumerable(Of String), Optional AllowedDefaultNames As IEnumerable(Of String) = Nothing) As String
        Dim Name As String = NormalizeName(Input)
        If Name.Length = 0 Then Return "分组名称不能为空！"
        If Name.Length > MaxGroupNameLength Then Return $"分组名称不能超过 {MaxGroupNameLength} 个字符！"
        If Name.Any(Function(c) Char.IsControl(c)) Then Return "分组名称不能包含控制字符！"
        If String.Equals(Name, DefaultChoiceTitle, StringComparison.OrdinalIgnoreCase) Then Return """默认""是移动菜单的保留选项，请换一个分组名称！"
        Dim Allowed As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
        If AllowedDefaultNames IsNot Nothing Then
            For Each Item As String In AllowedDefaultNames
                Allowed.Add(NormalizeName(Item))
            Next
        End If
        If ReservedDefaultTitles.Any(Function(n) String.Equals(n, Name, StringComparison.OrdinalIgnoreCase)) AndAlso Not Allowed.Contains(Name) Then
            Return "分组名称不能与默认分组重名！"
        End If
        If OtherNames IsNot Nothing AndAlso OtherNames.Any(Function(n) String.Equals(NormalizeName(n), Name, StringComparison.OrdinalIgnoreCase)) Then
            Return "已存在同名分组！"
        End If
        Return ""
    End Function

    ''' <summary>校验重命名输入；默认分组允许恢复自己的自动标题，不允许占用其他分组的标题。</summary>
    Public Function ValidateGroupRename(State As InstanceGroupState, GroupKey As String, Input As String, Optional ApiAutomaticTitle As String = "") As String
        If State Is Nothing Then Return "分组状态不存在。"
        If IsDefaultGroupKey(GroupKey) Then
            Dim Key As String = ""
            TryNormalizeDefaultKey(GroupKey, Key)
            Dim OtherNames As New List(Of String)
            For Each Existing As InstanceGroupInfo In State.Groups
                OtherNames.Add(Existing.Name)
            Next
            For Each Pair As KeyValuePair(Of String, String) In State.DefaultNames
                If Not String.Equals(Pair.Key, Key, StringComparison.OrdinalIgnoreCase) AndAlso Not String.IsNullOrWhiteSpace(Pair.Value) Then OtherNames.Add(Pair.Value)
            Next
            Dim Allowed As IEnumerable(Of String) = If(String.Equals(Key, "API", StringComparison.OrdinalIgnoreCase), ApiDefaultTitles, {GetDefaultGroupTitle(Key)})
            Dim ErrorMessage As String = ValidateGroupName(Input, OtherNames, Allowed)
            If ErrorMessage <> "" Then Return ErrorMessage
            '保持未改名 API 卡片的当前自动标题不会产生额外的别名。
            If Key = "API" AndAlso Not State.DefaultNames.ContainsKey(Key) AndAlso String.Equals(NormalizeName(Input), NormalizeName(ApiAutomaticTitle), StringComparison.OrdinalIgnoreCase) Then Return ""
            Return ""
        End If
        Dim Group As InstanceGroupInfo = FindGroup(State, GroupKey)
        If Group Is Nothing Then Return "目标分组不存在。"
        Dim Other As New List(Of String)(ReservedDefaultTitles)
        For Each Existing As InstanceGroupInfo In State.Groups
            If Existing IsNot Group Then Other.Add(Existing.Name)
        Next
        For Each GroupAlias As String In State.DefaultNames.Values
            If Not String.IsNullOrWhiteSpace(GroupAlias) Then Other.Add(GroupAlias)
        Next
        Return ValidateGroupName(Input, Other)
    End Function

    Public Function AddCustomGroup(Folder As String, GroupName As String) As InstanceGroupInfo
        Return ModifyState(Folder,
            Function(State) As InstanceGroupInfo
                Dim Name As String = NormalizeName(GroupName)
                Dim OtherNames As New List(Of String)(ReservedDefaultTitles)
                For Each Existing As InstanceGroupInfo In State.Groups
                    OtherNames.Add(Existing.Name)
                Next
                For Each GroupAlias As String In State.DefaultNames.Values
                    If Not String.IsNullOrWhiteSpace(GroupAlias) Then OtherNames.Add(GroupAlias)
                Next
                Dim ErrorMessage As String = ValidateGroupName(Name, OtherNames)
                If ErrorMessage <> "" Then Throw New ArgumentException(ErrorMessage, NameOf(GroupName))
                Dim NewGroup As New InstanceGroupInfo With {.Id = "g-" & Guid.NewGuid().ToString("N"), .Name = Name}
                State.Groups.Add(NewGroup)
                Return NewGroup
            End Function)
    End Function

    Public Function RenameCustomGroup(Folder As String, GroupId As String, NewName As String) As Boolean
        Return ModifyState(Folder,
            Function(State) As Boolean
                Dim Group As InstanceGroupInfo = FindGroup(State, GroupId)
                If Group Is Nothing Then Return False
                Dim Name As String = NormalizeName(NewName)
                If String.Equals(Group.Name, Name, StringComparison.Ordinal) Then Return False
                Dim OtherNames As New List(Of String)(ReservedDefaultTitles)
                For Each Existing As InstanceGroupInfo In State.Groups
                    If Existing IsNot Group Then OtherNames.Add(Existing.Name)
                Next
                For Each GroupAlias As String In State.DefaultNames.Values
                    If Not String.IsNullOrWhiteSpace(GroupAlias) Then OtherNames.Add(GroupAlias)
                Next
                Dim ErrorMessage As String = ValidateGroupName(Name, OtherNames)
                If ErrorMessage <> "" Then Throw New ArgumentException(ErrorMessage, NameOf(NewName))
                Group.Name = Name
                Return True
            End Function)
    End Function

    ''' <summary>API 分组可自动显示的名称。除静态原名外，其他名称都可能是随加载器变化的自动标题，重命名时须作为保留名称校验。</summary>
    Public ReadOnly ApiDefaultTitles As String() = {"可安装 Mod", "Forge 版本", "NeoForge 版本", "LiteLoader 版本", "Fabric 版本"}

    ''' <summary>是否为模块已知的、指定默认分组的静态原名。API 当前可动态显示其他加载器名称，因此不等于静态原名时视为显式标题。</summary>
    Public Function IsAutomaticDefaultTitle(DefaultGroupKey As String, Title As String) As Boolean
        Return String.Equals(GetDefaultGroupTitle(DefaultGroupKey), Title, StringComparison.OrdinalIgnoreCase)
    End Function

    ''' <summary>设置默认分组的自定义标题；传入空字符串则恢复默认标题。</summary>
    Public Function SetDefaultGroupAlias(Folder As String, DefaultGroupKey As String, GroupAlias As String) As Boolean
        Return ModifyState(Folder,
            Function(State) As Boolean
                Dim Key As String = ""
                If Not TryNormalizeDefaultKey(DefaultGroupKey, Key) Then Throw New ArgumentException("未知的默认分组。", NameOf(DefaultGroupKey))
                Dim NewAlias As String = NormalizeName(GroupAlias)
                Dim OldAlias As String = ""
                State.DefaultNames.TryGetValue(Key, OldAlias)
                OldAlias = If(OldAlias, "")
                If String.Equals(OldAlias, NewAlias, StringComparison.Ordinal) Then Return False
                '重命名为默认原名表示取消自定义标题；API 卡片的默认标题取决于实际加载器
                If IsAutomaticDefaultTitle(Key, NewAlias) Then NewAlias = ""
                If NewAlias <> "" Then
                    Dim OtherNames As IEnumerable(Of String) = State.Groups.Select(Function(g) g.Name).Concat(State.DefaultNames.Where(Function(p) Not String.Equals(p.Key, Key, StringComparison.OrdinalIgnoreCase)).Select(Function(p) p.Value)).Where(Function(n) Not String.IsNullOrWhiteSpace(n))
                    Dim AllowedNames As IEnumerable(Of String) = If(String.Equals(Key, "API", StringComparison.OrdinalIgnoreCase), ApiDefaultTitles, {GetDefaultGroupTitle(Key)})
                    Dim ErrorMessage As String = ValidateGroupName(NewAlias, OtherNames, AllowedNames)
                    If ErrorMessage <> "" Then Throw New ArgumentException(ErrorMessage, NameOf(GroupAlias))
                    State.DefaultNames(Key) = NewAlias
                Else
                    State.DefaultNames.Remove(Key)
                End If
                Return True
            End Function)
    End Function

    ''' <summary>删除自定义分组，其中的版本回到各自的自动分类。</summary>
    Public Function DeleteCustomGroup(Folder As String, GroupId As String) As Boolean
        Return ModifyState(Folder,
            Function(State) As Boolean
                Dim Group As InstanceGroupInfo = FindGroup(State, GroupId)
                If Group Is Nothing Then Return False
                State.Groups.Remove(Group)
                For Each VersionKey As String In State.Assignments.Where(Function(p) String.Equals(p.Value, Group.Id, StringComparison.OrdinalIgnoreCase)).Select(Function(p) p.Key).ToList()
                    State.Assignments.Remove(VersionKey)
                Next
                Return True
            End Function)
    End Function

    ''' <summary>低层归属写入：目标可为默认键或自定义 Id；界面移动自定义分组用本方法，交回自动分类请用 ClearGroupAssignment。</summary>
    Public Function AssignVersion(Folder As String, VersionKey As String, TargetGroupKey As String, AutoGroupKey As String) As Boolean
        Return ModifyState(Folder,
            Function(State) As Boolean
                If String.IsNullOrEmpty(VersionKey) Then Throw New ArgumentException("版本标识不能为空。", NameOf(VersionKey))
                Dim Canonical As String = ""
                If TargetGroupKey Is Nothing OrElse String.IsNullOrEmpty(TargetGroupKey) OrElse String.Equals(TargetGroupKey, "Auto", StringComparison.OrdinalIgnoreCase) Then
                    TargetGroupKey = AutoGroupKey
                End If
                If String.Equals(TargetGroupKey, AutoGroupKey, StringComparison.OrdinalIgnoreCase) Then
                    Canonical = ""
                ElseIf String.Equals(TargetGroupKey, "Auto", StringComparison.OrdinalIgnoreCase) Then
                    Canonical = ""
                ElseIf TryNormalizeDefaultKey(TargetGroupKey, Canonical) Then
                    '保持规范键名
                Else
                    Dim Group As InstanceGroupInfo = FindGroup(State, TargetGroupKey)
                    If Group Is Nothing Then Throw New ArgumentException("目标分组不存在。", NameOf(TargetGroupKey))
                    Canonical = Group.Id
                End If
                Dim Existing As String = ""
                State.Assignments.TryGetValue(VersionKey, Existing)
                If Canonical = "" Then
                    If Not State.Assignments.ContainsKey(VersionKey) Then Return False
                    State.Assignments.Remove(VersionKey)
                    Return True
                End If
                If String.Equals(Existing, Canonical, StringComparison.OrdinalIgnoreCase) Then Return False
                State.Assignments(VersionKey) = Canonical
                Return True
            End Function)
    End Function

    ''' <summary>清除版本的人工归属，让它回到当前自动分类；没有人工归属时返回 False。</summary>
    Public Function ClearGroupAssignment(Folder As String, VersionKey As String) As Boolean
        Return ModifyState(Folder,
            Function(State) As Boolean
                If String.IsNullOrEmpty(VersionKey) Then Return False
                Return State.Assignments.Remove(VersionKey)
            End Function)
    End Function

    ''' <summary>清理已经不存在的版本留下的人工归属与安装时间；只在完整加载后调用。</summary>
    Public Function PruneAssignments(Folder As String, ExistingVersionKeys As IEnumerable(Of String)) As Boolean
        Return ModifyState(Folder,
            Function(State) As Boolean
                Dim Existing As New HashSet(Of String)(ExistingVersionKeys, StringComparer.OrdinalIgnoreCase)
                Dim StaleKeys As List(Of String) = State.Assignments.Keys.Where(Function(k) Not Existing.Contains(k)).ToList()
                If StaleKeys.Count > 0 Then
                    For Each VersionKey As String In StaleKeys
                        State.Assignments.Remove(VersionKey)
                    Next
                End If
                Dim StaleTimes As List(Of String) = State.InstalledTimes.Keys.Where(Function(k) Not Existing.Contains(k)).ToList()
                If StaleTimes.Count > 0 Then
                    For Each VersionKey As String In StaleTimes
                        State.InstalledTimes.Remove(VersionKey)
                    Next
                End If
                Return StaleKeys.Count > 0 OrElse StaleTimes.Count > 0
            End Function)
    End Function

    ''' <summary>版本文件夹改名后把人工归属转移到新名称。</summary>
    Public Function RenameVersion(Folder As String, OldVersionKey As String, NewVersionKey As String) As Boolean
        If String.Equals(OldVersionKey, NewVersionKey, StringComparison.OrdinalIgnoreCase) Then Return False
        Return ModifyState(Folder,
            Function(State) As Boolean
                Dim Target As String = ""
                Dim Changed As Boolean = False
                If State.Assignments.TryGetValue(OldVersionKey, Target) Then
                    State.Assignments.Remove(OldVersionKey)
                    State.Assignments(NewVersionKey) = Target
                    Changed = True
                End If
                Dim Installed As DateTime
                If State.InstalledTimes.TryGetValue(OldVersionKey, Installed) Then
                    State.InstalledTimes.Remove(OldVersionKey)
                    State.InstalledTimes(NewVersionKey) = Installed
                    Changed = True
                End If
                Return Changed
            End Function)
    End Function

    ''' <summary>为尚未记录安装时间的版本补充时间。已有记录不会改变，包括版本改名后迁移的记录。</summary>
    Public Function RecordInstallTimes(Folder As String, Observed As Dictionary(Of String, DateTime)) As Boolean
        Return ModifyState(Folder,
            Function(State) As Boolean
                Dim Changed As Boolean = False
                For Each Pair As KeyValuePair(Of String, DateTime) In Observed
                    If Pair.Key = "" OrElse State.InstalledTimes.ContainsKey(Pair.Key) Then Continue For
                    If Pair.Value = DateTime.MinValue Then Continue For '填充解析期内可能有尚未完成的版本，下次完整加载时再记录。
                    '写入的始终是 UTC 时间；目录时间不可用时不能拿 MinValue 做时区转换。
                    Dim UtcValue As DateTime = Pair.Value
                    If UtcValue.Kind <> DateTimeKind.Utc Then UtcValue = UtcValue.ToUniversalTime()
                    State.InstalledTimes(Pair.Key) = UtcValue
                    Changed = True
                Next
                Return Changed
            End Function)
    End Function

    Public Function GetInstalledTime(State As InstanceGroupState, VersionKey As String) As DateTime
        If State Is Nothing OrElse String.IsNullOrEmpty(VersionKey) Then Return DateTime.MinValue
        Dim Value As DateTime
        If Not State.InstalledTimes.TryGetValue(VersionKey, Value) Then Return DateTime.MinValue
        Return Value.ToUniversalTime()
    End Function

    ''' <summary>取得用于排序的安装时间，尚未落盘时以当前可观察到的目录时间兜底。</summary>
    Public Function GetInstalledTimeForSort(State As InstanceGroupState, VersionKey As String, VersionPath As String) As DateTime
        Dim Recorded As DateTime = GetInstalledTime(State, VersionKey)
        If Recorded <> DateTime.MinValue Then Return Recorded
        Return GetObservedInstalledTime(VersionPath)
    End Function

    Public Function SetSortMode(Folder As String, Mode As GroupSortModes) As Boolean
        Return ModifyState(Folder,
            Function(State) As Boolean
                If Not [Enum].IsDefined(GetType(GroupSortModes), Mode) Then Throw New ArgumentOutOfRangeException(NameOf(Mode))
                If State.SortMode = Mode Then Return False
                State.SortMode = Mode
                Return True
            End Function)
    End Function

#End Region

#Region "排序"

    Private Function ParseVersionSegment(Segments As String(), Index As Integer) As Integer
        If Index >= Segments.Length Then Return 0
        Dim Match = System.Text.RegularExpressions.Regex.Match(Segments(Index), "^\d+")
        Dim Number As Integer
        If Match.Success AndAlso Integer.TryParse(Match.Value, Number) Then Return Number
        Return 0
    End Function

    ''' <summary>
    ''' 把 MC 版本名转成可比较的三段式版本号，采用项目的版本解析规则；旧快照等无法编号的返回 Nothing。
    ''' </summary>
    Public Function ParseGameVersion(VanillaName As String) As System.Version
        If String.IsNullOrWhiteSpace(VanillaName) Then Return Nothing
        Dim Lowered As String = VanillaName.Trim().ToLowerInvariant().Replace("_unobfuscated", "").Replace(" unobfuscated", "")
        Dim VersionAlias As String = ""
        Select Case Lowered
            Case "15w14a" : VersionAlias = "1.8.3"
            Case "24w14potato" : VersionAlias = "1.20.4"
            Case "25w14craftmine" : VersionAlias = "1.21.4"
            Case "26w14a" : VersionAlias = "26.1.1"
        End Select
        If Lowered.StartsWith("2.0") Then VersionAlias = "1.5.1"
        If Lowered.Contains(".rv-pre") Then VersionAlias = "1.9.2"
        If Lowered.Contains("shareware") Then VersionAlias = "1.13.2"
        If Lowered.StartsWith("20w14") AndAlso Lowered <> "20w14a" Then VersionAlias = "1.15.2"
        If Lowered.Contains("oneblockatatime") Then VersionAlias = "1.18.2"
        If Lowered.Contains("23w13a") AndAlso Lowered <> "20w13a" Then VersionAlias = "1.19.4"
        'Old、Unknown 与实验性快照 pending 没有数字版本号，不能把它们的名称当作可比较版本。
        If Lowered = "old" OrElse Lowered = "unknown" OrElse Lowered = "pending" Then Return Nothing
        If VersionAlias <> "" Then Lowered = VersionAlias
        '新版号采用 26.1 这样的两段年份格式，旧版为 1.x；按别名归一后的名称判断，避免把 26w14a 等快照漏掉。
        Dim IsNewScheme As Boolean = System.Text.RegularExpressions.Regex.IsMatch(Lowered, "^[2-9][0-9]\.")
        Dim Segments As String() = Lowered.Split({" "c, "_"c, "-"c, "."c})
        Try
            If Lowered.StartsWith("1.") Then Return New System.Version(ParseVersionSegment(Segments, 1), 0, ParseVersionSegment(Segments, 2))
            If IsNewScheme AndAlso Segments.Length > 0 Then
                Return New System.Version(ParseVersionSegment(Segments, 0), ParseVersionSegment(Segments, 1), ParseVersionSegment(Segments, 2))
            End If
        Catch
            Return Nothing
        End Try
        Return Nothing
    End Function

    ''' <summary>从 McVersion 信息生成摘要中的游戏版本部分；保留可靠的原版/组件信息，未知时置空。</summary>
    Public Function GetGameVersionForSort(VanillaName As String, Drop As Integer, Reliable As Boolean, KnownValid As Boolean) As Tuple(Of Integer, System.Version, String)
        If Not KnownValid OrElse Not Reliable OrElse String.IsNullOrWhiteSpace(VanillaName) Then Return Tuple.Create(-1, CType(Nothing, System.Version), "")
        If String.Equals(VanillaName, "Unknown", StringComparison.OrdinalIgnoreCase) OrElse String.Equals(VanillaName, "Old", StringComparison.OrdinalIgnoreCase) Then Return Tuple.Create(-1, CType(Nothing, System.Version), "")
        Dim Parsed As System.Version = ParseGameVersion(VanillaName)
        '无有效编号的标签不携带 Drop，避免按不可靠的版本顺序比较。
        If Parsed Is Nothing Then Return Tuple.Create(-1, CType(Nothing, System.Version), "")
        Return Tuple.Create(Drop, Parsed, VanillaName)
    End Function

    Public Function GetSortModeName(Mode As GroupSortModes) As String
        Select Case Mode
            Case GroupSortModes.InstalledTime : Return "创建时间"
            Case GroupSortModes.ModLoader : Return "模组加载器"
            Case GroupSortModes.GameVersion : Return "我的世界版本"
            Case Else : Return "首字母"
        End Select
    End Function

    ''' <summary>
    ''' 生成加载器排序键：原版在前，其余按加载器类别组合分组，未知或无效版本在后。
    ''' </summary>
    Public Function GetLoaderSortKey(hasForge As Boolean, hasNeoForge As Boolean, hasFabric As Boolean, hasLiteLoader As Boolean, hasOptiFine As Boolean, isCleanroom As Boolean, Optional isValid As Boolean = True) As String
        If Not isValid Then Return "99"
        Dim Parts As New List(Of String)
        If hasForge Then Parts.Add("01")
        If hasNeoForge Then Parts.Add("02")
        If hasFabric Then Parts.Add("03")
        If hasLiteLoader Then Parts.Add("04")
        If hasOptiFine Then Parts.Add("05")
        If isCleanroom Then Parts.Add("06")
        If Parts.Count = 0 Then Return "00"
        Return Parts.OrderBy(Function(p) p).Aggregate(Function(a, b) a & "+" & b)
    End Function

    ''' <summary>首次观察到版本时采用的安装时间：优先使用版本文件夹的创建时间，无效时退回最后修改时间。</summary>
    Public Function GetObservedInstalledTime(VersionPath As String) As DateTime
        Try
            Dim Info As New IO.DirectoryInfo(VersionPath)
            If Not Info.Exists Then Return DateTime.MinValue
            Dim Observed As DateTime = Info.CreationTimeUtc
            Dim ValidEarliest As New DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc)
            Dim ValidLatest As DateTime = DateTime.UtcNow.AddDays(1)
            If Observed <= ValidEarliest OrElse Observed > ValidLatest Then Observed = Info.LastWriteTimeUtc
            If Observed <= ValidEarliest OrElse Observed > ValidLatest Then Return DateTime.MinValue
            Return Observed.ToUniversalTime()
        Catch
            Return DateTime.MinValue
        End Try
    End Function

    Public Function GetNextSortMode(Mode As GroupSortModes) As GroupSortModes
        Select Case Mode
            Case GroupSortModes.Name : Return GroupSortModes.InstalledTime
            Case GroupSortModes.InstalledTime : Return GroupSortModes.ModLoader
            Case GroupSortModes.ModLoader : Return GroupSortModes.GameVersion
            Case Else : Return GroupSortModes.Name
        End Select
    End Function

    'GB2312 一级、二级汉字的区位首字母边界。拼音取首字母而非整字全拼，多音字按固定编码归类。
    Private ReadOnly PinyinBoundaries As Integer() = {45217, 45253, 45761, 46318, 46826, 47010, 47297, 47614, 48119, 49062, 49324, 49896, 50371, 50614, 50622, 50906, 51387, 51446, 52222, 52698, 52980, 53689, 54481, 55290}
    Private Const PinyinLetters As String = "ABCDEFGHJKLMNOPQRSTWXYZ"
    Private ReadOnly GbEncoding As Text.Encoding = Text.Encoding.GetEncoding(936)

    Private Function GetPinyinInitial(ch As Char) As Char
        Dim Bytes As Byte() = GbEncoding.GetBytes(ch.ToString())
        If Bytes.Length <> 2 Then Return ChrW(0)
        Dim Code As Integer = Bytes(0) * 256 + Bytes(1)
        For i = 0 To PinyinLetters.Length - 1
            If Code >= PinyinBoundaries(i) AndAlso Code < PinyinBoundaries(i + 1) Then Return PinyinLetters(i)
        Next
        Return ChrW(0)
    End Function

    ''' <summary>生成首字母排序键：拉丁字母不区分大小写，汉字取拼音首字母，标点和空白忽略。</summary>
    Public Function GetNameSortKey(Value As String) As String
        If String.IsNullOrEmpty(Value) Then Return ""
        Dim Builder As New Text.StringBuilder(Value.Length)
        Dim Normalized As String = Value
        Try
            '文件名可能包含不成对的代理项，此时正常化会抛异常；保留原字符并跳过无法识别的字符即可。
            Normalized = Value.Normalize(Text.NormalizationForm.FormKC)
        Catch ex As ArgumentException
        End Try
        For Each ch As Char In Normalized
            Dim Code As Integer = AscW(ch) And &HFFFF
            If (Code >= 65 AndAlso Code <= 90) OrElse (Code >= 97 AndAlso Code <= 122) OrElse Char.IsDigit(ch) Then
                Builder.Append(Char.ToLowerInvariant(ch))
            ElseIf Code >= &H4E00 AndAlso Code <= &H9FFF Then
                Dim Initial As Char = GetPinyinInitial(ch)
                If Initial <> ChrW(0) Then Builder.Append(Char.ToLowerInvariant(Initial))
            ElseIf Char.IsLetter(ch) Then
                Builder.Append(Char.ToLowerInvariant(ch))
            End If
        Next
        Return Builder.ToString()
    End Function

    Private Function CompareNameKeys(Left As String, Right As String) As Integer
        Dim i As Integer = 0, j As Integer = 0
        While i < Left.Length AndAlso j < Right.Length
            If Char.IsDigit(Left(i)) AndAlso Char.IsDigit(Right(j)) Then
                Dim iStart As Integer = i, jStart As Integer = j
                While i < Left.Length AndAlso Char.IsDigit(Left(i)) : i += 1 : End While
                While j < Right.Length AndAlso Char.IsDigit(Right(j)) : j += 1 : End While
                Dim iSignificant As Integer = iStart, jSignificant As Integer = jStart
                While iSignificant < i AndAlso Left(iSignificant) = "0"c : iSignificant += 1 : End While
                While jSignificant < j AndAlso Right(jSignificant) = "0"c : jSignificant += 1 : End While
                Dim iLength As Integer = i - iSignificant, jLength As Integer = j - jSignificant
                If iLength <> jLength Then Return iLength.CompareTo(jLength)
                For k = 0 To iLength - 1
                    If Left(iSignificant + k) <> Right(jSignificant + k) Then Return Left(iSignificant + k).CompareTo(Right(jSignificant + k))
                Next
            Else
                If Left(i) <> Right(j) Then Return Left(i).CompareTo(Right(j))
                i += 1 : j += 1
            End If
        End While
        Return (Left.Length - i).CompareTo(Right.Length - j)
    End Function

    Private Function CompareEntryNames(Left As InstanceSortEntry, Right As InstanceSortEntry) As Integer
        Dim Result As Integer = CompareNameKeys(Left.NameSortKeyValue, Right.NameSortKeyValue)
        If Result <> 0 Then Return Result
        Result = StringComparer.OrdinalIgnoreCase.Compare(Left.Name, Right.Name)
        If Result <> 0 Then Return Result
        Return StringComparer.Ordinal.Compare(Left.Name, Right.Name)
    End Function

    Private Class EntryComparer
        Implements IComparer(Of InstanceSortEntry)
        Private ReadOnly Mode As GroupSortModes
        Public Sub New(SortMode As GroupSortModes)
            Mode = SortMode
        End Sub
        Public Function Compare(Left As InstanceSortEntry, Right As InstanceSortEntry) As Integer Implements IComparer(Of InstanceSortEntry).Compare
            If Left Is Right Then Return 0
            If Left Is Nothing Then Return -1
            If Right Is Nothing Then Return 1
            Dim Result As Integer = 0
            Select Case Mode
                Case GroupSortModes.InstalledTime
                    Result = Right.InstalledAt.CompareTo(Left.InstalledAt)
                Case GroupSortModes.ModLoader
                    Result = StringComparer.OrdinalIgnoreCase.Compare(Left.LoaderKey, Right.LoaderKey)
                Case GroupSortModes.GameVersion
                    Dim LeftValid As Boolean = Left.GameDrop >= 0 AndAlso Left.GameVersion IsNot Nothing
                    Dim RightValid As Boolean = Right.GameDrop >= 0 AndAlso Right.GameVersion IsNot Nothing
                    If LeftValid <> RightValid Then Return If(LeftValid, -1, 1)
                    If LeftValid Then
                        Result = Right.GameDrop.CompareTo(Left.GameDrop)
                        If Result = 0 Then Result = Right.GameVersion.CompareTo(Left.GameVersion)
                        If Result = 0 Then Result = StringComparer.OrdinalIgnoreCase.Compare(Right.GameVersionName, Left.GameVersionName)
                    End If
            End Select
            If Result <> 0 Then Return Result
            Result = CompareEntryNames(Left, Right)
            If Result <> 0 Then Return Result
            Return StringComparer.OrdinalIgnoreCase.Compare(Left.Key, Right.Key)
        End Function
    End Class

    ''' <summary>按选定方式返回排好序的新列表，不修改传入的集合。</summary>
    Public Function SortInstanceEntries(Source As IEnumerable(Of InstanceSortEntry), Mode As GroupSortModes) As List(Of InstanceSortEntry)
        If Source Is Nothing Then Return New List(Of InstanceSortEntry)
        Return Source.Where(Function(e) e IsNot Nothing).OrderBy(Function(e) e, New EntryComparer(Mode)).ToList()
    End Function

#End Region

End Module
