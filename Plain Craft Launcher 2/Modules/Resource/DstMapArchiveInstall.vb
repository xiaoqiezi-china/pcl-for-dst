Imports System.IO
Imports System.IO.Compression
Imports System.Text
Imports System.Threading

''' <summary>地图压缩包安全安装的结果。</summary>
Public Class DstMapArchiveInstallResult
    Public ReadOnly Property Success As Boolean
    Public ReadOnly Property ErrorMessage As String
    Public ReadOnly Property InstalledDirectory As String
    Public ReadOnly Property WorldName As String

    Public Sub New(SuccessValue As Boolean, Message As String,
                   InstalledDir As String, Name As String)
        Success = SuccessValue
        ErrorMessage = If(Message, "")
        InstalledDirectory = If(InstalledDir, "")
        WorldName = If(Name, "")
    End Sub
End Class

''' <summary>
''' 把地图压缩包先解压到 saves 下的唯一暂存目录，定位并验证真正的世界根目录后，
''' 再移动到不冲突的新目录。过程中绝不直接向 saves 根目录解压，因此同名世界不会
''' 与已有存档合并，失败或取消时也不会留下看起来像可玩世界的半成品。
''' </summary>
Public Module DstMapArchiveInstall

    Private Const StagingPrefix As String = ".dst-map-install-"
    Private Const BufferSize As Integer = 81920

    Public Function Install(ArchivePath As String, SavesDir As String,
                            Optional CancellationToken As CancellationToken = Nothing) As DstMapArchiveInstallResult
        If String.IsNullOrWhiteSpace(ArchivePath) OrElse Not File.Exists(ArchivePath) Then
            Return Fail("找不到地图压缩包")
        End If
        If String.IsNullOrWhiteSpace(SavesDir) Then
            Return Fail("存档目录为空")
        End If

        Dim FullSaves As String = Path.GetFullPath(SavesDir)
        Directory.CreateDirectory(FullSaves)
        Dim StagingRoot As String = Path.Combine(FullSaves,
            StagingPrefix & Guid.NewGuid().ToString("N"))
        Dim ExtractRoot As String = Path.Combine(StagingRoot, "extract")

        Try
            Directory.CreateDirectory(ExtractRoot)
            ExtractArchiveSafely(ArchivePath, ExtractRoot, CancellationToken)
            CancellationToken.ThrowIfCancellationRequested()

            Dim CandidateRoots As New List(Of String)
            Dim CandidateNames As New List(Of String)
            Dim FoundFiles As String() = Directory.GetFiles(ExtractRoot, "level.dat", SearchOption.AllDirectories)
            For Each LevelFile In FoundFiles
                CancellationToken.ThrowIfCancellationRequested()
                Dim Name As String = ""
                Dim WorldRoot As String = Path.GetDirectoryName(LevelFile)
                If ValidateLevelDat(LevelFile, Name) Then
                    CandidateRoots.Add(WorldRoot)
                    CandidateNames.Add(Name)
                End If
            Next

            If CandidateRoots.Count = 0 Then
                Return Fail("压缩包里没有可识别的有效世界（缺少或损坏的 level.dat）")
            End If
            If CandidateRoots.Count > 1 Then
                Return Fail("压缩包里包含多个有效世界，无法确定要安装哪一个")
            End If

            Dim SourceRoot As String = CandidateRoots(0)
            Dim SuggestedName As String = GetSuggestedWorldName(ArchivePath, ExtractRoot, SourceRoot, CandidateNames(0))
            Dim SafeName As String = SanitizeDirectoryName(SuggestedName)
            If SafeName = "" Then SafeName = "导入的世界"

            CancellationToken.ThrowIfCancellationRequested()
            Dim TargetDir As String = MoveToUniqueDirectory(SourceRoot, FullSaves, SafeName, CancellationToken)
            Return New DstMapArchiveInstallResult(True, "", TargetDir, Path.GetFileName(TargetDir))
        Catch ex As OperationCanceledException
            Throw
        Catch ex As InvalidDataException
            Return Fail("地图压缩包损坏或不是有效的 ZIP：" & ex.Message)
        Catch ex As Exception
            Return Fail("安装地图失败：" & ex.Message)
        Finally
            TryDeleteDirectory(StagingRoot)
        End Try
    End Function

    Private Function Fail(Message As String) As DstMapArchiveInstallResult
        Return New DstMapArchiveInstallResult(False, Message, "", "")
    End Function

    Private Sub ExtractArchiveSafely(ArchivePath As String, ExtractRoot As String, C As CancellationToken)
        Dim RootFull As String = PadDirectorySeparator(Path.GetFullPath(ExtractRoot))
        Using Archive As ZipArchive = ZipFile.OpenRead(ArchivePath)
            For Each Entry In Archive.Entries
                C.ThrowIfCancellationRequested()
                If Entry Is Nothing OrElse String.IsNullOrEmpty(Entry.Name) Then Continue For

                Dim Relative As String = Entry.FullName.Replace("/"c, Path.DirectorySeparatorChar).
                    Replace("\"c, Path.DirectorySeparatorChar)
                If Path.IsPathRooted(Relative) Then
                    Throw New InvalidDataException("压缩包包含绝对路径：" & Entry.FullName)
                End If
                Dim TargetPath As String = Path.GetFullPath(Path.Combine(ExtractRoot, Relative))
                If Not IsWithinDirectory(RootFull, TargetPath) Then
                    Throw New InvalidDataException("压缩包包含越界路径：" & Entry.FullName)
                End If

                Dim TargetDir As String = Path.GetDirectoryName(TargetPath)
                If Not String.IsNullOrEmpty(TargetDir) Then Directory.CreateDirectory(TargetDir)
                Using Input = Entry.Open()
                    Using Output As New FileStream(TargetPath, FileMode.Create, FileAccess.Write, FileShare.None)
                        CopyStream(Input, Output, C)
                    End Using
                End Using
            Next
        End Using
    End Sub

    Private Sub CopyStream(Input As Stream, Output As Stream, C As CancellationToken)
        Dim Buffer(BufferSize - 1) As Byte
        Do
            C.ThrowIfCancellationRequested()
            Dim ReadCount As Integer = Input.Read(Buffer, 0, Buffer.Length)
            If ReadCount <= 0 Then Exit Do
            Output.Write(Buffer, 0, ReadCount)
        Loop
    End Sub

    Private Function PadDirectorySeparator(DirectoryPath As String) As String
        Dim Full As String = Path.GetFullPath(DirectoryPath)
        If Not Full.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal) Then
            Full &= Path.DirectorySeparatorChar
        End If
        Return Full
    End Function

    Private Function IsWithinDirectory(RootWithSeparator As String, CandidateFullPath As String) As Boolean
        Return CandidateFullPath.StartsWith(RootWithSeparator, StringComparison.OrdinalIgnoreCase)
    End Function

    Private Function ValidateLevelDat(LevelDatPath As String, ByRef LevelName As String) As Boolean
        LevelName = ""
        Try
            Dim Root As NbtTag = DstNbt.ReadFile(LevelDatPath)
            If Root Is Nothing OrElse Root.TagType <> DstNbt.TypeCompound Then Return False
            Dim Data As NbtTag = DstNbt.CompoundGet(Root, "Data")
            If Data Is Nothing OrElse Data.TagType <> DstNbt.TypeCompound Then Return False
            Dim NameTag As NbtTag = DstNbt.CompoundGet(Data, "LevelName")
            If NameTag Is Nothing OrElse NameTag.TagType <> DstNbt.TypeString Then Return False
            Dim NameValue As String = TryCast(NameTag.TagValue, String)
            If NameValue Is Nothing Then Return False
            LevelName = NameValue
            Return True
        Catch
            Return False
        End Try
    End Function

    Private Function GetSuggestedWorldName(ArchivePath As String, ExtractRoot As String,
                                           SourceRoot As String, LevelName As String) As String
        Dim SourceTrim As String = Path.GetFullPath(SourceRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
        Dim ExtractTrim As String = Path.GetFullPath(ExtractRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
        If String.Equals(SourceTrim, ExtractTrim, StringComparison.OrdinalIgnoreCase) Then
            Dim ArchiveName As String = Path.GetFileNameWithoutExtension(ArchivePath)
            If Not String.IsNullOrWhiteSpace(ArchiveName) Then Return ArchiveName
            Return LevelName
        End If
        Dim FolderName As String = Path.GetFileName(SourceTrim)
        If Not String.IsNullOrWhiteSpace(FolderName) Then Return FolderName
        If Not String.IsNullOrWhiteSpace(LevelName) Then Return LevelName
        Return Path.GetFileNameWithoutExtension(ArchivePath)
    End Function

    Private Function SanitizeDirectoryName(Value As String) As String
        Dim Text As String = If(Value, "").Trim()
        If Text = "" Then Return ""
        Dim Invalid As New HashSet(Of Char)(Path.GetInvalidFileNameChars())
        Dim Builder As New StringBuilder(Text.Length)
        For Each Ch In Text
            If Invalid.Contains(Ch) OrElse Char.IsControl(Ch) Then
                Builder.Append("_"c)
            Else
                Builder.Append(Ch)
            End If
        Next
        Dim Result As String = Builder.ToString().Trim().TrimEnd("."c, " "c)
        If Result = "." OrElse Result = ".." Then Return ""
        If Result.Length > 80 Then Result = Result.Substring(0, 80).TrimEnd("."c, " "c)
        Return Result
    End Function

    Private Function MoveToUniqueDirectory(SourceDir As String, SavesDir As String,
                                           BaseName As String, C As CancellationToken) As String
        Dim Index As Integer = 1
        Do
            C.ThrowIfCancellationRequested()
            Dim Suffix As String = If(Index = 1, "", " (" & Index.ToString() & ")")
            Dim Target As String = Path.Combine(SavesDir, BaseName & Suffix)
            If Not Directory.Exists(Target) AndAlso Not File.Exists(Target) Then
                Try
                    Directory.Move(SourceDir, Target)
                    Return Target
                Catch ex As IOException
                    '其他安装任务或外部程序刚好占用了这个名字时，换下一个后缀。
                    If Not Directory.Exists(Target) AndAlso Not File.Exists(Target) Then Throw
                End Try
            End If
            Index += 1
        Loop
    End Function

    Private Sub TryDeleteDirectory(Target As String)
        Try
            If Directory.Exists(Target) Then Directory.Delete(Target, True)
        Catch
            '暂存目录以点号开头且不含顶层 level.dat，不会被当作可玩存档。
        End Try
    End Sub

End Module
