Imports System.Text.RegularExpressions

''' <summary>
''' 一份可以直接编辑的 NBT 文档。
''' 玩家数据、level.dat 都通过它来读改，由文档负责安全的写回与备份。
''' </summary>
Public Class DstNbtDocument
    ''' <summary>文件路径。</summary>
    Public ReadOnly Property FilePath As String
    ''' <summary>根标签。修改后调用 Save 才会写盘。</summary>
    Public Root As NbtTag
    ''' <summary>最后一次读取或保存时的错误，空串表示正常。</summary>
    Public LastError As String = ""

    Public Sub New(TargetFile As String, RootTag As NbtTag)
        FilePath = TargetFile
        Root = RootTag
    End Sub

    ''' <summary>读取一个 NBT 文件；失败时返回 Nothing 并记录错误。</summary>
    Public Shared Function Open(TargetFile As String) As DstNbtDocument
        Try
            Dim Tag As NbtTag = DstNbt.ReadFile(TargetFile)
            Return New DstNbtDocument(TargetFile, Tag)
        Catch ex As Exception
            Logger.Warn(ex, "读取 NBT 失败：" & TargetFile)
            Return Nothing
        End Try
    End Function

    ''' <summary>
    ''' 安全写回：先写临时文件，重新读出来验证，再备份原文件、替换。
    ''' 任何一步失败都不会破坏原文件。
    ''' </summary>
    Public Function Save() As Boolean
        LastError = ""
        If Root Is Nothing Then
            LastError = "没有可写入的数据"
            Return False
        End If
        Dim Result As DstAtomicSaveResult = DstAtomicFile.SaveWithBackup(
            FilePath,
            FilePath & ".bak",
            Sub(TempPath As String) DstNbt.WriteFile(TempPath, Root, True),
            AddressOf ValidateSavedDocument)
        If Not Result.Success Then
            LastError = DescribeSaveFailure(Result)
            Logger.Error(New Exception(Result.ErrorMessage), "保存 NBT 失败：" & FilePath)
            Return False
        End If
        Return True
    End Function

    Private Shared Function ValidateSavedDocument(Target As String) As Boolean
        Dim Check As NbtTag = DstNbt.ReadFile(Target)
        Return Check IsNot Nothing AndAlso Check.TagType = DstNbt.TypeCompound AndAlso
               DstNbt.Children(Check).Count > 0
    End Function

    Private Shared Function DescribeSaveFailure(Result As DstAtomicSaveResult) As String
        Select Case Result.Stage
            Case DstAtomicSaveStage.Write
                Return "写入临时文件失败：" & Result.ErrorMessage
            Case DstAtomicSaveStage.Validate
                Return "回读校验失败：" & Result.ErrorMessage
            Case DstAtomicSaveStage.Backup
                Return "备份原文件失败：" & Result.ErrorMessage
            Case DstAtomicSaveStage.Replace
                Return "替换原文件失败：" & Result.ErrorMessage
            Case Else
                Return Result.ErrorMessage
        End Select
    End Function

    ''' <summary>按路径取标签。</summary>
    Public Function Find(Steps As List(Of NbtPathStep)) As NbtTag
        Return DstNbt.Resolve(Root, Steps)
    End Function

    ''' <summary>把整份文档导出为一段便于阅读的文本（等价于 SNBT 的简化版）。</summary>
    Public Function Dump(Optional MaxLines As Integer = 4000) As String
        Dim Lines As New List(Of String)
        DumpTag(Root, "", Lines, MaxLines)
        Return String.Join(Environment.NewLine, Lines)
    End Function

    Private Sub DumpTag(Tag As NbtTag, Indent As String, Lines As List(Of String), MaxLines As Integer)
        If Lines.Count >= MaxLines Then Return
        If Tag Is Nothing Then Return
        Select Case Tag.TagType
            Case DstNbt.TypeCompound
                Lines.Add(Indent & "{" & If(Tag.TagName = "", "", Tag.TagName & ": ") & "}")
                For Each Child In DstNbt.Children(Tag)
                    DumpTag(Child, Indent & "  ", Lines, MaxLines)
                Next
            Case DstNbt.TypeList
                Lines.Add(Indent & If(Tag.TagName = "", "", Tag.TagName & ": ") & "[列表 " & DstNbt.Children(Tag).Count & " 项]")
                For Each Child In DstNbt.Children(Tag)
                    DumpTag(Child, Indent & "  ", Lines, MaxLines)
                Next
            Case Else
                Lines.Add(Indent & If(Tag.TagName = "", "", Tag.TagName & ": ") & DstNbt.Describe(Tag))
        End Select
    End Sub

