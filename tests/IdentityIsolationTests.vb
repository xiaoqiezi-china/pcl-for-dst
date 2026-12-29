' 服务与账号身份隔离的纯逻辑回归测试。

Module IdentityIsolationTests

    Private Failed As Integer = 0
    Private Passed As Integer = 0

    Private Sub Check(Ok As Boolean, Name As String)
        If Ok Then
            Passed += 1
        Else
            Failed += 1
            Console.WriteLine("  [失败] " & Name)
        End If
    End Sub

    Sub Main()
        Console.OutputEncoding = Text.Encoding.UTF8
        Console.WriteLine("=== 服务身份隔离 ===")
        Dim ServiceA = DstIdentityCore.ServiceFingerprint("https://a.example/", "token-a")
        Dim ServiceA2 = DstIdentityCore.ServiceFingerprint("https://a.example", "token-a")
        Dim ServiceB = DstIdentityCore.ServiceFingerprint("https://b.example", "token-b")
        Dim SameUrlNewToken = DstIdentityCore.ServiceFingerprint("https://a.example", "token-new")
        Dim Account1 = DstIdentityCore.AccountFingerprint("user-1")
        Dim Account2 = DstIdentityCore.AccountFingerprint("user-2")

        Check(ServiceA = ServiceA2, "尾部斜杠不改变同一服务指纹")
        Check(ServiceA <> ServiceB, "不同服务指纹不同")
        Check(ServiceA <> SameUrlNewToken, "同地址换令牌也会使旧上下文失效")
        Check(Account1 <> Account2 AndAlso Account1 <> "", "不同账号指纹不同")
        Check(Not ServiceA.Contains("token") AndAlso Not Account1.Contains("user-1"),
              "指纹不泄露原始令牌或账号标识")

        Dim RequestA As New DstBotCallContext With {
            .ApiBase = "https://a.example",
            .ApiToken = "token-a",
            .UserKey = "user-1",
            .ServiceId = ServiceA,
            .AccountId = Account1,
            .BoundServiceId = ServiceA,
            .Generation = 1
        }
        Dim CurrentA As New DstBotCallContext With {
            .ApiBase = "https://a.example",
            .ApiToken = "token-a",
            .UserKey = "user-1",
            .ServiceId = ServiceA,
            .AccountId = Account1,
            .BoundServiceId = ServiceA,
            .Generation = 1
        }
        Check(DstIdentityCore.ContextMatches(RequestA, CurrentA), "相同服务账号代次匹配")
        Check(DstIdentityCore.AccountBoundToService(RequestA), "绑定标记与当前服务一致")
        Check(DstIdentityCore.CanUseCloud(True, True, False, CurrentA), "在线、启用且已绑定当前服务时允许云请求")
        Check(Not DstIdentityCore.CanUseCloud(False, True, False, CurrentA), "关闭同步时不访问云")
        Check(Not DstIdentityCore.CanUseCloud(True, False, False, CurrentA), "未配置服务时不访问云")
        Check(Not DstIdentityCore.CanUseCloud(True, True, True, CurrentA), "常规模式下不访问云")

        Dim ServiceChanged = Clone(CurrentA)
        ServiceChanged.ApiBase = "https://b.example"
        ServiceChanged.ServiceId = ServiceB
        ServiceChanged.Generation = 2
        Check(Not DstIdentityCore.ContextMatches(RequestA, ServiceChanged),
              "切换服务后旧请求过期")

        Dim TokenChanged = Clone(CurrentA)
        TokenChanged.ApiToken = "token-new"
        TokenChanged.ServiceId = SameUrlNewToken
        TokenChanged.Generation = 2
        Check(Not DstIdentityCore.ContextMatches(RequestA, TokenChanged),
              "同地址换令牌后旧请求过期")

        Dim AccountChanged = Clone(CurrentA)
        AccountChanged.UserKey = "user-2"
        AccountChanged.AccountId = Account2
        AccountChanged.Generation = 2
        Check(Not DstIdentityCore.ContextMatches(RequestA, AccountChanged),
              "切换账号后旧请求过期")

        Dim GenerationChanged = Clone(CurrentA)
        GenerationChanged.Generation = 2
        Check(Not DstIdentityCore.ContextMatches(RequestA, GenerationChanged),
              "身份代次递增后旧请求过期")

        ' 模拟 A 服务响应晚于 B 服务返回：只有当前 B 的上下文能写入界面状态。
        Dim RequestB = Clone(ServiceChanged)
        Check(Not DstIdentityCore.ContextMatches(RequestA, ServiceChanged) AndAlso
              DstIdentityCore.ContextMatches(RequestB, ServiceChanged),
              "乱序响应只接受当前服务结果")

        Dim Unbound = Clone(CurrentA)
        Unbound.UserKey = ""
        Unbound.AccountId = ""
        Check(Not DstIdentityCore.AccountBoundToService(Unbound),
              "解绑后账户上下文不能用于云请求")
        Dim OldBindingOnNewService = Clone(ServiceChanged)
        OldBindingOnNewService.UserKey = "user-1"
        OldBindingOnNewService.AccountId = Account1
        OldBindingOnNewService.BoundServiceId = ServiceA
        Check(Not DstIdentityCore.AccountBoundToService(OldBindingOnNewService),
              "旧服务绑定不能用于新服务")

        Console.WriteLine()
        Console.WriteLine($"通过 {Passed}，失败 {Failed}")
        Environment.ExitCode = If(Failed = 0, 0, 1)
    End Sub

    Private Function Clone(Source As DstBotCallContext) As DstBotCallContext
        Return New DstBotCallContext With {
            .ApiBase = Source.ApiBase,
            .ApiToken = Source.ApiToken,
            .UserKey = Source.UserKey,
            .ServiceId = Source.ServiceId,
            .AccountId = Source.AccountId,
            .BoundServiceId = Source.BoundServiceId,
            .Generation = Source.Generation
        }
    End Function

End Module
