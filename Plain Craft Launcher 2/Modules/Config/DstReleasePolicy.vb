Imports System.Text.RegularExpressions
Imports Newtonsoft.Json.Linq

''' <summary>一条 GitHub Release 信息。</summary>
Public Class ReleaseInfo
    Public Property Version As String = ""
    Public Property Notes As String = ""
    Public Property AssetUrl As String = ""
    Public Property AssetName As String = ""
    ''' <summary>Release 里声明的 SHA-256（小写十六进制）；空串表示未提供或格式非法。</summary>
    Public Property AssetSha256 As String = ""
    Public Property Err As String = ""
    ''' <summary>只拿到了版本号，附件列表取不到（多半是 API 限流）。</summary>
    Public Property VersionOnly As Boolean = False
    Public ReadOnly Property Ok As Boolean
        Get
            Return Err = "" AndAlso Version <> ""
        End Get
    End Property
    Public ReadOnly Property CanDownload As Boolean
        Get
            Return Ok AndAlso AssetUrl <> ""
        End Get
    End Property
End Class

Public Enum DstReleaseTagKind
    Unknown = 0
    Formal = 1
    Preview = 2
End Enum

Public Class DstReleaseTagInfo
    Public Property Valid As Boolean
    Public Property Kind As DstReleaseTagKind = DstReleaseTagKind.Unknown
    Public Property CoreVersion As String = ""
    Public Property ErrorMessage As String = ""
End Class

''' <summary>
''' 发布标签与更新决策的纯逻辑。工作流和客户端共用同一套规则口径：
''' 正式标签 x.y.z / vx.y.z；预览标签 x.y.z-(preview|rc)[.]N；其它标签一律拒绝发布。
''' </summary>
Public Module DstReleasePolicy

    Public Function ParseTag(Tag As String, Optional SourceVersion As String = Nothing) As DstReleaseTagInfo
        Dim Result As New DstReleaseTagInfo
        Dim Value As String = If(Tag, "").Trim()
        If Value = "" Then
            Result.ErrorMessage = "发布标签为空"
            Return Result
        End If
        Dim M As Match = Regex.Match(Value, "^v?([0-9]+\.[0-9]+\.[0-9]+)$", RegexOptions.CultureInvariant)
        If M.Success Then
            Result.Kind = DstReleaseTagKind.Formal
            Result.CoreVersion = M.Groups(1).Value
        Else
            M = Regex.Match(Value, "^v?([0-9]+\.[0-9]+\.[0-9]+)-(?:preview|rc)\.?[0-9]+$", RegexOptions.CultureInvariant)
            If Not M.Success Then
                Result.ErrorMessage = $"未知发布标签：{Value}。正式标签只允许 x.y.z / vx.y.z，预览标签只允许 x.y.z-(preview|rc)[.]N"
                Return Result
            End If
            Result.Kind = DstReleaseTagKind.Preview
            Result.CoreVersion = M.Groups(1).Value
        End If
        If SourceVersion IsNot Nothing AndAlso Not String.Equals(Result.CoreVersion, SourceVersion.Trim(), StringComparison.Ordinal) Then
            Result.ErrorMessage = $"发布标签版本 {Value} 与源码 VersionBaseName {SourceVersion} 不一致，拒绝发布"
            Result.Kind = DstReleaseTagKind.Unknown
            Return Result
        End If
        Result.Valid = True
        Return Result
    End Function

    Public Function IsValidSha256(Text As String) As Boolean
        Return Not String.IsNullOrEmpty(Text) AndAlso
               Regex.IsMatch(Text, "^[0-9A-Fa-f]{64}$", RegexOptions.CultureInvariant)
    End Function

    ''' <summary>解析本地或模拟的 GitHub Release 响应，不访问网络。</summary>
    Public Function ParseReleaseJson(Json As String, Optional AssetSuffix As String = ".exe",
                                     Optional AssetFilter As Func(Of String, Boolean) = Nothing,
                                     Optional SkipPrerelease As Boolean = False) As ReleaseInfo
        Dim Result As New ReleaseInfo
        If String.IsNullOrWhiteSpace(Json) Then
            Result.Err = "服务器返回为空"
            Return Result
        End If
        Try
            Dim Target As JObject = Nothing
            If SkipPrerelease Then
                Target = TryCast(JToken.Parse(Json), JObject)
                If Target Is Nothing OrElse Target("tag_name") Is Nothing Then
                    Result.Err = "没有获取到最新的正式 Release"
                    Return Result
                End If
                Dim DraftToken As JToken = Target("draft")
                Dim PreToken As JToken = Target("prerelease")
                If (DraftToken IsNot Nothing AndAlso DraftToken.Type = JTokenType.Boolean AndAlso DraftToken.Value(Of Boolean)()) OrElse
                   (PreToken IsNot Nothing AndAlso PreToken.Type = JTokenType.Boolean AndAlso PreToken.Value(Of Boolean)()) Then
                    Result.Err = "稳定通道返回了草稿或预览 Release，已拒绝"
                    Return Result
                End If
            Else
                Dim Arr = TryCast(JToken.Parse(Json), JArray)
                If Arr Is Nothing Then
                    Result.Err = "Release 列表格式异常"
                    Return Result
                End If
                If Arr.Count = 0 Then
                    Result.Err = "仓库里还没有发布过 Release"
                    Return Result
                End If
                For Each Candidate As JToken In Arr
                    Dim Item As JObject = TryCast(Candidate, JObject)
                    If Item Is Nothing Then Continue For
                    Dim Draft = Item("draft")
                    If Draft IsNot Nothing AndAlso Draft.Type = JTokenType.Boolean AndAlso Draft.Value(Of Boolean)() Then Continue For
                    Target = Item
                    Exit For
                Next
                If Target Is Nothing Then
                    Result.Err = "仓库里还没有可用的 Release"
                    Return Result
                End If
            End If

            Result.Version = If(Target("tag_name"), "").ToString().Trim().TrimStart("v"c, "V"c)
            Result.Notes = If(Target("body"), "").ToString()
            Dim Assets As JArray = TryCast(Target("assets"), JArray)
            If Assets IsNot Nothing Then
                For Each Item As JToken In Assets
                    Dim Name As String = If(Item("name"), "").ToString()
                    If (String.IsNullOrEmpty(AssetSuffix) OrElse Name.EndsWith(AssetSuffix, StringComparison.OrdinalIgnoreCase)) AndAlso
                       (AssetFilter Is Nothing OrElse AssetFilter(Name)) Then
                        Result.AssetName = Name
                        Result.AssetUrl = If(Item("browser_download_url"), "").ToString()
                        Dim Digest As String = If(Item("digest"), "").ToString().Trim()
                        If Digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) Then
                            Dim Hash As String = Digest.Substring(7).Trim()
                            If IsValidSha256(Hash) Then Result.AssetSha256 = Hash.ToLowerInvariant()
                        End If
                        Exit For
                    End If
                Next
            End If
            If Result.Version = "" Then Result.Err = "Release 里没有版本号"
        Catch ex As Exception
            Result.Err = "Release 响应解析失败：" & ex.Message
        End Try
        Return Result
    End Function

    ''' <summary>客户端下载前核对：版本未漂移、确实比当前新、附件摘要存在且格式正确。</summary>
    Public Function ValidateDownloadDecision(RequestedVersion As String, ActualVersion As String,
                                             CurrentVersion As String, Sha256 As String) As String
        If Not String.IsNullOrWhiteSpace(RequestedVersion) AndAlso
           Not String.Equals(ActualVersion.Trim().TrimStart("v"c, "V"c),
                             RequestedVersion.Trim().TrimStart("v"c, "V"c),
                             StringComparison.OrdinalIgnoreCase) Then
            Return $"更新版本已从 {RequestedVersion} 变为 {ActualVersion}，请重新检查更新后再确认"
        End If
        If CompareVersions(ActualVersion, CurrentVersion) <= 0 Then
            Return $"版本 {ActualVersion} 并不高于当前版本 {CurrentVersion}"
        End If
        If Not IsValidSha256(Sha256) Then
            Return "该 Release 没有提供有效的 SHA-256 摘要，已拒绝自动安装"
        End If
        Return ""
    End Function

    ''' <summary>
    ''' 比较两个发布版本：先按核心数字段比较；同核心时正式版高于预发布版，
    ''' 预发布版按标识符及序号递增比较。
    ''' </summary>
    Public Function CompareVersions(Left As String, Right As String) As Integer
        Dim A As String = NormalizeVersion(Left)
        Dim B As String = NormalizeVersion(Right)
        Dim Pa As Integer() = ParseVersionCore(A)
        Dim Pb As Integer() = ParseVersionCore(B)
        If Pa Is Nothing OrElse Pb Is Nothing Then Return Math.Sign(String.CompareOrdinal(A, B))
        For i = 0 To Math.Max(Pa.Length, Pb.Length) - 1
            Dim X As Integer = If(i < Pa.Length, Pa(i), 0)
            Dim Y As Integer = If(i < Pb.Length, Pb(i), 0)
            If X <> Y Then Return If(X > Y, 1, -1)
        Next
        Dim PreA As String = VersionPrerelease(A)
        Dim PreB As String = VersionPrerelease(B)
        If PreA = "" AndAlso PreB = "" Then Return 0
        If PreA = "" Then Return 1
        If PreB = "" Then Return -1
        Dim PartsA As String() = PreA.Split("."c)
        Dim PartsB As String() = PreB.Split("."c)
        For i = 0 To Math.Max(PartsA.Length, PartsB.Length) - 1
            If i >= PartsA.Length Then Return -1
            If i >= PartsB.Length Then Return 1
            Dim Cmp As Integer = ComparePrereleasePart(PartsA(i), PartsB(i))
            If Cmp <> 0 Then Return Cmp
        Next
        Return 0
    End Function

    Private Function NormalizeVersion(Value As String) As String
        Dim Text As String = If(Value, "").Trim().TrimStart("v"c, "V"c)
        Dim Plus As Integer = Text.IndexOf("+"c)
        If Plus >= 0 Then Text = Text.Substring(0, Plus)
        Return Text
    End Function

    Private Function ParseVersionCore(Value As String) As Integer()
        Dim Text As String = Value
        Dim Dash As Integer = Text.IndexOf("-"c)
        If Dash >= 0 Then Text = Text.Substring(0, Dash)
        Dim Parts As String() = Text.Split("."c)
        If Parts.Length = 0 Then Return Nothing
        Dim Result(Parts.Length - 1) As Integer
        For i = 0 To Parts.Length - 1
            If Not Integer.TryParse(Parts(i), Result(i)) OrElse Result(i) < 0 Then Return Nothing
        Next
        Return Result
    End Function

    Private Function VersionPrerelease(Value As String) As String
        Dim Dash As Integer = Value.IndexOf("-"c)
        If Dash < 0 Then Return ""
        ' 兼容 rc1 / preview2 这类紧凑写法，让比较时能按数字顺序处理。
        Return Regex.Replace(Value.Substring(Dash + 1), "^(preview|rc)([0-9]+)$", "$1.$2",
                             RegexOptions.IgnoreCase Or RegexOptions.CultureInvariant)
    End Function

    Private Function ComparePrereleasePart(A As String, B As String) As Integer
        Dim NA As Long, NB As Long
        Dim AIsNumber As Boolean = Long.TryParse(A, Globalization.NumberStyles.None, Globalization.CultureInfo.InvariantCulture, NA)
        Dim BIsNumber As Boolean = Long.TryParse(B, Globalization.NumberStyles.None, Globalization.CultureInfo.InvariantCulture, NB)
        If AIsNumber AndAlso BIsNumber Then Return NA.CompareTo(NB)
        If AIsNumber Then Return -1
        If BIsNumber Then Return 1
        Dim Cmp As Integer = String.Compare(A, B, StringComparison.OrdinalIgnoreCase)
        If Cmp <> 0 Then Return Math.Sign(Cmp)
        Return 0
    End Function

End Module