End Class

''' <summary>
''' level.dat 的安全保存。时间、天气、游戏规则等页面修改都走这里，
''' 并继续校验 Data.LevelName，避免写出结构异常的关卡文件。
''' </summary>
Public Module DstLevelDatFile

    Public Function Save(SaveDir As String, Root As NbtTag, ByRef ErrorMessage As String) As Boolean
        ErrorMessage = ""
        If String.IsNullOrWhiteSpace(SaveDir) Then
            ErrorMessage = "存档目录为空"
            Return False
        End If
        If Root Is Nothing Then
            ErrorMessage = "没有可写入的 level.dat 数据"
            Return False
        End If

        Dim LevelDat As String = IO.Path.Combine(SaveDir, "level.dat")
        Dim ExpectedName As String = ReadLevelName(Root)
        If ExpectedName Is Nothing Then
            ErrorMessage = "缺少 Data.LevelName"
            Return False
        End If

        Dim Result As DstAtomicSaveResult = DstAtomicFile.SaveWithBackup(
            LevelDat,
            LevelDat & ".bak",
            Sub(TempPath As String) DstNbt.WriteFile(TempPath, Root, True),
            Function(TempPath As String) As Boolean
                Dim Check As NbtTag = DstNbt.ReadFile(TempPath)
                Dim NewName As String = ReadLevelName(Check)
                Return NewName IsNot Nothing AndAlso NewName = ExpectedName
            End Function,
            Function(TempPath As String) As Boolean
                Dim Check As NbtTag = DstNbt.ReadFile(TempPath)
                Return Check IsNot Nothing AndAlso ReadLevelName(Check) IsNot Nothing
            End Function)

        If Not Result.Success Then
            ErrorMessage = Result.ErrorMessage
            Return False
        End If
        Return True
    End Function

    Private Function ReadLevelName(Tag As NbtTag) As String
        If Tag Is Nothing Then Return Nothing
        Dim NameTag As NbtTag = DstNbt.GetByPath(Tag, "Data.LevelName")
        If NameTag Is Nothing OrElse NameTag.TagType <> DstNbt.TypeString Then Return Nothing
        Return TryCast(NameTag.TagValue, String)
    End Function

End Module

''' <summary>物品 ID 的输入校验；支持现代命名空间 ID 与 1.7.10 的 #数值 ID。</summary>
Public Module DstItemValidate

    ''' <summary>合法的物品 ID：小写字母、数字、下划线、点、横线，可带命名空间。</summary>
    Public Function IsValidId(Id As String) As Boolean
        If String.IsNullOrWhiteSpace(Id) Then Return False
        Dim Text As String = Id.Trim().ToLower()
        If Text.StartsWith("#") Then
            Dim NumericId As Integer
            Return Integer.TryParse(Text.Substring(1), NumericId) AndAlso NumericId >= 0 AndAlso NumericId <= UShort.MaxValue
        End If
        If Not Text.Contains(":") Then Text = "minecraft:" & Text
        Return Regex.IsMatch(Text, "^[a-z0-9_.-]+:[a-z0-9_./-]+$")
    End Function

    ''' <summary>补全命名空间。</summary>
    Public Function NormalizeId(Id As String) As String
        Dim Text As String = If(Id, "").Trim().ToLower()
        If Text = "" Then Return ""
        If Text.StartsWith("#") Then
            Dim NumericId As Integer
            If Integer.TryParse(Text.Substring(1), NumericId) Then Return "#" & NumericId
        End If
        If Not Text.Contains(":") Then Text = "minecraft:" & Text
        Return Text
    End Function

End Module
