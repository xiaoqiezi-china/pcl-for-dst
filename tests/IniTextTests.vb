' INI 文本编辑的保真与分区插入回归测试。

Module IniTextTests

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
        Console.WriteLine("=== INI 文本编辑 ===")
        TestMissingKeyInsertsInsideItsSection()
        TestExistingKeyUpdatesInPlace()
        TestMissingSectionAppendsAtEnd()
        TestUnknownKeysAndCommentsPreserved()
        TestParseAndRemove()
        TestOnlyIfKeyExists()
        TestFlatIniPreservesCommentsAndUnknownKeys()

        Console.WriteLine()
        Console.WriteLine($"通过 {Passed}，失败 {Failed}")
        Environment.ExitCode = If(Failed = 0, 0, 1)
    End Sub

    Private Sub TestMissingKeyInsertsInsideItsSection()
        Dim Source As String =
            "; 顶部注释" & vbCrLf &
            "[Cloud]" & vbCrLf &
            "ApiBase=https://example.invalid" & vbCrLf &
            "; 属于下一项的说明" & vbCrLf &
            "UnknownKey=keep" & vbCrLf &
            vbCrLf &
            "; Modules 分区前的注释" & vbCrLf &
            "[Modules]" & vbCrLf &
            "I18nToolRepo=owner/repo" & vbCrLf
        Dim Updated = DstIniText.SetValue(Source, "Cloud", "PresetId", "preset-1")
        Dim ModulePos = Updated.IndexOf("[Modules]", StringComparison.Ordinal)
        Dim KeyPos = Updated.IndexOf("PresetId=preset-1", StringComparison.Ordinal)
        Check(KeyPos >= 0, "缺少键时插入目标键")
        Check(KeyPos < ModulePos, "键必须插在 Cloud 分区结束前，不能追加到 Modules 之后")
        Check(Updated.Contains("UnknownKey=keep"), "保留未知键")
        Check(Updated.Contains("; 顶部注释") AndAlso Updated.Contains("; 属于下一项的说明"), "保留注释")
        Check(Updated.Contains("[Modules]" & vbCrLf & "I18nToolRepo=owner/repo"), "其它分区内容保持原样")
        Check(Updated.Contains(vbCrLf), "保留 CRLF 换行风格")
    End Sub

    Private Sub TestExistingKeyUpdatesInPlace()
        Dim Source As String =
            "[Cloud]" & vbCrLf &
            "ApiBase=old" & vbCrLf &
            "[Modules]" & vbCrLf &
            "I18nToolRepo=keep" & vbCrLf
        Dim Updated = DstIniText.SetValue(Source, "cloud", "apibase", "new")
        Check(Updated.Contains("[Cloud]" & vbCrLf & "ApiBase=new"), "已有键原地更新")
        Check(Updated.Contains("I18nToolRepo=keep"), "更新不碰其它分区")
        Check(Not Updated.Contains("ApiBase=old"), "旧值已替换")
    End Sub

    Private Sub TestMissingSectionAppendsAtEnd()
        Dim Source As String = "[Cloud]" & vbCrLf & "Offline=True" & vbCrLf
        Dim Updated = DstIniText.SetValue(Source, "NewSection", "Key", "Value")
        Check(Updated.EndsWith("[NewSection]" & vbCrLf & "Key=Value" & vbCrLf),
              "缺少分区时在文件末尾新增，并保留末尾换行")
        Check(Updated.StartsWith("[Cloud]" & vbCrLf & "Offline=True"), "原有分区不变")
    End Sub

    Private Sub TestUnknownKeysAndCommentsPreserved()
        Dim Source As String =
            "# hash comment" & vbLf &
            "[Cloud]" & vbLf &
            "; keep me" & vbLf &
            "Unknown=A=B=C" & vbLf &
            "ApiKey=secret" & vbLf &
            vbLf &
            "[Modules]" & vbLf &
            "Custom=1" & vbLf
        Dim Updated = DstIniText.SetValue(Source, "Cloud", "GroupId", "123")
        Check(Updated.Contains("# hash comment"), "保留 # 注释")
        Check(Updated.Contains("; keep me"), "保留 ; 注释")
        Check(Updated.Contains("Unknown=A=B=C"), "保留含多个等号的未知键")
        Check(Updated.Contains("Custom=1"), "保留其它分区未知键")
        Check(Updated.IndexOf("GroupId=123", StringComparison.Ordinal) <
              Updated.IndexOf("[Modules]", StringComparison.Ordinal), "新键位于正确分区")
        Check(Not Updated.Contains(vbCrLf), "保留 LF 换行风格")
    End Sub

    Private Sub TestParseAndRemove()
        Dim Source As String =
            "[Cloud]" & vbCrLf &
            "; comment" & vbCrLf &
            "ApiKey=abc=def" & vbCrLf &
            "PresetId=p1" & vbCrLf &
            "PresetId=p2" & vbCrLf &
            "[Modules]" & vbCrLf &
            "PresetId=wrong-section" & vbCrLf
        Check(DstIniText.ParseValue(Source, "Cloud", "ApiKey") = "abc=def", "只按第一个等号拆键值")
        Check(DstIniText.ParseValue(Source, "Modules", "PresetId") = "wrong-section", "按分区解析键")
        Dim Removed = DstIniText.RemoveValue(Source, "Cloud", "PresetId")
        Check(Not Removed.Contains("PresetId=p1") AndAlso Not Removed.Contains("PresetId=p2"),
              "移除目标分区的重复键")
        Check(Removed.Contains("[Modules]" & vbCrLf & "PresetId=wrong-section"),
              "删除不会误伤其它分区的同名键")
        Check(Removed.Contains("; comment") AndAlso Removed.Contains("ApiKey=abc=def"),
              "删除保留注释和未知键")
    End Sub

    Private Sub TestOnlyIfKeyExists()
        Dim Source As String = "[Cloud]" & vbCrLf & "A=1" & vbCrLf
        Dim Updated = DstIniText.SetValue(Source, "Cloud", "B", "2", OnlyIfKeyExists:=True)
        Check(Updated = Source, "OnlyIfKeyExists 为真时不会新增键")
        Dim UpdatedA = DstIniText.SetValue(Source, "Cloud", "a", "9", OnlyIfKeyExists:=True)
        Check(UpdatedA.Contains("A=9"), "OnlyIfKeyExists 为真时仍会更新已有键并保留原键名大小写")
        Dim Sanitized = DstIniText.SetValue(Source, "Cloud", "A", " x" & vbCrLf & "B=bad", OnlyIfKeyExists:=True)
        Check(Not Sanitized.Contains(vbLf & "B=bad"), "写入值会去掉换行，避免伪造额外键")
    End Sub

    Private Sub TestFlatIniPreservesCommentsAndUnknownKeys()
        Dim Source As String =
            "; 用户注释" & vbCrLf &
            "WindowWidth:900" & vbCrLf &
            "UnknownKey:keep=this" & vbCrLf &
            "WindowHeight:550" & vbCrLf
        Dim Updated = DstIniText.SetFlatValue(Source, "WindowWidth", "1200")
        Check(Updated.Contains("; 用户注释"), "无分区 INI 更新保留注释")
        Check(Updated.Contains("UnknownKey:keep=this"), "无分区 INI 更新保留未知键")
        Check(Updated.Contains("WindowWidth:1200"), "无分区 INI 更新目标键")
        Check(Updated.Contains("WindowHeight:550"), "无分区 INI 不碰其它已有键")
        Dim Added = DstIniText.SetFlatValue(Updated, "NewKey", "v")
        Check(Added.EndsWith("NewKey:v" & vbCrLf), "无分区 INI 缺少键时追加在末尾")
        Dim Removed = DstIniText.SetFlatValue(Added, "WindowHeight", Nothing)
        Check(Not Removed.Contains("WindowHeight:550"), "无分区 INI 可删除键")
        Check(Removed.Contains("; 用户注释") AndAlso Removed.Contains("UnknownKey:keep=this"),
              "无分区 INI 删除键仍保留注释和未知键")
        Dim Changes As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase) From {
            {"windowwidth", "1440"}, {"WindowHeight", Nothing}, {"HashKey", "12345"}}
        Dim Batch = DstIniText.SetFlatValues(Source, Changes)
        Check(Batch = "; 用户注释" & vbCrLf & "WindowWidth:1440" & vbCrLf & "UnknownKey:keep=this" & vbCrLf & "HashKey:12345" & vbCrLf,
              "批量写入保留注释、顺序和键名，同时更新、删除和新增")
        Check(DstIniText.SetFlatValues(Batch, Changes) = Batch, "重复写入同批哈希不改变内容")
        Check(DstIniText.SetFlatValues("", Changes, OnlyIfKeyExists:=True) = "", "只更新已有键时不会新增哈希")
    End Sub

End Module
