Imports System.Globalization
Imports System.Diagnostics
Imports System.Windows.Interop
Imports System.Windows.Threading

''' <summary>
''' 游戏悬浮窗的生命周期、外观、移动模式和时长显示入口。
''' 游戏列表直接读取 ModPlayTime 已有的运行中会话表；跟随模式另用只读的 Win32 窗口几何和 Z-order，不设置游戏窗口父级。
''' </summary>
Friend Module DstGameOverlay

    Private _Window As WindowGameOverlay = Nothing
    Private _Enabled As Boolean = False
    Private _LockedPid As Integer = 0
    Private FollowTimer As DispatcherTimer = Nothing
    Private ReadOnly StopwatchClock As Stopwatch = Stopwatch.StartNew()

    Private Const FollowIntervalMs As Integer = 50
    Private Const GW_HWNDPREV As UInteger = 3
    Private Const GWL_EXSTYLE As Integer = -20
    Private Const WS_EX_TOPMOST As Integer = 8
    Private Const SWP_NOSIZE As UInteger = &H1
    Private Const SWP_NOACTIVATE As UInteger = &H10
    Private Const SWP_NOZORDER As UInteger = &H4
    Private Const SWP_NOOWNERZORDER As UInteger = &H200

    Private Structure NativeRect
        Public Left As Integer
        Public Top As Integer
        Public Right As Integer
        Public Bottom As Integer
        Public ReadOnly Property Width As Integer
            Get
                Return Right - Left
            End Get
        End Property
        Public ReadOnly Property Height As Integer
            Get
                Return Bottom - Top
            End Get
        End Property
    End Structure
    Private Delegate Function EnumWindowsCallback(hwnd As IntPtr, lParam As IntPtr) As Boolean
    Private Declare Function GetForegroundWindow Lib "user32" () As IntPtr
    Private Declare Function GetWindowThreadProcessId Lib "user32" (hWnd As IntPtr, ByRef lpdwProcessId As Integer) As Integer
    Private Declare Function GetWindowRect Lib "user32" (hWnd As IntPtr, ByRef lpRect As NativeRect) As Boolean
    Private Declare Function GetWindow Lib "user32" (hWnd As IntPtr, uCmd As UInteger) As IntPtr
    Private Declare Function IsWindowVisible Lib "user32" (hWnd As IntPtr) As Boolean
    Private Declare Function IsIconic Lib "user32" (hWnd As IntPtr) As Boolean
    Private Declare Function SetWindowPos Lib "user32" (hWnd As IntPtr, hWndInsertAfter As IntPtr, X As Integer, Y As Integer, cx As Integer, cy As Integer, uFlags As UInteger) As Boolean
    Private Declare Function EnumWindows Lib "user32" (lpEnumFunc As EnumWindowsCallback, lParam As IntPtr) As Boolean
    Private Declare Function GetWindowLongW Lib "user32" (hWnd As IntPtr, nIndex As Integer) As Integer

    ''' <summary>时长显示格式。数值与设置项 DstGameOverlayDurationFormat 一一对应。</summary>
    Friend Enum GameOverlayDurationFormat As Integer
        HoursMinutesSeconds = 0
        HoursMinutesSecondsMilliseconds = 1
        Seconds = 2
        Milliseconds = 3
    End Enum

    ''' <summary>当前是否有一个正在显示的悬浮窗。</summary>
    Friend ReadOnly Property IsShown As Boolean
        Get
            Return _Window IsNot Nothing AndAlso _Window.IsVisible AndAlso Not _Window.IsExitAnimating
        End Get
    End Property

