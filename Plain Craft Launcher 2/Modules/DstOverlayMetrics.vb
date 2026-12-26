Imports System.Diagnostics
Imports System.Net.NetworkInformation
Imports System.Runtime.InteropServices
Imports System.Threading

''' <summary>一次系统监控采样。百分比失败时为 -1，网速单位为 Byte/s。</summary>
Friend Class DstOverlayMetricsSnapshot
    Public ReadOnly CpuPercent As Integer
    Public ReadOnly GpuPercent As Integer
    Public ReadOnly MemoryPercent As Integer
    Public ReadOnly UploadBytesPerSecond As Double
    Public ReadOnly DownloadBytesPerSecond As Double

    Public Sub New(Cpu As Integer, Gpu As Integer, Memory As Integer, Upload As Double, Download As Double)
        CpuPercent = Cpu
        GpuPercent = Gpu
        MemoryPercent = Memory
        UploadBytesPerSecond = Upload
        DownloadBytesPerSecond = Download
    End Sub
End Class

''' <summary>
''' 游戏悬浮窗后台采样器：CPU 用 GetSystemTimes，内存复用物理内存快照，
''' 网络用网卡累计字节差，GPU 用 Windows 的 GPU Engine PDH 通配计数器。
''' 每 1 秒更新一次缓存，绝不在 WPF UI 线程上做系统查询。
''' </summary>
Friend NotInheritable Class DstOverlayMetricsSampler
    Implements IDisposable

    Private ReadOnly StopSignal As New ManualResetEventSlim(False)
    Private ReadOnly StateLock As New Object
    Private ReadOnly WorkerThread As Thread
    Private ReadOnly GpuWorkerThread As Thread = Nothing
    Private ReadOnly GpuLock As New Object
    Private ReadOnly SampleCpu As Boolean
    Private ReadOnly SampleGpu As Boolean
    Private ReadOnly SampleMemory As Boolean
    Private ReadOnly SampleNetwork As Boolean
    Private _GpuPercent As Integer = -1
    Private _Latest As New DstOverlayMetricsSnapshot(-1, -1, -1, 0, 0)

    Public Sub New(SampleCpu As Boolean, SampleGpu As Boolean, SampleMemory As Boolean, SampleNetwork As Boolean)
        Me.SampleCpu = SampleCpu
        Me.SampleGpu = SampleGpu
        Me.SampleMemory = SampleMemory
        Me.SampleNetwork = SampleNetwork
        WorkerThread = New Thread(AddressOf SampleLoop) With {
            .IsBackground = True,
            .Name = "DPCL Overlay Metrics"
        }
        WorkerThread.Start()
        If SampleGpu Then
            GpuWorkerThread = New Thread(AddressOf GpuSampleLoop) With {
                .IsBackground = True,
                .Name = "DPCL Overlay GPU Metrics"
            }
            GpuWorkerThread.Start()
        End If
    End Sub

    Public ReadOnly Property Latest As DstOverlayMetricsSnapshot
        Get
            SyncLock StateLock
                Return _Latest
            End SyncLock
        End Get
    End Property

    Private Sub Publish(Snapshot As DstOverlayMetricsSnapshot)
        SyncLock StateLock
            _Latest = Snapshot
        End SyncLock
    End Sub

    Private Sub SampleLoop()
        Dim PreviousCpu As CpuTimes = ReadCpuTimes()
        Dim PreviousNetwork As NetworkTotals = ReadNetworkTotals()
        Dim SampleClock = Stopwatch.StartNew()
        Try
            While Not StopSignal.Wait(1000)
                Dim CurrentCpu As CpuTimes = ReadCpuTimes()
                Dim CurrentNetwork As NetworkTotals = If(SampleNetwork, ReadNetworkTotals(), PreviousNetwork)
                Dim ElapsedSeconds As Double = Math.Max(0.001, SampleClock.Elapsed.TotalSeconds)
                Dim CpuPercent As Integer = If(SampleCpu, CalculateCpuPercent(PreviousCpu, CurrentCpu), -1)
                Dim GpuPercent As Integer = If(SampleGpu, CurrentGpuPercent(), -1)
                Dim MemoryPercent As Integer = -1
                If SampleMemory Then
                    Dim Memory As DstMemorySnapshot = DstMemoryCore.GetSnapshot()
                    If Memory IsNot Nothing Then MemoryPercent = Memory.LoadPercent
                End If
                Dim Upload As Double = If(SampleNetwork, Math.Max(0, (CurrentNetwork.Sent - PreviousNetwork.Sent) / ElapsedSeconds), 0)
                Dim Download As Double = If(SampleNetwork, Math.Max(0, (CurrentNetwork.Received - PreviousNetwork.Received) / ElapsedSeconds), 0)
                Publish(New DstOverlayMetricsSnapshot(CpuPercent, GpuPercent, MemoryPercent, Upload, Download))
                PreviousCpu = CurrentCpu
                PreviousNetwork = CurrentNetwork
                SampleClock.Restart()
            End While
        Catch ex As Exception
            Logger.Warn(ex, "悬浮窗系统监控采样停止")
        End Try
    End Sub

    Private Function CurrentGpuPercent() As Integer
        SyncLock GpuLock
            Return _GpuPercent
        End SyncLock
    End Function

    Private Sub GpuSampleLoop()
        Try
            If Not InitGpuQuery() Then Return
            While Not StopSignal.Wait(1000)
                Dim Value As Integer = ReadGpuPercent()
                SyncLock GpuLock
                    _GpuPercent = Value
                End SyncLock
            End While
        Catch ex As Exception
            Logger.Warn(ex, "悬浮窗 GPU 监控采样停止")
        Finally
            CloseGpuQuery()
        End Try
    End Sub

    Public Sub Dispose() Implements IDisposable.Dispose
        '只发停止信号；GPU/PDH 初始化有时需要数秒，不能在 UI 线程同步等线程退出。
        StopSignal.Set()
    End Sub

