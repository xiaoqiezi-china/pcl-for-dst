Imports Drawing = System.Drawing
Imports Drawing2D = System.Drawing.Drawing2D
Imports DrawingImaging = System.Drawing.Imaging

''' <summary>
''' 衣柜：本地保存多套皮肤，支持 3D 预览与应用到正版账号。
''' <para>
''' 皮肤文件与索引统一放在 %AppData%\PCL\Wardrobe\ 下，启动器换目录或重装都不会丢。
''' 导入时一律重新编码为 PNG，这样 WebP、JPG 也能正常预览和上传。
''' </para>
''' </summary>
Public Module ModWardrobe

    ''' <summary>正版皮肤接口的文件体积上限（字节）。</summary>
    Public Const WardrobeMaxBytes As Long = 24 * 1024

    Private ReadOnly WardrobeLock As New Object

    ''' <summary>
    ''' 衣柜数据的存放目录，以反斜杠结尾。
    ''' </summary>
    Public ReadOnly Property WardrobeFolder As String
        Get
            Return Paths.AppDataThenName & "Wardrobe\"
        End Get
    End Property

    Private ReadOnly Property WardrobeIndexPath As String
        Get
            Return WardrobeFolder & "Index.json"
        End Get
    End Property

    ''' <summary>
    ''' 衣柜中的一套皮肤。
    ''' </summary>
    Public Class WardrobeSkin
        Public Id As String = ""
        Public Name As String = ""
        ''' <summary>是否为爱丽克丝（细手臂）模型。</summary>
        Public Slim As Boolean = False
        ''' <summary>皮肤图片文件名（位于 WardrobeFolder 下）。</summary>
        Public File As String = ""
        ''' <summary>导入时间。</summary>
        Public Added As String = ""
        ''' <summary>图片高度，64 为新版格式，32 为旧版格式。</summary>
        Public Height As Integer = 64

        ''' <summary>皮肤文件的完整路径。</summary>
        Public ReadOnly Property FullPath As String
            Get
                Return ModWardrobe.WardrobeFolder & File
            End Get
        End Property
    End Class

#Region "读取与写入"

    Private Function WardrobeLoadIndex() As JObject
        Try
            DirectoryUtils.Create(WardrobeFolder)
            If FileUtils.Exists(WardrobeIndexPath) Then
                Dim Root As JObject = TryCast(FileUtils.ReadAsJson(WardrobeIndexPath), JObject)
                If Root IsNot Nothing Then
                    If TryCast(Root("Skins"), JArray) Is Nothing Then Root("Skins") = New JArray()
                    If Root("Selected") Is Nothing Then Root("Selected") = ""
                    Return Root
                End If
            End If
        Catch ex As Exception
            Logger.Warn(ex, "读取衣柜索引失败")
        End Try
        Return New JObject From {{"Skins", New JArray()}, {"Selected", ""}}
    End Function

    Private Sub WardrobeSaveIndex(Root As JObject)
        DirectoryUtils.Create(WardrobeFolder)
        FileUtils.WriteAtomic(WardrobeIndexPath, Root.ToString(Formatting.Indented))
    End Sub

    ''' <summary>
    ''' 读取衣柜中的全部皮肤，文件已经不存在的记录会被跳过。
    ''' </summary>
    Public Function WardrobeGetAll() As List(Of WardrobeSkin)
        Dim Result As New List(Of WardrobeSkin)
        SyncLock WardrobeLock
            Try
                Dim Root As JObject = WardrobeLoadIndex()
                For Each Token As JToken In CType(Root("Skins"), JArray)
                    Dim Item As JObject = TryCast(Token, JObject)
                    If Item Is Nothing Then Continue For
                    Dim Skin As New WardrobeSkin With {
                        .Id = WardrobeGetText(Item, "Id"),
                        .Name = WardrobeGetText(Item, "Name"),
                        .Slim = WardrobeGetBool(Item, "Slim"),
                        .File = WardrobeGetText(Item, "File"),
                        .Added = WardrobeGetText(Item, "Added"),
                        .Height = WardrobeGetInt(Item, "Height", 64)
                    }
                    If Skin.Id = "" OrElse Skin.File = "" Then Continue For
                    If Not FileUtils.Exists(Skin.FullPath) Then Continue For
                    If Skin.Name = "" Then Skin.Name = IO.Path.GetFileNameWithoutExtension(Skin.File)
                    Result.Add(Skin)
                Next
            Catch ex As Exception
                Logger.Warn(ex, "读取衣柜皮肤列表失败")
            End Try
        End SyncLock
        Return Result
    End Function

    ''' <summary>
    ''' 当前在衣柜中选中的皮肤 Id。
    ''' </summary>
    Public Function WardrobeGetSelectedId() As String
        SyncLock WardrobeLock
            Try
                Return WardrobeGetText(WardrobeLoadIndex(), "Selected")
            Catch ex As Exception
                Logger.Warn(ex, "读取衣柜选中项失败")
                Return ""
            End Try
        End SyncLock
    End Function

    ''' <summary>
    ''' 记录当前选中的皮肤。
    ''' </summary>
    Public Sub WardrobeSetSelected(Id As String)
        SyncLock WardrobeLock
            Try
                Dim Root As JObject = WardrobeLoadIndex()
                Root("Selected") = If(Id, "")
                WardrobeSaveIndex(Root)
            Catch ex As Exception
                Logger.Warn(ex, "保存衣柜选中项失败")
            End Try
        End SyncLock
    End Sub

