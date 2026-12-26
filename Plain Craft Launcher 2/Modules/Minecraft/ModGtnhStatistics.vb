''' <summary>
''' GTNH 统计入口的一次性激活。状态复用启动器集中配置（%AppData%\PCL\config.json），
''' 只通过 Configs / ConfigProviders.Default 读写；不另建文件或缓存。
''' </summary>
Public Module ModGtnhStatistics

    ''' <summary>GTNH 独立页当前是否已激活。安装后保持为 True，只有无 GTNH 版本时清理数据才由用户操作显式关闭。</summary>
    Public Function GtnhStatisticsIsActivated() As Boolean
        Try
            Return Configs.GtnhStatisticsActivated.Get()
        Catch ex As Exception
            Logger.Warn(ex, "读取 GTNH 统计激活状态失败")
            Return False
        End Try
    End Function

    ''' <summary>记录一次性激活并立即保存启动器配置；已激活时不重复写入。</summary>
    Public Function GtnhStatisticsActivate() As Boolean
        Try
            If Not Configs.GtnhStatisticsActivated.Get() Then
                Configs.GtnhStatisticsActivated.Set(True)
                '集中配置默认延迟保存；激活是持久承诺，立即落盘并在退出时也会由原有流程保存。
                ConfigUtils.SaveAll()
            End If
            Return Configs.GtnhStatisticsActivated.Get()
        Catch ex As Exception
            Logger.Warn(ex, "保存 GTNH 统计激活状态失败，将在下次启动重新检测")
            Return False
        End Try
    End Function

    ''' <summary>
    ''' 在用户清空 GTNH 数据且当前版本列表已无 GTNH 时关闭独立页，并持久化到集中配置。
    ''' 只清除一次激活标记，不改动任何时长或版本文件；以后再次安装/识别到 GTNH 仍可重新激活。
    ''' </summary>
    Public Function GtnhStatisticsDeactivate() As Boolean
        Try
            If Configs.GtnhStatisticsActivated.Get() Then
                Configs.GtnhStatisticsActivated.Set(False)
                ConfigUtils.SaveAll()
            End If
            Return Not Configs.GtnhStatisticsActivated.Get()
        Catch ex As Exception
            Logger.Warn(ex, "关闭 GTNH 统计入口失败")
            Return False
        End Try
    End Function

    ''' <summary>
    ''' 启动时补做激活：已有时长记录带 GTNH 类型，或当前目录仍有带标记的 GTNH 版本。
    ''' 新安装由安装流程直接调用 <see cref="GtnhStatisticsActivateFromInstalledVersion"/>，这里只负责旧数据与兜底识别。
    ''' </summary>
    Public Function GtnhStatisticsActivateIfDetected() As Boolean
        Try
            GtnhStatisticsMigrateLegacyFile()
            If GtnhStatisticsIsActivated() Then Return False
            Dim Found As Boolean = False
            Try
                Found = PlayTimeGetAll().Any(Function(Entry) Entry.IsGtnh)
            Catch ex As Exception
                Logger.Warn(ex, "检查 GTNH 时长记录以激活统计入口失败")
            End Try
            If Not Found Then Found = HasInstalledGtnhRuntime()
            If Not Found Then Return False
            If Not GtnhStatisticsActivate() Then Return False
            Logger.Info("GTNH 统计入口已根据已安装版本或已有记录激活")
            Return True
        Catch ex As Exception
            Logger.Warn(ex, "检测 GTNH 统计入口激活状态失败")
            Return False
        End Try
    End Function

    ''' <summary>
    ''' 安装流程在版本与运行库安装完成后调用；只对实际带专用标记的版本生效。
    ''' </summary>
    Public Function GtnhStatisticsActivateFromInstalledVersion(VersionPath As String, Optional PackVersion As String = "") As Boolean
        Try
            GtnhStatisticsMigrateLegacyFile()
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

    ''' <summary>启动时恢复集中配置里的激活状态；尚未激活时检查已安装版本和已有统计记录。</summary>
    Public Sub GtnhStatisticsInitialize()
        GtnhStatisticsMigrateLegacyFile()
        If GtnhStatisticsIsActivated() Then Return
        GtnhStatisticsActivateIfDetected()
    End Sub

    ''' <summary>
    ''' 将过渡版本单独创建在 AppData 的 GtnhStatistics.json 合并回集中配置，成功后移除旧文件。
    ''' 新版本不再创建该文件；迁移失败时保留旧文件，后续启动重试，已激活用户不会丢状态。
    ''' </summary>
    Private Sub GtnhStatisticsMigrateLegacyFile()
        Try
            Dim OldPath As String = Paths.AppDataThenName & "GtnhStatistics.json"
            If Not FileUtils.Exists(OldPath) Then Return
            Dim OldState As JObject = TryCast(FileUtils.ReadAsJson(OldPath), JObject)
            Dim Flag As JToken = If(OldState Is Nothing, Nothing, OldState("Activated"))
            If Flag IsNot Nothing AndAlso Flag.Type = JTokenType.Boolean AndAlso Flag.Value(Of Boolean)() Then
                If Not Configs.GtnhStatisticsActivated.Get() Then
                    Configs.GtnhStatisticsActivated.Set(True)
                    ConfigUtils.SaveAll()
                End If
            End If
            FileUtils.Delete(OldPath)
            Logger.Info("已将 GTNH 统计激活状态并入 AppData 启动器集中配置")
        Catch ex As Exception
            Logger.Warn(ex, "迁移旧 GTNH 统计激活状态到启动器集中配置失败")
        End Try
    End Sub

End Module