#Region "生命周期与设置变更"

    ''' <summary>按总开关显示或隐藏悬浮窗；重复调用不会创建第二个窗口。</summary>
    Friend Sub SetEnabled(Enabled As Boolean)
        Dim App = System.Windows.Application.Current
        If App Is Nothing Then Return
        If Not App.Dispatcher.CheckAccess() Then
            App.Dispatcher.Invoke(Sub() SetEnabled(Enabled))
            Return
        End If
        Try
            _Enabled = Enabled
            If Enabled Then
                If _Window Is Nothing Then
                    _Window = New WindowGameOverlay()
                    AddHandler _Window.Closed, AddressOf Window_Closed
                    AddHandler _Window.UserDragCompleted, AddressOf Overlay_UserDragCompleted
                    _Window.Topmost = GetMoveMode() <> "follow"
                    RefreshDisplaySettings()
                End If
                ApplyPlacementMode()
            Else
                PersistAbsolutePositionIfFree()
                StopFollowTimer()
                RequestHideAnimated()
            End If
        Catch ex As Exception
            Logger.Warn(ex, "切换游戏悬浮窗显示状态失败")
        End Try
    End Sub

    Private Sub Window_Closed(sender As Object, e As EventArgs)
        If _Window Is sender Then
            StopFollowTimer()
            _Window = Nothing
        End If
    End Sub

    ''' <summary>关闭并释放悬浮窗；只用于启动器退出，不改变用户保存的开关和模式。</summary>
    Friend Sub Shutdown()
        PersistAbsolutePositionIfFree()
        _Enabled = False
        StopFollowTimer()
        Dim Target = _Window
        _Window = Nothing
        If Target Is Nothing Then Return
        Try
            Target.HideImmediate()
            Target.Close()
        Catch ex As Exception
            Logger.Warn(ex, "关闭游戏悬浮窗失败")
        End Try
    End Sub

    ''' <summary>悬浮窗右键菜单“设置”：先恢复并置前启动器窗口（含托盘隐藏/最小化），再跳到现有游戏悬浮窗设置子页。</summary>
    Friend Sub OpenSetupPage()
        Try
            Dim App = System.Windows.Application.Current
            If App Is Nothing Then Return
            If Not App.Dispatcher.CheckAccess() Then
                App.Dispatcher.Invoke(Sub() OpenSetupPage())
                Return
            End If
            If FrmMain Is Nothing Then Return
            FrmMain.ShowWindowToTop()
            FrmMain.PageChange(New FormMain.PageStackData With {.Page = FormMain.PageType.GameOverlaySetup})
        Catch ex As Exception
            Logger.Warn(ex, "从悬浮窗菜单打开设置页失败")
        End Try
    End Sub

    ''' <summary>滚轮缩放并完成鼠标锚点平移后，记忆变换后的位置：自由模式更新绝对坐标，跟随模式重算相对百分比。</summary>
    Friend Sub OnOverlayZoomCompleted()
        If Not _Enabled OrElse _Window Is Nothing OrElse Not _Window.IsVisible Then Return
        Try
            If GetMoveMode() = "follow" Then
                Overlay_UserDragCompleted()
            Else
                PersistAbsolutePositionIfFree()
            End If
        Catch ex As Exception
            Logger.Warn(ex, "保存悬浮窗滚轮缩放后的位置失败")
        End Try
    End Sub

    ''' <summary>Settings.OnChanged 回调：双击标签与下拉框写入格式后都经同一路径刷新并通知设置页。</summary>
    Friend Sub OnDurationFormatSettingChanged(value As Object)
        RefreshDisplaySettings()
        RaiseEvent DurationFormatChanged()
    End Sub

    ''' <summary>任一新数据类型开关写入时立即同步现有悬浮窗。</summary>
    Friend Sub OnDisplaySettingChanged(value As Object)
        RefreshDisplaySettings()
    End Sub

    ''' <summary>时长格式被标签双击循环修改后通知仍打开的设置页同步下拉框。</summary>
    Friend Event DurationFormatChanged()

    ''' <summary>任意外观设置写入时立即刷新已存在的窗口，即使窗口当前被隐藏也保留新配置。</summary>
    Friend Sub OnAppearanceSettingChanged(value As Object)
        RefreshAppearanceSettings()
    End Sub

    Friend Sub OnMoveModeSettingChanged(value As Object)
        RefreshPlacementMode()
    End Sub

    ''' <summary>总开关或“始终显示/当游戏启动时”写入时重新评估是否应该显示；配置已由 Settings 保存。</summary>
    Friend Sub OnRuntimeSettingChanged(value As Object)
        SetEnabled(Settings.Get(Of Boolean)("DstGameOverlayEnabled"))
    End Sub

    ''' <summary>把已保存的显示时长/格式推到窗口，不改变总开关或窗口位置。</summary>
    Friend Sub RefreshDisplaySettings()
        Dim Target = _Window
        If Target Is Nothing Then Return
        If Not Target.Dispatcher.CheckAccess() Then
            Target.Dispatcher.Invoke(Sub() RefreshDisplaySettings())
            Return
        End If
        Target.ApplyDurationDisplay(Settings.Get(Of Boolean)("DstGameOverlayShowDuration"), NormalizeDurationFormat(Settings.Get(Of Integer)("DstGameOverlayDurationFormat")))
        Target.ApplyTimerDisplay(Settings.Get(Of Boolean)("DstGameOverlayShowTimer"), NormalizeDurationFormat(Settings.Get(Of Integer)("DstGameOverlayTimerFormat")))
        Target.ApplyMetricDisplay(
            Settings.Get(Of Boolean)("DstGameOverlayShowCpu"),
            Settings.Get(Of Boolean)("DstGameOverlayShowGpu"),
            Settings.Get(Of Boolean)("DstGameOverlayShowMemory"),
            Settings.Get(Of Boolean)("DstGameOverlayShowNetwork"))
    End Sub

    Friend Sub RefreshAppearanceSettings()
        Dim Target = _Window
        If Target Is Nothing Then Return
        If Not Target.Dispatcher.CheckAccess() Then
            Target.Dispatcher.Invoke(Sub() RefreshAppearanceSettings())
            Return
        End If
        Target.RefreshAppearance()
    End Sub

    ''' <summary>标签双击：按 时:分:秒 → 时:分:秒.毫秒 → 秒 → 毫秒 → 时:分:秒 循环并持久化。</summary>
    Friend Sub CycleDurationFormat()
        Dim App = System.Windows.Application.Current
        If App Is Nothing Then Return
        If Not App.Dispatcher.CheckAccess() Then
            App.Dispatcher.Invoke(AddressOf CycleDurationFormat)
            Return
        End If
        Dim NextFormat As Integer = (NormalizeDurationFormat(Settings.Get(Of Integer)("DstGameOverlayDurationFormat")) + 1) Mod 4
        Settings.Set("DstGameOverlayDurationFormat", NextFormat)
    End Sub

    ''' <summary>纯计时器使用独立单调时钟，不受游戏会话启动/结束影响。</summary>
    Friend Function OverlayTimerElapsed() As TimeSpan
        Return StopwatchClock.Elapsed
    End Function

    ''' <summary>点击悬浮窗中的计时标签：归零后继续计时，不依赖游戏是否正在运行。</summary>
    Friend Sub ResetOverlayTimer()
        Dim App = System.Windows.Application.Current
        If App IsNot Nothing AndAlso Not App.Dispatcher.CheckAccess() Then
            App.Dispatcher.Invoke(AddressOf ResetOverlayTimer)
            Return
        End If
        StopwatchClock.Restart()
        If _Window IsNot Nothing Then _Window.RefreshTimerText()
    End Sub

#End Region

#Region "自由移动 / 跟随游戏"

    Private Function GetMoveMode() As String
        Dim Mode As String = If(Settings.Get(Of String)("DstGameOverlayMoveMode"), "follow").Trim().ToLowerInvariant()
        Return If(Mode = "follow", "follow", "free")
    End Function

    ''' <summary>显示时机：resident=始终显示（总开关开启即可），game=仅当有被启动器跟踪的游戏运行时。</summary>
    Private Function GetDisplayMode() As String
        Dim Mode As String = If(Settings.Get(Of String)("DstGameOverlayMode"), "game").Trim().ToLowerInvariant()
        Return If(Mode = "resident", "resident", "game")
    End Function
    Private Function RuntimeTimerNeeded() As Boolean
        Return _Enabled AndAlso (GetMoveMode() = "follow" OrElse GetDisplayMode() = "game")
    End Function

    ''' <summary>移动方式改变或总开关打开时，按当前模式重新决定 Topmost、计时器和可见性。</summary>
    Friend Sub RefreshPlacementMode()
        Dim App = System.Windows.Application.Current
        If App Is Nothing Then Return
        If Not App.Dispatcher.CheckAccess() Then
            App.Dispatcher.Invoke(AddressOf RefreshPlacementMode)
            Return
        End If
        ApplyPlacementMode()
    End Sub

    Private Sub ApplyPlacementMode()
        If Not _Enabled OrElse _Window Is Nothing Then Return
        If GetMoveMode() = "follow" Then
            '离开自由模式时先保存它自己的绝对坐标，之后恢复时不沿用跟随坐标。
            PersistAbsolutePositionIfFree(ForceSave:=True)
            _Window.Topmost = False
            EnsureFollowTimer()
            EvaluateFollowTarget()
        Else
            Dim ReturningFromFollow As Boolean = Not _Window.Topmost
            _Window.Topmost = True
            If RuntimeTimerNeeded() Then EnsureFollowTimer() Else StopFollowTimer()
            '跟随→自由时即使窗口当前可见，也切回自由模式独立保存的绝对位置。
            If ReturningFromFollow Then ApplyStoredFreePosition(Force:=True)
            EvaluateFreeVisibility()
        End If
    End Sub

    ''' <summary>自由模式：始终显示或有任意被跟踪游戏运行时才显示；进入/退出都走窗口动画。</summary>
    Private Sub EvaluateFreeVisibility()
        If Not _Enabled OrElse _Window Is Nothing OrElse GetMoveMode() = "follow" Then Return
        If _Window.IsUserDragging Then Return
        Dim ShouldShow As Boolean = GetDisplayMode() = "resident" OrElse ModPlayTime.PlayTimeRunningSnapshot().Count > 0
        If ShouldShow Then
            ApplyStoredFreePosition()
            If Not _Window.IsVisible OrElse _Window.IsExitAnimating Then
                _Window.ShowAnimated()
                Logger.Info("已显示游戏悬浮窗")
            End If
        ElseIf _Window.IsVisible Then
            PersistAbsolutePositionIfFree()
            _Window.HideAnimated()
            Logger.Info("已隐藏游戏悬浮窗")
        End If
    End Sub

    Private Sub ApplyStoredFreePosition(Optional Force As Boolean = False)
        If _Window Is Nothing Then Return
        If _Window.IsVisible AndAlso Not Force Then Return
        If Settings.Get(Of Boolean)("DstGameOverlayHasFreePosition") Then
            _Window.SetFreePosition(Settings.Get(Of Double)("DstGameOverlayFreeLeft"), Settings.Get(Of Double)("DstGameOverlayFreeTop"))
        End If
    End Sub
    ''' <summary>自由模式窗口被关闭/退出/暂停显示前记住绝对屏幕位置；跟随坐标独立保存，绝不互相覆盖。</summary>
    Private Sub PersistAbsolutePositionIfFree(Optional ForceSave As Boolean = False)
        If _Window Is Nothing OrElse Not _Window.IsVisible Then Return
        If Not ForceSave AndAlso GetMoveMode() = "follow" Then Return
        Settings.Set("DstGameOverlayFreeLeft", _Window.Left)
        Settings.Set("DstGameOverlayFreeTop", _Window.Top)
        Settings.Set("DstGameOverlayHasFreePosition", True)
    End Sub

    Private Sub EnsureFollowTimer()
        If FollowTimer Is Nothing Then
            FollowTimer = New DispatcherTimer(DispatcherPriority.Background) With {.Interval = TimeSpan.FromMilliseconds(FollowIntervalMs)}
            AddHandler FollowTimer.Tick, Sub(sender, e)
                                               If Not _Enabled Then Return
                                               If GetMoveMode() = "follow" Then
                                                   EvaluateFollowTarget()
                                               ElseIf GetDisplayMode() = "game" Then
                                                   EvaluateFreeVisibility()
                                               Else
                                                   StopFollowTimer()
                                               End If
                                           End Sub
        End If
        If RuntimeTimerNeeded() AndAlso Not FollowTimer.IsEnabled Then FollowTimer.Start()
    End Sub
    Private Sub StopFollowTimer()
        If FollowTimer IsNot Nothing Then FollowTimer.Stop()
    End Sub

    ''' <summary>取前台顶层窗口所属 PID；没有或失败为 0。</summary>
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
    ''' 跟随目标：锁定进程仍被跟踪时保持；只有前台命中另一个受跟踪游戏才切换。
    ''' 原锁定消失后优先取前台受跟踪游戏，否则取最新启动的会话。
    ''' </summary>
    Private Function ResolveFollowLock(Sessions As List(Of ModPlayTime.PlayTimeSession), ForegroundPid As Integer) As ModPlayTime.PlayTimeSession
        Dim Locked As ModPlayTime.PlayTimeSession = Nothing
        For Each Session In Sessions
            If Session.Pid = _LockedPid Then Locked = Session : Exit For
        Next
        If Locked Is Nothing Then
            Dim Initial = SelectGameOverlaySession(Sessions, ForegroundPid)
            If Initial IsNot Nothing Then _LockedPid = Initial.Pid
            Return Initial
        End If
        If ForegroundPid > 0 AndAlso ForegroundPid <> _LockedPid Then
            For Each Session In Sessions
                If Session.Pid = ForegroundPid Then
                    _LockedPid = ForegroundPid
                    Return Session
                End If
            Next
        End If
        Return Locked
    End Function

    Private Sub RequestHideAnimated()
        If _Window IsNot Nothing AndAlso _Window.IsVisible Then _Window.HideAnimated()
    End Sub
    Private Sub HideFollowOverlay()
        RequestHideAnimated()
    End Sub

    ''' <summary>每 50ms：更新锁定、检查前台，前台属于锁定的游戏才显示并实时放到相对位置。</summary>
    Private Sub EvaluateFollowTarget()
        If Not _Enabled OrElse _Window Is Nothing OrElse GetMoveMode() <> "follow" Then Return
        If _Window.IsUserDragging Then Return
        Try
            Dim Sessions = ModPlayTime.PlayTimeRunningSnapshot()
            If Sessions.Count = 0 Then
                _LockedPid = 0
                HideFollowOverlay()
                Return
            End If
            Dim FgWindow = GetForegroundWindow()
            Dim FgPid As Integer = 0
            If FgWindow <> IntPtr.Zero Then GetWindowThreadProcessId(FgWindow, FgPid)
            Dim Target = ResolveFollowLock(Sessions, FgPid)
            If Target Is Nothing Then
                HideFollowOverlay()
                Return
            End If
            '非游戏窗口获得焦点不会隐藏：只要还有被跟踪游戏的可见、未最小化窗口就继续显示。
            '先跟最后锁定的游戏；它被最小化时改用任意仍在前台的受跟踪游戏窗口，全部最小化/隐藏才隐藏。
            Dim GameWindow = FindGameWindowForPid(_LockedPid)
            If GameWindow = IntPtr.Zero OrElse IsIconic(GameWindow) Then
                GameWindow = IntPtr.Zero
                For Each Session In Sessions
                    Dim Candidate = FindGameWindowForPid(Session.Pid)
                    If Candidate <> IntPtr.Zero AndAlso Not IsIconic(Candidate) Then
                        GameWindow = Candidate
                        Exit For
                    End If
                Next
                If GameWindow = IntPtr.Zero Then
                    HideFollowOverlay()
                    Return
                End If
            End If
            Dim OverlayHandle = New WindowInteropHelper(_Window).Handle
            _Window.Topmost = False
            If Not _Window.IsVisible OrElse _Window.IsExitAnimating Then
                _Window.ShowAnimated()
                Logger.Info("已显示游戏悬浮窗")
            End If
            '动画只作用于透明度/平移缩放，窗口矩形立即定位到游戏相对位置，入场从正确地点开始。
            OverlayHandle = New WindowInteropHelper(_Window).Handle
            PositionFollowWindow(GameWindow, OverlayHandle)
        Catch ex As Exception
            Logger.Warn(ex, "更新悬浮窗跟随位置失败")
        End Try
    End Sub

    Private _EnumPid As Integer
    Private _EnumBest As IntPtr
    Private _EnumBestArea As Long
    ''' <summary>从受跟踪 PID 的可见顶层窗口中取面积最大者作为游戏主窗口，不把悬浮窗设为它的子窗口。</summary>
    Private Function FindGameWindowForPid(ProcessId As Integer) As IntPtr
        '该进程拥有当前前台窗口时直接采用它；否则选面积最大的可见顶层窗口（通常是游戏主窗口）。
        Dim Foreground = GetForegroundWindow()
        If Foreground <> IntPtr.Zero AndAlso ( _Window Is Nothing OrElse Foreground <> New WindowInteropHelper(_Window).Handle ) AndAlso IsWindowVisible(Foreground) AndAlso Not IsIconic(Foreground) Then
            Dim ForegroundOwner As Integer = 0
            GetWindowThreadProcessId(Foreground, ForegroundOwner)
            If ForegroundOwner = ProcessId Then Return Foreground
        End If
        _EnumPid = ProcessId
        _EnumBest = IntPtr.Zero
        _EnumBestArea = 0
        EnumWindows(AddressOf EnumGameWindowCallback, IntPtr.Zero)
        Return _EnumBest
    End Function
    Private Function EnumGameWindowCallback(hwnd As IntPtr, lParam As IntPtr) As Boolean
        If _Window IsNot Nothing AndAlso hwnd = New WindowInteropHelper(_Window).Handle Then Return True
        If Not IsWindowVisible(hwnd) OrElse IsIconic(hwnd) Then Return True
        Dim OwnerPid As Integer
        GetWindowThreadProcessId(hwnd, OwnerPid)
        If OwnerPid <> _EnumPid Then Return True
        Dim Native As NativeRect
        If Not GetWindowRect(hwnd, Native) Then Return True
        Dim Area As Long = CLng(Math.Max(0, Native.Width)) * Math.Max(0, Native.Height)
        If Area > _EnumBestArea Then
            _EnumBestArea = Area
            _EnumBest = hwnd
        End If
        Return True
    End Function

    Private Sub PositionFollowWindow(GameWindow As IntPtr, OverlayHandle As IntPtr)
        Dim GameRect As NativeRect
        Dim OverlayRect As NativeRect
        If Not GetWindowRect(GameWindow, GameRect) OrElse Not GetWindowRect(OverlayHandle, OverlayRect) Then Return
        If GameRect.Width <= 0 OrElse GameRect.Height <= 0 OrElse OverlayRect.Width <= 0 Then Return
        '中心点的相对百分比（0..100，可带小数）：不同大小/位置/宽高比的游戏窗口都按同一比例落点。
        Dim RelX As Double = Math.Max(0, Math.Min(100, Settings.Get(Of Double)("DstGameOverlayFollowXPercent")))
        Dim RelY As Double = Math.Max(0, Math.Min(100, Settings.Get(Of Double)("DstGameOverlayFollowYPercent")))
        Dim DesiredLeft As Integer = CInt(Math.Round(GameRect.Left + GameRect.Width * (RelX / 100.0) - OverlayRect.Width / 2.0))
        Dim DesiredTop As Integer = CInt(Math.Round(GameRect.Top + GameRect.Height * (RelY / 100.0) - OverlayRect.Height / 2.0))
        Dim MaxLeft As Integer = GameRect.Right - OverlayRect.Width
        Dim MaxTop As Integer = GameRect.Bottom - OverlayRect.Height
        If MaxLeft < GameRect.Left Then DesiredLeft = GameRect.Left Else DesiredLeft = Math.Max(GameRect.Left, Math.Min(MaxLeft, DesiredLeft))
        If MaxTop < GameRect.Top Then DesiredTop = GameRect.Top Else DesiredTop = Math.Max(GameRect.Top, Math.Min(MaxTop, DesiredTop))
        Dim AboveGame = GetWindow(GameWindow, GW_HWNDPREV)
        Dim AlreadyDirectlyAbove As Boolean = AboveGame = OverlayHandle
        Dim PositionSame As Boolean = (OverlayRect.Left = DesiredLeft AndAlso OverlayRect.Top = DesiredTop)
        If PositionSame AndAlso AlreadyDirectlyAbove Then Return
        Dim Flags As UInteger = SWP_NOSIZE Or SWP_NOACTIVATE Or SWP_NOOWNERZORDER
        Dim InsertAfter As IntPtr = If(AboveGame = OverlayHandle, IntPtr.Zero, AboveGame)
        If AlreadyDirectlyAbove Then
            Flags = Flags Or SWP_NOZORDER
        ElseIf InsertAfter <> IntPtr.Zero AndAlso (GetWindowLongW(InsertAfter, GWL_EXSTYLE) And WS_EX_TOPMOST) <> 0 AndAlso (GetWindowLongW(GameWindow, GWL_EXSTYLE) And WS_EX_TOPMOST) = 0 Then
            '紧邻游戏上方的是一扇置顶窗口：悬浮窗自身保持非置顶，应插入普通窗口带的最上方，从而仍在游戏前、却在置顶窗口后。
            InsertAfter = IntPtr.Zero
        End If
        'SetWindowPos 把悬浮窗插到“原本紧邻游戏上方的窗口”之后，即游戏的正上方：不置顶，用户的其他前台窗口仍可遮挡。
        SetWindowPos(OverlayHandle, InsertAfter, DesiredLeft, DesiredTop, 0, 0, Flags)
    End Sub

    ''' <summary>跟随模式中完成一次鼠标拖动：以实际前台锁定游戏的窗口矩形重算中心相对坐标并保存。</summary>
    Private Sub Overlay_UserDragCompleted()
        If Not _Enabled OrElse _Window Is Nothing Then Return
        If GetMoveMode() <> "follow" Then
            PersistAbsolutePositionIfFree(ForceSave:=True)
            Return
        End If
        If _LockedPid <= 0 Then Return
        Try
            Dim GameWindow = FindGameWindowForPid(_LockedPid)
            If GameWindow = IntPtr.Zero Then Return
            Dim GameRect As NativeRect
            Dim OverlayRect As NativeRect
            Dim OverlayHandle = New WindowInteropHelper(_Window).Handle
            If Not GetWindowRect(GameWindow, GameRect) OrElse Not GetWindowRect(OverlayHandle, OverlayRect) Then Return
            If GameRect.Width <= 0 OrElse GameRect.Height <= 0 Then Return
            Dim RelX As Double = ((OverlayRect.Left + OverlayRect.Right) / 2.0 - GameRect.Left) / GameRect.Width
            Dim RelY As Double = ((OverlayRect.Top + OverlayRect.Bottom) / 2.0 - GameRect.Top) / GameRect.Height
            Settings.Set("DstGameOverlayFollowXPercent", Math.Round(Math.Max(0, Math.Min(100, RelX * 100)), 4))
            Settings.Set("DstGameOverlayFollowYPercent", Math.Round(Math.Max(0, Math.Min(100, RelY * 100)), 4))
        Catch ex As Exception
            Logger.Warn(ex, "保存悬浮窗相对位置失败")
        End Try
    End Sub

#End Region

#Region "时长显示与格式"

    Friend Function NormalizeDurationFormat(DurationFormat As Integer) As Integer
        If DurationFormat < GameOverlayDurationFormat.HoursMinutesSeconds OrElse DurationFormat > GameOverlayDurationFormat.Milliseconds Then Return GameOverlayDurationFormat.HoursMinutesSeconds
        Return DurationFormat
    End Function

    Friend Function DurationFormatUsesMilliseconds(DurationFormat As Integer) As Boolean
        Dim Normalized = NormalizeDurationFormat(DurationFormat)
        Return Normalized = GameOverlayDurationFormat.HoursMinutesSecondsMilliseconds OrElse Normalized = GameOverlayDurationFormat.Milliseconds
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