#Region "CPU / 网络 / 内存"

    <StructLayout(LayoutKind.Sequential)>
    Private Structure NativeFileTime
        Public Low As UInteger
        Public High As UInteger
    End Structure

    Private Structure CpuTimes
        Public Idle As ULong
        Public Kernel As ULong
        Public User As ULong
    End Structure

    Private Structure NetworkTotals
        Public Sent As Long
        Public Received As Long
    End Structure

    <DllImport("kernel32.dll", SetLastError:=True)>
    Private Shared Function GetSystemTimes(ByRef IdleTime As NativeFileTime, ByRef KernelTime As NativeFileTime, ByRef UserTime As NativeFileTime) As Boolean
    End Function

    Private Shared Function FileTimeValue(Time As NativeFileTime) As ULong
        Return (CULng(Time.High) << 32) Or CULng(Time.Low)
    End Function

    Private Shared Function ReadCpuTimes() As CpuTimes
        Dim Idle As NativeFileTime, Kernel As NativeFileTime, User As NativeFileTime
        If Not GetSystemTimes(Idle, Kernel, User) Then Return Nothing
        Return New CpuTimes With {
            .Idle = FileTimeValue(Idle),
            .Kernel = FileTimeValue(Kernel),
            .User = FileTimeValue(User)
        }
    End Function

    Private Shared Function CalculateCpuPercent(Previous As CpuTimes, Current As CpuTimes) As Integer
        If Current.Kernel = 0 AndAlso Current.User = 0 Then Return -1
        If Previous.Kernel = 0 AndAlso Previous.User = 0 Then Return -1
        Dim IdleDelta As ULong = If(Current.Idle >= Previous.Idle, Current.Idle - Previous.Idle, 0UL)
        Dim KernelDelta As ULong = If(Current.Kernel >= Previous.Kernel, Current.Kernel - Previous.Kernel, 0UL)
        Dim UserDelta As ULong = If(Current.User >= Previous.User, Current.User - Previous.User, 0UL)
        Dim Total As ULong = KernelDelta + UserDelta
        If Total = 0 Then Return -1
        Dim Busy As ULong = If(Total > IdleDelta, Total - IdleDelta, 0UL)
        Return CInt(Math.Max(0, Math.Min(100, Math.Round(Busy * 100.0 / Total))))
    End Function

    Private Shared Function ReadNetworkTotals() As NetworkTotals
        Dim Total As New NetworkTotals
        Try
            For Each Adapter As NetworkInterface In NetworkInterface.GetAllNetworkInterfaces()
                If Adapter.OperationalStatus <> OperationalStatus.Up OrElse
                   Adapter.NetworkInterfaceType = NetworkInterfaceType.Loopback OrElse
                   Adapter.NetworkInterfaceType = NetworkInterfaceType.Tunnel Then Continue For
                Try
                    Dim Stats = Adapter.GetIPStatistics()
                    Total.Sent += Stats.BytesSent
                    Total.Received += Stats.BytesReceived
                Catch
                End Try
            Next
        Catch
        End Try
        Return Total
    End Function

#End Region

