Imports System.IO
Imports Newtonsoft.Json.Linq

''' <summary>用于恢复映射的一个已安装版本。</summary>
Public Class DstCloudRestoreInstalled
    Public Property Id As String = ""
    Public Property Name As String = ""
    Public Property Key As String = ""
    Public Property Path As String = ""
End Class

''' <summary>
''' 云端时长快照到本地统计表的纯逻辑映射。
''' 稳定 ID 优先并预占，名称只在全局唯一且未占用时兜底；同名版本互不覆盖。
''' </summary>
Public Module DstPlayTimeCloudRestore

    Private Class ExistingRef
        Public Key As String = ""
        Public Name As String = ""
        Public Entry As JObject
    End Class

    Private Class MatchResult
        Public LocalKey As String = ""
        Public LocalPath As String = ""
        Public Existing As JObject = Nothing
    End Class

    ''' <summary>覆盖前的运行会话/可读性检查；返回空串表示允许，否则返回用户可读原因。</summary>
    Public Function ValidateRestoreAllowed(IsGameRunning As Boolean, StatsReadable As Boolean) As String
        If IsGameRunning Then Return "当前有游戏正在运行，请先退出游戏并等待时长结算后再拉取云端数据"
        If Not StatsReadable Then Return "本地游玩时长文件损坏或无法读取，请先保留恢复副本并处理后再拉取云端数据"
        Return ""
    End Function

    ''' <summary>
    ''' 根据现有总表、已安装版本列表和远端快照生成新的 Versions 对象。
    ''' 不修改传入对象；只有所有映射与总量复核通过才返回结果。
    ''' </summary>
    Public Function BuildRestoredVersions(Existing As JObject,
                                          Snapshot As ModPlayTimeCloud.CloudSnapshot,
                                          Installed As IEnumerable(Of DstCloudRestoreInstalled)) As JObject
        If Snapshot Is Nothing Then Throw New InvalidDataException("缺少云端快照")
        Dim ExistingVersions As JObject = If(Existing IsNot Nothing, TryCast(Existing("Versions"), JObject), Nothing)
        If ExistingVersions Is Nothing Then Throw New InvalidDataException("本地总表缺少 Versions 对象")

        Dim ExistingRefs As New List(Of ExistingRef)
        For Each Pair In ExistingVersions
            Dim Entry As JObject = TryCast(Pair.Value, JObject)
            If Entry Is Nothing Then Throw New InvalidDataException("本地总表包含非对象版本记录")
            ExistingRefs.Add(New ExistingRef With {
                .Key = Pair.Key,
                .Name = If(Entry("Name") Is Nothing, "", Entry("Name").ToString().Trim()),
                .Entry = Entry
            })
        Next

        Dim InstalledList As New List(Of DstCloudRestoreInstalled)
        If Installed IsNot Nothing Then
            For Each Item In Installed
                If Item IsNot Nothing AndAlso Not String.IsNullOrWhiteSpace(Item.Key) Then InstalledList.Add(Item)
            Next
        End If

        Dim ExistingById As New Dictionary(Of String, List(Of ExistingRef))(StringComparer.OrdinalIgnoreCase)
        Dim ExistingByName As New Dictionary(Of String, List(Of ExistingRef))(StringComparer.OrdinalIgnoreCase)
        For Each Ref In ExistingRefs
            AddLookup(ExistingById, ModPlayTimeCloud.VersionId(Ref.Key), Ref)
            If Ref.Name <> "" Then AddLookup(ExistingByName, Ref.Name, Ref)
        Next
        Dim InstalledById As New Dictionary(Of String, List(Of DstCloudRestoreInstalled))(StringComparer.OrdinalIgnoreCase)
        Dim InstalledByName As New Dictionary(Of String, List(Of DstCloudRestoreInstalled))(StringComparer.OrdinalIgnoreCase)
        For Each Item In InstalledList
            If Item.Id <> "" Then AddLookup(InstalledById, Item.Id, Item)
            Dim ItemName As String = If(Item.Name, "").Trim()
            If ItemName <> "" Then AddLookup(InstalledByName, ItemName, Item)
        Next
        Dim CloudNameCounts As New Dictionary(Of String, Integer)(StringComparer.OrdinalIgnoreCase)
        For Each Version In Snapshot.Versions
            Dim Name As String = If(Version.Name, "").Trim()
            If Name = "" Then Continue For
            Dim Count As Integer = 0
            CloudNameCounts.TryGetValue(Name, Count)
            CloudNameCounts(Name) = Count + 1
        Next

        Dim Matches As New List(Of MatchResult)
        For i = 0 To Snapshot.Versions.Count - 1
            Matches.Add(New MatchResult())
        Next
        Dim UsedExisting As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
        Dim UsedInstalled As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
        Dim UsedLocalKeys As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)

        ' 第一遍只处理稳定 ID，先把这些本地槽位预占掉，避免后续名称兜底抢走它们。
        For i = 0 To Snapshot.Versions.Count - 1
            Dim Version = Snapshot.Versions(i)
            Dim ExistingList As List(Of ExistingRef) = Nothing
            If ExistingById.TryGetValue(Version.Id, ExistingList) AndAlso ExistingList.Count = 1 Then
                Dim Ref = ExistingList(0)
                If UsedExisting.Add(Ref.Key) AndAlso UsedLocalKeys.Add(Ref.Key) Then
                    Matches(i).LocalKey = Ref.Key
                    Matches(i).LocalPath = If(Ref.Entry("Path") Is Nothing, "", Ref.Entry("Path").ToString())
                    Matches(i).Existing = Ref.Entry
                    Dim InstalledListSameId As List(Of DstCloudRestoreInstalled) = Nothing
                    If InstalledById.TryGetValue(Version.Id, InstalledListSameId) AndAlso InstalledListSameId.Count = 1 Then
                        UsedInstalled.Add(InstalledListSameId(0).Key)
                        Matches(i).LocalPath = InstalledListSameId(0).Path
                    End If
                    Continue For
                End If
            End If
            Dim InstalledMatches As List(Of DstCloudRestoreInstalled) = Nothing
            If InstalledById.TryGetValue(Version.Id, InstalledMatches) AndAlso InstalledMatches.Count = 1 Then
                Dim Item = InstalledMatches(0)
                If UsedInstalled.Add(Item.Key) AndAlso UsedLocalKeys.Add(Item.Key) Then
                    Matches(i).LocalKey = Item.Key
                    Matches(i).LocalPath = Item.Path
                End If
            End If
        Next

        ' 第二遍才允许名称兜底：名称必须全局唯一，并且对应本地槽位尚未被预占或使用。
        For i = 0 To Snapshot.Versions.Count - 1
            If Matches(i).LocalKey <> "" Then Continue For
            Dim Version = Snapshot.Versions(i)
            Dim Name As String = If(Version.Name, "").Trim()
            Dim CloudNameUnique As Boolean = Name <> "" AndAlso
                CloudNameCounts.ContainsKey(Name) AndAlso CloudNameCounts(Name) = 1
            If CloudNameUnique Then
                Dim ExistingCandidates As List(Of ExistingRef) = Nothing
                If ExistingByName.TryGetValue(Name, ExistingCandidates) AndAlso ExistingCandidates.Count = 1 Then
                    Dim Ref = ExistingCandidates(0)
                    If Not UsedExisting.Contains(Ref.Key) AndAlso UsedLocalKeys.Add(Ref.Key) Then
                        Matches(i).LocalKey = Ref.Key
                        Matches(i).LocalPath = If(Ref.Entry("Path") Is Nothing, "", Ref.Entry("Path").ToString())
                        Matches(i).Existing = Ref.Entry
                        UsedExisting.Add(Ref.Key)
                        Continue For
                    End If
                End If
                Dim InstalledCandidates As List(Of DstCloudRestoreInstalled) = Nothing
                If InstalledByName.TryGetValue(Name, InstalledCandidates) AndAlso InstalledCandidates.Count = 1 Then
                    Dim Item = InstalledCandidates(0)
                    If Not UsedInstalled.Contains(Item.Key) AndAlso UsedLocalKeys.Add(Item.Key) Then
                        Matches(i).LocalKey = Item.Key
                        Matches(i).LocalPath = Item.Path
                        UsedInstalled.Add(Item.Key)
                        Continue For
                    End If
                End If
            End If

            ' 没有可信本地映射时保留云端原始稳定 ID 作为键，刷新/重启后不会重新生成不同 ID。
            Dim BaseKey As String = "cloud:" & Version.Id
            Dim Candidate As String = BaseKey
            Dim Suffix As Integer = 2
            While UsedLocalKeys.Contains(Candidate)
                Candidate = BaseKey & ":" & Suffix.ToString()
                Suffix += 1
            End While
            UsedLocalKeys.Add(Candidate)
            Matches(i).LocalKey = Candidate
            Matches(i).LocalPath = ""
        Next

        Dim NewVersions As New JObject()
        For i = 0 To Snapshot.Versions.Count - 1
            Dim Version = Snapshot.Versions(i)
            Dim Match = Matches(i)
            Dim ExistingEntry As JObject = Match.Existing
            Dim Entry As New JObject()

            Dim VersionName As String = If(Version.Name, "").Trim()
            If VersionName = "" AndAlso ExistingEntry IsNot Nothing AndAlso ExistingEntry("Name") IsNot Nothing Then
                VersionName = ExistingEntry("Name").ToString()
            End If
            If VersionName = "" AndAlso Match.LocalPath <> "" Then VersionName = Path.GetFileName(Match.LocalPath.TrimEnd("\"c, "/"c))
            If VersionName = "" Then VersionName = "未知版本"
            Entry("Name") = VersionName
            Entry("Path") = Match.LocalPath
            If ExistingEntry IsNot Nothing AndAlso ExistingEntry("Logo") IsNot Nothing Then
                Entry("Logo") = ExistingEntry("Logo").DeepClone()
            End If

            ' 云端只有累计值：保留本地可确认的每日明细，把与云端目标的差值单独记录，绝不伪造日期。
            Dim ConfirmedDays As New JObject()
            If ExistingEntry IsNot Nothing Then
                Dim OldDays As JObject = TryCast(ExistingEntry("Days"), JObject)
                If OldDays IsNot Nothing Then ConfirmedDays = CType(OldDays.DeepClone(), JObject)
            End If
            Entry("Days") = ConfirmedDays
            Dim Adjustment As Double = CDbl(Version.TotalSeconds) - SumDays(ConfirmedDays)
            If Math.Abs(Adjustment) > 0.000001 Then Entry("AdjustmentSeconds") = Adjustment
            Entry("LaunchCount") = Version.LaunchCount
            Entry("LastSeconds") = Version.LastSeconds
            Dim LastEnd As String = ""
            If ExistingEntry IsNot Nothing AndAlso ExistingEntry("LastEndTime") IsNot Nothing Then
                LastEnd = ExistingEntry("LastEndTime").ToString()
            ElseIf Version.LastLaunch <> Date.MinValue Then
                LastEnd = Version.LastLaunch.ToString("o", Globalization.CultureInfo.InvariantCulture)
            End If
            Entry("LastEndTime") = LastEnd
            Entry("IsGtnh") = Version.IsGtnh
            If Version.FirstLaunch <> Date.MinValue Then
                Entry("FirstLaunchTime") = Version.FirstLaunch.ToString("o", Globalization.CultureInfo.InvariantCulture)
            ElseIf ExistingEntry IsNot Nothing AndAlso ExistingEntry("FirstLaunchTime") IsNot Nothing Then
                Entry("FirstLaunchTime") = ExistingEntry("FirstLaunchTime").DeepClone()
            End If
            If Version.LastLaunch <> Date.MinValue Then
                Entry("LastLaunchTime") = Version.LastLaunch.ToString("o", Globalization.CultureInfo.InvariantCulture)
            ElseIf ExistingEntry IsNot Nothing AndAlso ExistingEntry("LastLaunchTime") IsNot Nothing Then
                Entry("LastLaunchTime") = ExistingEntry("LastLaunchTime").DeepClone()
            End If
            If ExistingEntry IsNot Nothing AndAlso ExistingEntry.Value(Of Boolean?)("LegacyMigrated") = True Then
                Entry("LegacyMigrated") = True
            End If
            NewVersions(Match.LocalKey) = Entry
        Next

        If NewVersions.Count <> Snapshot.Versions.Count Then
            Throw New InvalidDataException("云端版本映射后条数不一致，已中止恢复")
        End If
        Dim ActualTotal As Double = 0
        For Each Pair In NewVersions
            Dim Entry As JObject = CType(Pair.Value, JObject)
            ActualTotal += SumDays(TryCast(Entry("Days"), JObject)) +
                           ReadDouble(Entry("AdjustmentSeconds"))
        Next
        If CLng(Math.Round(ActualTotal, MidpointRounding.AwayFromZero)) <> Snapshot.TotalSeconds Then
            Throw New InvalidDataException("云端版本映射后总时长不一致，已中止恢复")
        End If
        Return NewVersions
    End Function

    Private Sub AddLookup(Of T)(Lookup As Dictionary(Of String, List(Of T)), Key As String, Value As T)
        Dim List As List(Of T) = Nothing
        If Not Lookup.TryGetValue(Key, List) Then
            List = New List(Of T)
            Lookup(Key) = List
        End If
        List.Add(Value)
    End Sub

    Private Function SumDays(Days As JObject) As Double
        If Days Is Nothing Then Return 0
        Dim Total As Double = 0
        For Each Pair In Days
            Total += ReadDouble(Pair.Value)
        Next
        Return Total
    End Function

    Private Function ReadDouble(Token As JToken) As Double
        If Token Is Nothing Then Return 0
        Try
            Return Token.Value(Of Double)()
        Catch
            Return 0
        End Try
    End Function

End Module
