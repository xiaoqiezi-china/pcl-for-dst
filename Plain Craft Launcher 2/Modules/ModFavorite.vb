Imports Newtonsoft.Json.Linq

''' <summary>
''' 社区资源收藏夹。本地存文件（PCL\DstFavorites.json），开启同步时再写一份到云端。
''' </summary>
Friend Module ModFavorite

    Private Const CloudKey As String = "dst_favorites"
    Private Const SyncSettingKey As String = "DstFavCloud"
    Private Const LegacyKey As String = "DstFavorites"

    Private ReadOnly Items As New List(Of FavoriteEntry)
    Private Loaded As Boolean
    Private LoadFailed As Boolean
    Private LastLoadError As String = ""
    Private ReadOnly Tombstones As New Dictionary(Of String, Long)(StringComparer.Ordinal)
    Private TombstonesLoadFailed As Boolean
    Private ReadOnly Lock As New Object
    Private ReadOnly CloudPushStateLock As New Object
    Private ReadOnly CloudWriteLock As New Object
    Private CloudPushRunning As Boolean
    Private CloudPushRequested As Boolean
    Private CloudPushRequestedContext As DstBotCallContext = Nothing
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

    ''' <summary>本地删除标记（墓碑），不改动云端数组协议，旧客户端会忽略这份文件。</summary>
    Private ReadOnly Property TombstonePath As String
        Get
            Return Paths.AppDataThenName & "DstFavorites.tombstones.json"
        End Get
    End Property

    Public ReadOnly Property LoadErrorMessage As String
        Get
            Return LastLoadError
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
        SyncLock Lock
            Return DstFavoriteData.Serialize(Items)
        End SyncLock
    End Function

    Private Sub LoadTombstonesLocked()
        Tombstones.Clear()
        TombstonesLoadFailed = False
        If Not FileUtils.Exists(TombstonePath) Then Return
        Try
            Dim Parsed As Dictionary(Of String, Long) =
                DstFavoriteData.ParseTombstones(FileUtils.ReadAsString(TombstonePath))
            Dim Cutoff As Long = Date.Now.Ticks - TimeSpan.FromDays(90).Ticks
            For Each Pair In Parsed
                If Pair.Value >= Cutoff Then Tombstones(Pair.Key) = Pair.Value
            Next
        Catch ex As Exception
            TombstonesLoadFailed = True
            Logger.Warn(ex, "读取收藏夹删除标记失败，已保留原文件")
        End Try
    End Sub

    Private Function SaveTombstonesLocked() As Boolean
        If TombstonesLoadFailed Then Return False
        Try
            DirectoryUtils.Create(PathUtils.RemoveLastPart(TombstonePath))
            FileUtils.WriteAtomic(TombstonePath, DstFavoriteData.SerializeTombstones(Tombstones))
            Return True
        Catch ex As Exception
            Logger.Warn(ex, "保存收藏夹删除标记失败")
            Return False
        End Try
    End Function

    Private Sub WriteLocalJson(Json As String)
        DirectoryUtils.Create(PathUtils.RemoveLastPart(LocalSavePath))
        FileUtils.WriteAtomic(LocalSavePath, Json)
    End Sub

    Private Function EnsureLoaded() As Boolean
        SyncLock Lock
            If Loaded Then Return True
            If LoadFailed Then Return False
            LoadTombstonesLocked()
            Try
                MigrateLegacyData()
                ' 迁移失败时旧文件仍在，按旧路径读取；本地文件优先，不能用空表覆盖损坏文件。
                Dim ReadPath As String = If(FileUtils.Exists(LocalSavePath), LocalSavePath,
                                            If(FileUtils.Exists(LegacySavePath), LegacySavePath, ""))
                If ReadPath <> "" Then
                    Dim Parsed = DstFavoriteData.Parse(FileUtils.ReadAsString(ReadPath), False)
                    If Not Parsed.Success Then
                        LoadFailed = True
                        LastLoadError = $"{ReadPath}：{Parsed.ErrorMessage}"
                        Logger.Warn("读取本地收藏失败：" & LastLoadError)
                        Return False
                    End If
                    Items.Clear()
                    Items.AddRange(Parsed.Items)
                    Loaded = True
                    Return True
                End If

                Dim Old As String = Settings.Get(Of String)(LegacyKey)
                If Not String.IsNullOrWhiteSpace(Old) Then
                    Dim Parsed = DstFavoriteData.Parse(Old, False)
                    If Not Parsed.Success Then
                        LoadFailed = True
                        LastLoadError = "旧配置 DstFavorites：" & Parsed.ErrorMessage
                        Logger.Warn("读取旧版收藏失败：" & LastLoadError)
                        Return False
                    End If
                    Items.Clear()
                    Items.AddRange(Parsed.Items)
                    Loaded = True
                    If SaveLocal() Then
                        Settings.Set(LegacyKey, "")
                        Logger.Info("已把收藏夹从配置迁移到文件")
                    Else
                        Logger.Warn("收藏夹迁移文件写入失败，保留配置中的旧数据")
                    End If
                    Return True
                End If

                Items.Clear()
                Loaded = True
                Return True
            Catch ex As Exception
                LoadFailed = True
                LastLoadError = ex.Message
                Logger.Warn(ex, "读取本地收藏失败")
                Return False
            End Try
        End SyncLock
    End Function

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

    Public Function SaveLocal() As Boolean
        If Not EnsureLoaded() Then Return False
        SyncLock Lock
            Try
                WriteLocalJson(DstFavoriteData.Serialize(Items))
                Return True
            Catch ex As Exception
                Logger.Warn(ex, "保存本地收藏失败")
                Return False
            End Try
        End SyncLock
    End Function

    Private Function CanUseCloud(Optional Context As DstBotCallContext = Nothing) As Boolean
        Dim Current As DstBotCallContext = If(Context, DstBot.CaptureCallContext())
        Return DstIdentityCore.CanUseCloud(SyncToCloud, DstBot.HasService, DstBot.IsOffline, Current) AndAlso
               DstBot.IsCallContextCurrent(Current)
    End Function

    Private Function Save(Optional PushCloud As Boolean = True) As Boolean
        If Not SaveLocal() Then Return False
        If PushCloud AndAlso CanUseCloud() Then RequestCloudPush()
        Return True
    End Function

    Private Sub RequestCloudPush()
        Dim Context As DstBotCallContext = DstBot.CaptureCallContext()
        If Not CanUseCloud(Context) Then Return
        SyncLock CloudPushStateLock
            CloudPushRequestedContext = Context
            CloudPushRequested = True
            If CloudPushRunning Then Return
            CloudPushRunning = True
        End SyncLock
        RunInThread(
        Sub()
            Do
                Dim PendingContext As DstBotCallContext = Nothing
                SyncLock CloudPushStateLock
                    If Not CloudPushRequested Then
                        CloudPushRunning = False
                        Return
                    End If
                    CloudPushRequested = False
                    PendingContext = CloudPushRequestedContext
                    CloudPushRequestedContext = Nothing
                End SyncLock
                Try
                    If PendingContext IsNot Nothing AndAlso CanUseCloud(PendingContext) Then
                        Dim Err As String = PushSnapshotToCloud(PendingContext)
                        If Err IsNot Nothing Then Logger.Warn($"收藏夹云同步失败：{Err}")
                    End If
                Catch ex As Exception
                    Logger.Warn(ex, "收藏夹云同步失败")
                End Try
            Loop
        End Sub)
    End Sub

    Public Sub OnServiceIdentityChanged()
        SyncLock CloudPushStateLock
            CloudPushRequested = False
            CloudPushRequestedContext = Nothing
        End SyncLock
        SyncLock Lock
            LastSyncAt = Date.MinValue
        End SyncLock
    End Sub

    Private Function PushSnapshotToCloud(Optional RequiredContext As DstBotCallContext = Nothing) As String
        Dim Context As DstBotCallContext = If(RequiredContext, DstBot.CaptureCallContext())
        If Not DstBot.IsCallContextCurrent(Context) Then Return "服务或账号已切换，已丢弃旧上传请求"
        If Not CanUseCloud(Context) Then Return "收藏夹云同步未开启、处于常规模式或当前服务尚未绑定 QQ"
        SyncLock CloudWriteLock
            Dim Json As String
            SyncLock Lock
                Dim LimitErr As String = DstFavoriteData.ValidateForCloud(Items)
                If LimitErr <> "" Then Return LimitErr
                Json = DstFavoriteData.SerializeForCloud(Items)
            End SyncLock
            Return DstBot.CloudWriteInContext(Context, CloudKey, Json)
        End SyncLock
    End Function

    ''' <summary>
    ''' 统一提交本地变更：墓碑先落盘，再原子写本地收藏；任一失败都还原内存并保留磁盘旧数据。
    ''' 成功后若允许同步，只通知单个串行推送线程。
    ''' </summary>
    Private Function CommitMutation(ItemsBefore As List(Of FavoriteEntry),
                                    TombstonesBefore As Dictionary(Of String, Long),
                                    TombstonesChanged As Boolean,
                                    Optional PushCloud As Boolean = True) As Boolean
        If TombstonesChanged Then
            SyncLock Lock
                If Not SaveTombstonesLocked() Then
                    Items.Clear()
                    Items.AddRange(ItemsBefore)
                    Tombstones.Clear()
                    For Each Pair In TombstonesBefore
                        Tombstones(Pair.Key) = Pair.Value
                    Next
                    Return False
                End If
            End SyncLock
        End If
        If Not SaveLocal() Then
            SyncLock Lock
                Items.Clear()
                Items.AddRange(ItemsBefore)
                Tombstones.Clear()
                For Each Pair In TombstonesBefore
                    Tombstones(Pair.Key) = Pair.Value
                Next
                If TombstonesChanged Then SaveTombstonesLocked()
            End SyncLock
            Return False
        End If
        If PushCloud AndAlso CanUseCloud() Then RequestCloudPush()
        Return True
    End Function

    Public Function KeyOf(Project As ResourceProject) As String
        If Project Is Nothing Then Return ""
        Return $"{CInt(Project.Platform)}|{Project.Slug}"
    End Function

    ''' <summary>蓝图收藏的唯一键，与社区资源平台命名空间分开，避免和项目 Key 冲突。</summary>
    Public Function KeyOfBlueprint(PostId As Integer) As String
        If PostId <= 0 Then Return ""
        Return "cms|" & PostId.ToString(Globalization.CultureInfo.InvariantCulture)
    End Function

    ''' <summary>这张蓝图是否已经收藏。</summary>
    Public Function IsBlueprintFavorite(PostId As Integer) As Boolean
        Dim K As String = KeyOfBlueprint(PostId)
        If K = "" Then Return False
        If Not EnsureLoaded() Then Return False
        SyncLock Lock
            Return Items.Any(Function(E) E.ResourceType = CInt(ResourceTypes.Blueprint) AndAlso E.Key = K)
        End SyncLock
    End Function

    Public Function IsBlueprintFavorite(Post As ModCmsBlueprint.BlueprintSummary) As Boolean
        If Post Is Nothing Then Return False
        Return IsBlueprintFavorite(Post.Id)
    End Function

    ''' <summary>
    ''' 切换蓝图收藏状态，返回切换后是否处于已收藏状态。
    ''' 收藏时把蓝图摘要快照塞进 ProjectJson，离线时也能在收藏夹显示并重新拉取详情。
    ''' </summary>
    Public Function ToggleBlueprint(Post As ModCmsBlueprint.BlueprintSummary) As Boolean
        If Post Is Nothing OrElse Post.Id <= 0 Then Return False
        Dim K As String = KeyOfBlueprint(Post.Id)
        Dim Description As String = If(Post.Description, "").ReplaceLineEndings(" ").Trim()
        If Description = "" Then Description = "作者：" & If(Post.Author = "", "未知", Post.Author)
        If Not EnsureLoaded() Then Return False
        Dim NowFav As Boolean
        Dim WasFavorite As Boolean = False
        SyncLock Lock
            Dim ItemsBefore As New List(Of FavoriteEntry)(Items)
            Dim TombstonesBefore As New Dictionary(Of String, Long)(Tombstones)
            Dim TombstonesChanged As Boolean = False
            Dim Exist = Items.FirstOrDefault(Function(E) E.Key = K)
            If Exist IsNot Nothing Then
                Items.Remove(Exist)
                Tombstones(K) = Date.Now.Ticks
                TombstonesChanged = True
                WasFavorite = True
                NowFav = False
            Else
                Items.Add(New FavoriteEntry With {
                    .Key = K,
                    .ResourceType = CInt(ResourceTypes.Blueprint),
                    .Title = If(Post.Title = "", "未命名蓝图", Post.Title),
                    .SubTitle = "作者：" & If(Post.Author = "", "未知", Post.Author),
                    .Description = Description,
                    .Logo = If(Post.CoverUrl, ""),
                    .ProjectJson = ModCmsBlueprint.SerializeSummary(Post),
                    .TimeTicks = Date.Now.Ticks
                })
                NowFav = True
            End If
            Dim Saved As Boolean = CommitMutation(ItemsBefore, TombstonesBefore, TombstonesChanged)
            If Not Saved Then Return WasFavorite
        End SyncLock
        Return NowFav
    End Function

    ''' <summary>把收藏条目还原成蓝图摘要；不是蓝图或快照损坏时返回 Nothing。</summary>
    Public Function ToBlueprint(Entry As FavoriteEntry) As ModCmsBlueprint.BlueprintSummary
        If Entry Is Nothing OrElse Entry.ResourceType <> CInt(ResourceTypes.Blueprint) Then Return Nothing
        Return ModCmsBlueprint.ParseSummarySnapshot(Entry.ProjectJson)
    End Function

    Public Function IsFavorite(Project As ResourceProject) As Boolean
        Dim K As String = KeyOf(Project)
        If K = "" Then Return False
        If Not EnsureLoaded() Then Return False
        SyncLock Lock
            Return Items.Any(Function(E) E.Key = K)
        End SyncLock
    End Function

    Public Function Toggle(Project As ResourceProject, Category As ResourceTypes,
                           Optional LogoOverride As String = "") As Boolean
        Dim K As String = KeyOf(Project)
        If K = "" Then Return False
        If Not EnsureLoaded() Then Return False
        Dim NowFav As Boolean
        Dim WasFavorite As Boolean = False
        SyncLock Lock
            Dim ItemsBefore As New List(Of FavoriteEntry)(Items)
            Dim TombstonesBefore As New Dictionary(Of String, Long)(Tombstones)
            Dim TombstonesChanged As Boolean = False
            Dim Exist = Items.FirstOrDefault(Function(E) E.Key = K)
            If Exist IsNot Nothing Then
                Items.Remove(Exist)
                Tombstones(K) = Date.Now.Ticks
                TombstonesChanged = True
                WasFavorite = True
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
            If Not CommitMutation(ItemsBefore, TombstonesBefore, TombstonesChanged) Then Return WasFavorite
        End SyncLock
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
        If Not EnsureLoaded() Then Return False
        SyncLock Lock
            If Items.Any(Function(E) E.Key = K) Then Return False
            Dim ItemsBefore As New List(Of FavoriteEntry)(Items)
            Dim TombstonesBefore As New Dictionary(Of String, Long)(Tombstones)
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
            If Not CommitMutation(ItemsBefore, TombstonesBefore, False) Then Return False
        End SyncLock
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
        If Not EnsureLoaded() Then Return False
        SyncLock Lock
            '同一张原图只收藏一次，不管副本叫什么名字
            If Items.Any(Function(E) E.ResourceType = CInt(ResourceTypes.Screenshot) AndAlso
                            (E.Key = K OrElse E.SubTitle = Src)) Then Return False
            Dim ItemsBefore As New List(Of FavoriteEntry)(Items)
            Dim TombstonesBefore As New Dictionary(Of String, Long)(Tombstones)
            Items.Add(New FavoriteEntry With {
                .Key = K,
                .ResourceType = CInt(ResourceTypes.Screenshot),
                .Title = Title,
                .SubTitle = Src,
                .Description = Description,
                .Logo = FilePath,
                .ProjectJson = "",
                .TimeTicks = Date.Now.Ticks})
            If Not CommitMutation(ItemsBefore, TombstonesBefore, False) Then Return False
        End SyncLock
        Return True
    End Function

    ''' <summary>按原图路径找已收藏的截图条目；没有则返回 Nothing。</summary>
    Public Function FindScreenshotFavorite(SourcePath As String) As FavoriteEntry
        If String.IsNullOrWhiteSpace(SourcePath) Then Return Nothing
        If Not EnsureLoaded() Then Return Nothing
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


    Public Function TryRemove(Entry As FavoriteEntry) As Boolean
        If Entry Is Nothing Then Return False
        If Not EnsureLoaded() Then Return False
        SyncLock Lock
            Dim ItemsBefore As New List(Of FavoriteEntry)(Items)
            Dim TombstonesBefore As New Dictionary(Of String, Long)(Tombstones)
            Items.RemoveAll(Function(E) E.Key = Entry.Key)
            If Not String.IsNullOrEmpty(Entry.Key) Then Tombstones(Entry.Key) = Date.Now.Ticks
            Return CommitMutation(ItemsBefore, TombstonesBefore, Not String.IsNullOrEmpty(Entry.Key))
        End SyncLock
    End Function

    Public Sub Remove(Entry As FavoriteEntry)
        TryRemove(Entry)
    End Sub

    Public Function GetByType(Type As ResourceTypes) As List(Of FavoriteEntry)
        If Not EnsureLoaded() Then Return New List(Of FavoriteEntry)
        SyncLock Lock
            Return Items.Where(Function(E) E.ResourceType = CInt(Type)).
                         OrderByDescending(Function(E) E.TimeTicks).ToList()
        End SyncLock
    End Function

    Public Function CountOf(Type As ResourceTypes) As Integer
        If Not EnsureLoaded() Then Return 0
        SyncLock Lock
            Return Items.Where(Function(E) E.ResourceType = CInt(Type)).Count()
        End SyncLock
    End Function

    ''' <summary>收藏夹全部条目的数量（所有分类合计）。</summary>
    Public Function TotalCount() As Integer
        If Not EnsureLoaded() Then Return 0
        SyncLock Lock
            Return Items.Count
        End SyncLock
    End Function

    ''' <summary>
    ''' 清空本地收藏夹；若开启了收藏夹云同步且已绑定 QQ，Save 会同步推送空数组到云端。
    ''' </summary>
    Public Function TryClearAll(Optional PushCloud As Boolean = True) As Boolean
        If Not EnsureLoaded() Then Return False
        SyncLock Lock
            Dim ItemsBefore As New List(Of FavoriteEntry)(Items)
            Dim TombstonesBefore As New Dictionary(Of String, Long)(Tombstones)
            Dim NowTicks As Long = Date.Now.Ticks
            For Each Entry In ItemsBefore
                If Not String.IsNullOrEmpty(Entry.Key) Then Tombstones(Entry.Key) = NowTicks
            Next
            Items.Clear()
            Return CommitMutation(ItemsBefore, TombstonesBefore, ItemsBefore.Count > 0, PushCloud)
        End SyncLock
    End Function

    Public Sub ClearAll(Optional PushCloud As Boolean = True)
        TryClearAll(PushCloud)
    End Sub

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
        If Not EnsureLoaded() Then Return "本地收藏读取失败，未上传：" & LastLoadError
        Return PushSnapshotToCloud()
    End Function

    ''' <summary>
    ''' 与云端合并：按 Key 取并集，同一项保留 TimeTicks 较新的那份，合并结果写回本地并推上去。
    ''' 必须用合并而不是直接覆盖——云端是空数组时直接覆盖会把本地收藏清空。
    ''' 必须在工作线程调用。
    ''' </summary>
    Public Function PullFromCloud(Optional Force As Boolean = False) As String
        If Not EnsureLoaded() Then Return "本地收藏读取失败，未合并云端：" & LastLoadError
        If Not SyncToCloud Then Return "收藏夹云同步未开启"
        If Not DstBot.HasService Then Return "未配置远程服务"
        If DstBot.IsOffline Then Return "当前处于常规模式，未访问云收藏"
        If Not DstBot.IsQqBound Then Return "尚未绑定 QQ"
        Dim Context As DstBotCallContext = DstBot.CaptureCallContext()
        If Not CanUseCloud(Context) Then Return "当前服务/账号上下文已失效或同步已关闭"
        '自动同步做节流：短时间内重复进出页不必每次都打接口
        If Not Force Then
            SyncLock Lock
                If LastSyncAt <> Date.MinValue AndAlso Date.Now - LastSyncAt < SyncInterval Then Return Nothing
            End SyncLock
        End If
        Dim Remote As String
        Try
            Remote = DstBot.CloudReadInContext(Context, CloudKey)
        Catch ex As Exception
            If Not DstBot.IsCallContextCurrent(Context) Then Return "服务或账号已切换，已丢弃过期云端响应"
            Return FriendlyError(ex.Message)
        End Try

        If Not DstBot.IsCallContextCurrent(Context) Then Return "服务或账号已切换，已丢弃过期云端响应"
        Dim Parsed As DstFavoriteParseResult = DstFavoriteData.Parse(Remote, True)
        Dim RemoteItems As List(Of FavoriteEntry)
        Select Case Parsed.Status
            Case DstFavoriteParseStatus.Success, DstFavoriteParseStatus.Missing
                RemoteItems = Parsed.Items
            Case Else
                Return "云端收藏数据无效，未修改本地或回写云端：" & Parsed.ErrorMessage
        End Select

        SyncLock Lock
            If Not DstBot.IsCallContextCurrent(Context) OrElse Not DstIdentityCore.AccountBoundToService(Context) Then
                Return "服务或账号已切换，未修改本地收藏"
            End If
            '在真正合并的这一刻读取当前 Items，拉取网络数据期间发生的本地增删不会丢。
            Dim Merged As List(Of FavoriteEntry) = DstFavoriteData.Merge(Items, RemoteItems, Tombstones)
            Try
                WriteLocalJson(DstFavoriteData.Serialize(Merged))
            Catch ex As Exception
                Logger.Warn(ex, "保存云端合并后的本地收藏失败")
                Return "保存本地收藏失败，未修改内存或云端：" & ex.Message
            End Try
            Items.Clear()
            Items.AddRange(Merged)
        End SyncLock

        '合并结果回写云端，保持两边一致
        Dim Err As String = PushSnapshotToCloud(Context)
        If Err Is Nothing Then
            SyncLock Lock
                LastSyncAt = Date.Now
            End SyncLock
        End If
        Return Err
    End Function

End Module
