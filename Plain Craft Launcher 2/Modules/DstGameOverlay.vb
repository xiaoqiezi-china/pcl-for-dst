Imports System.Globalization

''' <summary>
''' 游戏悬浮窗的生命周期、时长显示选择与格式化入口。
''' 窗口单例由这里持有，总开关只控制显示与隐藏；隐藏时保留窗口和拖到的位置。
''' 游戏列表直接读取 ModPlayTime 已有的运行中会话表，不另扫系统进程。
''' </summary>
Friend Module DstGameOverlay

    Private _Window As WindowGameOverlay = Nothing

    ''' <summary>时长显示格式。数值与设置项 DstGameOverlayDurationFormat 一一对应。</summary>
    Friend Enum GameOverlayDurationFormat As Integer
        HoursMinutesSeconds = 0
        HoursMinutesSecondsMilliseconds = 1
        Seconds = 2
        Milliseconds = 3
    End Enum

    Private Declare Function GetForegroundWindow Lib "user32" () As IntPtr
    Private Declare Function GetWindowThreadProcessId Lib "user32" (hWnd As IntPtr, ByRef lpdwProcessId As Integer) As Integer

    ''' <summary>当前是否有一个正在显示的悬浮窗。</summary>
    Friend ReadOnly Property IsShown As Boolean
        Get
            Return _Window IsNot Nothing AndAlso _Window.IsVisible
        End Get
    End Property

    ''' <summary>按开关状态显示或隐藏悬浮窗；重复调用不会创建第二个窗口。</summary>
    Friend Sub SetEnabled(Enabled As Boolean)
        Dim App = System.Windows.Application.Current
        If App Is Nothing Then Return
        If Not App.Dispatcher.CheckAccess() Then
            App.Dispatcher.Invoke(Sub() SetEnabled(Enabled))
            Return
        End If
        Try
            If Enabled Then
                If _Window Is Nothing Then
                    Dim ShowDuration As Boolean
                    Dim DurationFormat As Integer
                    ReadDurationDisplaySettings(ShowDuration, DurationFormat)
                    _Window = New WindowGameOverlay(ShowDuration, DurationFormat)
                    AddHandler _Window.Closed, AddressOf Window_Closed
                    _Window.Show()
                    Logger.Info("已显示游戏悬浮窗")
                Else
                    '窗口可能已在隐藏期间修改过配置；每次重新显示前都按当前设置刷新时长控件。
                    RefreshDisplaySettings()
                    If Not _Window.IsVisible Then
                        _Window.Show()
                        Logger.Info("已重新显示游戏悬浮窗")
                    End If
                End If
            ElseIf _Window IsNot Nothing AndAlso _Window.IsVisible Then
                _Window.Hide()
                Logger.Info("已隐藏游戏悬浮窗")
            End If
        Catch ex As Exception
            Logger.Warn(ex, "切换游戏悬浮窗显示状态失败")
        End Try
    End Sub

    Private Sub Window_Closed(sender As Object, e As EventArgs)
        If _Window Is sender Then _Window = Nothing
    End Sub

    ''' <summary>关闭并释放悬浮窗；只用于启动器退出，不改变用户保存的开关状态。</summary>
    Friend Sub Shutdown()
        Dim Target = _Window
        _Window = Nothing
        If Target Is Nothing Then Return
        Try
            Target.Close()
        Catch ex As Exception
            Logger.Warn(ex, "关闭游戏悬浮窗失败")
        End Try
    End Sub

#Region "时长显示设置"

    Friend Function NormalizeDurationFormat(DurationFormat As Integer) As Integer
        If DurationFormat < GameOverlayDurationFormat.HoursMinutesSeconds OrElse DurationFormat > GameOverlayDurationFormat.Milliseconds Then Return GameOverlayDurationFormat.HoursMinutesSeconds
        Return DurationFormat
    End Function

    Friend Function DurationFormatUsesMilliseconds(DurationFormat As Integer) As Boolean
        Dim Normalized = NormalizeDurationFormat(DurationFormat)
        Return Normalized = GameOverlayDurationFormat.HoursMinutesSecondsMilliseconds OrElse Normalized = GameOverlayDurationFormat.Milliseconds
    End Function

    Private Sub ReadDurationDisplaySettings(ByRef ShowDuration As Boolean, ByRef DurationFormat As Integer)
        ShowDuration = Settings.Get(Of Boolean)("DstGameOverlayShowDuration")
        DurationFormat = NormalizeDurationFormat(Settings.Get(Of Integer)("DstGameOverlayDurationFormat"))
    End Sub

    ''' <summary>把已保存的「显示时长 / 显示方式」立即推给现有悬浮窗，不改变开关或位置。</summary>
    Friend Sub RefreshDisplaySettings()
        Dim Target = _Window
        If Target Is Nothing Then Return
        If Not Target.Dispatcher.CheckAccess() Then
            Target.Dispatcher.Invoke(Sub() RefreshDisplaySettings())
            Return
        End If
        Dim ShowDuration As Boolean
        Dim DurationFormat As Integer
        ReadDurationDisplaySettings(ShowDuration, DurationFormat)
        Target.ApplyDurationDisplay(ShowDuration, DurationFormat)
    End Sub

    ''' <summary>取鼠标焦点所在顶层窗口的进程 PID；没有前台窗口或查询失败时为 0。</summary>
    Friend Function GameOverlayForegroundProcessId() As Integer
        Try
            Dim Handle = GetForegroundWindow()
            If Handle = IntPtr.Zero Then Return 0
            Dim ProcessId As Integer
            If GetWindowThreadProcessId(Handle, ProcessId) = 0 Then Return 0
            Return ProcessId
        Catch ex As Exception
            Return 0
        End Try
    End Function

    ''' <summary>
    ''' 从启动器已跟踪的会话中选择显示对象：前台窗口属于其中某个游戏时选它，否则选最新启动的游戏。
    ''' 前台窗口属于启动器、悬浮窗或其他未跟踪的进程时不会越权切换。
    ''' </summary>
    Friend Function SelectGameOverlaySession(Sessions As IEnumerable(Of ModPlayTime.PlayTimeSession), ForegroundPid As Integer) As ModPlayTime.PlayTimeSession
        If Sessions Is Nothing Then Return Nothing
        Dim Latest As ModPlayTime.PlayTimeSession = Nothing
        Dim Focused As ModPlayTime.PlayTimeSession = Nothing
        For Each Session In Sessions
            If Session Is Nothing OrElse Session.Pid <= 0 Then Continue For
            If Latest Is Nothing OrElse Session.StartTime > Latest.StartTime OrElse
               (Session.StartTime = Latest.StartTime AndAlso Session.Pid > Latest.Pid) Then Latest = Session
            If ForegroundPid > 0 AndAlso Session.Pid = ForegroundPid Then Focused = Session
        Next
        If Focused IsNot Nothing Then Return Focused
        Return Latest
    End Function

    ''' <summary>按设置中的显示方式格式化运行时长；负值按 0 处理，非法模式回退为“时:分:秒”。</summary>
    Friend Function FormatGameOverlayDuration(Duration As TimeSpan, DurationFormat As Integer) As String
        If Duration < TimeSpan.Zero Then Duration = TimeSpan.Zero
        Select Case NormalizeDurationFormat(DurationFormat)
            Case GameOverlayDurationFormat.HoursMinutesSeconds
                Return (Duration.Days * 24L + Duration.Hours).ToString("00", CultureInfo.InvariantCulture) & ":" &
                       Duration.Minutes.ToString("00", CultureInfo.InvariantCulture) & ":" &
                       Duration.Seconds.ToString("00", CultureInfo.InvariantCulture)
            Case GameOverlayDurationFormat.HoursMinutesSecondsMilliseconds
                Return (Duration.Days * 24L + Duration.Hours).ToString("00", CultureInfo.InvariantCulture) & ":" &
                       Duration.Minutes.ToString("00", CultureInfo.InvariantCulture) & ":" &
                       Duration.Seconds.ToString("00", CultureInfo.InvariantCulture) & "." &
                       Duration.Milliseconds.ToString("000", CultureInfo.InvariantCulture)
            Case GameOverlayDurationFormat.Seconds
                Return (Duration.Ticks \ TimeSpan.TicksPerSecond).ToString(CultureInfo.InvariantCulture) & " 秒"
            Case Else
                Return (Duration.Ticks \ TimeSpan.TicksPerMillisecond).ToString(CultureInfo.InvariantCulture) & " 毫秒"
        End Select
    End Function

#End Region

End Module
