Imports System
Imports System.Collections.Generic
Imports System.Diagnostics
Imports System.IO
Imports System.Net
Imports System.Net.Sockets
Imports System.Text
Imports System.Threading
Imports System.Threading.Tasks

''' <summary>
''' DstPing 的本地协议回归测试。假服务器只监听回环地址，不访问外网。
''' </summary>
Module DstPingTests

    Private Const PongDelayMs As Integer = 120
    Private Const StatusDelayMs As Integer = 500

    Sub Main()
        TestPingMeasuresOnlyPongRoundTrip()
        TestMissingPongCannotLeaveConnectTiming()
        Console.WriteLine("DstPingTests 全部通过")
    End Sub

    Private Sub TestPingMeasuresOnlyPongRoundTrip()
        Using Server As New FakePingServer(False)
            '模拟一个不泵消息的 UI 上下文：只要内部误捕获 UI 上下文，探测就永远回不来。
            Dim PreviousContext = SynchronizationContext.Current
            SynchronizationContext.SetSynchronizationContext(New NonPumpingSynchronizationContext())
            Dim ProbeTask As Task(Of DstPing.PingResult)
            Dim Completed As Boolean
            Try
                Dim Watch = Stopwatch.StartNew()
                ProbeTask = DstPing.ProbeAsync("127.0.0.1", Server.Port, 5000)
                Dim ReturnDelay = Watch.ElapsedMilliseconds
                Assert(ReturnDelay < 100, $"ProbeAsync 调用阻塞了调用线程 {ReturnDelay} ms")
                Completed = ProbeTask.Wait(3000)
            Finally
                SynchronizationContext.SetSynchronizationContext(PreviousContext)
            End Try

            Assert(Completed, "探测误捕获了 UI 上下文，UI 没有继续泵消息时无法完成")
            Dim Result = ProbeTask.GetAwaiter().GetResult()
            Assert(Result.PingMs >= 80, $"没有测到服务端真实延迟，结果为 {Result.PingMs} ms")
            '状态响应故意拖慢 500 ms；真实 Pong 往返只有约 120 ms，旧实现会报错或报建连耗时。
            Assert(Result.PingMs < 400, $"状态 JSON 耗时被算进了 Ping：{Result.PingMs} ms")
            Assert(Result.OnlinePlayers = 7 AndAlso Result.MaxPlayers = 20, "状态响应中的玩家人数解析错误")
            Assert(Result.Error = "", "成功探测不应附带错误：" & Result.Error)
        End Using
    End Sub

    Private Sub TestMissingPongCannotLeaveConnectTiming()
        Using Server As New FakePingServer(True)
            Dim Task = DstPing.ProbeAsync("127.0.0.1", Server.Port, 2000)
            Dim Result = Task.GetAwaiter().GetResult()
            Assert(Result.PingMs = -1, $"没收到 Pong 却留下了假延迟：{Result.PingMs} ms")
            Assert(Result.Error <> "", "缺少 Pong 时应返回明确错误")
        End Using
    End Sub

    Private Sub Assert(Condition As Boolean, Message As String)
        If Not Condition Then Throw New Exception("断言失败：" & Message)
    End Sub

    ''' <summary>最小 Minecraft SLP 服务端；可分别放慢状态响应和 Pong，用来区分二者耗时。</summary>
    Private Class FakePingServer
        Implements IDisposable

        Private ReadOnly Listener As TcpListener
        Private ReadOnly ServerTask As Task
        Private ReadOnly CloseAfterStatus As Boolean

        Public ReadOnly Property Port As Integer

        Public Sub New(CloseAfterStatus As Boolean)
            Me.CloseAfterStatus = CloseAfterStatus
            Listener = New TcpListener(IPAddress.Loopback, 0)
            Listener.Start()
            Port = DirectCast(Listener.LocalEndpoint, IPEndPoint).Port
            ServerTask = Task.Run(AddressOf Serve)
        End Sub

        Private Sub Serve()
            Using Client = Listener.AcceptTcpClient()
                Client.NoDelay = True
                Using Stream = Client.GetStream()
                    ReadPacket(Stream) '握手
                    ReadPacket(Stream) '状态请求
                    Thread.Sleep(StatusDelayMs)
                    WriteStatus(Stream)
                    If CloseAfterStatus Then Return

                    For Sample As Integer = 0 To 2
                        Dim Request = ReadPacket(Stream)
                        Dim Cursor = New ByteCursor(Request)
                        If Cursor.ReadVarInt() <> 1 Then Return
                        Dim Payload = Cursor.ReadInt64()
                        Thread.Sleep(PongDelayMs)
                        WritePong(Stream, Payload)
                    Next
                End Using
            End Using
        End Sub

        Private Shared Sub WriteStatus(Stream As NetworkStream)
            Dim Json = "{""version"":{""name"":""1.20.1""}," &
                       """players"":{""max"":20,""online"":7,""sample"":[{""name"":""Alex""}]}}"
            Dim Body As New List(Of Byte)
            AppendVarInt(Body, 0)
            AppendString(Body, Json)
            WritePacket(Stream, Frame(Body))
        End Sub

        Private Shared Sub WritePong(Stream As NetworkStream, Payload As Long)
            Dim Body As New List(Of Byte)
            AppendVarInt(Body, 1)
            For Shift As Integer = 56 To 0 Step -8
                Body.Add(CByte((Payload >> Shift) And &HFFL))
            Next
            WritePacket(Stream, Frame(Body))
        End Sub

        Private Shared Function ReadPacket(Stream As NetworkStream) As Byte()
            Dim Length = ReadVarInt(Stream)
            If Length <= 0 OrElse Length > 2097152 Then Throw New InvalidDataException("测试服务端收到异常包")
            Dim Body(Length - 1) As Byte
            Dim Got As Integer = 0
            Do While Got < Body.Length
                Dim Count = Stream.Read(Body, Got, Body.Length - Got)
                If Count <= 0 Then Throw New EndOfStreamException("客户端提前断开")
                Got += Count
            Loop
            Return Body
        End Function

        Private Shared Function ReadVarInt(Stream As NetworkStream) As Integer
            Dim Value As Integer = 0
            For Index As Integer = 0 To 4
                Dim B = Stream.ReadByte()
                If B < 0 Then Throw New EndOfStreamException("客户端提前断开")
                Value = Value Or ((B And &H7F) << (Index * 7))
                If (B And &H80) = 0 Then Return Value
            Next
            Throw New InvalidDataException("VarInt 过长")
        End Function

        Private Shared Sub WritePacket(Stream As NetworkStream, Packet As Byte())
            Stream.Write(Packet, 0, Packet.Length)
            Stream.Flush()
        End Sub

        Private Shared Sub AppendVarInt(Bytes As List(Of Byte), Value As Integer)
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

        Private Shared Function Frame(Body As List(Of Byte)) As Byte()
            Dim Result As New List(Of Byte)
            AppendVarInt(Result, Body.Count)
            Result.AddRange(Body)
            Return Result.ToArray()
        End Function

        Public Sub Dispose() Implements IDisposable.Dispose
            Listener.Stop()
            Try
                ServerTask.Wait(2000)
            Catch ex As AggregateException
                '探测失败用例中客户端会提前关闭，测试服务端读流异常属于预期情况。
            End Try
        End Sub

        Private Class ByteCursor
            Private ReadOnly Data As Byte()
            Private Position As Integer

            Public Sub New(Data As Byte())
                Me.Data = Data
            End Sub

            Public Function ReadVarInt() As Integer
                Dim Value As Integer = 0
                For Index As Integer = 0 To 4
                    Dim B = Data(Position)
                    Position += 1
                    Value = Value Or ((CInt(B) And &H7F) << (Index * 7))
                    If (B And &H80) = 0 Then Return Value
                Next
                Throw New InvalidDataException("VarInt 过长")
            End Function

            Public Function ReadInt64() As Long
                Dim Value As Long = 0
                For Index As Integer = 0 To 7
                    Value = (Value << 8) Or CLng(Data(Position))
                    Position += 1
                Next
                Return Value
            End Function
        End Class
    End Class

    ''' <summary>只接收 Post 而不执行的上下文，用来验证探测链路完全不依赖调用线程继续工作。</summary>
    Private Class NonPumpingSynchronizationContext
        Inherits SynchronizationContext

        Public Overrides Sub Post(Callback As SendOrPostCallback, State As Object)
            '故意丢弃；正确的探测续体应通过 ConfigureAwait(False) 在线程池上运行。
        End Sub
    End Class

End Module
