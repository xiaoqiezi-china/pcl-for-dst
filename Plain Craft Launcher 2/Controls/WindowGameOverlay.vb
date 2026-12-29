Imports System.Diagnostics
Imports System.Runtime.InteropServices
Imports System.Windows.Interop
Imports System.Windows.Media.Animation
Imports System.Windows.Media.Effects
Imports System.Windows.Threading

''' <summary>
''' 游戏悬浮窗：无边框、透明底的 WPF 窗口。背景层与文字层分离，可单独着色、模糊、缩放。
''' 横向监控标签按固定槽位排版；时长标签双击切换格式，拖动采用阈值判定保留单击/双击语义。
''' </summary>
Public Class WindowGameOverlay
    Inherits Window

    Public Const CardWidth As Double = 180
    Public Const CardHeight As Double = 56
    Private Const CardRadius As Double = 16
    Private Const ShadowPadding As Double = 14
    Private Const CardHorizontalPadding As Double = 12
    Private Const CardVerticalPadding As Double = 12
    Private Const CardContentWidth As Double = CardWidth - CardHorizontalPadding * 2
    Private Const FastRefreshMilliseconds As Integer = 33
    Private Const NormalRefreshMilliseconds As Integer = 100
    Private Const GWL_EXSTYLE As Integer = -20
    Private Const WS_EX_NOACTIVATE As Integer = &H8000000

    ''' <summary>透明的内容命中与拖动区，时长标签是其子元素。</summary>
    Public ReadOnly Property Card As Border
    ''' <summary>真正的背景盒。它与文字层同级，尺寸由固定槽位和实际内容高度共同计算。</summary>
    Public ReadOnly Property BackgroundShape As Border
    Public ReadOnly Property LayoutRoot As Grid
    ''' <summary>卡片内显示运行时长或“未运行”的标签，双击缩放方向由本标签的鼠标事件处理。</summary>
    Public ReadOnly Property DurationText As TextBlock
    Public ReadOnly Property TimerText As TextBlock
    Public ReadOnly Property CpuUsageText As TextBlock
    Public ReadOnly Property GpuUsageText As TextBlock
    Public ReadOnly Property MemoryUsageText As TextBlock
    Public ReadOnly Property NetworkRateText As TextBlock

    Private ReadOnly ContentStack As CenteredWrapPanel
    Private ReadOnly DurationTimer As DispatcherTimer
    Private ReadOnly RgbTimer As DispatcherTimer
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
    Private ReadOnly ShadowLayer As Border
    Private _CardWidth As Double = CardWidth
    Private _CardHeight As Double = CardHeight
    Private _ContentWidth As Double = CardContentWidth
    Private _OverlayFontSize As Double = 18
    Private _BackgroundScaleX As Double = 1.0
    Private _BackgroundScaleY As Double = 1.0
    Private ShowDuration As Boolean = True
    Private ShowTimer As Boolean = False
    Private ShowCpuUsage As Boolean = False
    Private ShowGpuUsage As Boolean = False
    Private ShowMemoryUsage As Boolean = False
    Private ShowNetworkRate As Boolean = False
    Private MetricsSampler As DstOverlayMetricsSampler = Nothing
    Private MetricsSamplerMask As Integer = -1
    Private DurationFormat As Integer = DstGameOverlay.GameOverlayDurationFormat.HoursMinutesSeconds
    Private TimerFormat As Integer = DstGameOverlay.GameOverlayDurationFormat.HoursMinutesSeconds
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
            .Width = CardWidth,
            .Height = CardHeight,
            .Effect = CreateBackgroundShadow(),
            .Background = Brushes.White,
            .IsHitTestVisible = False,
            .Visibility = Visibility.Collapsed
        }
        BackgroundShape = New Border With {
            .Width = CardWidth,
            .Height = CardHeight,
            .CornerRadius = New CornerRadius(CardRadius),
            .BorderThickness = New Thickness(1),
            .HorizontalAlignment = HorizontalAlignment.Center,
            .VerticalAlignment = VerticalAlignment.Center,
            .IsHitTestVisible = True,
            .Child = Nothing
        }
        BackgroundShape.SetResourceReference(Border.BorderBrushProperty, "ColorBrush3")
        BackgroundShape.Background = Brushes.White

        'Card 是与背景盒同级的透明文字承载层；字号不随背景缩放改变。
        Card = New Border With {
            .Padding = New Thickness(0),
            .Background = Brushes.Transparent,
            .HorizontalAlignment = HorizontalAlignment.Stretch,
            .VerticalAlignment = VerticalAlignment.Stretch,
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
            .IsHitTestVisible = True,
            .TextTrimming = TextTrimming.CharacterEllipsis,
            .MaxWidth = CardContentWidth - 12,
            .Margin = New Thickness(6, 2, 6, 2)
        }
        AddHandler DurationText.MouseLeftButtonDown, AddressOf DurationText_MouseLeftButtonDown
        TimerText = New TextBlock With {
            .Text = "计时 00:00:00",
            .FontFamily = New FontFamily("Consolas"),
            .FontSize = 18,
            .FontWeight = FontWeights.SemiBold,
            .HorizontalAlignment = HorizontalAlignment.Center,
            .VerticalAlignment = VerticalAlignment.Center,
            .TextAlignment = TextAlignment.Center,
            .TextWrapping = TextWrapping.NoWrap,
            .IsHitTestVisible = True,
            .TextTrimming = TextTrimming.CharacterEllipsis,
            .MaxWidth = CardContentWidth - 12,
            .Margin = New Thickness(6, 2, 6, 2),
            .Cursor = Cursors.Hand,
            .ToolTip = "点击清空计时",
            .Visibility = Visibility.Collapsed
        }
        AddHandler TimerText.MouseLeftButtonDown, AddressOf TimerText_MouseLeftButtonDown
        CpuUsageText = CreateMetricText("CPU --%")
        GpuUsageText = CreateMetricText("GPU --%")
        MemoryUsageText = CreateMetricText("内存 --%")
        NetworkRateText = CreateMetricText("↑0 B/s ↓0 B/s")
        ContentStack = New CenteredWrapPanel With {
            .HorizontalAlignment = HorizontalAlignment.Center,
            .VerticalAlignment = VerticalAlignment.Center,
            .Width = CardContentWidth,
            .MaxWidth = CardContentWidth
        }
        ContentStack.Children.Add(DurationText)
        ContentStack.Children.Add(TimerText)
        ContentStack.Children.Add(CpuUsageText)
        ContentStack.Children.Add(GpuUsageText)
        ContentStack.Children.Add(MemoryUsageText)
        ContentStack.Children.Add(NetworkRateText)
        Card.Child = ContentStack

        LayoutRoot = New Grid With {
            .Background = Brushes.Transparent,
            .Width = CardWidth + ShadowPadding * 2,
            .Height = CardHeight + ShadowPadding * 2,
            .RenderTransformOrigin = New Point(0.5, 0.5)
        }
        LayoutRoot.RenderTransform = New TransformGroup With {.Children = New TransformCollection({EnterScale, EnterTranslate})}
        LayoutRoot.Children.Add(ShadowLayer)
        LayoutRoot.Children.Add(BackgroundShape)
        LayoutRoot.Children.Add(Card)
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
        RgbTimer = New DispatcherTimer With {.Interval = TimeSpan.FromMilliseconds(RgbRefreshMilliseconds)}
        AddHandler RgbTimer.Tick, Sub(sender, args) UpdateRgbLighting()
        DurationTimer = New DispatcherTimer With {.Interval = TimeSpan.FromMilliseconds(NormalRefreshMilliseconds)}
        AddHandler DurationTimer.Tick, AddressOf DurationTimer_Tick
        RefreshAppearance()
        ApplyDurationDisplay(ShowDuration, DurationFormat)
    End Sub

    Private Function CreateMetricText(InitialText As String) As TextBlock
        Return New TextBlock With {
            .Text = InitialText,
            .FontFamily = New FontFamily("Consolas"),
            .FontSize = 18,
            .FontWeight = FontWeights.SemiBold,
            .HorizontalAlignment = HorizontalAlignment.Center,
            .VerticalAlignment = VerticalAlignment.Center,
            .TextAlignment = TextAlignment.Center,
            .TextWrapping = TextWrapping.NoWrap,
            .IsHitTestVisible = True,
            .TextTrimming = TextTrimming.CharacterEllipsis,
            .MaxWidth = CardContentWidth - 12,
            .Margin = New Thickness(6, 4, 6, 2),
            .Visibility = Visibility.Collapsed
        }
    End Function

    Private Function AllDisplayTexts() As TextBlock()
        Return {DurationText, TimerText, CpuUsageText, GpuUsageText, MemoryUsageText, NetworkRateText}
    End Function

    Protected Overrides Sub OnSourceInitialized(e As EventArgs)
        MyBase.OnSourceInitialized(e)
        '禁止鼠标点击激活悬浮窗：跟随模式下拖动时游戏仍是前台窗口，也不会打乱 MC+1 的 Z-order。
        Dim Handle = New WindowInteropHelper(Me).Handle
        Dim Style = GetWindowLong(Handle, GWL_EXSTYLE)
        SetWindowLong(Handle, GWL_EXSTYLE, Style Or WS_EX_NOACTIVATE)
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
        Dim OverlayFont As FontFamily
        Try
            OverlayFont = New FontFamily(FontName)
        Catch ex As Exception
            OverlayFont = New FontFamily("Consolas")
        End Try
        Dim OverlayFontSize As Double = Math.Max(8, Math.Min(48, Settings.Get(Of Integer)("DstGameOverlayFontSize")))
        _OverlayFontSize = OverlayFontSize
        DurationText.FontFamily = OverlayFont
        DurationText.FontSize = OverlayFontSize
        TimerText.FontFamily = OverlayFont
        TimerText.FontSize = OverlayFontSize
        For Each Label In {CpuUsageText, GpuUsageText, MemoryUsageText, NetworkRateText}
            Label.FontFamily = OverlayFont
            Label.FontSize = Math.Max(8, OverlayFontSize * 0.72)
        Next

        '背景盒永远不折叠：隐藏背景只隐藏其视觉绘制，内部的标签继续可见并可拖动。
        BackgroundShape.Visibility = Visibility.Visible
        If ShowBackground Then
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
            BackgroundShape.Background = Brushes.Transparent
            BackgroundShape.BorderThickness = New Thickness(0)
            BackgroundShape.CornerRadius = New CornerRadius(CardRadius)
            ShadowLayer.Visibility = Visibility.Collapsed
        End If

        _OverallScale = Math.Max(50, Math.Min(200, Settings.Get(Of Integer)("DstGameOverlayOverallScale"))) / 100.0
        _BackgroundScaleX = Math.Max(15, Math.Min(150, Settings.Get(Of Integer)("DstGameOverlayBackgroundScale"))) / 100.0
        _BackgroundScaleY = Math.Max(15, Math.Min(150, Settings.Get(Of Integer)("DstGameOverlayBackgroundScaleY"))) / 100.0
        UpdateCardSize()
        ApplyTextForeground(LastRunning)
    End Sub

    ''' <summary>
    ''' 背景与文字现在是同级图层：先按背景缩放后的固定宽度约束文字，再按文字真实高度测量背景，
    ''' 所以背景边框永远包住文字，而文字字号不会随背景缩放变化。
    ''' </summary>
    Private Function UpdateCardSize() As Boolean
        '宽度只由已启用的数据类型、字号档位和用户设置的放大比例决定，绝不读取实时文本宽度。
        Dim NewWidth As Double = CalculateFixedVisualWidth()
        Dim HorizontalPadding As Double = CardHorizontalPadding * _BackgroundScaleX
        Dim VerticalPadding As Double = CardVerticalPadding * _BackgroundScaleY
        _ContentWidth = Math.Max(48, NewWidth - HorizontalPadding * 2)
        Card.Width = _ContentWidth
        ContentStack.Width = _ContentWidth
        ContentStack.MaxWidth = _ContentWidth
        Dim TextMaxWidth As Double = Math.Max(24, _ContentWidth - 12)
        For Each Label In AllDisplayTexts()
            Label.MaxWidth = TextMaxWidth
        Next
        Card.InvalidateMeasure()
        Card.Measure(New Size(_ContentWidth, Double.PositiveInfinity))
        '背景高度与最小高度同样跟随比例；文字不缩放，内容换行后超过缩放高度时再自然向下补足。
        Dim NewHeight As Double = Math.Max(
            CardHeight * _BackgroundScaleY,
            Math.Ceiling(Card.DesiredSize.Height + VerticalPadding * 2))
        If NewWidth = _CardWidth AndAlso NewHeight = _CardHeight Then
            ApplyLayoutMetrics()
            Return False
        End If
        _CardWidth = NewWidth
        _CardHeight = NewHeight
        BackgroundShape.Width = _CardWidth
        BackgroundShape.Height = _CardHeight
        ShadowLayer.Width = _CardWidth
        ShadowLayer.Height = _CardHeight
        ApplyLayoutMetrics()
        Return True
    End Function

    Private Function CalculateFixedVisualWidth() As Double
        Dim FontScale As Double = Math.Max(0.75, _OverlayFontSize / 18.0)
        Dim BaseWidth As Double = CardHorizontalPadding * 2
        If ShowDuration Then BaseWidth += 230 * FontScale
        If ShowTimer Then BaseWidth += 300 * FontScale
        If ShowCpuUsage Then BaseWidth += 120 * FontScale
        If ShowGpuUsage Then BaseWidth += 120 * FontScale
        If ShowMemoryUsage Then BaseWidth += 130 * FontScale
        If ShowNetworkRate Then BaseWidth += 350 * FontScale
        If Not ShowDuration AndAlso Not ShowTimer AndAlso Not AnyMetricEnabled Then BaseWidth = CardWidth
        '与高度、内边距使用同一个比例，背景才是真正的二维等比缩放。
        Return Math.Ceiling(Math.Max(80, BaseWidth * _BackgroundScaleX))
    End Function

    ''' <summary>按已经统一好的背景/文字视觉尺寸计算阴影留白和整体缩放后的窗口尺寸。</summary>
    Private Sub ApplyLayoutMetrics()
        Dim EnvelopeWidth As Double = _CardWidth + ShadowPadding * 2
        Dim EnvelopeHeight As Double = _CardHeight + ShadowPadding * 2
        LayoutRoot.Width = EnvelopeWidth
        LayoutRoot.Height = EnvelopeHeight
        LayoutRoot.LayoutTransform = New ScaleTransform(_OverallScale, _OverallScale)
        Width = EnvelopeWidth * _OverallScale
        Height = EnvelopeHeight * _OverallScale
    End Sub

    ''' <summary>文字彩色与发光互相独立：彩色只控制流动光谱前景，发光只控制RGB DropShadow光晕；关闭彩色时仍使用调色盘选择的文字实色。</summary>
    Private Sub ApplyTextForeground(Running As Boolean)
        Dim Labels = AllDisplayTexts()
        If _RgbColorEnabled Then
            For Each Label In Labels
                Label.Foreground = RgbGradient
            Next
        Else
            Dim ChosenColor = DstGameOverlayPalette.ColorFromColorRef(Settings.Get(Of Integer)("DstGameOverlayTextColor"))
            Dim TextBrush As New SolidColorBrush(ChosenColor)
            TextBrush.Freeze()
            For Each Label In Labels
                Label.Foreground = TextBrush
            Next
        End If
        If _RgbGlowEnabled Then
            For Each Label In Labels
                Label.Effect = RgbGlow
            Next
        Else
            For Each Label In Labels
                Label.Effect = Nothing
            Next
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



    ''' <summary>应用「是否显示时长 / 显示方式」。只在悬浮窗可见时运行刷新计时器。</summary>
    Friend Sub ApplyDurationDisplay(ShowDuration As Boolean, DurationFormat As Integer)
        Me.ShowDuration = ShowDuration
        Me.DurationFormat = DstGameOverlay.NormalizeDurationFormat(DurationFormat)
        RefreshDurationTimerInterval()
        If ShowDuration Then
            DurationText.Visibility = Visibility.Visible
            UpdateDuration()
        Else
            DurationText.Visibility = Visibility.Collapsed
            HasRenderedState = False
            LastTargetPid = -1
            LastRunning = False
        End If
        UpdateMetricsSamplerState()
        RestartDurationTimer()
        UpdateCardSize()
    End Sub

    ''' <summary>应用纯计时器的显示开关与四种格式。计时本身独立持续运行，不随游戏启动状态重置。</summary>
    Friend Sub ApplyTimerDisplay(ShowTimer As Boolean, TimerFormat As Integer)
        Me.ShowTimer = ShowTimer
        Me.TimerFormat = DstGameOverlay.NormalizeDurationFormat(TimerFormat)
        RefreshDurationTimerInterval()
        If ShowTimer Then
            TimerText.Visibility = Visibility.Visible
            UpdateTimer()
        Else
            TimerText.Visibility = Visibility.Collapsed
        End If
        RestartDurationTimer()
        UpdateCardSize()
    End Sub

    Private Sub RefreshDurationTimerInterval()
        Dim FastRefresh As Boolean =
            (ShowDuration AndAlso DstGameOverlay.DurationFormatUsesMilliseconds(DurationFormat)) OrElse
            (ShowTimer AndAlso DstGameOverlay.DurationFormatUsesMilliseconds(TimerFormat))
        DurationTimer.Interval = TimeSpan.FromMilliseconds(If(FastRefresh, FastRefreshMilliseconds, NormalRefreshMilliseconds))
    End Sub

    ''' <summary>应用 CPU、GPU、物理内存和网络速度的独立显示开关。</summary>
    Friend Sub ApplyMetricDisplay(ShowCpu As Boolean, ShowGpu As Boolean, ShowMemory As Boolean, ShowNetwork As Boolean)
        Dim NewMask As Integer = (If(ShowCpu, 1, 0) Or If(ShowGpu, 2, 0) Or If(ShowMemory, 4, 0) Or If(ShowNetwork, 8, 0))
        ShowCpuUsage = ShowCpu
        ShowGpuUsage = ShowGpu
        ShowMemoryUsage = ShowMemory
        ShowNetworkRate = ShowNetwork
        If NewMask <> MetricsSamplerMask AndAlso MetricsSampler IsNot Nothing Then
            MetricsSampler.Dispose()
            MetricsSampler = Nothing
        End If
        MetricsSamplerMask = NewMask
        CpuUsageText.Visibility = If(ShowCpu, Visibility.Visible, Visibility.Collapsed)
        GpuUsageText.Visibility = If(ShowGpu, Visibility.Visible, Visibility.Collapsed)
        MemoryUsageText.Visibility = If(ShowMemory, Visibility.Visible, Visibility.Collapsed)
        NetworkRateText.Visibility = If(ShowNetwork, Visibility.Visible, Visibility.Collapsed)
        UpdateMetricsSamplerState()
        UpdateMetricsTexts()
        RestartDurationTimer()
        UpdateCardSize()
    End Sub

    Private ReadOnly Property AnyMetricEnabled As Boolean
        Get
            Return ShowCpuUsage OrElse ShowGpuUsage OrElse ShowMemoryUsage OrElse ShowNetworkRate
        End Get
    End Property

    Private ReadOnly Property AnyDisplayEnabled As Boolean
        Get
            Return ShowDuration OrElse ShowTimer OrElse AnyMetricEnabled
        End Get
    End Property

    Private Sub UpdateMetricsSamplerState()
        If IsVisible AndAlso AnyMetricEnabled Then
            If MetricsSampler Is Nothing Then
                MetricsSampler = New DstOverlayMetricsSampler(ShowCpuUsage, ShowGpuUsage, ShowMemoryUsage, ShowNetworkRate)
            End If
        ElseIf MetricsSampler IsNot Nothing Then
            MetricsSampler.Dispose()
            MetricsSampler = Nothing
        End If
    End Sub

    Private Sub UpdateMetricsTexts()
        If Not AnyMetricEnabled Then Return
        Dim Sample As DstOverlayMetricsSnapshot = If(MetricsSampler Is Nothing, Nothing, MetricsSampler.Latest)
        Dim Cpu As Integer = If(Sample Is Nothing, -1, Sample.CpuPercent)
        Dim Gpu As Integer = If(Sample Is Nothing, -1, Sample.GpuPercent)
        Dim Memory As Integer = If(Sample Is Nothing, -1, Sample.MemoryPercent)
        Dim NewCpu As String = If(Cpu >= 0, "CPU " & Cpu & "%", "CPU --%")
        Dim NewGpu As String = If(Gpu >= 0, "GPU " & Gpu & "%", "GPU --%")
        Dim NewMemory As String = If(Memory >= 0, "内存 " & Memory & "%", "内存 --%")
        Dim Up As Double = If(Sample Is Nothing, 0, Sample.UploadBytesPerSecond)
        Dim Down As Double = If(Sample Is Nothing, 0, Sample.DownloadBytesPerSecond)
        Dim NewNetwork As String = "↑" & FormatOverlayRate(Up) & " ↓" & FormatOverlayRate(Down)
        Dim Changed As Boolean = CpuUsageText.Text <> NewCpu OrElse GpuUsageText.Text <> NewGpu OrElse
                                 MemoryUsageText.Text <> NewMemory OrElse NetworkRateText.Text <> NewNetwork
        If Not Changed Then Return
        CpuUsageText.Text = NewCpu
        GpuUsageText.Text = NewGpu
        MemoryUsageText.Text = NewMemory
        NetworkRateText.Text = NewNetwork
        UpdateCardSize()
    End Sub

    Private Sub RestartDurationTimer()
        DurationTimer.Stop()
        If IsVisible AndAlso AnyDisplayEnabled Then DurationTimer.Start()
    End Sub
    Private Sub Overlay_IsVisibleChanged(sender As Object, e As DependencyPropertyChangedEventArgs) Handles Me.IsVisibleChanged
        If IsVisible Then
            UpdateDuration()
            UpdateTimer()
            UpdateMetricsTexts()
            UpdateMetricsSamplerState()
            RestartDurationTimer()
            If _RgbLightEnabled Then RgbTimer.Start()
        Else
            DurationTimer.Stop()
            RgbTimer.Stop()
            UpdateMetricsSamplerState()
        End If
    End Sub
    Protected Overrides Sub OnClosed(e As EventArgs)
        _ExitGeneration += 1
        _IsExitAnimating = False
        DurationTimer.Stop()
        RgbTimer.Stop()
        If MetricsSampler IsNot Nothing Then
            MetricsSampler.Dispose()
            MetricsSampler = Nothing
        End If
        MyBase.OnClosed(e)
    End Sub

    Private Sub DurationTimer_Tick(sender As Object, e As EventArgs)
        UpdateDuration()
        UpdateTimer()
        UpdateMetricsTexts()
    End Sub

    Friend Shared Function FormatOverlayRate(BytesPerSecond As Double) As String
        If BytesPerSecond < 0 Then BytesPerSecond = 0
        If BytesPerSecond >= 1024.0 * 1024 * 1024 Then
            Return (BytesPerSecond / 1024.0 / 1024 / 1024).ToString("0.##", Globalization.CultureInfo.InvariantCulture) & " GB/s"
        End If
        If BytesPerSecond >= 1024.0 * 1024 Then
            Return (BytesPerSecond / 1024.0 / 1024).ToString("0.##", Globalization.CultureInfo.InvariantCulture) & " MB/s"
        End If
        If BytesPerSecond >= 1024.0 Then
            Return (BytesPerSecond / 1024.0).ToString("0.##", Globalization.CultureInfo.InvariantCulture) & " KB/s"
        End If
        Return Math.Round(BytesPerSecond).ToString("0", Globalization.CultureInfo.InvariantCulture) & " B/s"
    End Function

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

    Private Sub UpdateTimer()
        If Not ShowTimer Then Return
        Dim Elapsed As TimeSpan = DstGameOverlay.OverlayTimerElapsed()
        Dim NewText As String = "计时 " & DstGameOverlay.FormatGameOverlayDuration(Elapsed, TimerFormat)
        If TimerText.Text = NewText Then Return
        TimerText.Text = NewText
        UpdateCardSize()
    End Sub

    Friend Sub RefreshTimerText()
        UpdateTimer()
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

    ''' <summary>单击纯计时器标签立即清空并从头继续计时；不把这次点击交给卡片拖动逻辑。</summary>
    Private Sub TimerText_MouseLeftButtonDown(sender As Object, e As MouseButtonEventArgs)
        If e.ChangedButton <> MouseButton.Left Then Return
        If e.ClickCount = 1 Then DstGameOverlay.ResetOverlayTimer()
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

    ''' <summary>固定宽度的横向流式布局：一行放不下就换行，并让每一行都独立水平居中。</summary>
    Private NotInheritable Class CenteredWrapPanel
        Inherits Panel

        Protected Overrides Function MeasureOverride(availableSize As Size) As Size
            Dim MaxWidth As Double = If(Double.IsInfinity(availableSize.Width), Double.PositiveInfinity, Math.Max(0, availableSize.Width))
            Dim RowWidth As Double = 0, RowHeight As Double = 0, TotalHeight As Double = 0, WidestRow As Double = 0
            For Each Child As UIElement In InternalChildren
                If Child.Visibility = Visibility.Collapsed Then Continue For
                Child.Measure(New Size(MaxWidth, Double.PositiveInfinity))
                Dim Desired = Child.DesiredSize
                If RowWidth > 0 AndAlso RowWidth + Desired.Width > MaxWidth + 0.01 Then
                    TotalHeight += RowHeight
                    WidestRow = Math.Max(WidestRow, RowWidth)
                    RowWidth = 0
                    RowHeight = 0
                End If
                RowWidth += Desired.Width
                RowHeight = Math.Max(RowHeight, Desired.Height)
            Next
            If RowWidth > 0 Then
                TotalHeight += RowHeight
                WidestRow = Math.Max(WidestRow, RowWidth)
            End If
            Return New Size(WidestRow, TotalHeight)
        End Function

        Protected Overrides Function ArrangeOverride(finalSize As Size) As Size
            Dim RowStart As Integer = 0
            Dim Y As Double = 0
            Dim RowWidth As Double = 0, RowHeight As Double = 0
            For i = 0 To InternalChildren.Count - 1
                Dim Child = InternalChildren(i)
                If Child.Visibility = Visibility.Collapsed Then Continue For
                Dim Width = Child.DesiredSize.Width
                If RowWidth > 0 AndAlso RowWidth + Width > finalSize.Width + 0.01 Then
                    ArrangeRow(RowStart, i, RowWidth, RowHeight, Y, finalSize.Width)
                    Y += RowHeight
                    RowStart = i
                    RowWidth = 0
                    RowHeight = 0
                End If
                RowWidth += Width
                RowHeight = Math.Max(RowHeight, Child.DesiredSize.Height)
            Next
            If RowWidth > 0 Then ArrangeRow(RowStart, InternalChildren.Count, RowWidth, RowHeight, Y, finalSize.Width)
            Return finalSize
        End Function

        Private Sub ArrangeRow(StartIndex As Integer, EndIndex As Integer, RowWidth As Double,
                               RowHeight As Double, Y As Double, FinalWidth As Double)
            Dim X As Double = Math.Max(0, (FinalWidth - RowWidth) / 2)
            For i = StartIndex To EndIndex - 1
                Dim Child = InternalChildren(i)
                If Child.Visibility = Visibility.Collapsed Then Continue For
                Dim Desired = Child.DesiredSize
                Child.Arrange(New Rect(X, Y + Math.Max(0, (RowHeight - Desired.Height) / 2), Desired.Width, Desired.Height))
                X += Desired.Width
            Next
        End Sub
    End Class

End Class