#End Region

#Region "导入与删除"

    ''' <summary>
    ''' 检查一张皮肤文件是否可用。返回空串表示通过，否则是给玩家看的原因。
    ''' </summary>
    Public Function WardrobeValidate(FilePath As String) As String
        If String.IsNullOrWhiteSpace(FilePath) OrElse Not FileUtils.Exists(FilePath) Then Return "找不到这个皮肤文件"
        Try
            If FileUtils.GetInfo(FilePath).Length > 2 * 1024 * 1024 Then Return "皮肤文件过大，请换一张试试"
            Dim Image As New MyBitmap(FilePath)
            Dim Width As Integer = Image.Pic.Width, Height As Integer = Image.Pic.Height
            If Width <> 64 OrElse (Height <> 64 AndAlso Height <> 32) Then
                Return $"皮肤图片必须是 64×64（或旧版 64×32）像素，当前为 {Width}×{Height}"
            End If
        Catch ex As Exception
            Logger.Info($"皮肤图片无法解码：{ex.Message}")
            Return "这不是一张能识别的图片，请换一张试试"
        End Try
        Return ""
    End Function

    ''' <summary>
    ''' 把一张皮肤导入衣柜，并自动选中它。
    ''' </summary>
    Public Function WardrobeImport(FilePath As String, Slim As Boolean) As WardrobeSkin
        Dim ErrorText As String = WardrobeValidate(FilePath)
        If ErrorText <> "" Then
            Hint(ErrorText, HintType.Red)
            Return Nothing
        End If
        Dim Target As String = ""
        Try
            DirectoryUtils.Create(WardrobeFolder)
            Dim Id As String = Guid.NewGuid().ToString("N")
            Target = WardrobeFolder & Id & ".png"
            '统一转成 PNG，顺便规避 JPG、WebP 在正版接口上不被接受的问题
            Dim Image As New MyBitmap(FilePath)
            Dim Height As Integer = Image.Pic.Height
            Image.Save(Target)
            If FileUtils.GetInfo(Target).Length > WardrobeMaxBytes Then
                FileUtils.Delete(Target)
                Target = ""
                Hint($"这张皮肤转换为 PNG 后超过 {WardrobeMaxBytes \ 1024} KB，正版账号无法使用，请压缩后再试", HintType.Red)
                Return Nothing
            End If
            Dim Skin As New WardrobeSkin With {
                .Id = Id,
                .Name = IO.Path.GetFileNameWithoutExtension(FilePath),
                .Slim = Slim,
                .File = Id & ".png",
                .Added = Date.Now.ToString("o", Globalization.CultureInfo.InvariantCulture),
                .Height = Height
            }
            If Skin.Name = "" Then Skin.Name = "未命名皮肤"
            SyncLock WardrobeLock
                Dim Root As JObject = WardrobeLoadIndex()
                Skin.Name = WardrobeMakeName(Root, Skin.Name)
                CType(Root("Skins"), JArray).Add(New JObject From {
                    {"Id", Skin.Id}, {"Name", Skin.Name}, {"Slim", Skin.Slim},
                    {"File", Skin.File}, {"Added", Skin.Added}, {"Height", Skin.Height}
                })
                Root("Selected") = Skin.Id
                WardrobeSaveIndex(Root)
            End SyncLock
            WardrobeBuildThumbnail(Skin)
            Hint("皮肤已加入衣柜！", HintType.Green)
            Return Skin
        Catch ex As Exception
            If Target <> "" AndAlso FileUtils.Exists(Target) Then FileUtils.Delete(Target)
            Logger.Error(ex, "导入皮肤到衣柜失败", LogBehavior.Toast)
            Return Nothing
        End Try
    End Function

    ''' <summary>
    ''' 从衣柜删除一套皮肤。
    ''' </summary>
    Public Sub WardrobeDelete(Id As String)
        SyncLock WardrobeLock
            Try
                Dim Root As JObject = WardrobeLoadIndex()
                Dim Skins As JArray = CType(Root("Skins"), JArray)
                Dim Target As JObject = Nothing
                For Each Token As JToken In Skins
                    Dim Item As JObject = TryCast(Token, JObject)
                    If Item IsNot Nothing AndAlso WardrobeGetText(Item, "Id") = Id Then
                        Target = Item
                        Exit For
                    End If
                Next
                If Target Is Nothing Then Return
                Skins.Remove(Target)
                If WardrobeGetText(Root, "Selected") = Id Then
                    Root("Selected") = If(Skins.Count > 0, WardrobeGetText(CType(Skins(0), JObject), "Id"), "")
                End If
                WardrobeSaveIndex(Root)
                Dim FileName As String = WardrobeGetText(Target, "File")
                If FileName <> "" Then
                    Dim SkinPath As String = WardrobeFolder & FileName
                    If FileUtils.Exists(SkinPath) Then FileUtils.Delete(SkinPath)
                End If
                Dim ThumbPath As String = WardrobeThumbnailPath(Id)
                If FileUtils.Exists(ThumbPath) Then FileUtils.Delete(ThumbPath)
                Dim CardPath As String = WardrobeCardPath(Id)
                If FileUtils.Exists(CardPath) Then FileUtils.Delete(CardPath)
            Catch ex As Exception
                Logger.Warn(ex, "从衣柜删除皮肤失败")
            End Try
        End SyncLock
    End Sub

    ''' <summary>
    ''' 为索引里的重名皮肤生成不重复的名称。
    ''' </summary>
    Private Function WardrobeMakeName(Root As JObject, BaseName As String, Optional ExcludeId As String = "") As String
        Dim Used As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
        For Each Token As JToken In CType(Root("Skins"), JArray)
            Dim Item As JObject = TryCast(Token, JObject)
            If Item IsNot Nothing AndAlso WardrobeGetText(Item, "Id") <> ExcludeId Then
                Dim Name As String = WardrobeGetText(Item, "Name")
                If Name <> "" Then Used.Add(Name)
            End If
        Next
        If Not Used.Contains(BaseName) Then Return BaseName
        Dim Index As Integer = 2
        Do While Used.Contains(BaseName & " (" & Index & ")")
            Index += 1
        Loop
        Return BaseName & " (" & Index & ")"
    End Function

    ''' <summary>
    ''' 重命名衣柜中的皮肤。重名时会自动追加序号。
    ''' </summary>
    Public Sub WardrobeRename(Id As String, NewName As String)
        NewName = If(NewName, "").Trim()
        If Id = "" OrElse NewName = "" Then Return
        SyncLock WardrobeLock
            Try
                Dim Root As JObject = WardrobeLoadIndex()
                Dim Target As JObject = Nothing
                For Each Token As JToken In CType(Root("Skins"), JArray)
                    Dim Item As JObject = TryCast(Token, JObject)
                    If Item IsNot Nothing AndAlso WardrobeGetText(Item, "Id") = Id Then
                        Target = Item
                        Exit For
                    End If
                Next
                If Target Is Nothing Then Return
                Target("Name") = WardrobeMakeName(Root, NewName, Id)
                WardrobeSaveIndex(Root)
            Catch ex As Exception
                Logger.Warn(ex, "重命名衣柜皮肤失败")
            End Try
        End SyncLock
    End Sub

    ''' <summary>
    ''' 卡片缩略图的缓存路径。
    ''' </summary>
    Public Function WardrobeCardPath(Id As String) As String
        Return WardrobeFolder & "Card3D_" & Id & ".png"
    End Function

