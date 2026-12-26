Imports System.Diagnostics
Imports System.Runtime.InteropServices
Imports System.Windows.Interop
Imports System.Windows.Media.Animation
Imports System.Windows.Media.Effects
Imports System.Windows.Threading

''' <summary>
''' 游戏悬浮窗：无边框、透明底的 WPF 窗口。背景层与文字层分离，可单独着色、模糊、缩放。
''' 文字标签自己识别双击来循环切换时长格式，并采用捕获后的阈值拖动同时保留单击/双击语义。
''' </summary>
Public Class WindowGameOverlay
    Inherits Window

    Public Const CardWidth As Double = 180
    Public Const CardHeight As Double = 56
    Private Const CardRadius As Double = 16
    Private Const ShadowPadding As Double = 14
    Private Const CardHorizontalPadding As Double = 12
    Private Const CardVerticalPadding As Double = 12
    Private Const FrostedTint As UInteger = &H33FFFFFFUI
    Private Const FastRefreshMilliseconds As Integer = 33
    Private Const NormalRefreshMilliseconds As Integer = 100
    Private Const GWL_EXSTYLE As Integer = -20
    Private Const WS_EX_NOACTIVATE As Integer = &H8000000

    ''' <summary>透明的内容命中与拖动区，时长标签是其子元素。</summary>
    Public ReadOnly Property Card As Border
    ''' <summary>独立于文字的背景圆角层，背景缩放和模糊只影响它。</summary>
    Public ReadOnly Property BackgroundShape As Border
    Public ReadOnly Property LayoutRoot As Grid
    ''' <summary>卡片内显示运行时长或“未运行”的标签，双击缩放方向由本标签的鼠标事件处理。</summary>
    Public ReadOnly Property DurationText As TextBlock

    Private ReadOnly DurationTimer As DispatcherTimer
    Private ReadOnly RgbTimer As DispatcherTimer
    Private Const RgbRefreshMilliseconds As Integer = 33
    Private Const RgbCycleSeconds As Double = 4.8
    Private ReadOnly RgbGradient As New LinearGradientBrush With {
        .StartPoint = New Point(0, 0.5),
        .EndPoint = New Point(1, 0.5),
        .MappingMode = BrushMappingMode.RelativeToBoundingBox,
        .SpreadMethod = GradientSpreadMethod.Pad
    }
    Private ReadOnly RgbGlow As New DropShadowEffect With {
        .Color = Colors.Red,
        .BlurRadius = 18,
        .ShadowDepth = 0,
        .Opacity = 0.92,
        .RenderingBias = RenderingBias.Performance
    }
    Private _RgbPhaseStartTicks As Long = Stopwatch.GetTimestamp()
    Private _RgbLightEnabled As Boolean = False
    Private ReadOnly BackgroundScaleTransform As New ScaleTransform(1, 1)
    Private _CardWidth As Double = CardWidth
    Private _CardHeight As Double = CardHeight
    Private _BackgroundScale As Double = 1.0
    Private _FrostedActive As Boolean = False
    Private ShowDuration As Boolean = True
    Private DurationFormat As Integer = DstGameOverlay.GameOverlayDurationFormat.HoursMinutesSeconds
    Private HasRenderedState As Boolean = False
    Private LastTargetPid As Integer = -1
    Private LastRunning As Boolean = False
    Private _OverallScale As Double = 1.0
    Private ReadOnly EnterScale As New ScaleTransform(1, 1)
    Private ReadOnly EnterTranslate As New TranslateTransform(0, 0)
    Private _ExitGeneration As Integer = 0
    Private _IsExitAnimating As Boolean = False
    Private _DragPending As Boolean = False
    Private _DragStartPoint As Point
    Private _IsUserDragging As Boolean = False

    ''' <summary>用户用鼠标拖完一次后触发；跟随模式据此重新计算相对坐标。</summary>
    Friend Event UserDragCompleted()
    Friend ReadOnly Property IsUserDragging As Boolean
        Get
            Return _IsUserDragging
        End Get
    End Property
    ''' <summary>退出淡出/缩小动画进行中（窗口尚未真正 Hide）。</summary>
    Friend ReadOnly Property IsExitAnimating As Boolean
        Get
            Return _IsExitAnimating
        End Get
    End Property

    <DllImport("user32.dll", EntryPoint:="GetWindowLongW")>
    Private Shared Function GetWindowLong(hWnd As IntPtr, nIndex As Integer) As Integer
    End Function
    <DllImport("user32.dll", EntryPoint:="SetWindowLongW")>
    Private Shared Function SetWindowLong(hWnd As IntPtr, nIndex As Integer, dwNewLong As Integer) As Integer
    End Function


    <StructLayout(LayoutKind.Sequential)>
    Private Structure AccentPolicy
        Public AccentState As Integer
        Public AccentFlags As Integer
        Public GradientColor As UInteger
        Public AnimationId As Integer
    End Structure
    <StructLayout(LayoutKind.Sequential)>
    Private Structure WindowCompositionAttributeData
        Public Attribute As Integer
        Public Data As IntPtr
        Public SizeOfData As Integer
    End Structure
    <StructLayout(LayoutKind.Sequential)>
    Private Structure WindowRect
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
    <DllImport("user32.dll", EntryPoint:="SetWindowCompositionAttribute")>
    Private Shared Function SetWindowCompositionAttribute(hWnd As IntPtr, ByRef Data As WindowCompositionAttributeData) As Integer
    End Function
    <DllImport("user32.dll")>
    Private Shared Function GetWindowRect(hWnd As IntPtr, ByRef Rect As WindowRect) As <MarshalAs(UnmanagedType.Bool)> Boolean
    End Function
    <DllImport("gdi32.dll")>
    Private Shared Function CreateRoundRectRgn(Left As Integer, Top As Integer, Right As Integer, Bottom As Integer, Width As Integer, Height As Integer) As IntPtr
    End Function
    <DllImport("user32.dll")>
    Private Shared Function SetWindowRgn(hWnd As IntPtr, RegionHandle As IntPtr, <MarshalAs(UnmanagedType.Bool)> Redraw As Boolean) As Integer
    End Function
    <DllImport("gdi32.dll")>
    Private Shared Function DeleteObject(ObjectHandle As IntPtr) As <MarshalAs(UnmanagedType.Bool)> Boolean
    End Function
    <DllImport("dwmapi.dll")>
    Private Shared Function DwmSetWindowAttribute(hWnd As IntPtr, Attribute As Integer, ByRef Value As Integer, ValueSize As Integer) As Integer
    End Function

    Public Sub New(Optional ShowDuration As Boolean = True, Optional DurationFormat As Integer = 0)
        '窗口只作为承载画布，实际显示的圆角背景和文字都是独立的 WPF 元素。
        WindowStyle = WindowStyle.None
        AllowsTransparency = True
        Background = Brushes.Transparent
        ResizeMode = ResizeMode.NoResize
        ShowInTaskbar = False
        ShowActivated = False '显示/隐藏时不抢走启动器或游戏焦点
        Topmost = True
        WindowStartupLocation = WindowStartupLocation.CenterScreen
        SizeToContent = SizeToContent.Manual
        Width = CardWidth + ShadowPadding * 2
        Height = CardHeight + ShadowPadding * 2

        BackgroundShape = New Border With {
            .Width = CardWidth,
            .Height = CardHeight,
            .CornerRadius = New CornerRadius(CardRadius),
            .BorderThickness = New Thickness(1),
            .HorizontalAlignment = HorizontalAlignment.Center,
            .VerticalAlignment = VerticalAlignment.Center,
            .RenderTransformOrigin = New Point(0.5, 0.5),
            .RenderTransform = BackgroundScaleTransform,
            .IsHitTestVisible = False
        }
        BackgroundShape.SetResourceReference(Border.BorderBrushProperty, "ColorBrush3")
        BackgroundShape.Effect = CreateBackgroundShadow()
        BackgroundShape.Background = Brushes.White

        'Card 现在只是透明内容层；外部 LayoutRoot 统一接收拖动与未标记事件。
        Card = New Border With {
            .Width = CardWidth,
            .Height = CardHeight,
            .Padding = New Thickness(12),
            .Background = Brushes.Transparent,
            .HorizontalAlignment = HorizontalAlignment.Center,
            .VerticalAlignment = VerticalAlignment.Center,
            .Cursor = Cursors.SizeAll
        }
        DurationText = New TextBlock With {
            .Text = "未运行",
            .FontFamily = New FontFamily("Consolas"),
            .FontSize = 18,
            .FontWeight = FontWeights.SemiBold,
            .HorizontalAlignment = HorizontalAlignment.Center,
            .VerticalAlignment = VerticalAlignment.Center,
            .TextAlignment = TextAlignment.Center,
            .TextWrapping = TextWrapping.NoWrap,
            .IsHitTestVisible = True
        }
        AddHandler DurationText.MouseLeftButtonDown, AddressOf DurationText_MouseLeftButtonDown
        Card.Child = DurationText

        LayoutRoot = New Grid With {
            .Background = Brushes.Transparent,
            .Width = CardWidth + ShadowPadding * 2,
            .Height = CardHeight + ShadowPadding * 2,
            .RenderTransformOrigin = New Point(0.5, 0.5)
        }
        LayoutRoot.RenderTransform = New TransformGroup With {.Children = New TransformCollection({EnterScale, EnterTranslate})}
        LayoutRoot.Children.Add(BackgroundShape)
        LayoutRoot.Children.Add(Card)
        AddHandler LayoutRoot.MouseLeftButtonDown, AddressOf LayoutRoot_MouseLeftButtonDown
        AddHandler LayoutRoot.MouseMove, AddressOf LayoutRoot_MouseMove
        AddHandler LayoutRoot.MouseLeftButtonUp, AddressOf LayoutRoot_MouseLeftButtonUp
        AddHandler LayoutRoot.LostMouseCapture, AddressOf LayoutRoot_LostMouseCapture
        Content = LayoutRoot

        For Index = 0 To 6
            RgbGradient.GradientStops.Add(New GradientStop(Colors.Red, Index / 6.0))
        Next
        RgbTimer = New DispatcherTimer With {.Interval = TimeSpan.FromMilliseconds(RgbRefreshMilliseconds)}
        AddHandler RgbTimer.Tick, Sub(sender, args) UpdateRgbLighting()
        DurationTimer = New DispatcherTimer With {.Interval = TimeSpan.FromMilliseconds(NormalRefreshMilliseconds)}
        AddHandler DurationTimer.Tick, AddressOf DurationTimer_Tick
        RefreshAppearance()
        ApplyDurationDisplay(ShowDuration, DurationFormat)
    End Sub

    Protected Overrides Sub OnSourceInitialized(e As EventArgs)
        MyBase.OnSourceInitialized(e)
        '禁止鼠标点击激活悬浮窗：跟随模式下拖动时游戏仍是前台窗口，也不会打乱 MC+1 的 Z-order。
        Dim Handle = New WindowInteropHelper(Me).Handle
        Dim Style = GetWindowLong(Handle, GWL_EXSTYLE)
        SetWindowLong(Handle, GWL_EXSTYLE, Style Or WS_EX_NOACTIVATE)
        Dispatcher.BeginInvoke(New Action(Sub() UpdateFrostedBackdrop()), DispatcherPriority.Loaded)
    End Sub

    Private Shared Function CreateBackgroundShadow() As DropShadowEffect
        Return New DropShadowEffect With {
            .Color = Colors.Black,
            .BlurRadius = 16,
            .ShadowDepth = 2,
            .Direction = 270,
            .Opacity = 0.24
        }
    End Function

    ''' <summary>以淡入 + 轻微放大/上浮展示；若正在退场会取消退出续播入场，不重建窗口。</summary>
    Friend Sub ShowAnimated()
        _ExitGeneration += 1
        _IsExitAnimating = False
        ResetEnterState()
        Opacity = 0
        EnterScale.ScaleX = 0.92 : EnterScale.ScaleY = 0.92
        EnterTranslate.Y = 6
        IsHitTestVisible = True
        If Not IsVisible Then Show()
        Dim EaseOut As New QuadraticEase With {.EasingMode = EasingMode.EaseOut}
        Dim EnterDuration As New Duration(TimeSpan.FromMilliseconds(190))
        BeginAnimation(Window.OpacityProperty, New DoubleAnimation With {.From = 0, .To = 1, .Duration = EnterDuration, .EasingFunction = EaseOut})
        EnterScale.BeginAnimation(ScaleTransform.ScaleXProperty, New DoubleAnimation With {.From = 0.92, .To = 1, .Duration = EnterDuration, .EasingFunction = EaseOut})
        EnterScale.BeginAnimation(ScaleTransform.ScaleYProperty, New DoubleAnimation With {.From = 0.92, .To = 1, .Duration = EnterDuration, .EasingFunction = EaseOut})
        EnterTranslate.BeginAnimation(TranslateTransform.YProperty, New DoubleAnimation With {.From = 6, .To = 0, .Duration = EnterDuration, .EasingFunction = EaseOut})
    End Sub
    ''' <summary>以淡出 + 轻微缩小/下沉退出，完成后才 Hide；可被 ShowAnimated 中断。</summary>
    Friend Sub HideAnimated()
        If Not IsVisible OrElse _IsExitAnimating Then Return
        _ExitGeneration += 1
        Dim Generation = _ExitGeneration
        _IsExitAnimating = True
        _DragPending = False
        IsHitTestVisible = False
        Dim EaseIn As New QuadraticEase With {.EasingMode = EasingMode.EaseIn}
        Dim ExitDuration As New Duration(TimeSpan.FromMilliseconds(150))
        Dim Fade As New DoubleAnimation With {.To = 0, .Duration = ExitDuration, .EasingFunction = EaseIn}
        Dim CompletedHandler As EventHandler = Nothing
        CompletedHandler = Sub(sender, args)
                                RemoveHandler Fade.Completed, CompletedHandler
                                If Generation <> _ExitGeneration Then Return
                                _IsExitAnimating = False
                                Hide()
                                ResetEnterState()
                            End Sub
        AddHandler Fade.Completed, CompletedHandler
        BeginAnimation(Window.OpacityProperty, Fade)
        EnterScale.BeginAnimation(ScaleTransform.ScaleXProperty, New DoubleAnimation With {.To = 0.9, .Duration = ExitDuration, .EasingFunction = EaseIn})
        EnterScale.BeginAnimation(ScaleTransform.ScaleYProperty, New DoubleAnimation With {.To = 0.9, .Duration = ExitDuration, .EasingFunction = EaseIn})
        EnterTranslate.BeginAnimation(TranslateTransform.YProperty, New DoubleAnimation With {.To = 6, .Duration = ExitDuration, .EasingFunction = EaseIn})
    End Sub
    Friend Sub ShowImmediate()
        _ExitGeneration += 1
        _IsExitAnimating = False
        ResetEnterState()
        IsHitTestVisible = True
        If Not IsVisible Then Show()
    End Sub
    Friend Sub HideImmediate()
        _ExitGeneration += 1
        _IsExitAnimating = False
        ResetEnterState()
        If IsVisible Then Hide()
    End Sub
    Private Sub ResetEnterState()
        BeginAnimation(Window.OpacityProperty, Nothing)
        EnterScale.BeginAnimation(ScaleTransform.ScaleXProperty, Nothing)
        EnterScale.BeginAnimation(ScaleTransform.ScaleYProperty, Nothing)
        EnterTranslate.BeginAnimation(TranslateTransform.YProperty, Nothing)
        Opacity = 1
        EnterScale.ScaleX = 1 : EnterScale.ScaleY = 1
        EnterTranslate.Y = 0
    End Sub
    ''' <summary>恢复自由移动模式独立保存的 WPF 绝对坐标；只在自由模式调用。</summary>
    Friend Sub SetFreePosition(Left As Double, Top As Double)
        WindowStartupLocation = WindowStartupLocation.Manual
        Me.Left = Left
        Me.Top = Top
    End Sub

    ''' <summary>按设置刷新文字光效、字体、背景可见/背景色/模糊及整体/背景缩放。文字大小独立于背景缩放。</summary>
    Friend Sub RefreshAppearance()
        Dim ShowBackground As Boolean = Settings.Get(Of Boolean)("DstGameOverlayShowBackground")
        Dim EnableRgb As Boolean = Settings.Get(Of Boolean)("DstGameOverlayTextRgbEnabled")
        If EnableRgb AndAlso Not _RgbLightEnabled Then _RgbPhaseStartTicks = Stopwatch.GetTimestamp()
        _RgbLightEnabled = EnableRgb
        If _RgbLightEnabled Then
            UpdateRgbLighting()
            If IsVisible Then RgbTimer.Start()
        Else
            RgbTimer.Stop()
        End If
        Dim FontName As String = If(Settings.Get(Of String)("DstGameOverlayFontFamily"), "").Trim()
        If FontName = "" Then FontName = "Consolas"
        Try
            DurationText.FontFamily = New FontFamily(FontName)
        Catch ex As Exception
            DurationText.FontFamily = New FontFamily("Consolas")
        End Try
        DurationText.FontSize = Math.Max(8, Math.Min(48, Settings.Get(Of Integer)("DstGameOverlayFontSize")))

        BackgroundShape.Visibility = If(ShowBackground, Visibility.Visible, Visibility.Collapsed)
        _FrostedActive = ShowBackground AndAlso Settings.Get(Of Boolean)("DstGameOverlayBackgroundBlur")
        If _FrostedActive Then
            '毛玻璃完全由系统 Acrylic 实时模糊窗口背后内容；不再把自定义背景色铺在下面，也不叠加 WPF BlurEffect。
            BackgroundShape.Background = Brushes.Transparent
            BackgroundShape.Effect = Nothing
            BackgroundShape.BorderThickness = New Thickness(0)
            BackgroundShape.CornerRadius = New CornerRadius(0)
        Else
            BackgroundShape.BorderThickness = New Thickness(1)
            BackgroundShape.CornerRadius = New CornerRadius(CardRadius)
            Dim BackgroundColor = DstGameOverlayPalette.ColorFromColorRef(Settings.Get(Of Integer)("DstGameOverlayBackgroundColor"))
            Dim BackgroundBrush As New SolidColorBrush(BackgroundColor)
            BackgroundBrush.Freeze()
            BackgroundShape.Background = BackgroundBrush
            BackgroundShape.Effect = CreateBackgroundShadow()
            BackgroundShape.SetResourceReference(Border.BorderBrushProperty, "ColorBrush3")
        End If

        _OverallScale = Math.Max(50, Math.Min(200, Settings.Get(Of Integer)("DstGameOverlayOverallScale"))) / 100.0
        _BackgroundScale = Math.Max(50, Math.Min(150, Settings.Get(Of Integer)("DstGameOverlayBackgroundScale"))) / 100.0
        BackgroundScaleTransform.ScaleX = _BackgroundScale
        BackgroundScaleTransform.ScaleY = _BackgroundScale
        UpdateCardSize()
        ApplyTextForeground(LastRunning)
        UpdateFrostedBackdrop()
    End Sub

    ''' <summary>按标签实际字体和当前文本测量自然尺寸；宽高只增不减到最小卡片，文字换行关闭，背景与窗口包络随卡片一起更新。</summary>
    Private Function UpdateCardSize() As Boolean
        DurationText.Measure(New Size(Double.PositiveInfinity, Double.PositiveInfinity))
        Dim DesiredSize = DurationText.DesiredSize
        Dim NewWidth As Double = Math.Max(CardWidth, Math.Ceiling(DesiredSize.Width + CardHorizontalPadding * 2 + 2))
        Dim NewHeight As Double = Math.Max(CardHeight, Math.Ceiling(DesiredSize.Height + CardVerticalPadding * 2 + 2))
        If NewWidth = _CardWidth AndAlso NewHeight = _CardHeight Then Return False
        _CardWidth = NewWidth
        _CardHeight = NewHeight
        Card.Width = _CardWidth
        Card.Height = _CardHeight
        BackgroundShape.Width = _CardWidth
        BackgroundShape.Height = _CardHeight
        ApplyLayoutMetrics()
        If IsVisible Then UpdateFrostedBackdrop()
        Return True
    End Function

    ''' <summary>以随标签增长的卡片为基准计算阴影留白、背景缩放和整体缩放后的窗口尺寸。</summary>
    Private Sub ApplyLayoutMetrics()
        '毛玻璃下原生 Acrylic 覆盖整个 HWND 并由 DWM 圆角；窗口紧贴最终玻璃外形，不留透明阴影边距。
        Dim EdgePadding As Double = If(_FrostedActive, 0, ShadowPadding * 2)
        Dim EnvelopeWidth As Double = Math.Max(_CardWidth, _CardWidth * _BackgroundScale) + EdgePadding
        Dim EnvelopeHeight As Double = Math.Max(_CardHeight, _CardHeight * _BackgroundScale) + EdgePadding
        LayoutRoot.Width = EnvelopeWidth
        LayoutRoot.Height = EnvelopeHeight
        LayoutRoot.LayoutTransform = New ScaleTransform(_OverallScale, _OverallScale)
        Width = EnvelopeWidth * _OverallScale
        Height = EnvelopeHeight * _OverallScale
    End Sub

    Private Shared Function ToByteColor(Value As Integer) As Byte
        Return CByte(Math.Max(0, Math.Min(255, Value)))
    End Function
    ''' <summary>彩色RGB开启时文字使用同时可见多色的流动光谱，并叠加同色系柔和光晕；关闭时恢复主题前景且不留光效。</summary>
    Private Sub ApplyTextForeground(Running As Boolean)
        If _RgbLightEnabled Then
            UpdateRgbLighting()
            DurationText.Foreground = RgbGradient
            DurationText.Effect = RgbGlow
            If IsVisible Then RgbTimer.Start()
            Return
        End If
        RgbTimer.Stop()
        DurationText.Effect = Nothing
        Dim ChosenColor = DstGameOverlayPalette.ColorFromColorRef(Settings.Get(Of Integer)("DstGameOverlayTextColor"))
        Dim TextBrush As New SolidColorBrush(ChosenColor)
        TextBrush.Freeze()
        DurationText.Foreground = TextBrush
    End Sub

    ''' <summary>约30fps推进色相：七个色标横跨整段文字，相邻色标相差60°，整个光谱4.8s循环一周；光晕取时间相位偏移后的饱和色。</summary>
    Private Sub UpdateRgbLighting()
        If Not _RgbLightEnabled Then Return
        Dim ElapsedSeconds As Double = (Stopwatch.GetTimestamp() - _RgbPhaseStartTicks) / Stopwatch.Frequency
        Dim Phase As Double = (ElapsedSeconds / RgbCycleSeconds * 360.0) Mod 360.0
        If Phase < 0 Then Phase += 360.0
        For Index = 0 To RgbGradient.GradientStops.Count - 1
            RgbGradient.GradientStops(Index).Color = HsvToRgb((Phase + Index * 60.0) Mod 360.0, 1.0, 0.92)
        Next
        RgbGlow.Color = HsvToRgb((Phase + 180.0) Mod 360.0, 1.0, 1.0)
    End Sub

    Private Shared Function HsvToRgb(Hue As Double, Saturation As Double, Value As Double) As Color
        Dim NormalHue As Double = ((Hue Mod 360.0) + 360.0) Mod 360.0
        Dim Chroma As Double = Value * Saturation
        Dim Secondary As Double = Chroma * (1 - Math.Abs((NormalHue / 60.0) Mod 2 - 1))
        Dim Offset As Double = Value - Chroma
        Dim R As Double = 0, G As Double = 0, B As Double = 0
        Select Case CInt(Math.Floor(NormalHue / 60.0))
            Case 0 : R = Chroma : G = Secondary
            Case 1 : R = Secondary : G = Chroma
            Case 2 : G = Chroma : B = Secondary
            Case 3 : G = Secondary : B = Chroma
            Case 4 : R = Secondary : B = Chroma
            Case Else : R = Chroma : B = Secondary
        End Select
        Return Color.FromRgb(CByte(Math.Round((R + Offset) * 255)), CByte(Math.Round((G + Offset) * 255)), CByte(Math.Round((B + Offset) * 255)))
    End Function

    ''' <summary>仅在毛玻璃开启且背景可见时让系统 Acrylic 模糊窗口背后的实时内容；圆角区域取最终显示的玻璃卡片，毛玻璃下忽略更小的背景缩放以免裁切文字。</summary>
    Private Sub UpdateFrostedBackdrop()
        Dim Handle = New WindowInteropHelper(Me).Handle
        If Handle = IntPtr.Zero Then Return
        Try
            ApplyNativeAccent(Handle, _FrostedActive)
        Catch ex As Exception
            Logger.Warn(ex, "更新悬浮窗毛玻璃失败")
        End Try
    End Sub

    Private Shared Sub ApplyNativeAccent(Handle As IntPtr, Enabled As Boolean)
        'DWM 的窗口圆角作用于最终合成表面；DWMWA_WINDOW_CORNER_PREFERENCE=33，ROUND=2 / DONOTROUND=1。
        Dim Preference As Integer = If(Enabled, 2, 1)
        DwmSetWindowAttribute(Handle, 33, Preference, 4)
        Dim Policy As New AccentPolicy With {
            .AccentState = If(Enabled, 4, 0),
            .AccentFlags = If(Enabled, 2, 0),
            .GradientColor = If(Enabled, FrostedTint, 0UI),
            .AnimationId = 0
        }
        Dim PolicyPointer As IntPtr = Marshal.AllocHGlobal(Marshal.SizeOf(GetType(AccentPolicy)))
        Try
            Marshal.StructureToPtr(Policy, PolicyPointer, False)
            Dim Data As New WindowCompositionAttributeData With {
                .Attribute = 19,
                .Data = PolicyPointer,
                .SizeOfData = Marshal.SizeOf(GetType(AccentPolicy))
            }
            SetWindowCompositionAttribute(Handle, Data)
        Finally
            Marshal.FreeHGlobal(PolicyPointer)
        End Try
    End Sub

    ''' <summary>应用「是否显示时长 / 显示方式」。只在悬浮窗可见时运行刷新计时器。</summary>
    Friend Sub ApplyDurationDisplay(ShowDuration As Boolean, DurationFormat As Integer)
        Me.ShowDuration = ShowDuration
        Me.DurationFormat = DstGameOverlay.NormalizeDurationFormat(DurationFormat)
        DurationTimer.Interval = TimeSpan.FromMilliseconds(If(DstGameOverlay.DurationFormatUsesMilliseconds(Me.DurationFormat), FastRefreshMilliseconds, NormalRefreshMilliseconds))
        If Not ShowDuration Then
            DurationTimer.Stop()
            DurationText.Visibility = Visibility.Collapsed
            HasRenderedState = False
            LastTargetPid = -1
            LastRunning = False
            Return
        End If
        DurationText.Visibility = Visibility.Visible
        UpdateDuration()
        If IsVisible Then RestartDurationTimer()
    End Sub

    Private Sub RestartDurationTimer()
        DurationTimer.Stop()
        If IsVisible AndAlso ShowDuration Then DurationTimer.Start()
    End Sub
    Private Sub Overlay_IsVisibleChanged(sender As Object, e As DependencyPropertyChangedEventArgs) Handles Me.IsVisibleChanged
        If IsVisible Then
            UpdateDuration()
            RestartDurationTimer()
            If _RgbLightEnabled Then RgbTimer.Start()
            UpdateFrostedBackdrop()
        Else
            DurationTimer.Stop()
            RgbTimer.Stop()
        End If
    End Sub
    Protected Overrides Sub OnClosed(e As EventArgs)
        _ExitGeneration += 1
        _IsExitAnimating = False
        DurationTimer.Stop()
        RgbTimer.Stop()
        MyBase.OnClosed(e)
    End Sub

    Private Sub DurationTimer_Tick(sender As Object, e As EventArgs)
        UpdateDuration()
    End Sub

    Private Sub UpdateDuration()
        If Not ShowDuration Then Return
        Dim Sessions = ModPlayTime.PlayTimeRunningSnapshot()
        Dim Target As ModPlayTime.PlayTimeSession = Nothing
        If Sessions.Count = 1 Then
            Target = Sessions(0)
        ElseIf Sessions.Count > 1 Then
            Target = DstGameOverlay.SelectGameOverlaySession(Sessions, DstGameOverlay.GameOverlayForegroundProcessId())
        End If

        Dim NewRunning As Boolean = Target IsNot Nothing
        Dim NewPid As Integer = If(NewRunning, Target.Pid, 0)
        Dim NewText As String
        If NewRunning Then
            Dim Elapsed As TimeSpan = Date.Now - Target.StartTime
            If Elapsed < TimeSpan.Zero Then Elapsed = TimeSpan.Zero
            NewText = DstGameOverlay.FormatGameOverlayDuration(Elapsed, DurationFormat)
        Else
            NewText = "未运行"
        End If
        If DurationText.Text <> NewText Then
            DurationText.Text = NewText
            UpdateCardSize()
        End If

        Dim StateChanged As Boolean = Not HasRenderedState OrElse NewPid <> LastTargetPid OrElse NewRunning <> LastRunning
        If Not StateChanged Then Return
        ApplyTextForeground(NewRunning)
        Dim Fade As New DoubleAnimation With {
            .From = 0.25,
            .To = 1.0,
            .Duration = New Duration(TimeSpan.FromMilliseconds(140)),
            .EasingFunction = New QuadraticEase With {.EasingMode = EasingMode.EaseOut}
        }
        DurationText.BeginAnimation(UIElement.OpacityProperty, Fade)
        HasRenderedState = True
        LastTargetPid = NewPid
        LastRunning = NewRunning
    End Sub

    ''' <summary>标签自己的双击事件：循环到下一显示方式并写回设置，不在卡片或窗口上猜点击来源。</summary>
    Private Sub DurationText_MouseLeftButtonDown(sender As Object, e As MouseButtonEventArgs)
        If e.ChangedButton <> MouseButton.Left OrElse e.ClickCount <> 2 Then Return
        DstGameOverlay.CycleDurationFormat()
        e.Handled = True
    End Sub

    '按下先记录并捕获；移动超过系统阈值后才进入拖动。这样单击/双击标签不会先被 DragMove 吞掉。
    Private Sub LayoutRoot_MouseLeftButtonDown(sender As Object, e As MouseButtonEventArgs)
        If e.ChangedButton <> MouseButton.Left OrElse e.LeftButton <> MouseButtonState.Pressed Then Return
        _DragPending = True
        _DragStartPoint = e.GetPosition(LayoutRoot)
        LayoutRoot.CaptureMouse()
    End Sub
    Private Sub LayoutRoot_MouseMove(sender As Object, e As MouseEventArgs)
        If Not _DragPending OrElse e.LeftButton <> MouseButtonState.Pressed Then Return
        Dim Current = e.GetPosition(LayoutRoot)
        If Math.Abs(Current.X - _DragStartPoint.X) < SystemParameters.MinimumHorizontalDragDistance AndAlso
           Math.Abs(Current.Y - _DragStartPoint.Y) < SystemParameters.MinimumVerticalDragDistance Then Return
        _DragPending = False
        LayoutRoot.ReleaseMouseCapture()
        _IsUserDragging = True
        Try
            DragMove()
        Catch ex As InvalidOperationException
            '鼠标在进入系统移动循环前已松开：作为一次未拖动处理。
        Finally
            _IsUserDragging = False
        End Try
        RaiseEvent UserDragCompleted()
    End Sub
    Private Sub LayoutRoot_MouseLeftButtonUp(sender As Object, e As MouseButtonEventArgs)
        If _DragPending Then
            _DragPending = False
            LayoutRoot.ReleaseMouseCapture()
        End If
    End Sub
    Private Sub LayoutRoot_LostMouseCapture(sender As Object, e As MouseEventArgs)
        _DragPending = False
    End Sub

End Class
