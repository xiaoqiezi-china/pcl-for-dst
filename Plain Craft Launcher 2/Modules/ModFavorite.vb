Imports Newtonsoft.Json.Linq

''' <summary>
''' 一条收藏记录。存 ResourceProject 的完整 JSON，重启后能还原成可跳转的对象。
''' </summary>
Public Class FavoriteEntry
    Public Property ResourceType As Integer
    Public Property Title As String = ""
    Public Property SubTitle As String = ""
    Public Property Description As String = ""
    Public Property Logo As String = ""
    Public Property ProjectJson As String = ""
    Public Property TimeTicks As Long
    Public Property Key As String = ""
End Class

''' <summary>
''' 社区资源收藏夹。本地存文件（PCL\DstFavorites.json），开启同步时再写一份到云端。
''' </summary>
Friend Module ModFavorite

    Private Const CloudKey As String = "dst_favorites"
    Private Const SyncSettingKey As String = "DstFavCloud"
    Private Const LegacyKey As String = "DstFavorites"

    Private ReadOnly Items As New List(Of FavoriteEntry)
    Private Loaded As Boolean
    Private ReadOnly Lock As New Object
    ''' <summary>上次与云端合并成功的时间，用于节流。</summary>
    Private LastSyncAt As Date = Date.MinValue
    ''' <summary>两次自动同步之间的最小间隔。</summary>
    Private ReadOnly SyncInterval As TimeSpan = TimeSpan.FromMinutes(3)

    ''' <summary>本地收藏文件：放在 %AppData%\PCL 下，不随启动器副本移动而分裂。</summary>
    Public ReadOnly Property LocalSavePath As String
        Get
            Return Paths.AppDataThenName & "DstFavorites.json"
        End Get
    End Property

    ''' <summary>旧版收藏文件：启动器目录下的 PCL\DstFavorites.json，仅在迁移时读取。</summary>
    Private ReadOnly Property LegacySavePath As String
        Get
            Return Paths.Base & "PCL\DstFavorites.json"
        End Get
    End Property

    ''' <summary>是否同步至云。</summary>
    Public Property SyncToCloud As Boolean
        Get
            Return Settings.Get(Of Boolean)(SyncSettingKey)
        End Get
        Set(value As Boolean)
            Settings.Set(SyncSettingKey, value)
        End Set
    End Property

    Private Function Serialize() As String
        Dim Arr As New JArray
        SyncLock Lock
            For Each E In Items
                Arr.Add(New JObject From {
                    {"t", E.ResourceType}, {"n", E.Title}, {"s", E.SubTitle},
                    {"d", E.Description}, {"l", E.Logo}, {"p", E.ProjectJson},
                    {"k", E.TimeTicks}, {"id", E.Key}})
            Next
        End SyncLock
        Return Arr.ToString(Newtonsoft.Json.Formatting.None)
    End Function

    ''' <summary>云端数据的上限：超过就没法当成收藏夹，直接丢弃并记日志。</summary>
    Private Const CloudMaxBytes As Integer = 1024 * 1024
    Private Const CloudMaxItems As Integer = 10000

    Private Function ParseEntries(Json As String) As List(Of FavoriteEntry)
        Dim Result As New List(Of FavoriteEntry)
        If String.IsNullOrWhiteSpace(Json) Then Return Result
        '云端内容不是我们生成的，进来先做两道硬限制：
        '超长文本会把内存吃光，深层嵌套会让解析栈溢出
        If Json.Length > CloudMaxBytes Then
            Logger.Warn($"云端收藏数据过大（{Json.Length} 字符），已忽略")
            Return Result
        End If
        Try
            'Newtonsoft 的 JArray.Parse 没有深度参数，得自己用 JsonReader 卡住
            Dim Arr As JArray
            Using Reader As New IO.StringReader(Json)
                Using Jr As New Newtonsoft.Json.JsonTextReader(Reader) With {.MaxDepth = 32}
                    Arr = JArray.Load(Jr)
                End Using
            End Using
            If Arr.Count > CloudMaxItems Then
                Logger.Warn($"云端收藏条目过多（{Arr.Count} 条），已只取前 {CloudMaxItems} 条")
            End If
            For Each One As JToken In Arr
                If Result.Count >= CloudMaxItems Then Exit For
                Dim E As New FavoriteEntry With {
                    .ResourceType = Val(If(One("t"), "0").ToString()),
                    .Title = If(One("n"), "").ToString(),
                    .SubTitle = If(One("s"), "").ToString(),
                    .Description = If(One("d"), "").ToString(),
                    .Logo = If(One("l"), "").ToString(),
                    .ProjectJson = If(One("p"), "").ToString(),
                    .TimeTicks = Val(If(One("k"), "0").ToString()),
                    .Key = If(One("id"), "").ToString()
                }
                If E.Key <> "" Then Result.Add(E)
            Next
        Catch ex As Exception
            Logger.Warn(ex, "解析收藏数据失败")
        End Try
        Return Result
    End Function

    Private Sub Deserialize(Json As String)
        Dim Parsed As List(Of FavoriteEntry) = ParseEntries(Json)
        SyncLock Lock
            Items.Clear()
            Items.AddRange(Parsed)
        End SyncLock
    End Sub

    ''' <summary>
    ''' AppData 没有收藏数据时，把旧启动器目录里的收藏文件迁移过去；AppData 已有数据时绝不覆盖。
    ''' 文件缺失、空白或空数组视为没有数据；损坏的非空文件保留给读取阶段报错，不擅自替换。
    ''' </summary>
    ''' <returns>是否发生了文件迁移。</returns>
    Public Function MigrateLegacyData() As Boolean
        SyncLock Lock
            Try
                If Not IsDestinationWithoutData() Then Return False
                If GetFavoriteRecordCount(LegacySavePath) <= 0 Then Return False
                DirectoryUtils.Create(Paths.AppDataThenName)
                If FileUtils.Exists(LocalSavePath) Then FileUtils.Delete(LocalSavePath)
                If Not MoveFileVerified(LegacySavePath, LocalSavePath) Then Return False
                Logger.Info($"已迁移旧版收藏夹数据：{LegacySavePath} → {LocalSavePath}")
                Return True
            Catch ex As Exception
                ' 迁移失败保留旧文件；读取阶段仍可回退到旧路径，下次启动再重试。
                Logger.Warn(ex, "迁移旧版收藏夹数据失败")
                Return False
            End Try
        End SyncLock
    End Function

    ''' <summary>返回文件里的收藏条数；文件不存在或空白为空，无法解析时返回 -1（视为已有非空内容）。</summary>
    Private Function GetFavoriteRecordCount(FilePath As String) As Integer
        If Not FileUtils.Exists(FilePath) Then Return 0
        Try
            Dim Raw As String = FileUtils.ReadAsString(FilePath)
            If String.IsNullOrWhiteSpace(Raw) Then Return 0
            Return JArray.Parse(Raw).Count
        Catch ex As Exception
            Logger.Warn(ex, $"读取收藏文件结构失败：{FilePath}")
            Return -1
        End Try
    End Function

    ''' <summary>AppData 目标是否缺失或没有收藏记录；损坏的非空文件不视为空。</summary>
    Private Function IsDestinationWithoutData() As Boolean
        Return GetFavoriteRecordCount(LocalSavePath) = 0
    End Function

    Private Sub EnsureLoaded()
        SyncLock Lock
            If Loaded Then Return
            Loaded = True
        End SyncLock
        Try
            MigrateLegacyData()
            ' 迁移失败时旧文件还在，按旧路径读取，避免本次启动直接变空收藏夹。
            Dim ReadPath As String = If(FileUtils.Exists(LocalSavePath), LocalSavePath, LegacySavePath)
            If FileUtils.Exists(ReadPath) Then
                Deserialize(FileUtils.ReadAsString(ReadPath))
                Return
            End If
            Dim Old As String = Settings.Get(Of String)(LegacyKey)
            If Not String.IsNullOrWhiteSpace(Old) Then
                Deserialize(Old)
                If SaveLocal() Then
                    Settings.Set(LegacyKey, "")
                    Logger.Info("已把收藏夹从配置迁移到文件")
                Else
                    Logger.Warn("收藏夹迁移文件写入失败，保留配置中的旧数据")
                End If
            End If
        Catch ex As Exception
            Logger.Warn(ex, "读取本地收藏失败")
        End Try
    End Sub

    Public Function SaveLocal() As Boolean
        Try
            DirectoryUtils.Create(PathUtils.RemoveLastPart(LocalSavePath))
            FileUtils.WriteAtomic(LocalSavePath, Serialize())
            Return True
        Catch ex As Exception
            Logger.Warn(ex, "保存本地收藏失败")
            Return False
        End Try
    End Function

    Private Sub Save(Optional PushCloud As Boolean = True)
        Dim Json As String = Serialize()
        SaveLocal()
        If Not PushCloud OrElse Not SyncToCloud Then Return
        If Not DstBot.IsQqBound Then Return
        RunInThread(
        Sub()
            Dim Err As String = DstBot.CloudWrite(CloudKey, Json)
            If Err IsNot Nothing Then Logger.Warn($"收藏夹云同步失败：{Err}")
        End Sub)
    End Sub

    Public Function KeyOf(Project As ResourceProject) As String
        If Project Is Nothing Then Return ""
        Return $"{CInt(Project.Platform)}|{Project.Slug}"
    End Function

    Public Function IsFavorite(Project As ResourceProject) As Boolean
        Dim K As String = KeyOf(Project)
        If K = "" Then Return False
        EnsureLoaded()
        SyncLock Lock
            Return Items.Any(Function(E) E.Key = K)
        End SyncLock
    End Function

    Public Function Toggle(Project As ResourceProject, Category As ResourceTypes,
                           Optional LogoOverride As String = "") As Boolean
        Dim K As String = KeyOf(Project)
        If K = "" Then Return False
        EnsureLoaded()
        Dim NowFav As Boolean
        SyncLock Lock
            Dim Exist = Items.FirstOrDefault(Function(E) E.Key = K)
            If Exist IsNot Nothing Then
                Items.Remove(Exist)
                NowFav = False
            Else
                Dim Titles = Project.GetControlTitle(True)
                Items.Add(New FavoriteEntry With {
                    .Key = K,
                    .ResourceType = CInt(Category),
                    .Title = Titles.Title,
                    .SubTitle = Titles.SubTitle,
                    .Description = If(Project.Description, "").ReplaceLineEndings(" "),
                    .Logo = If(LogoOverride <> "", LogoOverride, If(Project.LogoUrl, "")),
                    .ProjectJson = Project.ToJson().ToString(Newtonsoft.Json.Formatting.None),
                    .TimeTicks = Date.Now.Ticks
                })
                NowFav = True
            End If
        End SyncLock
        Save()
        Return NowFav
    End Function

    ''' <summary>
    ''' 加入收藏。已经收藏过则保持不变，不会像 Toggle 那样把它取消掉。
    ''' 返回是否为新加入。
    ''' </summary>
    Public Function Add(Project As ResourceProject, Category As ResourceTypes,
                       Optional LogoOverride As String = "") As Boolean
        Dim K As String = KeyOf(Project)
        If K = "" Then Return False
        EnsureLoaded()
        SyncLock Lock
            If Items.Any(Function(E) E.Key = K) Then Return False
            Dim Titles = Project.GetControlTitle(True)
            Items.Add(New FavoriteEntry With {
                .Key = K,
                .ResourceType = CInt(Category),
                .Title = Titles.Title,
                .SubTitle = Titles.SubTitle,
                .Description = If(Project.Description, "").ReplaceLineEndings(" "),
                .Logo = If(LogoOverride <> "", LogoOverride, If(Project.LogoUrl, "")),
                .ProjectJson = Project.ToJson().ToString(Newtonsoft.Json.Formatting.None),
                .TimeTicks = Date.Now.Ticks
            })
        End SyncLock
        Save()
        Return True
    End Function

    ''' <summary>
    ''' 收藏一张本地截图。截图不是社区资源，没有 ResourceProject，所以单独走这条路。
    ''' </summary>
    ''' <param name="FilePath">收藏后实际保存的路径，可能是复制出去的副本。</param>
    ''' <param name="Title">显示名，一般是文件名。</param>
    ''' <param name="Description">尺寸、大小这类副信息。</param>
    ''' <param name="SourcePath">原图路径。取消收藏时用它来认，因为副本路径每次都不一样。</param>
    ''' <returns>是否为新加入；已收藏过则返回 False。</returns>
    Public Function AddScreenshot(FilePath As String, Title As String, Description As String,
                                  Optional SourcePath As String = "") As Boolean
        If String.IsNullOrWhiteSpace(FilePath) Then Return False
        Dim K As String = "screenshot:" & FilePath
        Dim Src As String = If(SourcePath = "", FilePath, SourcePath)
        EnsureLoaded()
        SyncLock Lock
            '同一张原图只收藏一次，不管副本叫什么名字
            If Items.Any(Function(E) E.ResourceType = CInt(ResourceTypes.Screenshot) AndAlso
                            (E.Key = K OrElse E.SubTitle = Src)) Then Return False
            Items.Add(New FavoriteEntry With {
                .Key = K,
                .ResourceType = CInt(ResourceTypes.Screenshot),
                .Title = Title,
                .SubTitle = Src,
                .Description = Description,
                .Logo = FilePath,
                .ProjectJson = "",
                .TimeTicks = Date.Now.Ticks})
        End SyncLock
        Save()
        Return True
    End Function

    ''' <summary>按原图路径找已收藏的截图条目；没有则返回 Nothing。</summary>
    Public Function FindScreenshotFavorite(SourcePath As String) As FavoriteEntry
        If String.IsNullOrWhiteSpace(SourcePath) Then Return Nothing
        EnsureLoaded()
        SyncLock Lock
            Return Items.FirstOrDefault(Function(E) E.ResourceType = CInt(ResourceTypes.Screenshot) AndAlso
                                                    (E.SubTitle = SourcePath OrElse E.Key = "screenshot:" & SourcePath))
        End SyncLock
    End Function

    ''' <summary>这张原图是否已经收藏过。</summary>
    Public Function IsScreenshotFavorite(SourcePath As String) As Boolean
        Return FindScreenshotFavorite(SourcePath) IsNot Nothing
    End Function

    ''' <summary>这条收藏是不是截图。</summary>
    Public Function IsScreenshot(Entry As FavoriteEntry) As Boolean
        Return Entry IsNot Nothing AndAlso Entry.ResourceType = CInt(ResourceTypes.Screenshot)
    End Function


    Public Sub Remove(Entry As FavoriteEntry)
        If Entry Is Nothing Then Return
        EnsureLoaded()
        SyncLock Lock
            Items.RemoveAll(Function(E) E.Key = Entry.Key)
        End SyncLock
        Save()
    End Sub

    Public Function GetByType(Type As ResourceTypes) As List(Of FavoriteEntry)
        EnsureLoaded()
        SyncLock Lock
            Return Items.Where(Function(E) E.ResourceType = CInt(Type)).
                         OrderByDescending(Function(E) E.TimeTicks).ToList()
        End SyncLock
    End Function

    Public Function CountOf(Type As ResourceTypes) As Integer
        EnsureLoaded()
        SyncLock Lock
            Return Items.Where(Function(E) E.ResourceType = CInt(Type)).Count()
        End SyncLock
    End Function

    Public Function ToProject(Entry As FavoriteEntry) As ResourceProject
        If Entry Is Nothing OrElse Entry.ProjectJson = "" Then Return Nothing
        Try
            Return New ResourceProject(JObject.Parse(Entry.ProjectJson))
        Catch ex As Exception
            Logger.Warn(ex, "还原收藏项目失败")
            Return Nothing
        End Try
    End Function

    ''' <summary>推送到云端。返回 Nothing 表示成功。必须在工作线程调用。</summary>
    Public Function PushToCloud() As String
        EnsureLoaded()
        Return DstBot.CloudWrite(CloudKey, Serialize())
    End Function

    ''' <summary>
    ''' 与云端合并：按 Key 取并集，同一项保留 TimeTicks 较新的那份，合并结果写回本地并推上去。
    ''' 必须用合并而不是直接覆盖——云端是空数组时直接覆盖会把本地收藏清空。
    ''' 必须在工作线程调用。
    ''' </summary>
    Public Function PullFromCloud(Optional Force As Boolean = False) As String
        EnsureLoaded()
        '自动同步做节流：短时间内重复进出页不必每次都打接口
        If Not Force AndAlso Date.Now - LastSyncAt < SyncInterval Then Return Nothing
        Dim Remote As String
        Try
            Remote = DstBot.CloudRead(CloudKey)
        Catch ex As Exception
            Return FriendlyError(ex.Message)
        End Try
        Dim RemoteItems As List(Of FavoriteEntry) = ParseEntries(Remote)
        Dim Merged As New List(Of FavoriteEntry)
        SyncLock Lock
            Merged.AddRange(Items)
        End SyncLock
        For Each R In RemoteItems
            Dim L As FavoriteEntry = Merged.FirstOrDefault(Function(E) E.Key = R.Key)
            If L Is Nothing Then
                Merged.Add(R)
            ElseIf R.TimeTicks > L.TimeTicks Then
                Merged(Merged.IndexOf(L)) = R
            End If
        Next
        SyncLock Lock
            Items.Clear()
            Items.AddRange(Merged)
        End SyncLock
        SaveLocal()
        '合并结果回写云端，保持两边一致
        Dim Err As String = PushToCloud()
        If Err Is Nothing Then LastSyncAt = Date.Now
        Return Err
    End Function

End Module