#Region "GPU（PDH GPU Engine）"

    Private Const PdhMoreData As UInteger = &H800007D2UI
    Private Const PdhFmtDouble As UInteger = &H00000200UI
    Private Const PdhCStatusValidData As UInteger = 0
    Private Const PdhCStatusNewData As UInteger = 1

    <StructLayout(LayoutKind.Explicit)>
    Private Structure PdhFormattedCounterValue
        <FieldOffset(0)> Public CStatus As UInteger
        <FieldOffset(8)> Public DoubleValue As Double
    End Structure

    <StructLayout(LayoutKind.Sequential)>
    Private Structure PdhFormattedCounterValueItem
        Public Name As IntPtr
        Public Value As PdhFormattedCounterValue
    End Structure

    <DllImport("pdh.dll", EntryPoint:="PdhOpenQueryW", CharSet:=CharSet.Unicode)>
    Private Shared Function PdhOpenQuery(DataSource As String, UserData As IntPtr, ByRef Query As IntPtr) As UInteger
    End Function
    <DllImport("pdh.dll", EntryPoint:="PdhAddEnglishCounterW", CharSet:=CharSet.Unicode)>
    Private Shared Function PdhAddEnglishCounter(Query As IntPtr, Path As String, UserData As IntPtr, ByRef Counter As IntPtr) As UInteger
    End Function
    <DllImport("pdh.dll")>
    Private Shared Function PdhCollectQueryData(Query As IntPtr) As UInteger
    End Function
    <DllImport("pdh.dll", EntryPoint:="PdhGetFormattedCounterArrayW", CharSet:=CharSet.Unicode)>
    Private Shared Function PdhGetFormattedCounterArray(Counter As IntPtr, Format As UInteger,
                                                       ByRef BufferSize As UInteger, ByRef ItemCount As UInteger,
                                                       Buffer As IntPtr) As UInteger
    End Function
    <DllImport("pdh.dll")>
    Private Shared Function PdhRemoveCounter(Counter As IntPtr) As UInteger
    End Function
    <DllImport("pdh.dll")>
    Private Shared Function PdhCloseQuery(Query As IntPtr) As UInteger
    End Function

    Private _GpuQuery As IntPtr
    Private _GpuCounter As IntPtr

    Private Function InitGpuQuery() As Boolean
        Try
            If PdhOpenQuery(Nothing, IntPtr.Zero, _GpuQuery) <> 0 Then Return False
            If PdhAddEnglishCounter(_GpuQuery, "\GPU Engine(*)\Utilization Percentage", IntPtr.Zero, _GpuCounter) <> 0 Then
                CloseGpuQuery()
                Return False
            End If
            '先收集一次作为基线，下一次收集才会产生区间利用率。
            If PdhCollectQueryData(_GpuQuery) <> 0 Then
                CloseGpuQuery()
                Return False
            End If
            Return True
        Catch
            CloseGpuQuery()
            Return False
        End Try
    End Function

    Private Function ReadGpuPercent() As Integer
        If _GpuQuery = IntPtr.Zero OrElse _GpuCounter = IntPtr.Zero Then Return -1
        Try
            If PdhCollectQueryData(_GpuQuery) <> 0 Then Return -1
            Dim BufferSize As UInteger = 0
            Dim ItemCount As UInteger = 0
            Dim Status = PdhGetFormattedCounterArray(_GpuCounter, PdhFmtDouble, BufferSize, ItemCount, IntPtr.Zero)
            If Status <> PdhMoreData AndAlso Status <> 0 Then Return -1
            If ItemCount = 0 OrElse BufferSize = 0 Then Return 0
            Dim Buffer As IntPtr = Marshal.AllocHGlobal(CInt(BufferSize))
            Try
                Status = PdhGetFormattedCounterArray(_GpuCounter, PdhFmtDouble, BufferSize, ItemCount, Buffer)
                If Status <> 0 Then Return -1
                Dim ItemSize As Integer = Marshal.SizeOf(GetType(PdhFormattedCounterValueItem))
                Dim Total As Double = 0
                For i = 0 To CInt(ItemCount) - 1
                    Dim ItemPtr As New IntPtr(Buffer.ToInt64() + CLng(i * ItemSize))
                    Dim Item = Marshal.PtrToStructure(Of PdhFormattedCounterValueItem)(ItemPtr)
                    If (Item.Value.CStatus = PdhCStatusValidData OrElse Item.Value.CStatus = PdhCStatusNewData) AndAlso
                       Not Double.IsNaN(Item.Value.DoubleValue) AndAlso Not Double.IsInfinity(Item.Value.DoubleValue) Then
                        Total += Math.Max(0, Item.Value.DoubleValue)
                    End If
                Next
                Return CInt(Math.Max(0, Math.Min(100, Math.Round(Total))))
            Finally
                Marshal.FreeHGlobal(Buffer)
            End Try
        Catch
            Return -1
        End Try
    End Function

    Private Sub CloseGpuQuery()
        Try
            If _GpuCounter <> IntPtr.Zero Then PdhRemoveCounter(_GpuCounter)
        Catch
        End Try
        _GpuCounter = IntPtr.Zero
        Try
            If _GpuQuery <> IntPtr.Zero Then PdhCloseQuery(_GpuQuery)
        Catch
        End Try
        _GpuQuery = IntPtr.Zero
    End Sub

#End Region

End Class
