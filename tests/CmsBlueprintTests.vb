Imports System
Imports System.Net.Http
Imports Newtonsoft.Json.Linq

''' <summary>测试用网络桩，替换 PCL 的 NetRequestByClient。</summary>
Friend Module CmsBlueprintNetStub
    Public LastUrl As String = ""
    Public MockResponse As String = ""

    Public Function NetRequestByClient(Url As String, Optional Method As HttpMethod = Nothing,
                                       Optional Content As Object = Nothing, Optional ContentType As String = Nothing,
                                       Optional Accept As String = "*/*", Optional Timeout As Integer = 25000,
                                       Optional Headers As String(,) = Nothing, Optional RequireJson As Boolean = False,
                                       Optional Encoding As Text.Encoding = Nothing, Optional SimulateBrowserHeaders As Boolean = False,
                                       Optional MakeLog As Boolean = True, Optional MaxBytes As Integer? = Nothing) As String
        LastUrl = Url
        Return MockResponse
    End Function
End Module

Module CmsBlueprintTests

    Private Failed As Integer = 0
    Private Passed As Integer = 0

    Private Sub Check(Ok As Boolean, Name As String, Optional Detail As String = "")
        If Ok Then
            Passed += 1
        Else
            Failed += 1
            Console.WriteLine("  [失败] " & Name & If(Detail = "", "", "  <- " & Detail))
        End If
    End Sub

    Sub Main()
        Console.OutputEncoding = Text.Encoding.UTF8
        Console.WriteLine("=== CMS 蓝图 API ===")
        TestQueryUrl()
        TestSearchParse()
        TestDetailParse()
        TestSummarySnapshot()
        TestBlueprintFileHelpers()
        TestErrorText()
        Console.WriteLine()
        Console.WriteLine($"通过 {Passed}，失败 {Failed}")
        Environment.ExitCode = If(Failed = 0, 0, 1)
    End Sub

    Private Sub TestQueryUrl()
        Dim Url As String = ModCmsBlueprint.BuildSearchUrl(New ModCmsBlueprint.BlueprintQuery With {
            .Keyword = "刷铁机",
            .McVersionIds = {"1", "78"},
            .LoaderIds = {"9", "81"},
            .FunctionId = "8",
            .Sort = "download",
            .Order = "down",
            .Page = 2,
            .PageSize = 20
        })
        Check(Url.StartsWith(ModCmsBlueprint.SiteBase & "/api/v1/posts/?"), "搜索地址前缀正确")
        Check(Url.Contains("q=%E5%88%B7%E9%93%81%E6%9C%BA"), "关键词已 URL 编码")
        Check(Url.Contains("mc_ver=1&mc_ver=78&loader=9&loader=81&function=8"), "多选版本和加载器使用重复键，分类单选")
        Dim DefaultUrl = ModCmsBlueprint.BuildSearchUrl(New ModCmsBlueprint.BlueprintQuery)
        Check(Not DefaultUrl.Contains("mc_ver=") AndAlso Not DefaultUrl.Contains("loader=") AndAlso Not DefaultUrl.Contains("function="), "清空筛选后不限版本、加载器和分类")
        Check(Url.Contains("sort=download") AndAlso Url.Contains("order=down"), "排序参数正确")
        Check(Url.Contains("page=2") AndAlso Url.Contains("page_size=20"), "分页参数正确")
    End Sub

    Private Sub TestSearchParse()
        CmsBlueprintNetStub.MockResponse =
            "{""count"":1039,""page"":1,""page_size"":2,""pages"":520,""results"":[" &
            "{""id"":458,""title"":""555刷铁机 9600铁锭/h"",""description"":"""",""author"":""涵涵子""," &
            """created_at"":""2025-04-12T08:47:22.821Z"",""url"":""https://www.creativemechanicserver.com/detail/458/""," &
            """cover_url"":""https://www.creativemechanicserver.com/upload/post/a.webp"",""dimensions"":[5,5,5]," &
            """stress"":31232,""delay"":0,""downloads"":64058,""blueprint_count"":3," &
            """function"":{""id"":8,""name"":""刷铁机"",""parent_id"":3}," &
            """tags"":{""working_behavior"":[{""id"":57,""name"":""无无线红石""}],""space_behavior"":[],""design"":[{""id"":66,""name"":""高密度压缩""}]}," &
            """versions"":[{""id"":101,""minecraft"":{""id"":78,""name"":""1.21.1""},""create"":{""id"":83,""name"":""6.0.3""},""loader"":{""id"":81,""name"":""neoforge""}}," &
            "{""id"":103,""minecraft"":{""id"":1,""name"":""1.20.1""},""create"":{""id"":83,""name"":""6.0.3""},""loader"":{""id"":9,""name"":""forge""}}]}]}"
        Dim Result = ModCmsBlueprint.SearchPosts(New ModCmsBlueprint.BlueprintQuery With {.Page = 1, .PageSize = 2}, Force:=True)
        Check(CmsBlueprintNetStub.LastUrl.Contains("/api/v1/posts/?"), "搜索请求地址正确")
        Check(Result.Count = 1039 AndAlso Result.Pages = 520, "分页元数据正确")
        Check(Result.Results.Count = 1, "搜索结果数量正确")
        Dim Post = Result.Results(0)
        Check(Post.Id = 458 AndAlso Post.Title.Contains("刷铁机"), "标题和 ID 正确")
        Check(Post.Author = "涵涵子" AndAlso Post.Downloads = 64058, "作者和下载量正确")
        Check(Post.Dimensions.Count = 3 AndAlso Post.Dimensions(0) = 5, "尺寸解析正确")
        Check(Post.FunctionName = "刷铁机", "分类解析正确")
        Check(Post.Tags.Contains("无无线红石") AndAlso Post.Tags.Contains("高密度压缩"), "标签展平正确")
        Check(Post.Versions.Count = 2 AndAlso Post.Versions(0).Minecraft = "1.21.1" AndAlso Post.Versions(0).Loader = "neoforge", "兼容版本解析正确")
        Check(Post.CreatedAt <> Date.MinValue, "发布时间解析正确")
    End Sub

    Private Sub TestDetailParse()
        CmsBlueprintNetStub.MockResponse =
            "{""id"":1503,""title"":""罗斯伍德消防局"",""description"":""全内饰"",""author"":""温斯格""," &
            """created_at"":""2026-12-28T09:45:49.776Z"",""url"":""https://www.creativemechanicserver.com/detail/1503/""," &
            """cover_url"":""https://www.creativemechanicserver.com/upload/post/b.webp"",""dimensions"":[125,30,115]," &
            """stress"":0,""delay"":0,""downloads"":9,""blueprint_count"":1,""content_html"":""<p>Hello<br>World</p>""," &
            """dependencies"":[{""id"":2141,""name"":""汽鸣铁道"",""identifier"":""Create: Steam 'n' Rails"",""icon_url"":""""}]," &
            """images"":[{""id"":1,""url"":""https://www.creativemechanicserver.com/upload/post/c.webp""}]," &
            """blueprints"":[{""id"":2240,""name"":""罗斯伍德消防局"",""notes"":""说明"",""format"":""nbt"",""size_bytes"":101975,""downloads"":9," &
            """download_url"":""https://www.creativemechanicserver.com/api/v1/blueprints/2240/download/""," &
            """preview_url"":""https://www.creativemechanicserver.com/three/2240"",""materials"":{""minecraft:stone"":10,""create:shaft"":64}," &
            """analysis"":{""block_count"":26514,""dimensions"":[125,30,115]}}]}"
        Dim Detail = ModCmsBlueprint.FetchDetail(1503, Force:=True)
        Check(CmsBlueprintNetStub.LastUrl.EndsWith("/api/v1/posts/1503/"), "详情请求地址正确")
        Check(Detail.Summary.Title = "罗斯伍德消防局", "详情标题正确")
        Check(Detail.GetDescriptionText() = "全内饰", "优先使用纯文本简介")
        Check(Detail.Dependencies.Count = 1 AndAlso Detail.Dependencies(0).Name = "汽鸣铁道", "依赖解析正确")
        Check(Detail.Images.Count = 1, "图片列表解析正确")
        Check(Detail.Blueprints.Count = 1, "附件数量解析正确")
        Dim File = Detail.Blueprints(0)
        Check(File.Id = 2240 AndAlso File.Format = "nbt" AndAlso File.SizeBytes = 101975, "附件基础字段正确")
        Check(File.BlockCount = 26514 AndAlso File.Dimensions.Count = 3, "附件解析摘要正确")
        Check(File.Materials.Count = 2 AndAlso File.Materials(0).Id = "create:shaft" AndAlso File.Materials(0).Count = 64, "材料按数量降序")
        Check(File.DownloadUrl.EndsWith("/api/v1/blueprints/2240/download/"), "下载地址正确")
        Try
            ModCmsBlueprint.FetchDetail(1504, Force:=True)
            Check(False, "拒绝与所选项目不符的附件")
        Catch ex As FormatException
            Check(True, "拒绝与所选项目不符的附件")
        End Try
    End Sub

    Private Sub TestSummarySnapshot()
        Dim Post As New ModCmsBlueprint.BlueprintSummary With {
            .Id = 458,
            .Title = "555刷铁机",
            .Description = "高密度刷铁机",
            .Author = "涵涵子",
            .CreatedAt = New Date(2025, 4, 12, 8, 47, 22, DateTimeKind.Utc),
            .UpdatedAt = New Date(2025, 5, 1, 3, 20, 0, DateTimeKind.Utc),
            .Url = "https://www.creativemechanicserver.com/detail/458/",
            .CoverUrl = "https://www.creativemechanicserver.com/upload/post/a.webp",
            .Stress = 31232,
            .Delay = 2,
            .Downloads = 64058,
            .BlueprintCount = 3,
            .FunctionId = 8,
            .FunctionName = "刷铁机"
        }
        Post.Dimensions.AddRange({5, 6, 7})
        Post.Tags.AddRange({"高密度压缩", "无无线红石"})
        Post.Versions.Add(New ModCmsBlueprint.BlueprintVersion With {
            .Minecraft = "1.21.1", .Create = "6.0.3", .Loader = "neoforge"
        })
        Dim Json As String = ModCmsBlueprint.SerializeSummary(Post)
        Check(Json <> "", "蓝图摘要可以序列化")
        Dim Back As ModCmsBlueprint.BlueprintSummary = ModCmsBlueprint.ParseSummarySnapshot(Json)
        Check(Back IsNot Nothing AndAlso Back.Id = 458, "摘要快照保留 ID")
        Check(Back.Title = "555刷铁机" AndAlso Back.Author = "涵涵子", "摘要快照保留标题和作者")
        Check(Back.Description = "高密度刷铁机" AndAlso Back.Downloads = 64058, "摘要快照保留描述和下载量")
        Check(Back.Dimensions.Count = 3 AndAlso Back.Dimensions(1) = 6, "摘要快照保留尺寸")
        Check(Back.Tags.Contains("高密度压缩") AndAlso Back.Tags.Contains("无无线红石"), "摘要快照保留标签")
        Check(Back.Versions.Count = 1 AndAlso Back.Versions(0).Minecraft = "1.21.1" AndAlso Back.Versions(0).Loader = "neoforge", "摘要快照保留兼容版本")
        Check(Back.CreatedAt.ToUniversalTime() = Post.CreatedAt AndAlso Back.UpdatedAt.ToUniversalTime() = Post.UpdatedAt, "摘要快照保留时间",
              $"created={Back.CreatedAt:o}/{Post.CreatedAt:o}, updated={Back.UpdatedAt:o}/{Post.UpdatedAt:o}")
        Check(ModCmsBlueprint.ParseSummarySnapshot("不是 JSON") Is Nothing, "损坏摘要返回 Nothing")
        Check(ModCmsBlueprint.ParseSummarySnapshot("{""title"":""缺少 ID""}") Is Nothing, "缺少 ID 的摘要被拒绝")
    End Sub

    Private Sub TestBlueprintFileHelpers()
        Check(ModCmsBlueprint.NormalizeBlueprintExtension("") = "nbt", "空扩展名回退为 nbt")
        Check(ModCmsBlueprint.NormalizeBlueprintExtension(".NBT") = "nbt", "扩展名统一为小写且无点")
        Dim BadName As String = ModCmsBlueprint.BuildBlueprintFileName(New ModCmsBlueprint.BlueprintAttachment With {
            .Id = 12, .Name = "bad/name:?", .Format = "nbt"
        })
        Check(BadName.EndsWith(".nbt", StringComparison.OrdinalIgnoreCase), "附件名自动补扩展名")
        Check(BadName.IndexOfAny(IO.Path.GetInvalidFileNameChars()) < 0, "附件名移除非法字符")
        Check(ModCmsBlueprint.BuildBlueprintFileName(New ModCmsBlueprint.BlueprintAttachment With {
            .Id = 12, .Name = "消防局.nbt", .Format = "NBT"
        }) = "消防局.nbt", "已有扩展名不会重复追加")
        Check(ModCmsBlueprint.BuildBlueprintFileName(New ModCmsBlueprint.BlueprintAttachment With {
            .Id = 12, .Name = "", .Format = ""
        }) = "blueprint-12.nbt", "空名称回退为 blueprint-ID")
        Dim F As New ModCmsBlueprint.BlueprintAttachment With {
            .Id = 12, .Name = "x", .Format = "nbt", .DownloadUrl = "https://example.com/download?id=1"
        }
        Dim Url1 As String = ModCmsBlueprint.BuildBlueprintDownloadUrl(F)
        Dim Url2 As String = ModCmsBlueprint.BuildBlueprintDownloadUrl(F)
        Check(Url1.StartsWith("https://example.com/download?id=1&operation="), "有查询参数时使用 & 追加 operation")
        Check(Url2.StartsWith("https://example.com/download?id=1&operation="), "重复生成保持原下载地址")
        Check(Url1 <> Url2, "每次下载生成唯一 operation")
        F.DownloadUrl = "https://example.com/download"
        Check(ModCmsBlueprint.BuildBlueprintDownloadUrl(F).StartsWith("https://example.com/download?operation="), "无查询参数时使用 ? 追加 operation")
    End Sub

    Private Sub TestErrorText()
        Check(ModCmsBlueprint.FormatError(New Exception("错误码 (418)")).Contains("限频"), "418 映射为限频提示")
        Check(ModCmsBlueprint.FormatError(New Exception("错误码 (404)")).Contains("不存在"), "404 映射为不存在提示")
        Check(ModCmsBlueprint.FormatError(New Exception("连接超时")).Contains("超时"), "超时映射正确")
    End Sub

End Module
