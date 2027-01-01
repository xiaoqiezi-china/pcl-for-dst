Imports System.Text

''' <summary>
''' 保留注释、未知键、分区顺序和换行风格的 INI 文本编辑工具。
''' 只处理文本，不碰文件系统，便于配置模块与回归测试共用。
''' </summary>
Public Module DstIniText

    ''' <summary>读取指定分区下某个键的第一个值。</summary>
    Public Function ParseValue(Text As String, Section As String, Key As String) As String
        If String.IsNullOrEmpty(Text) Then Return ""
        Dim InSection As Boolean = False
        For Each RawLine In Text.Replace(vbCrLf, vbLf).Replace(vbCr, vbLf).Split(CChar(vbLf))
            Dim Line As String = RawLine.Trim()
            If Line.Length = 0 OrElse Line.StartsWith(";", StringComparison.Ordinal) OrElse
               Line.StartsWith("#", StringComparison.Ordinal) Then Continue For
            If Line.StartsWith("[", StringComparison.Ordinal) Then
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

    ''' <summary>
    ''' 设置指定分区中的键值。已有键原地修改；缺少键时插入该分区末尾、下一个分区标题之前；
    ''' 分区不存在时才在文件末尾新建分区。其它分区、注释与未知键保持原样。
    ''' </summary>
    Public Function SetValue(Text As String, Section As String, Key As String,
                             Value As String, Optional OnlyIfKeyExists As Boolean = False) As String
        Dim Source As String = If(Text, "")
        Dim NewLineToken As String = If(Source.Contains(vbCrLf), vbCrLf,
                                      If(Source.Contains(vbCr), vbCr, vbLf))
        Dim HadTrailingNewLine As Boolean = Source.EndsWith(vbLf, StringComparison.Ordinal) OrElse
                                            Source.EndsWith(vbCr, StringComparison.Ordinal)
        Dim Normalized As String = Source.Replace(vbCrLf, vbLf).Replace(vbCr, vbLf)
        If HadTrailingNewLine Then Normalized = Normalized.Substring(0, Normalized.Length - 1)
        Dim Lines As New List(Of String)()
        If Normalized.Length > 0 Then Lines.AddRange(Normalized.Split(CChar(vbLf)))

        Dim SectionStart As Integer = -1
        Dim SectionEnd As Integer = Lines.Count
        For i = 0 To Lines.Count - 1
            Dim Trimmed As String = Lines(i).Trim()
            If Not IsSectionHeader(Trimmed) Then Continue For
            If SectionStart >= 0 Then
                SectionEnd = i
                Exit For
            End If
            If Trimmed.Equals($"[{Section}]", StringComparison.OrdinalIgnoreCase) Then SectionStart = i
        Next

        Dim Sanitized As String = Sanitize(Value)
        If SectionStart >= 0 Then
            For i = SectionStart + 1 To SectionEnd - 1
                Dim Trimmed As String = Lines(i).Trim()
                If Trimmed.Length = 0 OrElse Trimmed.StartsWith(";", StringComparison.Ordinal) OrElse
                   Trimmed.StartsWith("#", StringComparison.Ordinal) Then Continue For
                Dim Pos As Integer = Trimmed.IndexOf("="c)
                If Pos > 0 AndAlso Trimmed.Substring(0, Pos).Trim().Equals(Key, StringComparison.OrdinalIgnoreCase) Then
                    ' 保留原有键名大小写与缩进，只替换等号后的值。
                    Dim OriginalPos As Integer = Lines(i).IndexOf("="c)
                    Lines(i) = Lines(i).Substring(0, OriginalPos + 1) & Sanitized
                    Return JoinLines(Lines, NewLineToken, HadTrailingNewLine)
                End If
            Next
            If OnlyIfKeyExists Then Return Source

            ' 插在分区内最后一个有效行之后，避免落到留给下一个分区的注释或空行后面。
            Dim InsertAt As Integer = SectionEnd
            Do While InsertAt - 1 > SectionStart
                Dim Previous As String = Lines(InsertAt - 1).Trim()
                If Previous.Length = 0 OrElse Previous.StartsWith(";", StringComparison.Ordinal) OrElse
                   Previous.StartsWith("#", StringComparison.Ordinal) Then
                    InsertAt -= 1
                Else
                    Exit Do
                End If
            Loop
            Lines.Insert(InsertAt, Key & "=" & Sanitized)
            Return JoinLines(Lines, NewLineToken, HadTrailingNewLine)
        End If

        If OnlyIfKeyExists Then Return Source
        If Lines.Count > 0 AndAlso Lines(Lines.Count - 1).Trim().Length > 0 Then Lines.Add("")
        Lines.Add("[" & Section & "]")
        Lines.Add(Key & "=" & Sanitized)
        Return JoinLines(Lines, NewLineToken, HadTrailingNewLine)
    End Function

    ''' <summary>移除指定分区内某个键的所有匹配行，保留注释、未知键和其他分区。</summary>
    Public Function RemoveValue(Text As String, Section As String, Key As String) As String
        Dim Source As String = If(Text, "")
        If Source.Length = 0 Then Return Source
        Dim NewLineToken As String = If(Source.Contains(vbCrLf), vbCrLf,
                                      If(Source.Contains(vbCr), vbCr, vbLf))
        Dim HadTrailingNewLine As Boolean = Source.EndsWith(vbLf, StringComparison.Ordinal) OrElse
                                            Source.EndsWith(vbCr, StringComparison.Ordinal)
        Dim Normalized As String = Source.Replace(vbCrLf, vbLf).Replace(vbCr, vbLf)
        If HadTrailingNewLine Then Normalized = Normalized.Substring(0, Normalized.Length - 1)
        Dim Lines As New List(Of String)()
        If Normalized.Length > 0 Then Lines.AddRange(Normalized.Split(CChar(vbLf)))

        Dim RemoveIndexes As New List(Of Integer)
        Dim InSection As Boolean = False
        Dim Removed As Boolean = False
        For i = 0 To Lines.Count - 1
            Dim Trimmed As String = Lines(i).Trim()
            If IsSectionHeader(Trimmed) Then
                InSection = Trimmed.Equals($"[{Section}]", StringComparison.OrdinalIgnoreCase)
                Continue For
            End If
            If Not InSection Then Continue For
            If Trimmed.Length = 0 OrElse Trimmed.StartsWith(";", StringComparison.Ordinal) OrElse
               Trimmed.StartsWith("#", StringComparison.Ordinal) Then Continue For
            Dim Pos As Integer = Trimmed.IndexOf("="c)
            If Pos > 0 AndAlso Trimmed.Substring(0, Pos).Trim().Equals(Key, StringComparison.OrdinalIgnoreCase) Then
                RemoveIndexes.Add(i)
            End If
        Next
        For i = RemoveIndexes.Count - 1 To 0 Step -1
            Lines.RemoveAt(RemoveIndexes(i))
            Removed = True
        Next
        If Not Removed Then Return Source
        Return JoinLines(Lines, NewLineToken, HadTrailingNewLine)
    End Function

    ''' <summary>
    ''' 编辑无分区的 Key:Value 配置文本，保留注释、未知键、顺序与换行风格。
    ''' Value 为 Nothing 时删除所有同名键。
    ''' </summary>
    Public Function SetFlatValue(Text As String, Key As String, Value As String,
                                 Optional OnlyIfKeyExists As Boolean = False) As String
        Return SetFlatValues(Text, New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase) From {{Key, Value}}, OnlyIfKeyExists)
    End Function

    ''' <summary>单次扫描更新一组键；保留原有大小写、注释和重复键处理方式。</summary>
    Friend Function SetFlatValues(Text As String, Changes As Dictionary(Of String, String),
                                  Optional OnlyIfKeyExists As Boolean = False) As String
        Dim Source As String = If(Text, "")
        Dim NewLineToken As String = If(Source.Contains(vbCrLf), vbCrLf,
                                      If(Source.Contains(vbCr), vbCr, vbCrLf))
        Dim HadTrailingNewLine As Boolean = Source.EndsWith(vbLf, StringComparison.Ordinal) OrElse
                                            Source.EndsWith(vbCr, StringComparison.Ordinal)
        Dim Normalized As String = Source.Replace(vbCrLf, vbLf).Replace(vbCr, vbLf)
        If HadTrailingNewLine Then Normalized = Normalized.Substring(0, Normalized.Length - 1)
        Dim Lines As New List(Of String)()
        If Normalized.Length > 0 Then Lines.AddRange(Normalized.Split(CChar(vbLf)))

        Dim Found As New HashSet(Of String)(Changes.Comparer)
        For i = 0 To Lines.Count - 1
            Dim Trimmed As String = Lines(i).Trim()
            If Trimmed.Length = 0 OrElse Trimmed.StartsWith(";", StringComparison.Ordinal) OrElse
               Trimmed.StartsWith("#", StringComparison.Ordinal) Then Continue For
            Dim Pos As Integer = Trimmed.IndexOf(":"c)
            If Pos <= 0 Then Continue For
            Dim Key As String = Trimmed.Substring(0, Pos).Trim()
            Dim Value As String = Nothing
            If Not Changes.TryGetValue(Key, Value) Then Continue For
            Found.Add(Key)
            If Value Is Nothing Then
                Lines(i) = Nothing
            Else
                Dim OriginalPos As Integer = Lines(i).IndexOf(":"c)
                Lines(i) = Lines(i).Substring(0, OriginalPos + 1) & Sanitize(Value)
            End If
        Next
        Lines.RemoveAll(Function(Line) Line Is Nothing)

        If Not OnlyIfKeyExists Then
            For Each Pair In Changes
                If Pair.Value IsNot Nothing AndAlso Found.Add(Pair.Key) Then Lines.Add(Pair.Key & ":" & Sanitize(Pair.Value))
            Next
        End If
        If Found.Count = 0 Then Return Source
        Return JoinLines(Lines, NewLineToken, HadTrailingNewLine)
    End Function

    Private Function IsSectionHeader(TrimmedLine As String) As Boolean
        Return TrimmedLine.StartsWith("[", StringComparison.Ordinal) AndAlso
               TrimmedLine.EndsWith("]", StringComparison.Ordinal)
    End Function

    Private Function JoinLines(Lines As List(Of String), NewLineToken As String,
                               HadTrailingNewLine As Boolean) As String
        Dim Result As String = String.Join(NewLineToken, Lines)
        If HadTrailingNewLine Then Result &= NewLineToken
        Return Result
    End Function

    Private Function Sanitize(Value As String) As String
        If String.IsNullOrEmpty(Value) Then Return ""
        Dim Builder As New StringBuilder(Value.Length)
        For Each Ch As Char In Value
            If Not Char.IsControl(Ch) Then Builder.Append(Ch)
        Next
        Return Builder.ToString().Trim()
    End Function

End Module
