' 收藏夹数据解析、网络限制、合并与删除标记回归测试。

Imports System
Imports System.Collections.Generic
Imports System.Linq
Imports System.Text

Module FavoriteDataTests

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
        Console.OutputEncoding = Encoding.UTF8
        Console.WriteLine("=== 收藏夹数据层 ===")
        TestBlankAndInvalid()
        TestCloudBytesVsLocalCharacters()
        TestCloudItemLimit()
        TestRoundTrip()
        TestMergeNewerAndTombstone()
        TestTombstoneRoundTrip()
        TestScreenshotPathsStayLocal()
        TestFavoriteGroupRoundTrip()
        TestFavoriteGroupMerge()
        TestFavoriteGroupInvalid()

        Console.WriteLine()
        Console.WriteLine($"通过 {Passed}，失败 {Failed}")
        Environment.ExitCode = If(Failed = 0, 0, 1)
    End Sub

    Private Function MakeEntry(Key As String, Ticks As Long, Optional Description As String = "") As FavoriteEntry
        Return New FavoriteEntry With {
            .Key = Key,
            .ResourceType = 1,
            .Title = "项目 " & Key,
            .SubTitle = "副标题",
            .Description = Description,
            .Logo = "https://example.invalid/logo.png",
            .ProjectJson = "{""id"":""" & Key & """}",
            .TimeTicks = Ticks
        }
    End Function

    Private Function MakeGroup(Id As String, Name As String, Type As Integer, Ticks As Long) As FavoriteGroupInfo
        Return New FavoriteGroupInfo With {
            .Id = Id,
            .Name = Name,
            .ResourceType = Type,
            .UpdatedTicks = Ticks
        }
    End Function

    Private Sub TestBlankAndInvalid()
        Dim CloudBlank = DstFavoriteData.Parse("", True)
        Check(CloudBlank.Status = DstFavoriteParseStatus.Missing, "云端空白区分为不存在")
        Dim LocalBlank = DstFavoriteData.Parse("  ", False)
        Check(LocalBlank.Success AndAlso LocalBlank.Items.Count = 0, "本地空白视为合法空收藏")

        Dim Broken = DstFavoriteData.Parse("[{""id"":", True)
        Check(Broken.Status = DstFavoriteParseStatus.Invalid AndAlso Broken.Items.Count = 0,
              "损坏 JSON 整体失败且不返回部分结果")

        Dim MissingId = DstFavoriteData.Parse("[{""id"":""ok"",""t"":1,""k"":1},{""t"":1,""k"":1}]", True)
        Check(MissingId.Status = DstFavoriteParseStatus.Invalid AndAlso MissingId.Items.Count = 0,
              "单条缺键导致整体失败，不能悄悄丢掉坏条目")

        Dim WrongType = DstFavoriteData.Parse("[{""id"":""ok"",""t"":""x"",""k"":1}]", False)
        Check(WrongType.Status = DstFavoriteParseStatus.Invalid, "非法条目类型字段使本地读取失败")
    End Sub

    Private Sub TestCloudBytesVsLocalCharacters()
        ' 40 万个中文字符：字符数低于 1,048,576，但 UTF-8 字节数超过 1 MB。
        Dim HugeChinese As New String("界"c, 400000)
        Dim Json = DstFavoriteData.Serialize({MakeEntry("cn", 1, HugeChinese)})
        Check(Json.Length < 1048576, "测试样本字符数低于旧上限")
        Check(Encoding.UTF8.GetByteCount(Json) > 1048576, "测试样本 UTF-8 字节数超过 1 MB")
        Dim Cloud = DstFavoriteData.Parse(Json, True)
        Check(Cloud.Status = DstFavoriteParseStatus.TooLarge, "云端按 UTF-8 字节数拒绝超限数据")
        Dim Local = DstFavoriteData.Parse(Json, False)
        Check(Local.Success AndAlso Local.Items.Count = 1, "本地不受云端 1 MB 字符协议限制")

        ' 大于 1,048,576 字符的多条目本地文件也必须完整读取。
        Dim Many As New List(Of FavoriteEntry)
        Dim BigDescription As New String("数"c, 120)
        For i = 0 To 11999
            Many.Add(MakeEntry("k" & i.ToString(), i, BigDescription))
        Next
        Dim BigJson = DstFavoriteData.Serialize(Many)
        Check(BigJson.Length > 1048576, "本地多条目样本字符数超过旧上限")
        Dim BigLocal = DstFavoriteData.Parse(BigJson, False)
        Check(BigLocal.Success AndAlso BigLocal.Items.Count = 12000, "大于 1,048,576 字符的合法本地收藏完整加载")
    End Sub

    Private Sub TestCloudItemLimit()
        Dim Sb As New StringBuilder("[")
        For i = 0 To DstFavoriteData.CloudMaxItems
            If i > 0 Then Sb.Append(","c)
            Sb.Append("{""t"":0,""n"":"""",""s"":"""",""d"":"""",""l"":"""",""p"":"""",""k"":0,""id"":""i" & i.ToString() & """}")
        Next
        Sb.Append("]")
        Dim Json As String = Sb.ToString()
        Check(Encoding.UTF8.GetByteCount(Json) < DstFavoriteData.CloudMaxValueBytes, "条目上限样本仍在字节限制内")
        Dim Parsed = DstFavoriteData.Parse(Json, True)
        Check(Parsed.Status = DstFavoriteParseStatus.TooMany AndAlso Parsed.Items.Count = 0,
              "云端条目超限整体失败，不截断成部分结果")
    End Sub

    Private Sub TestRoundTrip()
        Dim Source As New List(Of FavoriteEntry) From {
            MakeEntry("a", 123456789, "中文说明"),
            MakeEntry("b", 987654321, "")
        }
        Dim Json = DstFavoriteData.Serialize(Source)
        Dim Parsed = DstFavoriteData.Parse(Json, False)
        Check(Parsed.Success AndAlso Parsed.Items.Count = 2, "序列化往返可解析")
        Check(Parsed.Items(0).Key = "a" AndAlso Parsed.Items(0).Description = "中文说明" AndAlso
              Parsed.Items(0).TimeTicks = 123456789, "往返字段一致")
    End Sub

    Private Sub TestMergeNewerAndTombstone()
        Dim Local As New List(Of FavoriteEntry) From {
            MakeEntry("same", 100),
            MakeEntry("local-only", 100)
        }
        Dim Remote As New List(Of FavoriteEntry) From {
            MakeEntry("same", 200),
            MakeEntry("remote-only", 150),
            MakeEntry("deleted", 100),
            MakeEntry("re-add", 400)
        }
        Dim Tombstones As New Dictionary(Of String, Long) From {
            {"deleted", 300},
            {"re-add", 300}
        }
        Dim Merged = DstFavoriteData.Merge(Local, Remote, Tombstones)
        Check(Merged.Count = 4, "合并结果数量正确")
        Check(Merged.First(Function(E) E.Key = "same").TimeTicks = 200, "同 Key 保留较新的远端")
        Check(Merged.Any(Function(E) E.Key = "local-only"), "保留本地独有条目")
        Check(Merged.Any(Function(E) E.Key = "remote-only"), "加入远端独有条目")
        Check(Not Merged.Any(Function(E) E.Key = "deleted"), "旧于删除标记的远端条目不复活")
        Check(Merged.Any(Function(E) E.Key = "re-add"), "晚于删除标记的新编辑可重新加入")
        Check(Local.Count = 2 AndAlso Remote.Count = 4, "合并不修改输入集合")
    End Sub

    Private Sub TestTombstoneRoundTrip()
        Dim Source As New Dictionary(Of String, Long) From {
            {"a|1", 111L},
            {"cms|2", 222L}
        }
        Dim Json = DstFavoriteData.SerializeTombstones(Source)
        Dim Parsed = DstFavoriteData.ParseTombstones(Json)
        Check(Parsed.Count = 2 AndAlso Parsed("a|1") = 111 AndAlso Parsed("cms|2") = 222,
              "删除标记可持久化往返")
        Check(DstFavoriteData.ParseTombstones("").Count = 0, "空删除标记文件合法")
    End Sub

    Private Sub TestScreenshotPathsStayLocal()
        Dim Shot As New FavoriteEntry With {
            .Key = "screenshot:C:\Users\Player\Pictures\shot.png",
            .ResourceType = DstFavoriteData.ScreenshotResourceType,
            .Title = "shot.png",
            .SubTitle = "C:\Users\Player\Pictures\shot-source.png",
            .Description = "1920×1080",
            .Logo = "C:\Users\Player\Pictures\shot.png",
            .ProjectJson = "",
            .TimeTicks = 10
        }
        Dim Normal = MakeEntry("mod|test", 11)
        Dim Entries As New List(Of FavoriteEntry) From {Shot, Normal}
        Dim LocalJson = DstFavoriteData.Serialize(Entries)
        Dim CloudJson = DstFavoriteData.SerializeForCloud(Entries)
        Check(LocalJson.Contains("shot-source.png") AndAlso LocalJson.Contains("shot.png"),
              "本地序列化保留截图路径")
        Check(Not CloudJson.Contains("shot-source.png") AndAlso Not CloudJson.Contains("shot.png") AndAlso
              Not CloudJson.Contains("screenshot:"),
              "云端序列化剔除 Key/SubTitle/Logo 中的截图绝对路径")
        Check(CloudJson.Contains("mod|test"), "云端仍保留普通资源收藏")

        Dim RemoteJson =
            "[{""t"":128,""n"":""shot.png"",""s"":""C:\\Users\\Player\\shot-source.png"",""d"":""x"",""l"":""C:\\Users\\Player\\shot.png"",""p"":"""",""k"":10,""id"":""screenshot:C:\\Users\\Player\\shot.png""}," &
            "{""t"":1,""n"":""mod"",""s"":"""",""d"":"""",""l"":"""",""p"":""{}"",""k"":11,""id"":""mod|test""}]"
        Dim Parsed = DstFavoriteData.Parse(RemoteJson, True)
        Check(Parsed.Success AndAlso Parsed.Items.Count = 1 AndAlso Parsed.Items(0).Key = "mod|test",
              "读取旧云端数据时也不会把截图路径带回")
    End Sub

    Private Sub TestFavoriteGroupRoundTrip()
        Dim State As New DstFavoriteGroupState
        State.Groups.Add(MakeGroup("g-fav", "常用", 1, 100))
        State.Groups.Add(MakeGroup("g-shader", "光影", 8, 200))
        State.Deleted("g-old") = 50
        State.Assignments("mod|a") = New FavoriteGroupAssignment With {.GroupId = "g-fav", .UpdatedTicks = 150}
        State.Assignments("mod|b") = New FavoriteGroupAssignment With {.GroupId = "", .UpdatedTicks = 160}

        Dim Json As String = DstFavoriteData.SerializeGroups(State)
        Dim Parsed = DstFavoriteData.ParseGroups(Json, False)
        Check(Parsed.Success AndAlso Parsed.State.Groups.Count = 2, "收藏分组可序列化往返")
        Dim Fav = Parsed.State.Groups.FirstOrDefault(Function(G) G.Id = "g-fav")
        Check(Fav IsNot Nothing AndAlso Fav.Name = "常用" AndAlso Fav.ResourceType = 1 AndAlso
              Fav.UpdatedTicks = 100, "收藏分组字段保持一致")
        Check(Parsed.State.Deleted("g-old") = 50, "分组删除标记往返保留")
        Check(Parsed.State.Assignments("mod|a").GroupId = "g-fav" AndAlso
              Parsed.State.Assignments("mod|a").UpdatedTicks = 150, "收藏归属可持久化")
        Check(Parsed.State.Assignments("mod|b").GroupId = "", "显式未分组状态可持久化")
        Check(DstFavoriteData.ParseGroups("", True).Status = DstFavoriteParseStatus.Missing,
              "云端空白分组状态区分不存在")
    End Sub

    Private Sub TestFavoriteGroupMerge()
        Dim Local As New DstFavoriteGroupState
        Local.Groups.Add(MakeGroup("g-same", "旧名字", 1, 100))
        Local.Groups.Add(MakeGroup("g-local", "本地组", 4, 100))
        Local.Groups.Add(MakeGroup("g-dup-local", "同名", 1, 100))
        Local.Groups.Add(MakeGroup("g-deleted", "已删", 1, 100))
        Local.Deleted("g-deleted") = 150
        Local.Assignments("mod|keep") = New FavoriteGroupAssignment With {.GroupId = "g-same", .UpdatedTicks = 100}
        Local.Assignments("mod|clear") = New FavoriteGroupAssignment With {.GroupId = "g-same", .UpdatedTicks = 300}
        Local.Assignments("mod|move-remote") = New FavoriteGroupAssignment With {.GroupId = "g-same", .UpdatedTicks = 150}
        Local.Assignments("mod|dup") = New FavoriteGroupAssignment With {.GroupId = "g-dup-local", .UpdatedTicks = 150}
        Local.Assignments("mod|gone") = New FavoriteGroupAssignment With {.GroupId = "g-deleted", .UpdatedTicks = 300}

        Dim Remote As New DstFavoriteGroupState
        Remote.Groups.Add(MakeGroup("g-same", "新名字", 1, 200))
        Remote.Groups.Add(MakeGroup("g-remote", "远端组", 8, 220))
        Remote.Groups.Add(MakeGroup("g-dup-remote", "同名", 1, 200))
        Remote.Groups.Add(MakeGroup("g-deleted", "远端旧数据", 1, 100))
        Remote.Assignments("mod|keep") = New FavoriteGroupAssignment With {.GroupId = "g-same", .UpdatedTicks = 200}
        Remote.Assignments("mod|clear") = New FavoriteGroupAssignment With {.GroupId = "", .UpdatedTicks = 400}
        Remote.Assignments("mod|move-remote") = New FavoriteGroupAssignment With {.GroupId = "g-remote", .UpdatedTicks = 200}
        Remote.Assignments("cms|remote-only") = New FavoriteGroupAssignment With {.GroupId = "g-same", .UpdatedTicks = 210}

        Dim Merged = DstFavoriteData.MergeGroups(Local, Remote)
        Check(Merged.Groups.Any(Function(G) G.Id = "g-same" AndAlso G.Name = "新名字"),
              "同一分组合并保留更新时间较新的名称")
        Check(Merged.Groups.Any(Function(G) G.Id = "g-local"), "保留本地独有分组")
        Check(Merged.Groups.Any(Function(G) G.Id = "g-remote"), "加入远端独有分组")
        Check(Not Merged.Groups.Any(Function(G) G.Id = "g-deleted"), "分组删除标记阻止旧分组复活")
        Check(Merged.Deleted.ContainsKey("g-deleted"), "合并保留分组删除标记")
        Check(Merged.Assignments("mod|keep").UpdatedTicks = 200, "同一归属保留更新时间较新的记录")
        Check(Merged.Assignments("mod|clear").GroupId = "", "较新的未分组状态不会被旧归属覆盖")
        Check(Merged.Assignments("mod|move-remote").GroupId = "g-remote", "较新的远端归属覆盖本地归属")
        Check(Merged.Assignments("mod|gone").GroupId = "", "指向已删除分组的归属自动清空")
        Check(Merged.Groups.Where(Function(G) G.ResourceType = 1 AndAlso G.Name = "同名").Count() = 1,
              "并发创建的同名分组合并为一个")
        Check(Merged.Assignments("mod|dup").GroupId = "g-dup-remote",
              "同名分组合并后原成员归属转到保留的分组")
        Check(Local.Groups.Count = 4 AndAlso Remote.Groups.Count = 4, "分组合并不修改输入状态")
    End Sub

    Private Sub TestFavoriteGroupInvalid()
        Check(DstFavoriteData.ParseGroups("[]", False).Status = DstFavoriteParseStatus.Invalid,
              "分组文件根节点必须是对象")
        Dim BadType =
            "{""v"":1,""groups"":[{""id"":""g-1"",""n"":""非法"",""t"":3,""u"":1}],""deleted"":{},""assignments"":{}}"
        Check(DstFavoriteData.ParseGroups(BadType, False).Status = DstFavoriteParseStatus.Invalid,
              "分组资源类型必须是单一收藏分类")
        Dim DuplicateId =
            "{""v"":1,""groups"":[{""id"":""g-1"",""n"":""甲"",""t"":1,""u"":1},{""id"":""g-1"",""n"":""乙"",""t"":1,""u"":2}],""deleted"":{},""assignments"":{}}"
        Check(DstFavoriteData.ParseGroups(DuplicateId, False).Status = DstFavoriteParseStatus.Invalid,
              "重复分组 id 使整份分组文件判为损坏")
        Check(Not DstFavoriteData.IsFavoriteGroupType(0) AndAlso DstFavoriteData.IsFavoriteGroupType(256),
              "分组类型白名单覆盖蓝图等收藏分类")
    End Sub

End Module
