Imports System.Text

''' <summary>
''' 启动器的本地配置文件（PCL\config.ini）。
''' <para>
''' 和 ReadIni / WriteIni 那一套的区别：这个文件是用户可见、可手工编辑的，
''' 而且要在启动器更新之后依然保留，所以它不进注册表、不参与版本覆盖。
''' </para>
''' <para>
''' 这里只放「不敏感、需要用户手改」的配置（服务地址、模块下载地址等）。
''' 微软 ClientId 与 CurseForge Key 是敏感凭据，走加密注册表，
''' 见 <see cref="ModSecret"/>。旧版本曾把它们明文写在这个文件里，
''' 启动时会被 <see cref="MigrateLegacyCredentials"/> 搬进注册表并抹掉。
''' </para>
''' </summary>
Friend Module ModConfigFile

    ''' <summary>配置文件的简写名，实际路径为 PCL\config.ini。</summary>
    Public Const IniFileName As String = "config.ini"

    Public Const SectionCredential As String = "Credential"
    Public Const SectionCloud As String = "Cloud"
    ''' <summary>可选模块的下载地址等。发布版可在这里换成自己的镜像。</summary>
    Public Const SectionModules As String = "Modules"

    ''' <summary>读过的键缓存，键为 节/键。</summary>
    Private ReadOnly Cache As New ConcurrentDictionary(Of String, String)

    ''' <summary>
    ''' 配置文件完整路径。
    ''' 放在 %AppData%\PCL 下，确保服务器预设等信息不随启动器移动位置而丢失。
    ''' </summary>
    Public ReadOnly Property IniFullPath As String
        Get
            Return Paths.AppDataThenName & IniFileName
        End Get
    End Property

    ''' <summary>旧版配置文件路径（启动器目录 PCL\config.ini）。</summary>
    Private ReadOnly Property LegacyIniFullPath As String
        Get
            Return Paths.Base & "PCL\" & IniFileName
        End Get
    End Property

    ''' <summary>读取一个配置项；文件或键不存在时返回空串。</summary>
    Public Function Read(Section As String, Key As String) As String
        Dim CacheKey As String = Section & "/" & Key
        Dim Cached As String = Nothing
        If Cache.TryGetValue(CacheKey, Cached) Then Return Cached
        Dim Value As String = ""
        Try
            If FileUtils.Exists(IniFullPath) Then Value = ParseValue(FileUtils.ReadAsString(IniFullPath), Section, Key)
        Catch ex As Exception
            Logger.Warn(ex, $"读取 {IniFileName} 失败（{Section}/{Key}）")
        End Try
        Cache(CacheKey) = Value
        Return Value
    End Function

    ''' <summary>清空缓存，供文件被外部改动后调用。</summary>
    Public Sub ClearCache()
        Cache.Clear()
    End Sub

    ''' <summary>
    ''' 文件不存在时释放一份初始配置。已存在则什么都不做，绝不覆盖用户改动。
    ''' </summary>
    Public Sub EnsureExists()
        Try
            '旧版放在启动器目录，升级后搬到 AppData；新路径已有文件时以新路径为准
            If Not FileUtils.Exists(IniFullPath) AndAlso FileUtils.Exists(LegacyIniFullPath) Then
                DirectoryUtils.Create(Paths.AppDataThenName)
                If MoveFileVerified(LegacyIniFullPath, IniFullPath) Then
                    Logger.Info($"已迁移配置文件到 AppData：{IniFullPath}")
                Else
                    Logger.Warn($"迁移 {IniFileName} 时发现目标已有不同内容，保留两份文件")
                End If
            End If
            If FileUtils.Exists(IniFullPath) Then Return
            DirectoryUtils.Create(Paths.AppDataThenName)
            Dim Sb As New StringBuilder
            Sb.AppendLine("; DPCL 本地配置")
            Sb.AppendLine("; 改完重启启动器生效。更新启动器不会覆盖这个文件。")
            Sb.AppendLine()
            Sb.AppendLine("[" & SectionCloud & "]")
            Sb.AppendLine("; 服务地址与凭证，留空则用启动器内置值")
            Sb.AppendLine("ApiBase=")
            Sb.AppendLine("ApiKey=")
            Sb.AppendLine("; 当前选中的预设 id，切换预设时由启动器维护")
            Sb.AppendLine("PresetId=")
            Sb.AppendLine("; 机器人所在的群号，随预设一起下发；留空则由用户在设置里挑")
            Sb.AppendLine("GroupId=")
            Sb.AppendLine("; 常规模式初始值。预设版写 False（直连），开源版写 True")
            Sb.AppendLine("Offline=")
            Sb.AppendLine()
            Sb.AppendLine("[" & SectionModules & "]")
            Sb.AppendLine("; 汉化工具（独立副程序）所在的 GitHub 仓库，形如 owner/repo")
            Sb.AppendLine("; 留空则用启动器内置的 " & DstI18nTool.RepoOwner & "/" & DstI18nTool.RepoName)
            Sb.AppendLine("I18nToolRepo=")
            Sb.AppendLine("; 汉化工具的直链下载地址（exe 或 zip）。填了就只下这个地址，并跳过摘要校验")
            Sb.AppendLine("; 这是接口被限流时的逃生口，正常情况下留空即可")
            Sb.AppendLine("I18nToolUrl=")
            Sb.AppendLine()
            Sb.AppendLine("; QQ 登录（DST-Mode）的签发服务器地址（要带 /dstmode 这一层路径前缀）")
            Sb.AppendLine("; 留空即可：会自动用预设服务地址 + /dstmode，这一段不需要任何令牌")
            Sb.AppendLine("; 只有部署在别处时才需要填，末尾不要加斜杠")
            Sb.AppendLine("DstModeAuthBase=")
            Sb.AppendLine("; 稳定清单地址，运营方换服务器时只改清单即可；一般留空")
            Sb.AppendLine("DstModeManifest=")
            Sb.AppendLine("; DST-Mode Agent 的下载地址；留空则用内置的官方发布地址")
            Sb.AppendLine("DstModeAgentUrl=")
            Sb.AppendLine("; 固定 Agent 的 SHA-256（64 位小写十六进制）。留空表示只做结构校验（大小 + jar 入口类）")
            Sb.AppendLine("; 注意：同一个 Release 附件可能被重新打包，填死后要跟着更新")
            Sb.AppendLine("DstModeAgentSha256=")
            Dim Initial As String = Sb.ToString()
            '闭源发布版会带一份初始数据，由这里填进去；开源版这段是空操作
            Initial = MergeBuiltinDefaults(Initial)
            FileUtils.WriteAtomic(IniFullPath, Initial)
            Cache.Clear()
            Logger.Info($"已释放默认配置：{IniFullPath}")
        Catch ex As Exception
            Logger.Warn(ex, $"释放默认配置失败：{IniFullPath}")
        End Try
    End Sub

    ''' <summary>
    ''' 把编译期内置值填进初始配置文本；开源版没有内置值，原样返回。
    ''' <para>
    ''' 只填服务地址这类非敏感项。凭据留在程序里当兜底，不落盘——
    ''' 写进明文文件就等于把内置 Key 公开了。
    ''' </para>
    ''' </summary>
    Private Function MergeBuiltinDefaults(Text As String) As String
        Dim Result As String = Text
        Result = ReplaceValue(Result, SectionCloud, "ApiBase", DstBotPresetApi)
        Result = ReplaceValue(Result, SectionCloud, "ApiKey", DstBotPresetToken)
        Result = ReplaceValue(Result, SectionCloud, "PresetId", BuiltinPresetId)
        Result = ReplaceValue(Result, SectionCloud, "GroupId", BuiltinGroupId)
        '有内置预设就写 False（开箱直连），没有则写 True（默认常规模式）
        Result = ReplaceValue(Result, SectionCloud, "Offline", If(DstBotPresetApi = "", "True", "False"))
        Return Result
    End Function

    ''' <summary>
    ''' 把旧版本明文写在 config.ini 里的凭据搬进注册表，然后从文件里抹掉。
    ''' <para>
    ''' 只在「注册表里还没有同步值」时搬，避免覆盖用户后来同步到的新凭据；
    ''' 搬完把文件里那两行清空，免得明文一直躺在那儿。
    ''' 这一步在 <see cref="EnsureExists"/> 之后调用，此时文件一定已经存在。
    ''' </para>
    ''' </summary>
    Public Sub MigrateLegacyCredentials()
        Try
            If Not FileUtils.Exists(IniFullPath) Then Return
            Dim LegacyId As String = Read(SectionCredential, "ClientId").Trim()
            Dim LegacyCf As String = Read(SectionCredential, "CurseForgeKey").Trim()
            If LegacyId = "" AndAlso LegacyCf = "" Then Return
            '手填的那一项优先，没填才把旧值当同步值收下
            If LegacyId <> "" Then
                If Settings.Get(Of String)("DstOAuthClientId").Trim() = "" AndAlso
                   Settings.Get(Of String)("DstSyncedClientId").Trim() = "" Then
                    Settings.Set("DstSyncedClientId", LegacyId)
                    If Settings.Get(Of String)("DstSyncedClientId") = LegacyId Then
                        Logger.Info("已把 config.ini 里的 ClientId 迁移到注册表")
                        Write(SectionCredential, "ClientId", "")
                    Else
                        Logger.Warn("ClientId 写入注册表失败，已保留 config.ini 中的旧值")
                    End If
                End If
            End If
            If LegacyCf <> "" Then
                If Settings.Get(Of String)("DstCurseForgeKey").Trim() = "" AndAlso
                   Settings.Get(Of String)("DstSyncedCurseForgeKey").Trim() = "" Then
                    Settings.Set("DstSyncedCurseForgeKey", LegacyCf)
                    If Settings.Get(Of String)("DstSyncedCurseForgeKey") = LegacyCf Then
                        Logger.Info("已把 config.ini 里的 CurseForgeKey 迁移到注册表")
                        Write(SectionCredential, "CurseForgeKey", "")
                    Else
                        Logger.Warn("CurseForgeKey 写入注册表失败，已保留 config.ini 中的旧值")
                    End If
                End If
            End If
        Catch ex As Exception
            Logger.Warn(ex, "迁移 config.ini 里的凭据到注册表失败")
        End Try
    End Sub

    ''' <summary>把某一行 Key= 补上值；值为空时不动。</summary>
    Private Function ReplaceValue(Text As String, Section As String, Key As String, Value As String) As String
        If String.IsNullOrWhiteSpace(Value) Then Return Text
        Dim Lines As String() = Text.Replace(vbCrLf, vbLf).Split(CChar(vbLf))
        Dim InSection As Boolean = False
        For i = 0 To Lines.Length - 1
            Dim Line As String = Lines(i).Trim()
            If Line.StartsWithF("[") Then
                InSection = Line.Equals($"[{Section}]", StringComparison.OrdinalIgnoreCase)
            ElseIf InSection Then
                Dim Pos As Integer = Line.IndexOf("="c)
                If Pos > 0 AndAlso Line.Substring(0, Pos).Trim().Equals(Key, StringComparison.OrdinalIgnoreCase) Then
                    Lines(i) = Key & "=" & Sanitize(Value)
                    Return String.Join(vbCrLf, Lines)
                End If
            End If
        Next
        Return Text
    End Function

    ''' <summary>从 ini 文本里取出某个节下某个键的值；只认第一个等号。</summary>
    Private Function ParseValue(Text As String, Section As String, Key As String) As String
        If String.IsNullOrEmpty(Text) Then Return ""
        Dim InSection As Boolean = False
        For Each RawLine In Text.Replace(vbCrLf, vbLf).Split(CChar(vbLf))
            Dim Line As String = RawLine.Trim()
            If Line.Length = 0 OrElse Line.StartsWithF(";") OrElse Line.StartsWithF("#") Then Continue For
            If Line.StartsWithF("[") Then
                InSection = Line.Equals($"[{Section}]", StringComparison.OrdinalIgnoreCase)
                Continue For
            End If
            If Not InSection Then Continue For
            Dim Pos As Integer = Line.IndexOf("="c)
            If Pos <= 0 Then Continue For
            If Line.Substring(0, Pos).Trim().Equals(Key, StringComparison.OrdinalIgnoreCase) Then
                Return Line.Substring(Pos + 1).Trim()
            End If
        Next
        Return ""
    End Function

    ''' <summary>写入一行配置；只改目标行，保留注释与其它内容。</summary>
    Public Function Write(Section As String, Key As String, Value As String) As Boolean
        Try
            Dim Text As String = If(FileUtils.Exists(IniFullPath), FileUtils.ReadAsString(IniFullPath), "")
            Dim Lines As New List(Of String)()
            If Not String.IsNullOrEmpty(Text) Then Lines.AddRange(Text.Replace(vbCrLf, vbLf).Split(CChar(vbLf)))
            Dim InSection As Boolean = False
            Dim Done As Boolean = False
            For i = 0 To Lines.Count - 1
                Dim Line As String = Lines(i).Trim()
                If Line.StartsWithF("[") Then
                    InSection = Line.Equals($"[{Section}]", StringComparison.OrdinalIgnoreCase)
                    Continue For
                End If
                If Not InSection Then Continue For
                Dim Pos As Integer = Line.IndexOf("="c)
                If Pos > 0 AndAlso Line.Substring(0, Pos).Trim().Equals(Key, StringComparison.OrdinalIgnoreCase) Then
                    Lines(i) = Key & "=" & Sanitize(Value)
                    Done = True
                    Exit For
                End If
            Next
            If Not Done Then
                If Not Lines.Any(Function(L) L.Trim().Equals($"[{Section}]", StringComparison.OrdinalIgnoreCase)) Then
                    If Lines.Count > 0 Then Lines.Add("")
                    Lines.Add("[" & Section & "]")
                End If
                Lines.Add(Key & "=" & Sanitize(Value))
            End If
            DirectoryUtils.Create(PathUtils.RemoveLastPart(IniFullPath))
            FileUtils.WriteAtomic(IniFullPath, String.Join(vbCrLf, Lines))
            Cache(Section & "/" & Key) = Value
            Return True
        Catch ex As Exception
            Logger.Warn(ex, $"写入 {IniFileName} 失败（{Section}/{Key}）")
            Return False
        End Try
    End Function

    ''' <summary>
    ''' 净化写入 ini 的文本：去掉换行与其它控制字符。
    ''' 这些值可能来自远程，留换行就有机会在文件里伪造出额外的键。
    ''' </summary>
    Private Function Sanitize(Value As String) As String
        If String.IsNullOrEmpty(Value) Then Return ""
        Dim Sb As New StringBuilder
        For Each C As Char In Value
            If Not Char.IsControl(C) Then Sb.Append(C)
        Next
        Return Sb.ToString().Trim()
    End Function

End Module
