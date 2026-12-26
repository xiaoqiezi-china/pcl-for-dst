Imports System
Imports System.Threading

''' <summary>测试汇编只需要采样器用到的日志入口，不加载启动器界面。</summary>
Friend Module Logger
    Public Sub Warn(ex As Exception, message As String)
        Console.WriteLine("采样器警告：" & message & "：" & ex.Message)
    End Sub
End Module

''' <summary>悬浮窗系统监控采样冒烟测试。GPU 在无 PDH 计数器的机器上允许返回 -1。</summary>
Module OverlayMetricsTests

    Sub Main()
        Using Sampler As New DstOverlayMetricsSampler(True, True, True, True)
            Thread.Sleep(2300)
            Dim Sample = Sampler.Latest
            Check(Sample.CpuPercent >= -1 AndAlso Sample.CpuPercent <= 100, "CPU 百分比越界")
            Check(Sample.GpuPercent >= -1 AndAlso Sample.GpuPercent <= 100, "GPU 百分比越界")
            Check(Sample.MemoryPercent >= -1 AndAlso Sample.MemoryPercent <= 100, "内存百分比越界")
            Check(Sample.UploadBytesPerSecond >= 0, "上行为负数")
            Check(Sample.DownloadBytesPerSecond >= 0, "下行为负数")
            Console.WriteLine($"OverlayMetricsTests 通过：CPU={Sample.CpuPercent}% GPU={Sample.GpuPercent}% MEM={Sample.MemoryPercent}%")
        End Using
    End Sub

    Private Sub Check(Condition As Boolean, Message As String)
        If Not Condition Then Throw New Exception("断言失败：" & Message)
    End Sub

End Module
