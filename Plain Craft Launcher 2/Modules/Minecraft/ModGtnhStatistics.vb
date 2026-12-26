Imports System.Globalization

''' <summary>
''' GTNH 统计入口的一次性激活状态。
''' 独立保存在 %AppData%\PCL\GtnhStatistics.json 中；激活后不会因版本删除或清空时长统计而消失。
''' </summary>
Public Module ModGtnhStatistics

    Private ReadOnly StateLock As New Object
    Private _StateLoaded As Boolean = False
    Private _Activated As Boolean = False
    Private _Persisted As Boolean = False
    Private _ActivatedAtText As String = ""

    ''' <summary>激活状态的持久化文件；新文件只写入 AppData，不写启动器目录或 Minecraft 目录。</summary>
    Public Function GetGtnhStatisticsPath() As String
        Return Paths.AppDataThenName & "GtnhStatistics.json"
    End Function

    ''' <summary>是否已经安装过 GTNH 并激活统计入口。首次激活后永久为 True。</summary>
    Public Function GtnhStatisticsIsActivated() As Boolean
        SyncLock StateLock
            EnsureGtnhStatisticsLoaded()
            Return _Activated
        End SyncLock
    End Function

    ''' <summary>首次激活时间（ISO 8601）；尚未激活时为空字符串。</summary>
    Public Function GtnhStatisticsGetActivatedAt() As String
        SyncLock StateLock
            EnsureGtnhStatisticsLoaded()
            Return _ActivatedAtText
        End SyncLock
    End Function

    ''' <summary>在当前进程中记录一次性激活并原子写入 AppData；已有有效状态时不会重复写入。</summary>
    Public Function GtnhStatisticsActivate() As Boolean
        SyncLock StateLock
            EnsureGtnhStatisticsLoaded()
            If Not _Activated Then
                _Activated = True
                _ActivatedAtText = Date.Now.ToString("o", CultureInfo.InvariantCulture)
            End If
            If Not _Persisted Then _Persisted = TryPersistGtnhStatistics()
            Return _Activated
        End SyncLock
    End Function

    ''' <summary>
    ''' 在启动时补做激活：已有时长记录带 GTNH 类型，或当前目录仍有带标记的 GTNH 版本。
    ''' 新安装由安装流程直接调用 <see cref="GtnhStatisticsActivateFromInstalledVersion"/>，这里只负责旧数据与兜底识别。
    ''' </summary>
    Public Function GtnhStatisticsActivateIfDetected() As Boolean
        Try
            If GtnhStatisticsIsActivated() Then Return False
            Dim Found As Boolean = False
            Try
                Found = PlayTimeGetAll().Any(Function(Entry) Entry.IsGtnh)
            Catch ex As Exception
                Logger.Warn(ex, "检查 GTNH 时长记录以激活统计入口失败")
            End Try
            If Not Found Then Found = HasInstalledGtnhRuntime()
            If Not Found Then Return False
            Dim WasActivated As Boolean = GtnhStatisticsIsActivated()
            GtnhStatisticsActivate()
            If Not WasActivated Then Logger.Info("GTNH 统计入口已根据已安装版本或已有记录激活")
            Return Not WasActivated
        Catch ex As Exception
            Logger.Warn(ex, "检测 GTNH 统计入口激活状态失败")
            Return False
        End Try
    End Function

    ''' <summary>
    ''' 安装流程在确认最终版本 JSON 已写入并完成所有安装步骤后调用；只对实际带专用标记的版本生效。
    ''' </summary>
    Public Function GtnhStatisticsActivateFromInstalledVersion(VersionPath As String, Optional PackVersion As String = "") As Boolean
        Try
            If Not IsGtnhRuntimeAtPath(VersionPath) Then
                Logger.Warn($"GTNH 安装后未找到持久化标记，统计入口保持原状态：{VersionPath}")
                Return False
            End If
            Dim WasActivated As Boolean = GtnhStatisticsIsActivated()
            If Not GtnhStatisticsActivate() Then Return False
            If Not WasActivated Then Logger.Info($"GTNH 安装完成，已激活统计入口{If(String.IsNullOrEmpty(PackVersion), "", "：" & PackVersion)}")
            Return True
        Catch ex As Exception
            Logger.Warn(ex, $"GTNH 安装完成后的统计激活失败（{VersionPath}）")
            Return False
        End Try
    End Function

    ''' <summary>启动时恢复持久化的激活状态；尚未激活时检查已安装版本和已有统计记录。</summary>
    Public Sub GtnhStatisticsInitialize()
        If GtnhStatisticsIsActivated() Then Return
        GtnhStatisticsActivateIfDetected()
    End Sub

    Private Sub EnsureGtnhStatisticsLoaded()
        If _StateLoaded Then Return
        _StateLoaded = True
        Try
            Dim FilePath As String = GetGtnhStatisticsPath()
            If Not FileUtils.Exists(FilePath) Then Return
            Dim Root As JObject = TryCast(FileUtils.ReadAsJson(FilePath), JObject)
            If Root Is Nothing Then Return
            Dim Flag As JToken = Root("Activated")
            If Flag Is Nothing OrElse Flag.Type <> JTokenType.Boolean Then Return
            _Activated = Flag.Value(Of Boolean)()
            If Not _Activated Then Return
            _Persisted = True
            Dim TimeToken As JToken = Root("ActivatedAt")
            If TimeToken Is Nothing Then Return
            'JSON 读取会把 ISO 时间文本识别为日期类型；按日期取回再转回 ISO，保留首次激活时间。
            If TimeToken.Type = JTokenType.Date Then
                _ActivatedAtText = TimeToken.Value(Of Date)().ToString("o", CultureInfo.InvariantCulture)
            ElseIf TimeToken.Type = JTokenType.String Then
                _ActivatedAtText = TimeToken.ToString()
            End If
        Catch ex As Exception
            _Activated = False
            _Persisted = False
            _ActivatedAtText = ""
            Logger.Warn(ex, "读取 GTNH 统计激活状态失败")
        End Try
    End Sub

    Private Function TryPersistGtnhStatistics() As Boolean
        Try
            Dim FilePath As String = GetGtnhStatisticsPath()
            DirectoryUtils.Create(Paths.AppDataThenName)
            Dim Root As New JObject From {
                {"SchemaVersion", 1},
                {"Activated", True},
                {"ActivatedAt", _ActivatedAtText}
            }
            FileUtils.WriteAtomic(FilePath, Root.ToString(Formatting.Indented))
            Return True
        Catch ex As Exception
            Logger.Warn(ex, "保存 GTNH 统计激活状态失败，将在下次启动重新检测")
            Return False
        End Try
    End Function

End Module
