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
    'Acrylic 的 GradientColor 是 AABBGGRR；强度同时提高着色灰度与Alpha：低强度是薄而通透的浅灰雾，高强度趋近乳白。
    Private Const FrostedMinGray As Integer = 204
    Private Const FrostedMaxGray As Integer = 255
    Private Const FrostedMinAlpha As Integer = 8
    Private Const FrostedMaxAlpha As Integer = 200
    Private Const WS_EX_TRANSPARENT As Integer = &H20
    Private Const WS_EX_TOOLWINDOW As Integer = &H80
    Private Const BackdropWindowStyle As UInteger = &H80000004UI
    Private Const NativeSWP_NOACTIVATE As UInteger = &H10UI
    Private Const NativeSWP_SHOWWINDOW As UInteger = &H40UI
    Private Const NativeSWP_NOOWNERZORDER As UInteger = &H200UI
    Private Const FastRefreshMilliseconds As Integer = 33
    Private Const NormalRefreshMilliseconds As Integer = 100
    Private Const GWL_EXSTYLE As Integer = -20
    Private Const WS_EX_NOACTIVATE As Integer = &H8000000

    ''' <summary>透明的内容命中与拖动区，时长标签是其子元素。</summary>
    Public ReadOnly Property Card As Border
    ''' <summary>真正的背景盒：直接包含透明标签层和时长标签；自身背景/边框/渲染尺寸随标签自然撑大。</summary>
    Public ReadOnly Property BackgroundShape As Border
    Public ReadOnly Property LayoutRoot As Grid
    ''' <summary>卡片内显示运行时长或“未运行”的标签，双击缩放方向由本标签的鼠标事件处理。</summary>
    Public ReadOnly Property DurationText As TextBlock

    Private ReadOnly DurationTimer As DispatcherTimer
    Private ReadOnly RgbTimer As DispatcherTimer
    Private _FrostedWindow As Window = Nothing
    Private _FrostedBackdropHandle As IntPtr = IntPtr.Zero
    Private ReadOnly FrostedSyncTimer As DispatcherTimer
    Private ReadOnly OverlayContextMenu As ContextMenu
    Private Const OverallZoomWheelStep As Integer = 5
    Private Const RgbRefreshMilliseconds As Integer = 33
    Private Const RgbCycleSeconds As Double = 4.8
    Private ReadOnly RgbGradient As New LinearGradientBrush With {
        .StartPoint = New Point(0, 0.5),
        .EndPoint = New Point(1, 0.5),
        .MappingMode = BrushMappingMode.RelativeToBoundingBox,
        .SpreadMethod = GradientSpreadMethod.Pad
    }
    Private ReadOnly LiquidGradient As New LinearGradientBrush
    Private ReadOnly LiquidBorderBrush As New LinearGradientBrush
    Private ReadOnly LiquidTranslate As New TranslateTransform
    Private ReadOnly LiquidTimer As DispatcherTimer
    Private _LiquidGlassActive As Boolean = False
    Private _LiquidPhaseStartTicks As Long = Stopwatch.GetTimestamp()
    Private ReadOnly RgbGlow As New DropShadowEffect With {
        .Color = Colors.Red,
        .BlurRadius = 18,
        .ShadowDepth = 0,
        .Opacity = 0.92,
        .RenderingBias = RenderingBias.Performance
    }
    Private _RgbPhaseStartTicks As Long = Stopwatch.GetTimestamp()
    Private _RgbLightEnabled As Boolean = False
    Private _RgbColorEnabled As Boolean = False
    Private _RgbGlowEnabled As Boolean = False
    Private ReadOnly BackgroundScaleTransform As New ScaleTransform(1, 1)
    Private ReadOnly BackgroundShadowScaleTransform As New ScaleTransform(1, 1)
    Private ReadOnly CardCompensationTransform As New ScaleTransform(1, 1)
    Private ReadOnly ShadowLayer As Border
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
    ''' <summary>毛玻璃使用独立原生底层窗口时它的HWND；非毛玻璃或未创建时为0，供跟随定位维持Z-order。</summary>
    Friend ReadOnly Property FrostedBackdropHandle As IntPtr
        Get
            Return _FrostedBackdropHandle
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
    <DllImport("user32.dll", EntryPoint:="CreateWindowExW", CharSet:=CharSet.Unicode, SetLastError:=True)>
    Private Shared Function CreateWindowEx(dwExStyle As UInteger, lpClassName As String, lpWindowName As String, dwStyle As UInteger, X As Integer, Y As Integer, Width As Integer, Height As Integer, hWndParent As IntPtr, hMenu As IntPtr, hInstance As IntPtr, lpParam As IntPtr) As IntPtr
    End Function
    <DllImport("user32.dll")>
    Private Shared Function DestroyWindow(hWnd As IntPtr) As <MarshalAs(UnmanagedType.Bool)> Boolean
    End Function
    <DllImport("user32.dll")>
    Private Shared Function ShowWindow(hWnd As IntPtr, nCmdShow As Integer) As <MarshalAs(UnmanagedType.Bool)> Boolean
    End Function
    <DllImport("user32.dll")>
    Private Shared Function SetWindowPos(hWnd As IntPtr, hWndInsertAfter As IntPtr, X As Integer, Y As Integer, cx As Integer, cy As Integer, uFlags As UInteger) As <MarshalAs(UnmanagedType.Bool)> Boolean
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

        '整体盒 LayoutRoot → 背景盒 BackgroundShape → 透明标签层 Card → DurationText；
        '阴影单独放背景视觉下层，避免 WPF 父级 Effect 连文字一起栅格化。
        ShadowLayer = New Border With {
            .CornerRadius = New CornerRadius(CardRadius),
            .HorizontalAlignment = HorizontalAlignment.Center,
            .VerticalAlignment = VerticalAlignment.Center,
            .RenderTransformOrigin = New Point(0.5, 0.5),
            .RenderTransform = BackgroundShadowScaleTransform,
            .Effect = CreateBackgroundShadow(),
            .Background = Brushes.White,
            .IsHitTestVisible = False,
            .Visibility = Visibility.Collapsed
        }
        BackgroundShape = New Border With {
            .MinWidth = CardWidth,
            .MinHeight = CardHeight,
            .Padding = New Thickness(CardHorizontalPadding, CardVerticalPadding, CardHorizontalPadding, CardVerticalPadding),
            .CornerRadius = New CornerRadius(CardRadius),
            .BorderThickness = New Thickness(1),
            .HorizontalAlignment = HorizontalAlignment.Center,
            .VerticalAlignment = VerticalAlignment.Center,
            .RenderTransformOrigin = New Point(0.5, 0.5),
            .RenderTransform = BackgroundScaleTransform,
            .IsHitTestVisible = True,
            .Child = Nothing
        }
        BackgroundShape.SetResourceReference(Border.BorderBrushProperty, "ColorBrush3")
        BackgroundShape.Background = Brushes.White

        'Card 是背景盒内部的透明标签载体，反向缩放抵消背景缩放，标签字号永远不随背景盒放大/缩小。
        Card = New Border With {
            .Padding = New Thickness(0),
            .Background = Brushes.Transparent,
            .HorizontalAlignment = HorizontalAlignment.Stretch,
            .VerticalAlignment = VerticalAlignment.Stretch,
            .RenderTransformOrigin = New Point(0.5, 0.5),
            .RenderTransform = CardCompensationTransform,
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
        BackgroundShape.Child = Card

        LayoutRoot = New Grid With {
            .Background = Brushes.Transparent,
            .Width = CardWidth + ShadowPadding * 2,
            .Height = CardHeight + ShadowPadding * 2,
            .RenderTransformOrigin = New Point(0.5, 0.5)
        }
        LayoutRoot.RenderTransform = New TransformGroup With {.Children = New TransformCollection({EnterScale, EnterTranslate})}
        LayoutRoot.Children.Add(ShadowLayer)
        LayoutRoot.Children.Add(BackgroundShape)
        AddHandler LayoutRoot.MouseLeftButtonDown, AddressOf LayoutRoot_MouseLeftButtonDown
        AddHandler LayoutRoot.MouseMove, AddressOf LayoutRoot_MouseMove
        AddHandler LayoutRoot.MouseLeftButtonUp, AddressOf LayoutRoot_MouseLeftButtonUp
        AddHandler LayoutRoot.LostMouseCapture, AddressOf LayoutRoot_LostMouseCapture
        AddHandler LayoutRoot.PreviewMouseWheel, AddressOf LayoutRoot_PreviewMouseWheel
        OverlayContextMenu = New ContextMenu
        Dim SettingsMenuItem As New MenuItem With {.Header = "设置"}
        AddHandler SettingsMenuItem.Click, AddressOf OverlaySettingsMenuItem_Click
        OverlayContextMenu.Items.Add(SettingsMenuItem)
        LayoutRoot.ContextMenu = OverlayContextMenu
        Content = LayoutRoot

        For Index = 0 To 6
            RgbGradient.GradientStops.Add(New GradientStop(Colors.Red, Index / 6.0))
        Next
        '液态玻璃：真实的系统背后模糊保留，WPF叠加缓慢流动的斜向镜面高光、冷色折射边与柔和外发光。
        LiquidGradient.StartPoint = New Point(0, 0)
        LiquidGradient.EndPoint = New Point(1, 1)
        LiquidGradient.MappingMode = BrushMappingMode.RelativeToBoundingBox
        LiquidGradient.SpreadMethod = GradientSpreadMethod.Reflect
        LiquidGradient.RelativeTransform = LiquidTranslate
        LiquidGradient.GradientStops.Add(New GradientStop(Color.FromArgb(4, 255, 255, 255), 0.0))
        LiquidGradient.GradientStops.Add(New GradientStop(Color.FromArgb(8, 255, 255, 255), 0.18))
        LiquidGradient.GradientStops.Add(New GradientStop(Color.FromArgb(112, 255, 255, 255), 0.32))
        LiquidGradient.GradientStops.Add(New GradientStop(Color.FromArgb(22, 255, 255, 255), 0.41))
        LiquidGradient.GradientStops.Add(New GradientStop(Color.FromArgb(0, 255, 255, 255), 0.55))
        LiquidGradient.GradientStops.Add(New GradientStop(Color.FromArgb(64, 225, 243, 255), 0.7))
        LiquidGradient.GradientStops.Add(New GradientStop(Color.FromArgb(142, 255, 255, 255), 0.82))
        LiquidGradient.GradientStops.Add(New GradientStop(Color.FromArgb(28, 224, 242, 255), 0.91))
        LiquidGradient.GradientStops.Add(New GradientStop(Color.FromArgb(4, 255, 240, 250), 1.0))
        LiquidBorderBrush.StartPoint = New Point(0, 0)
        LiquidBorderBrush.EndPoint = New Point(1, 1)
        LiquidBorderBrush.GradientStops.Add(New GradientStop(Color.FromArgb(235, 255, 255, 255), 0.0))
        LiquidBorderBrush.GradientStops.Add(New GradientStop(Color.FromArgb(42, 255, 255, 255), 0.3))
        LiquidBorderBrush.GradientStops.Add(New GradientStop(Color.FromArgb(205, 209, 238, 255), 0.52))
        LiquidBorderBrush.GradientStops.Add(New GradientStop(Color.FromArgb(36, 255, 255, 255), 0.76))
        LiquidBorderBrush.GradientStops.Add(New GradientStop(Color.FromArgb(225, 255, 240, 250), 1.0))
        LiquidTimer = New DispatcherTimer With {.Interval = TimeSpan.FromMilliseconds(33)}
        AddHandler LiquidTimer.Tick, Sub(sender, args) UpdateLiquidGlassPhase()
        RgbTimer = New DispatcherTimer With {.Interval = TimeSpan.FromMilliseconds(RgbRefreshMilliseconds)}
        AddHandler RgbTimer.Tick, Sub(sender, args) UpdateRgbLighting()
        FrostedSyncTimer = New DispatcherTimer With {.Interval = TimeSpan.FromMilliseconds(220)}
        AddHandler FrostedSyncTimer.Tick, Sub(sender, args)
                                                  FrostedSyncTimer.Stop()
                                                  If _FrostedActive AndAlso IsVisible Then UpdateFrostedBackdrop()
                                              End Sub
        AddHandler Me.LocationChanged, Sub(sender, args) If _FrostedActive AndAlso IsVisible Then UpdateFrostedBackdrop()
        AddHandler Me.SizeChanged, Sub(sender, args) If _FrostedActive AndAlso IsVisible Then UpdateFrostedBackdrop()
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
        If _FrostedActive Then
            FrostedSyncTimer.Stop()
            FrostedSyncTimer.Start()
        End If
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
        Dim EnableRgbColor As Boolean = Settings.Get(Of Boolean)("DstGameOverlayTextRgbEnabled")
        Dim EnableRgbGlow As Boolean = Settings.Get(Of Boolean)("DstGameOverlayTextRgbGlowEnabled")
        Dim EnableRgbAnimation As Boolean = EnableRgbColor OrElse EnableRgbGlow
        If EnableRgbAnimation AndAlso Not _RgbLightEnabled Then _RgbPhaseStartTicks = Stopwatch.GetTimestamp()
        _RgbColorEnabled = EnableRgbColor
        _RgbGlowEnabled = EnableRgbGlow
        _RgbLightEnabled = EnableRgbAnimation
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

        '背景盒永远不折叠：隐藏背景只隐藏其视觉绘制，内部的标签继续可见并可拖动。
        BackgroundShape.Visibility = Visibility.Visible
        _FrostedActive = ShowBackground AndAlso Settings.Get(Of Boolean)("DstGameOverlayBackgroundBlur")
        If _FrostedActive Then
            '液态玻璃保留系统 Acrylic 的真实背景模糊，叠加缓慢流动的斜向高光、折射色边和外层柔光。
            '强度0完全透明只留不可见命中层；100纯白不透明；1..99显示液态玻璃。
            Dim Strength As Integer = GetFrostedStrength()
            LiquidTimer.Stop()
            If Strength >= 100 Then
                _LiquidGlassActive = False
                BackgroundShape.BorderThickness = New Thickness(0)
                BackgroundShape.Background = Brushes.White
                BackgroundShape.CornerRadius = New CornerRadius(CardRadius)
                ShadowLayer.Visibility = Visibility.Collapsed
            ElseIf Strength <= 0 Then
                _LiquidGlassActive = False
                BackgroundShape.BorderThickness = New Thickness(0)
                Dim HitGlass As New SolidColorBrush(Color.FromArgb(1, 255, 255, 255))
                HitGlass.Freeze()
                BackgroundShape.Background = HitGlass
                BackgroundShape.CornerRadius = New CornerRadius(0)
                ShadowLayer.Visibility = Visibility.Collapsed
            Else
                If Not _LiquidGlassActive Then _LiquidPhaseStartTicks = Stopwatch.GetTimestamp()
                _LiquidGlassActive = True
                UpdateLiquidGlassPhase()
                BackgroundShape.BorderThickness = New Thickness(1)
                BackgroundShape.BorderBrush = LiquidBorderBrush
                BackgroundShape.CornerRadius = New CornerRadius(8)
                BackgroundShape.Background = LiquidGradient
                ShadowLayer.Width = _CardWidth
                ShadowLayer.Height = _CardHeight
                ShadowLayer.CornerRadius = New CornerRadius(8)
                Dim GlowFill As New SolidColorBrush(Color.FromArgb(44, 232, 246, 255))
                GlowFill.Freeze()
                ShadowLayer.Background = GlowFill
                ShadowLayer.Effect = New DropShadowEffect With {
                    .Color = Color.FromRgb(221, 242, 255),
                    .BlurRadius = 20,
                    .ShadowDepth = 0,
                    .Opacity = 0.62,
                    .RenderingBias = RenderingBias.Performance
                }
                ShadowLayer.Visibility = Visibility.Visible
                If IsVisible Then LiquidTimer.Start()
            End If
        ElseIf ShowBackground Then
            _LiquidGlassActive = False
            LiquidTimer.Stop()
            BackgroundShape.BorderThickness = New Thickness(1)
            BackgroundShape.CornerRadius = New CornerRadius(CardRadius)
            Dim BackgroundColor = DstGameOverlayPalette.ColorFromColorRef(Settings.Get(Of Integer)("DstGameOverlayBackgroundColor"))
            Dim BackgroundBrush As New SolidColorBrush(BackgroundColor)
            BackgroundBrush.Freeze()
            BackgroundShape.Background = BackgroundBrush
            BackgroundShape.SetResourceReference(Border.BorderBrushProperty, "ColorBrush3")
            ShadowLayer.Background = BackgroundBrush
            ShadowLayer.CornerRadius = New CornerRadius(CardRadius)
            ShadowLayer.Effect = CreateBackgroundShadow()
            ShadowLayer.Visibility = Visibility.Visible
        Else
            '无背景：只有标签裸露；背景盒保留透明命中区域供拖动。
            _LiquidGlassActive = False
            LiquidTimer.Stop()
            BackgroundShape.Background = Brushes.Transparent
            BackgroundShape.BorderThickness = New Thickness(0)
            BackgroundShape.CornerRadius = New CornerRadius(CardRadius)
            ShadowLayer.Visibility = Visibility.Collapsed
        End If

        _OverallScale = Math.Max(50, Math.Min(200, Settings.Get(Of Integer)("DstGameOverlayOverallScale"))) / 100.0
        _BackgroundScale = Math.Max(50, Math.Min(150, Settings.Get(Of Integer)("DstGameOverlayBackgroundScale"))) / 100.0
        BackgroundScaleTransform.ScaleX = _BackgroundScale
        BackgroundScaleTransform.ScaleY = _BackgroundScale
        BackgroundShadowScaleTransform.ScaleX = _BackgroundScale
        BackgroundShadowScaleTransform.ScaleY = _BackgroundScale
        '背景盒缩放会沿视觉树传给子级，透明标签层以反向缩放抵消，保持字号和内部布局不变。
        CardCompensationTransform.ScaleX = 1.0 / _BackgroundScale
        CardCompensationTransform.ScaleY = 1.0 / _BackgroundScale
        UpdateCardSize()
        ApplyTextForeground(LastRunning)
        UpdateFrostedBackdrop()
    End Sub

    ''' <summary>让 WPF 从标签自然测量透明层再传给背景 Border（含Padding/MinWidth/MinHeight），整体盒只需容纳该背景盒及其缩放后的外形。</summary>
    Private Function UpdateCardSize() As Boolean
        '标签/字体/内边距或边框变化会先使子级测量失效；直接测量真实背景盒得到自然DesiredSize，不再手工拼宽高。
        BackgroundShape.InvalidateMeasure()
        BackgroundShape.Measure(New Size(Double.PositiveInfinity, Double.PositiveInfinity))
        Dim NaturalSize = BackgroundShape.DesiredSize
        Dim NewWidth As Double = Math.Max(CardWidth, Math.Ceiling(NaturalSize.Width))
        Dim NewHeight As Double = Math.Max(CardHeight, Math.Ceiling(NaturalSize.Height))
        If NewWidth = _CardWidth AndAlso NewHeight = _CardHeight Then
            '背景缩放或边距变化时自然尺寸可能不变，但整体盒仍必须按新的缩放/留白重算。
            ApplyLayoutMetrics()
            If IsVisible Then UpdateFrostedBackdrop()
            Return False
        End If
        _CardWidth = NewWidth
        _CardHeight = NewHeight
        '阴影辅助层复刻背景盒的外形；它不包含标签，因此父级DropShadow不会作用到文字或RGB光效。
        ShadowLayer.Width = _CardWidth
        ShadowLayer.Height = _CardHeight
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

    ''' <summary>文字彩色与发光互相独立：彩色只控制流动光谱前景，发光只控制RGB DropShadow光晕；关闭彩色时仍使用调色盘选择的文字实色。</summary>
    Private Sub ApplyTextForeground(Running As Boolean)
        If _RgbColorEnabled Then
            DurationText.Foreground = RgbGradient
        Else
            Dim ChosenColor = DstGameOverlayPalette.ColorFromColorRef(Settings.Get(Of Integer)("DstGameOverlayTextColor"))
            Dim TextBrush As New SolidColorBrush(ChosenColor)
            TextBrush.Freeze()
            DurationText.Foreground = TextBrush
        End If
        If _RgbGlowEnabled Then
            DurationText.Effect = RgbGlow
        Else
            DurationText.Effect = Nothing
        End If
        If _RgbLightEnabled Then
            UpdateRgbLighting()
            If IsVisible Then RgbTimer.Start() Else RgbTimer.Stop()
        Else
            RgbTimer.Stop()
        End If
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

    ''' <summary>液态光泽缓慢游移：高光斜率保持不变，镜面亮带在两个不同周期上轻微漂移，避免机械直线感。</summary>
    Private Sub UpdateLiquidGlassPhase()
        If Not _LiquidGlassActive Then
            LiquidTimer.Stop()
            Return
        End If
        Dim Seconds As Double = (Stopwatch.GetTimestamp() - _LiquidPhaseStartTicks) / Stopwatch.Frequency
        LiquidTranslate.X = 0.32 * Math.Sin(Seconds / 6.4 * 2 * Math.PI)
        LiquidTranslate.Y = 0.16 * Math.Sin(Seconds / 8.1 * 2 * Math.PI + 1.15)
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

    ''' <summary>毛玻璃由独立、不可命中的原生Acrylic底层窗口绘制；大小/圆角严格取实际BackgroundShape渲染范围，不随外层透明留白或整体盒扩张。强度映射为中性灰tint的Alpha(8..64)。</summary>
    Private Sub UpdateFrostedBackdrop()
        Dim Handle = New WindowInteropHelper(Me).Handle
        If Handle = IntPtr.Zero Then Return
        Try
            ApplyNativeAccent(Handle, False, 0)
            Dim Strength As Integer = GetFrostedStrength()
            '强度0完全透明、100完全纯白，两个端点都不需要原生Acrylic宿主。
            If Not _FrostedActive OrElse Not IsVisible OrElse Strength <= 0 OrElse Strength >= 100 Then
                If _FrostedBackdropHandle <> IntPtr.Zero Then ShowWindow(_FrostedBackdropHandle, 0)
                Return
            End If
            Dim Backdrop = EnsureFrostedBackdrop()
            If Backdrop = IntPtr.Zero Then Return
            If BackgroundShape.ActualWidth <= 0 OrElse BackgroundShape.ActualHeight <= 0 Then Return
            Dim Bounds As Rect = BackgroundShape.TransformToAncestor(Me).TransformBounds(New Rect(0, 0, BackgroundShape.ActualWidth, BackgroundShape.ActualHeight))
            Dim TopLeft As Point = PointToScreen(Bounds.TopLeft)
            Dim BottomRight As Point = PointToScreen(Bounds.BottomRight)
            Dim PixelWidth As Integer = Math.Max(1, CInt(Math.Round(BottomRight.X - TopLeft.X)))
            Dim PixelHeight As Integer = Math.Max(1, CInt(Math.Round(BottomRight.Y - TopLeft.Y)))
            Dim X As Integer = CInt(Math.Round(TopLeft.X))
            Dim Y As Integer = CInt(Math.Round(TopLeft.Y))
            Dim RadiusX As Integer = CInt(Math.Round(CardRadius * (BottomRight.X - TopLeft.X) / Math.Max(1.0, BackgroundShape.ActualWidth)))
            Dim RadiusY As Integer = CInt(Math.Round(CardRadius * (BottomRight.Y - TopLeft.Y) / Math.Max(1.0, BackgroundShape.ActualHeight)))
            Dim DiameterX As Integer = Math.Max(1, Math.Min(PixelWidth, RadiusX * 2))
            Dim DiameterY As Integer = Math.Max(1, Math.Min(PixelHeight, RadiusY * 2))
            SetWindowPos(Backdrop, Handle, X, Y, PixelWidth, PixelHeight, NativeSWP_NOACTIVATE Or NativeSWP_SHOWWINDOW Or NativeSWP_NOOWNERZORDER)
            ApplyNativeAccent(Backdrop, True, GetFrostedTint())
        Catch ex As Exception
            Logger.Warn(ex, "更新悬浮窗毛玻璃失败")
        End Try
    End Sub

    Private Function EnsureFrostedBackdrop() As IntPtr
        If _FrostedBackdropHandle <> IntPtr.Zero Then Return _FrostedBackdropHandle
        Try
            '旧版 SetWindowCompositionAttribute Acrylic 在普通原生窗口上会退化为不透明白底；使用与主窗相同的透明分层 WPF 宿主才能由DWM合成模糊。
            _FrostedWindow = New Window With {
                .WindowStyle = WindowStyle.None,
                .AllowsTransparency = True,
                .Background = Brushes.Transparent,
                .ShowInTaskbar = False,
                .ShowActivated = False,
                .ResizeMode = ResizeMode.NoResize,
                .WindowStartupLocation = WindowStartupLocation.Manual,
                .Width = 1,
                .Height = 1
            }
            _FrostedWindow.Show()
            _FrostedBackdropHandle = New WindowInteropHelper(_FrostedWindow).Handle
            If _FrostedBackdropHandle <> IntPtr.Zero Then
                Dim Style = GetWindowLong(_FrostedBackdropHandle, GWL_EXSTYLE)
                SetWindowLong(_FrostedBackdropHandle, GWL_EXSTYLE, Style Or WS_EX_NOACTIVATE Or WS_EX_TRANSPARENT Or WS_EX_TOOLWINDOW)
            End If
        Catch ex As Exception
            Logger.Warn(ex, "创建毛玻璃底层宿主失败")
        End Try
        Return _FrostedBackdropHandle
    End Function

    Private Shared Function GetFrostedStrength() As Integer
        Return Math.Max(0, Math.Min(100, Settings.Get(Of Integer)("DstGameOverlayBackgroundBlurStrength")))
    End Function

    Private Shared Function GetFrostedTint() As UInteger
        Dim Strength As Integer = GetFrostedStrength()
        If Strength <= 0 Then Return 0UI
        If Strength >= 100 Then Return &HFFFFFFFFUI
        Dim Ratio As Double = Strength / 100.0
        'Intermediate 1..99 interpolates from nearly clear to almost opaque white; endpoints are handled without native tint.
        Dim Alpha As Integer = Math.Max(1, Math.Min(254, CInt(Math.Round(255 * Ratio))))
        Dim Gray As Integer = FrostedMinGray + CInt(Math.Round((FrostedMaxGray - FrostedMinGray) * Ratio))
        Dim GrayBits As UInteger = CUInt(Gray)
        Return (CUInt(Alpha) << 24) Or (GrayBits << 16) Or (GrayBits << 8) Or GrayBits
    End Function

    Private Shared Sub ApplyNativeAccent(Handle As IntPtr, Enabled As Boolean, Gradient As UInteger)
        'DWM 的窗口圆角作用于最终合成表面；毛玻璃独立底层使用圆角区域裁剪，主透明窗口禁系统圆角。
        Dim Preference As Integer = If(Enabled, 2, 1)
        DwmSetWindowAttribute(Handle, 33, Preference, 4)
        Dim Policy As New AccentPolicy With {
            .AccentState = If(Enabled, 4, 0),
            .AccentFlags = If(Enabled, 2, 0),
            .GradientColor = If(Enabled, Gradient, 0UI),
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

    ''' <summary>跟随模式下由定位器显式同步底层位置与Z-order。</summary>
    Friend Sub RefreshFrostedPlacement()
        If _FrostedActive AndAlso IsVisible Then UpdateFrostedBackdrop()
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
            If _LiquidGlassActive Then LiquidTimer.Start()
            UpdateFrostedBackdrop()
        Else
            DurationTimer.Stop()
            RgbTimer.Stop()
            LiquidTimer.Stop()
            FrostedSyncTimer.Stop()
            UpdateFrostedBackdrop()
        End If
    End Sub
    Protected Overrides Sub OnClosed(e As EventArgs)
        _ExitGeneration += 1
        _IsExitAnimating = False
        DurationTimer.Stop()
        RgbTimer.Stop()
        LiquidTimer.Stop()
        FrostedSyncTimer.Stop()
        If _FrostedBackdropHandle <> IntPtr.Zero Then ShowWindow(_FrostedBackdropHandle, 0)
        _FrostedBackdropHandle = IntPtr.Zero
        If _FrostedWindow IsNot Nothing Then
            _FrostedWindow.Close()
            _FrostedWindow = Nothing
        End If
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

    Private Sub OverlaySettingsMenuItem_Click(sender As Object, e As RoutedEventArgs)
        DstGameOverlay.OpenSetupPage()
    End Sub

    ''' <summary>滚轮缩放整体盒：保持鼠标下的同一局部点在屏幕原位不动，范围沿用设置的50..200%，每格5%。</summary>
    Private Sub LayoutRoot_PreviewMouseWheel(sender As Object, e As MouseWheelEventArgs)
        If e.Delta = 0 Then Return
        Dim Current As Integer = Math.Max(50, Math.Min(200, Settings.Get(Of Integer)("DstGameOverlayOverallScale")))
        Dim WheelSteps As Double = e.Delta / 120.0
        Dim Change As Integer = CInt(Math.Round(WheelSteps * OverallZoomWheelStep))
        If Change = 0 Then Change = If(e.Delta > 0, OverallZoomWheelStep, -OverallZoomWheelStep)
        Dim NextScale As Integer = Math.Max(50, Math.Min(200, Current + Change))
        e.Handled = True
        If NextScale = Current Then Return
        Dim AnchorLocal As Point = e.GetPosition(LayoutRoot)
        Dim AnchorScreen As Point = PointToScreen(e.GetPosition(Me))
        'Settings.OnChanged 同步刷新几何；随后平移窗口使同一局部点仍位于原屏幕位置。
        Settings.Set("DstGameOverlayOverallScale", NextScale)
        RepositionAfterOverallZoom(AnchorLocal, AnchorScreen)
        DstGameOverlay.OnOverlayZoomCompleted()
    End Sub

    Private Sub RepositionAfterOverallZoom(AnchorLocal As Point, AnchorScreenBefore As Point)
        Dim AnchorInWindow As Point = LayoutRoot.TransformToAncestor(Me).Transform(AnchorLocal)
        Dim AnchorScreenAfter As Point = PointToScreen(AnchorInWindow)
        Dim Dpi = VisualTreeHelper.GetDpi(Me)
        Left += (AnchorScreenBefore.X - AnchorScreenAfter.X) / Dpi.DpiScaleX
        Top += (AnchorScreenBefore.Y - AnchorScreenAfter.Y) / Dpi.DpiScaleY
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