#End Region

#Region "头像缩略图"

    Private Function WardrobeThumbnailPath(Id As String) As String
        Return WardrobeFolder & "Thumb_" & Id & ".png"
    End Function

    ''' <summary>
    ''' 取列表用的头像缩略图；没有缓存时现场生成一张。
    ''' </summary>
    Public Function WardrobeThumbnail(Skin As WardrobeSkin) As String
        Dim Path As String = WardrobeThumbnailPath(Skin.Id)
        If FileUtils.Exists(Path) Then Return Path
        WardrobeBuildThumbnail(Skin)
        Return Path
    End Function

    ''' <summary>
    ''' 生成 64×64 的头部缩略图（含帽子层），放大时使用最近邻采样，保持像素风。
    ''' </summary>
    Private Sub WardrobeBuildThumbnail(Skin As WardrobeSkin)
        Try
            Dim Source As New MyBitmap(Skin.FullPath)
            Using Result As New Drawing.Bitmap(64, 64, DrawingImaging.PixelFormat.Format32bppArgb)
                Using G As Drawing.Graphics = Drawing.Graphics.FromImage(Result)
                    G.InterpolationMode = Drawing2D.InterpolationMode.NearestNeighbor
                    G.PixelOffsetMode = Drawing2D.PixelOffsetMode.Half
                    G.DrawImage(Source.Pic, New Drawing.Rectangle(0, 0, 64, 64), New Drawing.Rectangle(8, 8, 8, 8), Drawing.GraphicsUnit.Pixel)
                    If Source.Pic.Height >= 64 Then
                        G.DrawImage(Source.Pic, New Drawing.Rectangle(0, 0, 64, 64), New Drawing.Rectangle(40, 8, 8, 8), Drawing.GraphicsUnit.Pixel)
                    End If
                End Using
                Result.Save(WardrobeThumbnailPath(Skin.Id), DrawingImaging.ImageFormat.Png)
            End Using
        Catch ex As Exception
            Logger.Warn(ex, "生成衣柜头像失败")
        End Try
    End Sub

