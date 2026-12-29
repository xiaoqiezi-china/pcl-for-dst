Imports System.IO
Imports System.IO.Compression
Imports System.Text
Imports System.Text.RegularExpressions
Imports Newtonsoft.Json.Linq

''' <summary>
''' 读取资源包内部的材质与语言文件。
''' <para>
''' 这里只碰文件、压缩包和 JSON，不依赖 WPF，方便在后台线程扫描；
''' 资源包管理页在右侧列表里只负责展示这些结果。
''' </para>
''' </summary>
Public Module ModResourcePackContent

    Public Const TextureCategory As String = "textures"
    Public Const LanguageCategory As String = "lang"

    ''' <summary>资源包里的一个材质或语言文件。</summary>
    Public Class PackAsset
        ''' <summary>压缩包内或文件夹内的相对路径，统一使用 / 分隔。</summary>
        Public EntryName As String = ""
        ''' <summary>assets/ 下的命名空间；旧版根目录结构按 minecraft 处理。</summary>
        Public [Namespace] As String = "minecraft"
        ''' <summary>textures/ 或 lang/ 后面的相对路径。</summary>
        Public RelativePath As String = ""
        Public FileName As String = ""
        ''' <summary>不带点的小写扩展名。</summary>
        Public Extension As String = ""
        Public SizeBytes As Long = 0
        ''' <summary>仅语言文件使用，例如 zh_cn。</summary>
        Public Locale As String = ""
        ''' <summary>语言键数量；无法解析时为 -1。</summary>
        Public KeyCount As Integer = -1
        Public Width As Integer = 0
        Public Height As Integer = 0

        Public ReadOnly Property IsImage As Boolean
            Get
                Select Case Extension
                    Case "png", "jpg", "jpeg", "bmp", "gif", "tga"
                        Return True
                    Case Else
                        Return False
                End Select
            End Get
        End Property

        Public ReadOnly Property CanPreview As Boolean
            Get
                Select Case Extension
                    Case "png", "jpg", "jpeg", "bmp", "gif"
                        Return True
                    Case Else
                        Return False
                End Select
            End Get
        End Property

        ''' <summary>能否交给列表的位图控件生成缩略图。</summary>
        Public ReadOnly Property CanThumbnail As Boolean
            Get
                Select Case Extension
                    Case "png", "jpg", "jpeg", "webp"
                        Return True
                    Case Else
                        Return False
                End Select
            End Get
        End Property
    End Class

    ''' <summary>一次资源包扫描的结果。</summary>
    Public Class PackSnapshot
        Public PackPath As String = ""
        Public PackName As String = ""
        Public Exists As Boolean = False
        Public IsFolder As Boolean = False
        Public Format As Integer = 0
        ''' <summary>pack.mcmeta 中的格式文本；兼容旧版 pack_format 与新版 min/max_format。</summary>
        Public FormatText As String = ""
        Public Description As String = ""
        Public ErrorMessage As String = ""
        Public SourceVersion As String = ""
        Public Textures As New List(Of PackAsset)
        Public Languages As New List(Of PackAsset)
    End Class

    ''' <summary>
    ''' 一次资源包读取会话：ZIP 只打开并建立一次路径索引，之后批量缩略图/读取复用同一句柄；
    ''' 文件夹包则按安全路径直接读取。Dispose 后立即释放压缩包句柄。
    ''' </summary>
    Public NotInheritable Class PackAssetSession
        Implements IDisposable

        Public Shared ArchiveOpenCount As Long = 0

        Public Property PackPath As String = ""
        Public Property IsFolder As Boolean = False
        Public Property Archive As ZipArchive = Nothing
        Private ReadOnly Entries As New Dictionary(Of String, ZipArchiveEntry)(StringComparer.OrdinalIgnoreCase)
        Private ReadOnly ReadLock As New Object()
        Private Disposed As Boolean = False

        Public ReadOnly Property IsArchiveOpen As Boolean
            Get
                SyncLock ReadLock
                    Return Archive IsNot Nothing
                End SyncLock
            End Get
        End Property

        Public ReadOnly Property IndexedEntryCount As Integer
            Get
                SyncLock ReadLock
                    Return Entries.Count
                End SyncLock
            End Get
        End Property

        Public Shared Function Open(PackPath As String) As PackAssetSession
            Dim Session As New PackAssetSession With {.PackPath = If(PackPath, "")}
            If String.IsNullOrWhiteSpace(PackPath) Then Return Session
            If Directory.Exists(PackPath) Then
                Session.IsFolder = True
                Return Session
            End If
            If Not File.Exists(PackPath) Then Return Session
            Try
                Session.Archive = ZipFile.OpenRead(PackPath)
                System.Threading.Interlocked.Increment(ArchiveOpenCount)
                For Each Entry As ZipArchiveEntry In Session.Archive.Entries
                    Dim Normalized As String = NormalizeEntryName(Entry.FullName)
                    If Normalized <> "" AndAlso Not EntriesContains(Session.Entries, Normalized) Then
                        Session.Entries(Normalized) = Entry
                    End If
                Next
            Catch
                Session.Dispose()
            End Try
            Return Session
        End Function

        Public Function GetFolderDiskPath(EntryName As String) As String
            If Not IsFolder Then Return ""
            Return ModResourcePackContent.GetAssetDiskPath(PackPath, EntryName)
        End Function

        Public Function ReadBytes(EntryName As String) As Byte()
            If Disposed OrElse Not IsSafeEntryName(EntryName) Then Return Nothing
            If IsFolder Then
                Dim FilePath As String = ModResourcePackContent.GetAssetDiskPath(PackPath, EntryName)
                If FilePath = "" Then Return Nothing
                Try
                    Return File.ReadAllBytes(FilePath)
                Catch
                    Return Nothing
                End Try
            End If
            Dim Normalized As String = NormalizeEntryName(EntryName)
            SyncLock ReadLock
                If Disposed OrElse Archive Is Nothing Then Return Nothing
                Dim Entry As ZipArchiveEntry = Nothing
                If Not Entries.TryGetValue(Normalized, Entry) Then Return Nothing
                Try
                    Using Input As Stream = Entry.Open()
                        Using Output As New MemoryStream()
                            Input.CopyTo(Output)
                            Return Output.ToArray()
                        End Using
                    End Using
                Catch
                    Return Nothing
                End Try
            End SyncLock
        End Function

        Public Sub Dispose() Implements IDisposable.Dispose
            SyncLock ReadLock
                If Disposed Then Return
                Disposed = True
                Entries.Clear()
                Try
                    Archive?.Dispose()
                Catch
                End Try
                Archive = Nothing
            End SyncLock
        End Sub

        Private Shared Function EntriesContains(Dictionary As Dictionary(Of String, ZipArchiveEntry), Key As String) As Boolean
            Return Dictionary.ContainsKey(Key)
        End Function

    End Class

    ''' <summary>语言文件里的一条键值。</summary>
    Public Class TranslationEntry
        Public Key As String = ""
        Public Value As String = ""
    End Class

    Private ReadOnly AssetPattern As New Regex(
        "^assets/([^/]+)/(textures|lang)/(.+)$",
        RegexOptions.IgnoreCase Or RegexOptions.Compiled Or RegexOptions.CultureInvariant)

    Private ReadOnly LegacyAssetPattern As New Regex(
        "^(textures|lang)/(.+)$",
        RegexOptions.IgnoreCase Or RegexOptions.Compiled Or RegexOptions.CultureInvariant)

    ''' <summary>
    ''' 扫描一个资源包（.zip、.zip.disabled 或文件夹）。
    ''' 读取失败不会抛出异常，而是写进 <see cref="PackSnapshot.ErrorMessage"/>。
    ''' </summary>
    Public Function InspectPack(PackPath As String) As PackSnapshot
        Dim Snapshot As New PackSnapshot With {.PackPath = If(PackPath, "")}
        If String.IsNullOrWhiteSpace(PackPath) Then
            Snapshot.ErrorMessage = "资源包路径为空"
            Return Snapshot
        End If
        Try
            If Directory.Exists(PackPath) Then
                InspectFolder(PackPath, Snapshot)
            ElseIf File.Exists(PackPath) Then
                InspectZip(PackPath, Snapshot)
            Else
                Snapshot.ErrorMessage = "资源包已经不存在，可能已被移动或删除"
                Return Snapshot
            End If
        Catch ex As Exception
            Snapshot.ErrorMessage = "读取资源包失败：" & ex.Message
        End Try

        Snapshot.Textures.Sort(
            Function(A As PackAsset, B As PackAsset)
                Dim Ns As Integer = String.Compare(A.Namespace, B.Namespace, StringComparison.OrdinalIgnoreCase)
                If Ns <> 0 Then Return Ns
                Return String.Compare(A.RelativePath, B.RelativePath, StringComparison.OrdinalIgnoreCase)
            End Function)
        Snapshot.Languages.Sort(
            Function(A As PackAsset, B As PackAsset)
                Dim Locale As Integer = String.Compare(A.Locale, B.Locale, StringComparison.OrdinalIgnoreCase)
                If Locale <> 0 Then Return Locale
                Dim Ns As Integer = String.Compare(A.Namespace, B.Namespace, StringComparison.OrdinalIgnoreCase)
                If Ns <> 0 Then Return Ns
                Return String.Compare(A.RelativePath, B.RelativePath, StringComparison.OrdinalIgnoreCase)
            End Function)
        Return Snapshot
    End Function

    ''' <summary>把一个资源包名还原成适合显示的名字（去掉 .zip / .disabled）。</summary>
    Public Function GetPackDisplayName(PackPath As String) As String
        If String.IsNullOrWhiteSpace(PackPath) Then Return ""
        Dim Name As String = Path.GetFileName(PackPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
        If Name.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase) Then
            Name = Name.Substring(0, Name.Length - ".disabled".Length)
        ElseIf Name.EndsWith(".disable", StringComparison.OrdinalIgnoreCase) Then
            Name = Name.Substring(0, Name.Length - ".disable".Length)
        End If
        If Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) Then
            Name = Name.Substring(0, Name.Length - ".zip".Length)
        End If
        Return Name
    End Function

    ''' <summary>读取资源包内单个文件的原始字节。</summary>
    Public Function ReadAssetBytes(PackPath As String, EntryName As String) As Byte()
        If String.IsNullOrWhiteSpace(PackPath) OrElse Not IsSafeEntryName(EntryName) Then Return Nothing
        Using Session As PackAssetSession = PackAssetSession.Open(PackPath)
            Return Session.ReadBytes(EntryName)
        End Using
    End Function

    ''' <summary>读取资源包内文本文件，优先按 UTF-8 解码。</summary>
    Public Function ReadAssetText(PackPath As String, EntryName As String) As String
        Dim Bytes As Byte() = ReadAssetBytes(PackPath, EntryName)
        If Bytes Is Nothing Then Return ""
        Try
            Using Reader As New StreamReader(New MemoryStream(Bytes), Encoding.UTF8, True)
                Return Reader.ReadToEnd()
            End Using
        Catch ex As Exception
            Return ""
        End Try
    End Function

    ''' <summary>解析 JSON（1.13+）或旧版 .lang 语言文件。</summary>
    Public Function ReadLanguageEntries(PackPath As String, EntryName As String) As List(Of TranslationEntry)
        Dim Text As String = ReadAssetText(PackPath, EntryName)
        If Text = "" Then Return New List(Of TranslationEntry)
        Return ParseLanguageText(Text, Path.GetExtension(EntryName))
    End Function

    ''' <summary>把资源包内单个文件导出到指定位置。</summary>
    Public Function ExtractAssetToFile(PackPath As String, EntryName As String, TargetPath As String) As Boolean
        If String.IsNullOrWhiteSpace(TargetPath) Then Return False
        Dim Bytes As Byte() = ReadAssetBytes(PackPath, EntryName)
        If Bytes Is Nothing Then Return False
        Try
            Dim Parent As String = Path.GetDirectoryName(TargetPath)
            If Not String.IsNullOrWhiteSpace(Parent) Then Directory.CreateDirectory(Parent)
            File.WriteAllBytes(TargetPath, Bytes)
            Return True
        Catch ex As Exception
            Return False
        End Try
    End Function

    ''' <summary>
    ''' 文件夹形态的资源包可以直接拿到磁盘路径；压缩包内部文件返回空字符串。
    ''' </summary>
    Public Function GetAssetDiskPath(PackPath As String, EntryName As String) As String
        If String.IsNullOrWhiteSpace(PackPath) OrElse Not Directory.Exists(PackPath) OrElse
           Not IsSafeEntryName(EntryName) Then Return ""
        Try
            Dim Root As String = Path.GetFullPath(PackPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            Dim Relative As String = NormalizeEntryName(EntryName).Replace("/"c, Path.DirectorySeparatorChar)
            Dim FullPath As String = Path.GetFullPath(Path.Combine(Root, Relative))
            Dim RootPrefix As String = Root & Path.DirectorySeparatorChar
            If Not FullPath.StartsWith(RootPrefix, StringComparison.OrdinalIgnoreCase) Then Return ""
            If Not File.Exists(FullPath) Then Return ""
            Return FullPath
        Catch ex As Exception
            Return ""
        End Try
    End Function

    ''' <summary>语言代码对应的中文名称；未知代码原样返回。</summary>
    Public Function GetLanguageDisplayName(Locale As String) As String
        Select Case If(Locale, "").ToLowerInvariant()
            Case "zh_cn" : Return "简体中文"
            Case "zh_tw" : Return "繁體中文"
            Case "zh_hk" : Return "繁體中文（香港）"
            Case "en_us" : Return "English (United States)"
            Case "en_gb" : Return "English (United Kingdom)"
            Case "en_au" : Return "English (Australia)"
            Case "en_ca" : Return "English (Canada)"
            Case "ja_jp" : Return "日本語"
            Case "ko_kr" : Return "한국어"
            Case "de_de" : Return "Deutsch"
            Case "fr_fr" : Return "Français"
            Case "es_es" : Return "Español"
            Case "es_mx" : Return "Español (México)"
            Case "pt_br" : Return "Português (Brasil)"
            Case "it_it" : Return "Italiano"
            Case "pl_pl" : Return "Polski"
            Case "ru_ru" : Return "Русский"
            Case "uk_ua" : Return "Українська"
            Case "tr_tr" : Return "Türkçe"
            Case "cs_cz" : Return "Čeština"
            Case "nl_nl" : Return "Nederlands"
            Case "sv_se" : Return "Svenska"
            Case "fi_fi" : Return "Suomi"
            Case "da_dk" : Return "Dansk"
            Case "nb_no", "no_no" : Return "Norsk"
            Case "hu_hu" : Return "Magyar"
            Case "ro_ro" : Return "Română"
            Case "sk_sk" : Return "Slovenčina"
            Case "bg_bg" : Return "Български"
            Case "el_gr" : Return "Ελληνικά"
            Case "he_il" : Return "עברית"
            Case "ar_sa" : Return "العربية"
            Case "hi_in" : Return "हिन्दी"
            Case "th_th" : Return "ไทย"
            Case "vi_vn" : Return "Tiếng Việt"
            Case "id_id" : Return "Bahasa Indonesia"
            Case "ms_my" : Return "Bahasa Melayu"
            Case Else : Return If(Locale, "")
        End Select
    End Function

#Region "内部扫描"

    Private Sub InspectFolder(RootPath As String, Snapshot As PackSnapshot)
        Dim Root As String = Path.GetFullPath(RootPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
        Snapshot.Exists = True
        Snapshot.IsFolder = True
        Snapshot.PackName = Path.GetFileName(Root)
        Dim DirInfo As New DirectoryInfo(Root)
        Snapshot.SourceVersion = "d:" & DirInfo.LastWriteTimeUtc.Ticks

        ReadPackMetaFile(Path.Combine(Root, "pack.mcmeta"), Snapshot)
        For Each FilePath In Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories)
            Dim Relative As String = NormalizeEntryName(FilePath.Substring(Root.Length))
            Dim Info As FileInfo
            Try
                Info = New FileInfo(FilePath)
            Catch ex As Exception
                Continue For
            End Try
            Dim CapturedPath As String = FilePath
            AddAsset(Snapshot, Relative, Info.Length, Function() File.OpenRead(CapturedPath))
        Next
    End Sub

    Private Sub InspectZip(PackPath As String, Snapshot As PackSnapshot)
        Snapshot.Exists = True
        Snapshot.IsFolder = False
        Snapshot.PackName = GetPackDisplayName(PackPath)
        Dim Info As New FileInfo(PackPath)
        Snapshot.SourceVersion = "z:" & Info.LastWriteTimeUtc.Ticks & ":" & Info.Length
        Using Archive As ZipArchive = ZipFile.OpenRead(PackPath)
            For Each Entry As ZipArchiveEntry In Archive.Entries
                Dim Relative As String = NormalizeEntryName(Entry.FullName)
                If Relative = "" OrElse Relative.EndsWith("/", StringComparison.Ordinal) Then Continue For
                If String.Equals(Relative, "pack.mcmeta", StringComparison.OrdinalIgnoreCase) Then
                    Using Input As Stream = Entry.Open()
                        ReadPackMetaStream(Input, Snapshot)
                    End Using
                    Continue For
                End If
                Dim CapturedEntry As ZipArchiveEntry = Entry
                AddAsset(Snapshot, Relative, Entry.Length, Function() CapturedEntry.Open())
            Next
        End Using
    End Sub

    Private Sub AddAsset(Snapshot As PackSnapshot, EntryName As String, SizeBytes As Long,
                         OpenStream As Func(Of Stream))
        Dim Category As String = ""
        Dim Ns As String = ""
        Dim Relative As String = ""
        Dim Locale As String = ""
        If Not TryParseAssetPath(EntryName, Category, Ns, Relative, Locale) Then Return

        Dim Asset As New PackAsset With {
            .EntryName = EntryName,
            .Namespace = Ns,
            .RelativePath = Relative,
            .FileName = Path.GetFileName(Relative),
            .Extension = Path.GetExtension(Relative).TrimStart("."c).ToLowerInvariant(),
            .SizeBytes = Math.Max(0, SizeBytes)
        }

        If Category = TextureCategory Then
            If Not IsTextureExtension(Asset.Extension) Then Return
            If Asset.CanPreview OrElse Asset.Extension = "tga" Then
                Try
                    Using Input As Stream = OpenStream()
                        Dim Width As Integer = 0
                        Dim Height As Integer = 0
                        If TryReadImageSize(Input, Asset.Extension, Width, Height) Then
                            Asset.Width = Width
                            Asset.Height = Height
                        End If
                    End Using
                Catch ex As Exception
                    '单张图片读取失败不影响整包扫描
                End Try
            End If
            Snapshot.Textures.Add(Asset)
        ElseIf Category = LanguageCategory Then
            Asset.Locale = Locale
            Try
                Using Input As Stream = OpenStream()
                    Asset.KeyCount = CountLanguageKeys(Input, Path.GetExtension(Relative))
                End Using
            Catch ex As Exception
                Asset.KeyCount = -1
            End Try
            Snapshot.Languages.Add(Asset)
        End If
    End Sub

    Private Function TryParseAssetPath(EntryName As String, ByRef Category As String, ByRef Ns As String,
                                       ByRef Relative As String, ByRef Locale As String) As Boolean
        Category = "" : Ns = "" : Relative = "" : Locale = ""
        If Not IsSafeEntryName(EntryName) Then Return False
        Dim PathName As String = NormalizeEntryName(EntryName)
        For Each Segment In PathName.Split("/"c)
            If Segment = "" OrElse Segment = "." OrElse Segment = ".." Then Return False
            If Segment.StartsWith(".", StringComparison.Ordinal) Then Return False
            If Segment.Equals("__MACOSX", StringComparison.OrdinalIgnoreCase) Then Return False
        Next

        Dim Match As Match = AssetPattern.Match(PathName)
        If Match.Success Then
            Ns = Match.Groups(1).Value
            Category = Match.Groups(2).Value.ToLowerInvariant()
            Relative = Match.Groups(3).Value
        Else
            Match = LegacyAssetPattern.Match(PathName)
            If Not Match.Success Then Return False
            Ns = "minecraft"
            Category = Match.Groups(1).Value.ToLowerInvariant()
            Relative = Match.Groups(2).Value
        End If

        If Category = LanguageCategory Then
            If Relative.Contains("/") Then Return False
            Dim Ext As String = Path.GetExtension(Relative).ToLowerInvariant()
            If Ext <> ".json" AndAlso Ext <> ".lang" Then Return False
            Locale = Path.GetFileNameWithoutExtension(Relative)
            If Locale = "" Then Return False
        End If
        Return True
    End Function

    Private Function IsTextureExtension(Extension As String) As Boolean
        Select Case Extension
            Case "png", "jpg", "jpeg", "bmp", "gif", "tga", "dds", "webp"
                Return True
            Case Else
                Return False
        End Select
    End Function

#End Region

#Region "元数据与语言解析"

    Private Sub ReadPackMetaFile(MetaPath As String, Snapshot As PackSnapshot)
        If Not File.Exists(MetaPath) Then Return
        Try
            Using Input As Stream = File.OpenRead(MetaPath)
                ReadPackMetaStream(Input, Snapshot)
            End Using
        Catch ex As Exception
            'pack.mcmeta 写坏时仍应允许浏览内部文件
        End Try
    End Sub

    Private Sub ReadPackMetaStream(Input As Stream, Snapshot As PackSnapshot)
        Try
            Using Reader As New StreamReader(Input, Encoding.UTF8, True, 1024, True)
                Dim Text As String = Reader.ReadToEnd()
                If String.IsNullOrWhiteSpace(Text) Then Return
                Dim Root As JObject = JObject.Parse(Text)
                Dim Pack As JObject = TryCast(Root("pack"), JObject)
                If Pack Is Nothing Then Return
                Dim FormatToken As JToken = Pack("pack_format")
                If FormatToken IsNot Nothing Then
                    Dim Value As Integer = 0
                    If Integer.TryParse(FormatToken.ToString(), Value) Then
                        Snapshot.Format = Value
                        Snapshot.FormatText = Value.ToString()
                    End If
                Else
                    Dim MinFormat As String = ReadFormatToken(Pack("min_format"))
                    Dim MaxFormat As String = ReadFormatToken(Pack("max_format"))
                    If MinFormat <> "" AndAlso MaxFormat <> "" Then
                        Snapshot.FormatText = If(MinFormat = MaxFormat, MinFormat, MinFormat & "–" & MaxFormat)
                    ElseIf MinFormat <> "" Then
                        Snapshot.FormatText = MinFormat
                    ElseIf MaxFormat <> "" Then
                        Snapshot.FormatText = MaxFormat
                    End If
                End If
                Dim Desc As JToken = Pack("description")
                If Desc IsNot Nothing Then
                    Select Case Desc.Type
                        Case JTokenType.String
                            Snapshot.Description = Desc.ToString().Trim()
                        Case JTokenType.Object
                            Dim TextToken As JToken = Desc("text")
                            If TextToken IsNot Nothing Then Snapshot.Description = TextToken.ToString().Trim()
                    End Select
                End If
            End Using
        Catch ex As Exception
            '元数据格式错误不阻止内容浏览
        End Try
    End Sub

    ''' <summary>
    ''' 新版资源包格式既可能是整数，也可能是 [主版本, 次版本]。
    ''' 显示时丢掉无意义的 .0，例如 [65, 0] 写成 65，[65, 1] 写成 65.1。
    ''' </summary>
    Private Function ReadFormatToken(Token As JToken) As String
        If Token Is Nothing Then Return ""
        If Token.Type = JTokenType.Integer Then Return Token.ToString()
        If Token.Type = JTokenType.Array Then
            Dim ArrayToken = TryCast(Token, JArray)
            If ArrayToken Is Nothing OrElse ArrayToken.Count = 0 Then Return ""
            Dim Parts As New List(Of String)
            For Each Child In ArrayToken
                Dim N As Integer = 0
                If Integer.TryParse(Child.ToString(), N) Then Parts.Add(N.ToString()) Else Parts.Add(Child.ToString())
            Next
            If Parts.Count = 1 Then Return Parts(0)
            If Parts.Count >= 2 AndAlso (Parts(1) = "0" OrElse Parts(1) = "") Then Return Parts(0)
            Return Parts(0) & "." & Parts(1)
        End If
        Return Token.ToString()
    End Function

    Private Function CountLanguageKeys(Input As Stream, Extension As String) As Integer
        Try
            Using Reader As New StreamReader(Input, Encoding.UTF8, True)
                Dim Text As String = Reader.ReadToEnd()
                If Extension.Equals(".json", StringComparison.OrdinalIgnoreCase) Then
                    Try
                        Return JObject.Parse(Text).Count
                    Catch ex As Exception
                        Return -1
                    End Try
                End If
                Dim Count As Integer = 0
                For Each Line In Text.Replace(vbCrLf, vbLf).Replace(vbCr, vbLf).Split(ChrW(10))
                    Dim Trimmed As String = Line.Trim()
                    If Trimmed = "" OrElse Trimmed.StartsWith("#", StringComparison.Ordinal) OrElse
                       Trimmed.IndexOf("="c) <= 0 Then Continue For
                    Count += 1
                Next
                Return Count
            End Using
        Catch ex As Exception
            Return -1
        End Try
    End Function

    Private Function ParseLanguageText(Text As String, Extension As String) As List(Of TranslationEntry)
        Dim Entries As New List(Of TranslationEntry)
        If String.IsNullOrEmpty(Text) Then Return Entries
        If Extension.Equals(".json", StringComparison.OrdinalIgnoreCase) Then
            Try
                Dim Root As JObject = JObject.Parse(Text)
                For Each Prop As JProperty In Root.Properties()
                    Dim Value As String
                    If Prop.Value IsNot Nothing AndAlso Prop.Value.Type = JTokenType.String Then
                        Value = Prop.Value.ToString()
                    ElseIf Prop.Value Is Nothing Then
                        Value = ""
                    Else
                        Value = Prop.Value.ToString(Newtonsoft.Json.Formatting.None)
                    End If
                    Entries.Add(New TranslationEntry With {.Key = Prop.Name, .Value = Value})
                Next
            Catch ex As Exception
                Return Entries
            End Try
            Return Entries
        End If

        For Each Line In Text.Replace(vbCrLf, vbLf).Replace(vbCr, vbLf).Split(ChrW(10))
            Dim Trimmed As String = Line.Trim()
            If Trimmed = "" OrElse Trimmed.StartsWith("#", StringComparison.Ordinal) Then Continue For
            Dim SplitAt As Integer = Trimmed.IndexOf("="c)
            If SplitAt <= 0 Then Continue For
            Entries.Add(New TranslationEntry With {
                .Key = Trimmed.Substring(0, SplitAt).Trim(),
                .Value = Trimmed.Substring(SplitAt + 1)
            })
        Next
        Return Entries
    End Function

#End Region

#Region "图片头解析"

    Private Function TryReadImageSize(Input As Stream, Extension As String, ByRef Width As Integer,
                                      ByRef Height As Integer) As Boolean
        Width = 0 : Height = 0
        Dim Buffer(65535) As Byte
        Dim Total As Integer = 0
        While Total < Buffer.Length
            Dim ReadCount As Integer = Input.Read(Buffer, Total, Buffer.Length - Total)
            If ReadCount <= 0 Then Exit While
            Total += ReadCount
        End While
        If Total = 0 Then Return False

        Select Case Extension.ToLowerInvariant()
            Case "png"
                If Total < 24 Then Return False
                If Buffer(0) <> &H89 OrElse Buffer(1) <> &H50 OrElse Buffer(2) <> &H4E OrElse
                   Buffer(3) <> &H47 OrElse Buffer(4) <> &H0D OrElse Buffer(5) <> &H0A OrElse
                   Buffer(6) <> &H1A OrElse Buffer(7) <> &H0A Then Return False
                Width = CInt(ReadUInt32BE(Buffer, 16))
                Height = CInt(ReadUInt32BE(Buffer, 20))
                Return Width > 0 AndAlso Height > 0
            Case "jpg", "jpeg"
                Return TryReadJpegSize(Buffer, Total, Width, Height)
            Case "gif"
                If Total < 10 Then Return False
                If Buffer(0) <> &H47 OrElse Buffer(1) <> &H49 OrElse Buffer(2) <> &H46 Then Return False
                Width = ReadUInt16LE(Buffer, 6)
                Height = ReadUInt16LE(Buffer, 8)
                Return Width > 0 AndAlso Height > 0
            Case "bmp"
                If Total < 26 OrElse Buffer(0) <> &H42 OrElse Buffer(1) <> &H4D Then Return False
                Width = Math.Abs(BitConverter.ToInt32(Buffer, 18))
                Height = Math.Abs(BitConverter.ToInt32(Buffer, 22))
                Return Width > 0 AndAlso Height > 0
            Case "tga"
                If Total < 18 Then Return False
                Dim ImageType As Byte = Buffer(2)
                If ImageType <> 1 AndAlso ImageType <> 2 AndAlso ImageType <> 3 AndAlso
                   ImageType <> 9 AndAlso ImageType <> 10 AndAlso ImageType <> 11 Then Return False
                Width = ReadUInt16LE(Buffer, 12)
                Height = ReadUInt16LE(Buffer, 14)
                Return Width > 0 AndAlso Height > 0
            Case Else
                Return False
        End Select
    End Function

    Private Function TryReadJpegSize(Buffer As Byte(), Length As Integer, ByRef Width As Integer,
                                     ByRef Height As Integer) As Boolean
        If Length < 4 OrElse Buffer(0) <> &HFF OrElse Buffer(1) <> &HD8 Then Return False
        Dim Offset As Integer = 2
        While Offset + 3 < Length
            If Buffer(Offset) <> &HFF Then
                Offset += 1
                Continue While
            End If
            While Offset < Length AndAlso Buffer(Offset) = &HFF
                Offset += 1
            End While
            If Offset >= Length Then Exit While
            Dim Marker As Byte = Buffer(Offset)
            Offset += 1
            If Marker = &HD8 OrElse Marker = &HD9 OrElse Marker = &H1 OrElse
               (Marker >= &HD0 AndAlso Marker <= &HD7) Then Continue While
            If Offset + 1 >= Length Then Exit While
            Dim SegmentLength As Integer = (CInt(Buffer(Offset)) << 8) Or Buffer(Offset + 1)
            If SegmentLength < 2 Then Exit While
            Dim IsStartOfFrame As Boolean =
                (Marker >= &HC0 AndAlso Marker <= &HC3) OrElse
                (Marker >= &HC5 AndAlso Marker <= &HC7) OrElse
                (Marker >= &HC9 AndAlso Marker <= &HCB) OrElse
                (Marker >= &HCD AndAlso Marker <= &HCF)
            If IsStartOfFrame Then
                If Offset + 7 >= Length Then Exit While
                Height = (CInt(Buffer(Offset + 3)) << 8) Or Buffer(Offset + 4)
                Width = (CInt(Buffer(Offset + 5)) << 8) Or Buffer(Offset + 6)
                Return Width > 0 AndAlso Height > 0
            End If
            Offset += SegmentLength
        End While
        Return False
    End Function

    Private Function ReadUInt32BE(Buffer As Byte(), Offset As Integer) As UInt32
        Return (CType(Buffer(Offset), UInt32) << 24) Or
               (CType(Buffer(Offset + 1), UInt32) << 16) Or
               (CType(Buffer(Offset + 2), UInt32) << 8) Or
               CType(Buffer(Offset + 3), UInt32)
    End Function

    Private Function ReadUInt16LE(Buffer As Byte(), Offset As Integer) As Integer
        Return CInt(Buffer(Offset)) Or (CInt(Buffer(Offset + 1)) << 8)
    End Function

#End Region

#Region "路径安全"

    Private Function NormalizeEntryName(Value As String) As String
        If Value Is Nothing Then Return ""
        Return Value.Replace("\"c, "/"c).TrimStart("/"c)
    End Function

    Private Function IsSafeEntryName(Value As String) As Boolean
        If String.IsNullOrWhiteSpace(Value) Then Return False
        Dim Normalized As String = NormalizeEntryName(Value)
        If Normalized = "" OrElse Normalized.IndexOf(ChrW(0)) >= 0 Then Return False
        If Normalized.Contains(":") Then Return False
        For Each Segment In Normalized.Split("/"c)
            If Segment = "" OrElse Segment = "." OrElse Segment = ".." Then Return False
        Next
        Return True
    End Function

#End Region

End Module
