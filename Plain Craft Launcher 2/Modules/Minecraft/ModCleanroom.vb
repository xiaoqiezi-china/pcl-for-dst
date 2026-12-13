''' <summary>
''' Cleanroom（Minecraft 1.12.2 的社区维护加载器）的版本列表与安装。
''' </summary>
Public Module ModCleanroom

    ''' <summary>
    ''' Cleanroom 版本列表，主加载器。
    ''' </summary>
    Public DlCleanroomListLoader As New LoaderTask(Of Integer, List(Of String))("DlCleanroomList Main", AddressOf DlCleanroomListMain)

    Private Sub DlCleanroomListMain(Loader As LoaderTask(Of Integer, List(Of String)))
        '从官方 Maven 获取版本列表
        Dim Metadata As String = NetRequestByLoader(
            "https://repo.cleanroommc.com/releases/com/cleanroommc/cleanroom/maven-metadata.xml",
            SimulateBrowserHeaders:=True)
        Loader.Progress = 0.7
        Dim Versions As List(Of String) = Metadata.RegexSearch("(?<=<version>)[^<]+(?=</version>)").
            Select(Function(v) v.Trim()).
            Where(Function(v) v <> "").
            Distinct().
            ToList()
        If Not Versions.Any() Then Throw New Exception("未能从 Cleanroom 的 Maven 仓库中获取任何版本")
        'Maven 元数据按发布时间升序排列，反转后为最新版本在前
        Versions.Reverse()
        Loader.Output = Versions
        Logger.Info($"Cleanroom 版本列表加载完成，共 {Versions.Count} 个版本，最新为 {Versions(0)}")
    End Sub

    ''' <summary>
    ''' 获取安装某个 Cleanroom 版本的加载器列表。
    ''' </summary>
    ''' <param name="VersionName">Cleanroom 版本，如 0.7.19-alpha。</param>
    ''' <param name="InstanceName">安装后的版本文件夹名。</param>
    Public Function McInstallCleanroomLoader(VersionName As String, InstanceName As String) As List(Of LoaderBase)
        Dim VersionFolder As String = $"{McFolderSelected}versions\{InstanceName}\"
        Dim TempFolder As String = RequestTaskTempFolder()
        Dim InstallerPath As String = TempFolder & "cleanroom_installer.jar"
        Dim JarRelativePath As String = $"com/cleanroommc/cleanroom/{VersionName}/cleanroom-{VersionName}-universal.jar"
        Dim JarLocalPath As String = $"{McFolderSelected}libraries\{JarRelativePath.Replace("/", "\")}"
        Dim NewInstance As McInstance = Nothing
        Dim Loaders As New List(Of LoaderBase)

        '下载安装器（其中打包了版本 JSON 与 Cleanroom 主 Jar，因此无需运行安装器，也就不需要 Java）
        Loaders.Add(New LoaderTask(Of String, List(Of NetFile))("获取 Cleanroom 安装器",
            Sub(Task As LoaderTask(Of String, List(Of NetFile)))
                Task.Output = New List(Of NetFile) From {
                    New NetFile({
                        $"https://repo.cleanroommc.com/releases/com/cleanroommc/cleanroom/{VersionName}/cleanroom-{VersionName}-installer.jar",
                        $"https://github.com/CleanroomMC/Cleanroom/releases/download/{VersionName}/cleanroom-{VersionName}-installer.jar"
                    }, InstallerPath, New FileChecker With {.MinSize = 1024 * 1024})
                }
            End Sub) With {.ProgressWeight = 1, .Show = False})
        Loaders.Add(New LoaderDownload("下载 Cleanroom 安装器", New List(Of NetFile)) With {.ProgressWeight = 5})

        '解压版本 JSON 与主 Jar
        Loaders.Add(New LoaderTask(Of Integer, Integer)("解压 Cleanroom 安装包",
            Sub(Task As LoaderTask(Of Integer, Integer))
                If FileUtils.Exists($"{VersionFolder}{InstanceName}.json") Then Throw New Exception($"版本 {InstanceName} 已经存在！")
                DirectoryUtils.Create(VersionFolder)
                DirectoryUtils.Create(Path.GetDirectoryName(JarLocalPath))
                Using Zip = FileUtils.OpenZip(InstallerPath)
                    '版本 JSON
                    Dim JsonEntry = Zip.GetEntry("version.json")
                    If JsonEntry Is Nothing Then Throw New Exception("Cleanroom 安装器中缺少 version.json")
                    Dim VersionJson As JObject
                    Using Reader As New StreamReader(JsonEntry.Open)
                        VersionJson = Reader.ReadToEnd().DeserializeJson(Of JObject)()
                    End Using
                    VersionJson("id") = InstanceName
                    'Cleanroom 的 JSON 不含原版版本号，补上以便启动器直接识别
                    If VersionJson("clientVersion") Is Nothing Then VersionJson("clientVersion") = "1.12.2"
                    FileUtils.Write($"{VersionFolder}{InstanceName}.json", VersionJson.ToString())
                    Task.Progress = 0.3
                    'Cleanroom 主 Jar
                    Dim JarEntry = Zip.GetEntry("maven/" & JarRelativePath)
                    If JarEntry Is Nothing Then Throw New Exception("Cleanroom 安装器中缺少主 Jar 文件")
                    Using Input = JarEntry.Open(), Output = File.Create(JarLocalPath)
                        Input.CopyTo(Output)
                    End Using
                End Using
                Task.Progress = 0.9
            End Sub) With {.ProgressWeight = 2})

        '读取版本信息
        Loaders.Add(New LoaderTask(Of String, String)("读取 Cleanroom 版本信息",
            Sub(Task As LoaderTask(Of String, String))
                NewInstance = New McInstance(VersionFolder)
                NewInstance.Load()
            End Sub) With {.ProgressWeight = 0, .Show = False})

        '补全支持库
        Dim LibLoaders As New List(Of LoaderBase)
        LibLoaders.Add(New LoaderTask(Of String, List(Of NetFile))("分析 Cleanroom 支持库文件",
            Sub(Task As LoaderTask(Of String, List(Of NetFile)))
                Task.Output = McLibNetFilesFromInstance(NewInstance)
            End Sub) With {.ProgressWeight = 1, .Show = False})
        LibLoaders.Add(New LoaderDownload("下载 Cleanroom 支持库文件", New List(Of NetFile)) With {.ProgressWeight = 16})
        Loaders.Add(New LoaderCombo(Of String)("下载 Cleanroom 支持库文件", LibLoaders) With {.ProgressWeight = 17})

        '补全资源文件
        Dim AssetLoaders As New List(Of LoaderBase)
        AssetLoaders.Add(New LoaderTask(Of String, List(Of NetFile))("分析 Cleanroom 资源文件索引",
            Sub(Task As LoaderTask(Of String, List(Of NetFile)))
                Dim AssetIndex = DlClientAssetIndexGet(NewInstance)
                Task.Output = If(AssetIndex Is Nothing, New List(Of NetFile), New List(Of NetFile) From {AssetIndex})
            End Sub) With {.ProgressWeight = 1, .Show = False})
        AssetLoaders.Add(New LoaderDownload("下载 Cleanroom 资源文件索引", New List(Of NetFile)) With {.ProgressWeight = 3})
        AssetLoaders.Add(New LoaderTask(Of String, List(Of NetFile))("分析 Cleanroom 所需资源文件",
            Sub(Task As LoaderTask(Of String, List(Of NetFile)))
                Task.Output = McAssetsFixList(NewInstance, True, Task)
            End Sub) With {.ProgressWeight = 0.01, .Show = False})
        AssetLoaders.Add(New LoaderDownload("下载 Cleanroom 资源文件", New List(Of NetFile)) With {.ProgressWeight = 14})
        Loaders.Add(New LoaderCombo(Of String)("下载 Cleanroom 资源文件", AssetLoaders) With {.ProgressWeight = 18})

        Return Loaders
    End Function

End Module
