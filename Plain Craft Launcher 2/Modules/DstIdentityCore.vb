Imports System.Security.Cryptography
Imports System.Text

''' <summary>一次异步请求所绑定的服务、账号和身份代次。</summary>
Public Class DstBotCallContext
    Public Property ApiBase As String = ""
    Public Property ApiToken As String = ""
    Public Property UserKey As String = ""
    Public Property ServiceId As String = ""
    Public Property AccountId As String = ""
    Public Property BoundServiceId As String = ""
    Public Property Generation As Long
End Class

''' <summary>
''' 服务/账号身份隔离的纯逻辑：地址、令牌或绑定账号任一变化，旧请求上下文立即失效。
''' 指纹只保存不可逆摘要，不把令牌或 user_key 写进日志。
''' </summary>
Public Module DstIdentityCore

    Public Function NormalizeApiBase(ApiUrl As String) As String
        Return If(ApiUrl, "").Trim().TrimEnd("/"c)
    End Function

    Public Function ServiceFingerprint(ApiUrl As String, ApiToken As String) As String
        Return ShortHash("service" & vbNullChar & NormalizeApiBase(ApiUrl) & vbNullChar & If(ApiToken, ""))
    End Function

    Public Function AccountFingerprint(UserKey As String) As String
        Dim Key As String = If(UserKey, "").Trim()
        If Key = "" Then Return ""
        Return ShortHash("account" & vbNullChar & Key)
    End Function

    Public Function ContextMatches(Request As DstBotCallContext, Current As DstBotCallContext) As Boolean
        If Request Is Nothing OrElse Current Is Nothing Then Return False
        Return Request.Generation = Current.Generation AndAlso
               String.Equals(Request.ServiceId, Current.ServiceId, StringComparison.Ordinal) AndAlso
               String.Equals(Request.AccountId, Current.AccountId, StringComparison.Ordinal)
    End Function

    ''' <summary>绑定标记为旧服务/空标记时不能用于新服务请求。</summary>
    Public Function AccountBoundToService(Context As DstBotCallContext) As Boolean
        If Context Is Nothing OrElse String.IsNullOrWhiteSpace(Context.UserKey) Then Return False
        Return String.Equals(Context.BoundServiceId, Context.ServiceId, StringComparison.Ordinal)
    End Function

    ''' <summary>任何自动/手动云请求前的统一门槛：开关、服务、常规模式和当前服务绑定必须同时满足。</summary>
    Public Function CanUseCloud(CloudEnabled As Boolean, HasService As Boolean, IsOffline As Boolean,
                                Context As DstBotCallContext) As Boolean
        Return CloudEnabled AndAlso HasService AndAlso Not IsOffline AndAlso
               Context IsNot Nothing AndAlso Not String.IsNullOrWhiteSpace(Context.ApiBase) AndAlso
               AccountBoundToService(Context)
    End Function

    Private Function ShortHash(Text As String) As String
        Using Sha As SHA256 = SHA256.Create()
            Dim Hash As Byte() = Sha.ComputeHash(Encoding.UTF8.GetBytes(Text))
            Return BitConverter.ToString(Hash, 0, 16).Replace("-", "").ToLowerInvariant()
        End Using
    End Function

End Module