#End Region

#Region "应用到正版账号"

    ''' <summary>
    ''' 把衣柜中的皮肤上传到当前登录的微软正版账号。
    ''' <para>必须在工作线程调用。成功返回空串，失败返回给玩家看的原因。</para>
    ''' </summary>
    Public Function WardrobeApplyToMs(Skin As WardrobeSkin) As String
        If Skin Is Nothing Then Return "请先选择一个皮肤"
        If Not FileUtils.Exists(Skin.FullPath) Then Return "皮肤文件已丢失，请重新导入"
        If String.IsNullOrWhiteSpace(Settings.Get(Of String)("CacheMsV2Name")) Then Return "请先在启动页完成正版登录"

Retry:
        Try
            Do While McLoginMsLoader.State = LoadState.Loading
                Thread.Sleep(10)
            Loop
            If McLoginMsLoader.State = LoadState.Failed Then Return "正版登录失败，请重新登录后再试"
            Dim AccessToken As String = Settings.Get(Of String)("CacheMsV2Access")
            If String.IsNullOrWhiteSpace(AccessToken) Then Return "正版登录已失效，请重新登录后再试"

            Logger.Info($"正在上传衣柜皮肤到正版账号：{Skin.Name}（{If(Skin.Slim, "slim", "classic")}）")
            Dim Result As String = NetRequestByClientRetry("https://api.minecraftservices.com/minecraft/profile/skins", HttpMethod.Post,
                Content:=New Net.Http.MultipartFormDataContent From {
                    {New Net.Http.StringContent(If(Skin.Slim, "slim", "classic")), "variant"},
                    {New Net.Http.ByteArrayContent(FileUtils.ReadAsBytes(Skin.FullPath)), "file", PathUtils.GetLastPart(Skin.FullPath)}
                },
                Headers:={{"Authorization", "Bearer " & AccessToken}, {"Accept", "*/*"}, {"User-Agent", "MojangSharp/0.1"}})

            If Result.Contains("request requires user authentication") Then
                Hint("登录凭据已过期，正在重新登录……")
                McLoginMsLoader.Start(PageLoginMsSkin.GetLoginData(), IsForceRestart:=True)
                GoTo Retry
            End If

            Logger.Info($"皮肤修改返回值：{vbCrLf}{Result}")
            Dim ResultJson As JObject = Result.DeserializeJson()
            If ResultJson Is Nothing Then Return "正版服务器返回了无法识别的内容，请稍后再试"
            If ResultJson("errorMessage") IsNot Nothing Then Return ResultJson("errorMessage").ToString
            Dim Skins As JArray = TryCast(ResultJson("skins"), JArray)
            If Skins IsNot Nothing Then
                For Each Item As JObject In Skins.OfType(Of JObject)()
                    If Item("state")?.ToString = "ACTIVE" Then
                        MySkin.ReloadCache(Item("url")?.ToString)
                        Return ""
                    End If
                Next
            End If
            Return "正版服务器没有返回生效的皮肤，请稍后再试"
        Catch ex As Exception
            Dim RequestException As HttpRequestCodeException = TryCast(ex, HttpRequestCodeException)
            If RequestException IsNot Nothing Then
                Select Case RequestException.StatusCode
                    Case HttpStatusCode.BadRequest
                        Logger.Warn(ex, "上传正版皮肤时遭遇 400 错误")
                        If RequestException.Response?.Contains("""error""") Then
                            Return RequestException.Response.DeserializeJson()("error").ToString
                        ElseIf RequestException.Response?.Contains("""errorMessage""") Then
                            Return RequestException.Response.DeserializeJson()("errorMessage").ToString
                        End If
                    Case HttpStatusCode.Unauthorized
                        Logger.Warn(ex, "上传正版皮肤时遭遇 401 错误")
                        Hint("登录凭据已过期，正在重新登录……")
                        McLoginMsLoader.Start(PageLoginMsSkin.GetLoginData(), IsForceRestart:=True)
                        GoTo Retry
                End Select
            ElseIf ex.IsBadNetwork Then
                Return "连接 Mojang 服务器超时，请稍后再试，或使用 VPN 改善网络环境"
            End If
            Logger.Error(ex, "上传衣柜皮肤到正版账号失败", LogBehavior.Toast)
            Return "应用皮肤失败，请稍后再试"
        End Try
    End Function

#End Region

#Region "JSON 取值"

    Private Function WardrobeGetText(Token As JObject, Key As String) As String
        If Token Is Nothing OrElse Token(Key) Is Nothing Then Return ""
        Return Token(Key).ToString()
    End Function

    Private Function WardrobeGetBool(Token As JObject, Key As String) As Boolean
        If Token Is Nothing OrElse Token(Key) Is Nothing Then Return False
        Try
            Return Token(Key).Value(Of Boolean)()
        Catch
            Return False
        End Try
    End Function

    Private Function WardrobeGetInt(Token As JObject, Key As String, DefaultValue As Integer) As Integer
        If Token Is Nothing OrElse Token(Key) Is Nothing Then Return DefaultValue
        Try
            Return Token(Key).Value(Of Integer)()
        Catch
            Return DefaultValue
        End Try
    End Function

#End Region

End Module
