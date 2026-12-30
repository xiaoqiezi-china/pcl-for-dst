Imports System.Globalization
Imports System.Text

''' <summary>
''' 百宝箱下载器的任务配置辅助：文件名提取、请求头与数值校验。
''' 这里只放不依赖界面和运行环境的纯逻辑，方便单独回归测试。
''' </summary>
Public Module DstDownloadTask

    Public Const MaxThreadCount As Integer = 256
    Public Const MaxSpeedKb As Long = 10 * 1024 * 1024 '10 TB/s，仅作为输入上限防止溢出

    ''' <summary>
    ''' 是否为 GitHub 下载地址（含 githubusercontent 与把 GitHub 完整地址拼在后面的加速镜像）。
    ''' 这类地址允许立即启用分片线程，不再等待全局低速阈值。
    ''' </summary>
    Public Function IsGitHubDownloadUrl(Url As String) As Boolean
        If String.IsNullOrWhiteSpace(Url) Then Return False
        Dim Value As String = Url.Trim()
        Return Value.IndexOf("github.com", StringComparison.OrdinalIgnoreCase) >= 0 OrElse
               Value.IndexOf("githubusercontent.com", StringComparison.OrdinalIgnoreCase) >= 0
    End Function

    Private ReadOnly ProtectedHeaders As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase) From {
        "Range", "If-Range", "Content-Range", "Host", "Content-Length",
        "Transfer-Encoding", "Accept-Encoding", "Connection"
    }
    Private ReadOnly InvalidHeaderNameChars As String = "()<>@,;:\""/[]?={} " & vbTab
    Private ReadOnly ReservedDeviceNames As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase) From {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    }

    ''' <summary>
    ''' 从下载地址里猜一个文件名：取最后一段路径并去掉查询串与锚点。
    ''' </summary>
    Public Function GuessFileName(Url As String) As String
        Try
            Dim PathOnly As String = If(Url, "").Split("?"c)(0).Split("#"c)(0).TrimEnd("/"c)
            Dim Name As String = PathOnly.Substring(PathOnly.LastIndexOf("/"c) + 1)
            Name = Uri.UnescapeDataString(Name)
            Name = SanitizeFileName(Name)
            If Name = "" OrElse Name = "." OrElse Name = ".." Then Return "download.bin"
            If Not Name.Contains(".") Then Name &= ".bin"
            Return Name
        Catch
            Return "download.bin"
        End Try
    End Function

    ''' <summary>把任意文本清理成 Windows 可用的文件名片段。</summary>
    Public Function SanitizeFileName(Value As String) As String
        If String.IsNullOrEmpty(Value) Then Return ""
        Dim InvalidChars As Char() = IO.Path.GetInvalidFileNameChars()
        Dim Builder As New StringBuilder(Value.Length)
        For Each Ch As Char In Value
            If Ch < " "c OrElse Array.IndexOf(InvalidChars, Ch) >= 0 Then
                Builder.Append("_"c)
            Else
                Builder.Append(Ch)
            End If
        Next
        Return Builder.ToString().Trim().TrimEnd("."c)
    End Function

    ''' <summary>校验用户填写的文件名；返回空串表示通过，否则返回可直接显示的原因。</summary>
    Public Function ValidateFileName(FileName As String) As String
        Dim Name As String = If(FileName, "").Trim()
        If Name = "" Then Return "请输入文件名。"
        If Name = "." OrElse Name = ".." Then Return "文件名不能是 . 或 ..。"
        If Name.IndexOfAny(IO.Path.GetInvalidFileNameChars()) >= 0 Then
            Return "文件名不能包含 \ / : * ? "" < > | 等字符。"
        End If
        If Name.EndsWith(" "c) OrElse Name.EndsWith("."c) Then
            Return "文件名不能以空格或句点结尾。"
        End If
        Dim BaseName As String = IO.Path.GetFileNameWithoutExtension(Name).Trim()
        If ReservedDeviceNames.Contains(BaseName) Then
            Return $"「{BaseName}」是 Windows 保留名称，请换一个文件名。"
        End If
        Return ""
    End Function

    ''' <summary>同名文件不覆盖：优先使用原名，其次依次尝试「名称 (1).扩展名」。</summary>
    Public Function GetAvailableFileName(Folder As String, FileName As String) As String
        Dim Name As String = FileName
        Dim Target As String = IO.Path.Combine(Folder, Name)
        If Not IO.File.Exists(Target) AndAlso Not IO.Directory.Exists(Target) Then Return Name
        Dim BaseName As String = IO.Path.GetFileNameWithoutExtension(Name)
        Dim Extension As String = IO.Path.GetExtension(Name)
        For Index As Integer = 1 To 9999
            Name = $"{BaseName} ({Index}){Extension}"
            Target = IO.Path.Combine(Folder, Name)
            If Not IO.File.Exists(Target) AndAlso Not IO.Directory.Exists(Target) Then Return Name
        Next
        Return $"{BaseName} ({Date.Now:yyyyMMddHHmmssfff}){Extension}"
    End Function

    ''' <summary>
    ''' 解析高级设置中的请求头。每行一个，格式为「名称: 值」，空行与 # 开头的行会忽略。
    ''' </summary>
    Public Function ParseHeaders(Text As String, ByRef Headers As Dictionary(Of String, String), ByRef ErrorText As String) As Boolean
        Headers = New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)
        ErrorText = ""
        If String.IsNullOrWhiteSpace(Text) Then Return True
        Dim Lines As String() = Text.Replace(vbCrLf, vbLf).Replace(vbCr, vbLf).Split(New Char() {ControlChars.Lf}, StringSplitOptions.None)
        For Index As Integer = 0 To Lines.Length - 1
            Dim Line As String = Lines(Index).Trim()
            If Line = "" OrElse Line.StartsWith("#", StringComparison.Ordinal) Then Continue For
            Dim ColonIndex As Integer = Line.IndexOf(":"c)
            If ColonIndex <= 0 Then
                ErrorText = $"请求头第 {Index + 1} 行缺少冒号，应写成「名称: 值」。"
                Return False
            End If
            Dim Name As String = Line.Substring(0, ColonIndex).Trim()
            Dim Value As String = Line.Substring(ColonIndex + 1).Trim()
            If Not IsValidHeaderName(Name) Then
                ErrorText = $"请求头第 {Index + 1} 行的名称「{Name}」不合法。"
                Return False
            End If
            If ProtectedHeaders.Contains(Name) Then
                ErrorText = $"请求头 {Name} 由下载引擎管理，不能手动设置。"
                Return False
            End If
            Headers(Name) = Value
        Next
        Return True
    End Function

    Private Function IsValidHeaderName(Name As String) As Boolean
        If String.IsNullOrEmpty(Name) Then Return False
        For Each Ch As Char In Name
            If AscW(Ch) <= 32 OrElse AscW(Ch) >= 127 OrElse InvalidHeaderNameChars.IndexOf(Ch) >= 0 Then Return False
        Next
        Return True
    End Function

    ''' <summary>解析限速，输入单位为 KB/s，转换为 Byte/s；留空表示跟随全局设置。</summary>
    Public Function ParseSpeedLimitKb(Text As String, ByRef BytesPerSecond As Long, ByRef ErrorText As String) As Boolean
        BytesPerSecond = 0
        ErrorText = ""
        Dim Raw As String = If(Text, "").Trim()
        If Raw = "" Then Return True
        Raw = Raw.Replace("，", "").Replace(",", ".")
        Dim Value As Decimal
        If Not Decimal.TryParse(Raw, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, Value) Then
            ErrorText = "限速请输入数字，单位为 KB/s；留空表示跟随全局设置。"
            Return False
        End If
        If Value <= 0 Then
            ErrorText = "限速必须大于 0；不需要限速时请留空。"
            Return False
        End If
        If Value > MaxSpeedKb Then
            ErrorText = "限速数值过大，请填写更小的 KB/s 数值。"
            Return False
        End If
        Dim Converted As Decimal = Decimal.Round(Value * 1024D, 0, MidpointRounding.AwayFromZero)
        If Converted < 1024D Then
            ErrorText = "限速过小，至少需要 1 KB/s。"
            Return False
        End If
        BytesPerSecond = CLng(Converted)
        Return True
    End Function

    ''' <summary>解析下载线程数；留空返回 0，由下载引擎沿用全局设置。</summary>
    Public Function ParseThreadCount(Text As String, ByRef ThreadCount As Integer, ByRef ErrorText As String) As Boolean
        ThreadCount = 0
        ErrorText = ""
        Dim Raw As String = If(Text, "").Trim()
        If Raw = "" Then Return True
        Dim Value As Integer
        If Not Integer.TryParse(Raw, NumberStyles.Integer, CultureInfo.InvariantCulture, Value) OrElse
           Value < 1 OrElse Value > MaxThreadCount Then
            ErrorText = $"下载线程数应为 1 到 {MaxThreadCount} 之间的整数。"
            Return False
        End If
        ThreadCount = Value
        Return True
    End Function

End Module
