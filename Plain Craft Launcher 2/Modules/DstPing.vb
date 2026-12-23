Imports System
Imports System.Collections.Generic
Imports System.Diagnostics
Imports System.IO
Imports System.Net.Sockets
Imports System.Text
Imports System.Threading
Imports System.Threading.Tasks

''' <summary>
''' Minecraft Server List Ping 协议的极简实现（1.7+ 全版本兼容）。
''' 延迟只统计 Ping 请求到对应 Pong 的往返；DNS、建连和状态 JSON 不参与计时，并多次采样排除调度抖动。
''' </summary>
Friend Class DstPing

    Public Class PingResult
        ''' <summary>协议往返延迟毫秒。-1 = 尚未得到可信结果或失败。</summary>
        Public Property PingMs As Integer = -1
        ''' <summary>当前在线人数。-1 = 未知。</summary>
        Public Property OnlinePlayers As Integer = -1
        ''' <summary>最大人数。-1 = 未知。</summary>
        Public Property MaxPlayers As Integer = -1
        ''' <summary>在线玩家列表（可能为空，MOTD 里带 anonymous 时已转义）。</summary>
        Public Property Players As New List(Of String)
        ''' <summary>服务器版本名。</summary>
        Public Property Version As String = ""
        ''' <summary>失败原因。</summary>
        Public Property [Error] As String = ""
    End Class

    '同时探测太多服务器会在首次启动时争抢解析器和线程池。这里限制并发，排队等待不计入网络超时。
    Private Const MaxConcurrentProbes As Integer = 4
    '调度器偶尔会晚唤醒接收线程；取多次完整 Ping/Pong 中最小的值，排除这类只会让结果偏大的噪声。
    Private Const PingSampleCount As Integer = 3
    Private Const MaxPacketLength As Integer = 2097160
    Private Const MaxJsonLength As Integer = 2097152

    Private Shared ReadOnly ProbeSlots As New SemaphoreSlim(MaxConcurrentProbes, MaxConcurrentProbes)

    ''' <summary>
    ''' 对 host:port 做一次完整的握手、状态查询和 Ping/Pong。
    ''' 这是纯异步实现；等待并发名额、DNS、建连、读写都不会阻断调用线程。
    ''' 只有收到和请求内容一致的 Pong 才返回延迟，其余情况 PingMs 一律为 -1。
    ''' </summary>
    Public Shared Async Function ProbeAsync(Host As String, Port As Integer, Optional TimeoutMs As Integer = 5000) As Task(Of PingResult)
        Dim R As New PingResult
        If String.IsNullOrWhiteSpace(Host) Then
            R.Error = "地址为空"
            Return R
        End If
        If Port < 1 OrElse Port > 65535 Then
            R.Error = "端口无效"
            Return R
        End If

        '即使调用方误把这里放在 UI 线程上，也要先返回，不能在创建探测任务时同步触发 DNS/建连。
        '不能只写 Task.Yield：它会捕获 UI 上下文，续体仍可能在 UI 线程上调用 ConnectAsync。
        Await Task.Run(Function() True).ConfigureAwait(False)
        Await ProbeSlots.WaitAsync().ConfigureAwait(False)
        Try
            Return Await ProbeCoreAsync(Host, Port, Math.Max(1, TimeoutMs)).ConfigureAwait(False)
        Finally
            ProbeSlots.Release()
        End Try
    End Function

    Private Shared Async Function ProbeCoreAsync(Host As String, Port As Integer, TimeoutMs As Integer) As Task(Of PingResult)
        Dim R As New PingResult
        Dim Deadline = Stopwatch.StartNew()
        Try
            Using Client As New TcpClient()
                'ConnectAsync 的耗时包含 DNS、TCP 握手和冷启动排队，均不属于 Minecraft 的显示延迟。
                Await WithTimeoutAsync(Client.ConnectAsync(Host, Port), TimeoutMs, "连接超时").ConfigureAwait(False)
                Client.NoDelay = True
                Using Stream = Client.GetStream()
                    Dim Handshake As New List(Of Byte)
                    AppendVarInt(Handshake, 0)             '包 ID
                    AppendVarInt(Handshake, -1)            '未知协议版本由服务端按名称探测
                    AppendString(Handshake, Host)
                    AppendUShort(Handshake, Port)
                    AppendVarInt(Handshake, 1)             '下一状态：status
                    Await WriteRawAsync(Stream, Frame(Handshake), Deadline, TimeoutMs).ConfigureAwait(False)

                    Dim StatusRequest As New List(Of Byte)
                    AppendVarInt(StatusRequest, 0)
                    Await WriteRawAsync(Stream, Frame(StatusRequest), Deadline, TimeoutMs).ConfigureAwait(False)

                    Dim StatusPacket = Await ReadPacketAsync(Stream, Deadline, TimeoutMs).ConfigureAwait(False)
                    Dim Status = New PacketCursor(StatusPacket)
                    If Status.ReadVarInt() <> 0 Then Throw New InvalidDataException("状态响应包类型异常")
                    Dim JsonLength = Status.ReadVarInt()
                    If JsonLength <= 0 OrElse JsonLength > MaxJsonLength Then Throw New InvalidDataException("字符串长度异常")
                    Dim Json = Encoding.UTF8.GetString(Status.ReadBytes(JsonLength))
                    ParseJson(Json, R)
                    If R.Error <> "" Then Return R

                    Dim BestTicks As Long = -1
                    Dim CompletedSamples As Integer = 0
                    For SampleIndex As Integer = 0 To PingSampleCount - 1
                        Try
                            Dim RoundTripTicks = Await ExchangePingAsync(Stream, Deadline, TimeoutMs, SampleIndex).ConfigureAwait(False)
                            If BestTicks < 0 OrElse RoundTripTicks < BestTicks Then BestTicks = RoundTripTicks
                            CompletedSamples += 1
                        Catch ex As Exception When CompletedSamples > 0
                            '少数代理只回一次 Pong；已经拿到完整样本时保留它，绝不能用建连或状态耗时凑数。
                            Exit For
                        End Try
                    Next

                    If BestTicks < 0 Then Throw New InvalidDataException("服务器未返回匹配的 Pong")
                    '向上取整且最小值固定为 1，避免把极快的本机回环显示成 0 ms。
                    R.PingMs = Math.Max(1, CInt(Math.Ceiling(BestTicks * 1000.0 / Stopwatch.Frequency)))
                    Return R
                End Using
            End Using
        Catch ex As Exception
            '连接成功、甚至读到了状态 JSON 都不等于得到了延迟；任何一步失败都不能留下旧值或建连耗时。
            R.PingMs = -1
            R.Error = DescribeError(ex)
            Return R
        End Try
    End Function

    Private Shared Async Function ExchangePingAsync(Stream As NetworkStream, Deadline As Stopwatch,
                                                    TimeoutMs As Integer, SampleIndex As Integer) As Task(Of Long)
        'Ping 载荷由服务端原样返回。时间戳只用于校验回包，不参与延迟计算。
        Dim Payload = Stopwatch.GetTimestamp() Xor (CLng(SampleIndex + 1) << 32)
        Dim Body As New List(Of Byte)
        AppendVarInt(Body, 1)
        AppendInt64(Body, Payload)
        Dim Packet = Frame(Body)

        '从交给网络栈发送开始计时，到包含同一个载荷的完整 Pong 为止；这段时间才是协议往返延迟。
        Dim Started = Stopwatch.GetTimestamp()
        Await WriteRawAsync(Stream, Packet, Deadline, TimeoutMs).ConfigureAwait(False)
        Dim PongPacket = Await ReadPacketAsync(Stream, Deadline, TimeoutMs).ConfigureAwait(False)
        Dim Finished = Stopwatch.GetTimestamp()

        Dim Pong = New PacketCursor(PongPacket)
        If Pong.ReadVarInt() <> 1 OrElse Pong.Remaining <> 8 Then Throw New InvalidDataException("Pong 包格式异常")
        If Pong.ReadInt64() <> Payload Then Throw New InvalidDataException("Pong 载荷不匹配")
        Return Math.Max(0L, Finished - Started)
    End Function

    ''' <summary>解析 status 响应 JSON，只取我们关心的字段。</summary>
    Private Shared Sub ParseJson(Json As String, R As PingResult)
        Try
            Dim Obj As Newtonsoft.Json.Linq.JObject = Newtonsoft.Json.Linq.JObject.Parse(Json)
            Dim Ver = TryCast(Obj("version"), Newtonsoft.Json.Linq.JObject)
            If Ver IsNot Nothing Then
                R.Version = If(Ver("name"), "").ToString()
            End If
            Dim Players = TryCast(Obj("players"), Newtonsoft.Json.Linq.JObject)
            If Players IsNot Nothing Then
                TrySetPlayerCount(Players("online"), R.OnlinePlayers)
                TrySetPlayerCount(Players("max"), R.MaxPlayers)
                Dim Sample = TryCast(Players("sample"), Newtonsoft.Json.Linq.JArray)
                If Sample IsNot Nothing Then
                    For Each Item As Newtonsoft.Json.Linq.JToken In Sample
                        Dim Player = TryCast(Item, Newtonsoft.Json.Linq.JObject)
                        If Player Is Nothing Then Continue For
                        Dim N = If(Player("name"), "").ToString().Trim()
                        If N = "" Then Continue For
                        'anonymous player 是正版离线名，统一转义
                        If N.ToLower().StartsWith("anonymous player") Then
                            '格式 "Anonymous Player ***b2f3"，取后 4 位显示 匿名(b2f3)
                            Dim Hash = ""
                            Dim Star = N.LastIndexOf("*"c)
                            If Star >= 0 AndAlso Star + 1 < N.Length Then Hash = N.Substring(Star + 1)
                            R.Players.Add(If(Hash <> "", $"匿名({Hash})", "匿名"))
                        Else
                            R.Players.Add(N)
                        End If
                    Next
                End If
            End If
        Catch ex As Exception
            R.Error = "响应解析失败"
        End Try
    End Sub

    ''' <summary>人数只是可选的展示信息；字段缺失、为 null 或类型异常都不能影响已经成功的 Ping。</summary>
    Private Shared Sub TrySetPlayerCount(Token As Newtonsoft.Json.Linq.JToken, ByRef Target As Integer)
        If Token Is Nothing OrElse Token.Type = Newtonsoft.Json.Linq.JTokenType.Null Then Return
        Dim Parsed As Long
        If Long.TryParse(Token.ToString(), Globalization.NumberStyles.Integer,
                          Globalization.CultureInfo.InvariantCulture, Parsed) AndAlso
           Parsed >= 0 AndAlso Parsed <= Integer.MaxValue Then
            Target = CInt(Parsed)
        End If
    End Sub

#Region "异步网络与超时"

    Private Shared Function RemainingMs(Deadline As Stopwatch, TimeoutMs As Integer) As Integer
        Return TimeoutMs - CInt(Math.Min(Integer.MaxValue, Deadline.ElapsedMilliseconds))
    End Function

    Private Shared Async Function WithTimeoutAsync(Operation As Task, TimeoutMs As Integer, Message As String) As Task
        If TimeoutMs <= 0 Then Throw New TimeoutException(Message)
        If Operation.IsCompleted Then
            Await Operation.ConfigureAwait(False)
            Return
        End If
        Dim Delay = Task.Delay(TimeoutMs)
        If Await Task.WhenAny(Operation, Delay).ConfigureAwait(False) IsNot Operation Then Throw New TimeoutException(Message)
        Await Operation.ConfigureAwait(False)
    End Function

    Private Shared Async Function WithTimeoutAsync(Of T)(Operation As Task(Of T), TimeoutMs As Integer, Message As String) As Task(Of T)
        If TimeoutMs <= 0 Then Throw New TimeoutException(Message)
        If Operation.IsCompleted Then Return Await Operation.ConfigureAwait(False)
        Dim Delay = Task.Delay(TimeoutMs)
        If Await Task.WhenAny(Operation, Delay).ConfigureAwait(False) IsNot Operation Then Throw New TimeoutException(Message)
        Return Await Operation.ConfigureAwait(False)
    End Function

    Private Shared Async Function WriteRawAsync(Stream As NetworkStream, Bytes As Byte(), Deadline As Stopwatch,
                                                TimeoutMs As Integer) As Task
        Await WithTimeoutAsync(Stream.WriteAsync(Bytes, 0, Bytes.Length),
                               RemainingMs(Deadline, TimeoutMs), "发送请求超时").ConfigureAwait(False)
    End Function

    Private Shared Async Function ReadPacketAsync(Stream As NetworkStream, Deadline As Stopwatch,
                                                  TimeoutMs As Integer) As Task(Of Byte())
        Dim PacketLength = Await ReadVarIntAsync(Stream, Deadline, TimeoutMs).ConfigureAwait(False)
        If PacketLength <= 0 OrElse PacketLength > MaxPacketLength Then Throw New InvalidDataException("数据包长度异常")
        Dim Body(PacketLength - 1) As Byte
        Await ReadExactlyAsync(Stream, Body, Deadline, TimeoutMs).ConfigureAwait(False)
        Return Body
    End Function

    Private Shared Async Function ReadVarIntAsync(Stream As NetworkStream, Deadline As Stopwatch,
                                                  TimeoutMs As Integer) As Task(Of Integer)
        Dim Value As Integer = 0
        For Index As Integer = 0 To 4
            Dim One(0) As Byte
            Dim Count = Await WithTimeoutAsync(Stream.ReadAsync(One, 0, 1),
                                               RemainingMs(Deadline, TimeoutMs), "读取响应超时").ConfigureAwait(False)
            If Count = 0 Then Throw New EndOfStreamException("读取 VarInt 时流结束")
            Dim B = One(0)
            Value = Value Or ((CInt(B) And &H7F) << (Index * 7))
            If (B And &H80) = 0 Then Return Value
        Next
        Throw New InvalidDataException("VarInt 过长")
    End Function

    Private Shared Async Function ReadExactlyAsync(Stream As NetworkStream, Buffer As Byte(), Deadline As Stopwatch,
                                                   TimeoutMs As Integer) As Task
        Dim Got As Integer = 0
        Do While Got < Buffer.Length
            Dim Count = Await WithTimeoutAsync(Stream.ReadAsync(Buffer, Got, Buffer.Length - Got),
                                               RemainingMs(Deadline, TimeoutMs), "读取响应超时").ConfigureAwait(False)
            If Count = 0 Then Throw New EndOfStreamException("读取响应时流结束")
            Got += Count
        Loop
    End Function

    Private Shared Function DescribeError(ex As Exception) As String
        If TypeOf ex Is TimeoutException Then Return "响应超时"
        If TypeOf ex Is InvalidDataException Then Return "响应数据异常"
        If TypeOf ex Is EndOfStreamException Then Return "连接已中断"
        If TypeOf ex Is SocketException Then Return "连接超时或无法连接"
        Return "探测失败"
    End Function

#End Region

#Region "协议编解码"

    Private Shared Sub AppendVarInt(Bytes As List(Of Byte), Value As Integer)
        '协议里的“-1”（未知协议版本）在 VarInt 里是 5 字节的无符号 0xFFFFFFFF。
        Dim Unsigned As Long = CLng(Value) And &HFFFFFFFFL
        Do
            Dim B = CByte(Unsigned And &H7FL)
            Unsigned >>= 7
            If Unsigned <> 0 Then B = CByte(B Or &H80)
            Bytes.Add(B)
        Loop While Unsigned <> 0
    End Sub

    Private Shared Sub AppendString(Bytes As List(Of Byte), Value As String)
        Dim Data = Encoding.UTF8.GetBytes(Value)
        AppendVarInt(Bytes, Data.Length)
        Bytes.AddRange(Data)
    End Sub

    Private Shared Sub AppendUShort(Bytes As List(Of Byte), Value As Integer)
        Bytes.Add(CByte((Value >> 8) And &HFF))
        Bytes.Add(CByte(Value And &HFF))
    End Sub

    Private Shared Sub AppendInt64(Bytes As List(Of Byte), Value As Long)
        For Shift As Integer = 56 To 0 Step -8
            Bytes.Add(CByte((Value >> Shift) And &HFFL))
        Next
    End Sub

    Private Shared Function Frame(Body As List(Of Byte)) As Byte()
        Dim Result As New List(Of Byte)
        AppendVarInt(Result, Body.Count)
        Result.AddRange(Body)
        Return Result.ToArray()
    End Function

    Private Class PacketCursor
        Private ReadOnly Data As Byte()
        Private Position As Integer

        Public Sub New(Packet As Byte())
            Data = Packet
        End Sub

        Public ReadOnly Property Remaining As Integer
            Get
                Return Data.Length - Position
            End Get
        End Property

        Public Function ReadVarInt() As Integer
            Dim Value As Integer = 0
            For Index As Integer = 0 To 4
                If Position >= Data.Length Then Throw New EndOfStreamException("VarInt 不完整")
                Dim B = Data(Position)
                Position += 1
                Value = Value Or ((CInt(B) And &H7F) << (Index * 7))
                If (B And &H80) = 0 Then Return Value
            Next
            Throw New InvalidDataException("VarInt 过长")
        End Function

        Public Function ReadBytes(Length As Integer) As Byte()
            If Length < 0 OrElse Length > Remaining Then Throw New EndOfStreamException("字段长度超出数据包")
            Dim Result(Length - 1) As Byte
            Buffer.BlockCopy(Data, Position, Result, 0, Length)
            Position += Length
            Return Result
        End Function

        Public Function ReadInt64() As Long
            If Remaining < 8 Then Throw New EndOfStreamException("Int64 不完整")
            Dim Value As Long = 0
            For Index As Integer = 0 To 7
                Value = (Value << 8) Or CLng(Data(Position))
                Position += 1
            Next
            Return Value
        End Function
    End Class

#End Region

End Class
