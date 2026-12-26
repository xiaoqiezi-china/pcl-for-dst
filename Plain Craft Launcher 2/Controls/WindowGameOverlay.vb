Imports System.Windows.Media.Animation
Imports System.Windows.Media.Effects
Imports System.Windows.Threading

''' <summary>
''' 游戏悬浮窗：无边框、透明底的置顶 WPF 窗口，中央是一张圆角卡片。
''' 按住卡片任意位置即可通过系统拖动循环移动窗口；卡片内的时长文本读取 ModPlayTime 的运行会话。
''' </summary>
Public Class WindowGameOverlay
    Inherits Window

    Public Const CardWidth As Double = 180
    Public Const CardHeight As Double = 56
    Private Const CardRadius As Double = 16
    Private Const ShadowPadding As Double = 14
    Private Const FastRefreshMilliseconds As Integer = 33
    Private Const NormalRefreshMilliseconds As Integer = 100

    ''' <summary>承载可见卡片的圆角矩形，后续悬浮窗内容也放在这个边界内。</summary>
    Public ReadOnly Property Card As Border
    ''' <summary>卡片内显示运行时长或灰色“未运行”的文本控件。</summary>
    Public ReadOnly Property DurationText As TextBlock

    Private ReadOnly DurationTimer As DispatcherTimer
    Private ShowDuration As Boolean = True
    Private DurationFormat As Integer = DstGameOverlay.GameOverlayDurationFormat.HoursMinutesSeconds
    Private HasRenderedState As Boolean = False
    Private LastTargetPid As Integer = -1
    Private LastRunning As Boolean = False

    Public Sub New(Optional ShowDuration As Boolean = True, Optional DurationFormat As Integer = 0)
        '窗口只作为承载画布，实际显示的圆角卡片和阴影都来自 WPF 元素。
        WindowStyle = WindowStyle.None
        AllowsTransparency = True
        Background = Brushes.Transparent
        ResizeMode = ResizeMode.NoResize
        ShowInTaskbar = False
        ShowActivated = False '切换开关时不要抢走启动器或游戏的焦点
        Topmost = True
        WindowStartupLocation = WindowStartupLocation.CenterScreen
        SizeToContent = SizeToContent.Manual
        Width = CardWidth + ShadowPadding * 2
        Height = CardHeight + ShadowPadding * 2

        Card = New Border With {
            .Width = CardWidth,
            .Height = CardHeight,
            .CornerRadius = New CornerRadius(CardRadius),
            .BorderThickness = New Thickness(1),
            .Padding = New Thickness(12, 0, 12, 0),
            .Cursor = Cursors.SizeAll
        }
        '沿用 PCL 的动态主题画刷，深浅外观改变时卡片配色同步变化。
        Card.SetResourceReference(Border.BackgroundProperty, "ColorBrushCard")
        Card.SetResourceReference(Border.BorderBrushProperty, "ColorBrush3")
        Card.Effect = New DropShadowEffect With {
            .Color = Colors.Black,
            .BlurRadius = 16,
            .ShadowDepth = 2,
            .Direction = 270,
            .Opacity = 0.24
        }
        AddHandler Card.MouseLeftButtonDown, AddressOf Card_MouseLeftButtonDown

        '等宽字体让毫秒跳动时数字不左右抖；中文和缺字由系统字体回退。
        DurationText = New TextBlock With {
            .Text = "未运行",
            .FontFamily = New FontFamily("Consolas, Microsoft YaHei UI"),
            .FontSize = 18,
            .FontWeight = FontWeights.SemiBold,
            .HorizontalAlignment = HorizontalAlignment.Center,
            .VerticalAlignment = VerticalAlignment.Center,
            .TextAlignment = TextAlignment.Center,
            .IsHitTestVisible = False
        }
        DurationText.SetResourceReference(TextBlock.ForegroundProperty, "ColorBrushGray2")
        Card.Child = DurationText

        Dim Root As New Grid With {.Background = Brushes.Transparent}
        Root.Children.Add(Card)
        Content = Root

        DurationTimer = New DispatcherTimer With {.Interval = TimeSpan.FromMilliseconds(NormalRefreshMilliseconds)}
        AddHandler DurationTimer.Tick, AddressOf DurationTimer_Tick
        ApplyDurationDisplay(ShowDuration, DurationFormat)
    End Sub

    ''' <summary>应用「是否显示时长 / 显示方式」。只在悬浮窗可见时运行刷新计时器。</summary>
    Friend Sub ApplyDurationDisplay(ShowDuration As Boolean, DurationFormat As Integer)
        Me.ShowDuration = ShowDuration
        Me.DurationFormat = DstGameOverlay.NormalizeDurationFormat(DurationFormat)
        DurationTimer.Interval = TimeSpan.FromMilliseconds(If(DstGameOverlay.DurationFormatUsesMilliseconds(Me.DurationFormat), FastRefreshMilliseconds, NormalRefreshMilliseconds))
        If Not ShowDuration Then
            DurationTimer.Stop()
            DurationText.Visibility = Visibility.Collapsed
            '再次打开显示时按新的状态重新淡入。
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
        '隐藏时停止轮询；重新显示立即刷新一次，避免出现上次隐藏前的旧数值。
        If IsVisible Then
            UpdateDuration()
            RestartDurationTimer()
        Else
            DurationTimer.Stop()
        End If
    End Sub
    Protected Overrides Sub OnClosed(e As EventArgs)
        DurationTimer.Stop()
        MyBase.OnClosed(e)
    End Sub

    Private Sub DurationTimer_Tick(sender As Object, e As EventArgs)
        UpdateDuration()
    End Sub

    ''' <summary>
    ''' 以启动器当前跟踪的游玩会话为唯一数据源刷新文本。
    ''' 单游戏直接显示；多游戏时焦点在某个被跟踪的游戏上则显示它，否则显示最新启动的会话。
    ''' </summary>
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
            If Elapsed < TimeSpan.Zero Then Elapsed = TimeSpan.Zero '系统时钟回拨时不让计时变负
            NewText = DstGameOverlay.FormatGameOverlayDuration(Elapsed, DurationFormat)
        Else
            NewText = "未运行"
        End If
        If DurationText.Text <> NewText Then DurationText.Text = NewText

        Dim StateChanged As Boolean = Not HasRenderedState OrElse NewPid <> LastTargetPid OrElse NewRunning <> LastRunning
        If Not StateChanged Then Return
        If NewRunning Then
            DurationText.SetResourceReference(TextBlock.ForegroundProperty, "ColorBrush1")
        Else
            DurationText.SetResourceReference(TextBlock.ForegroundProperty, "ColorBrushGray2")
        End If
        '仅在“未运行/运行中/切换到另一局”时淡入，不干扰每帧的数值更新。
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

    Private Sub Card_MouseLeftButtonDown(sender As Object, e As MouseButtonEventArgs)
        If e.ChangedButton <> MouseButton.Left OrElse e.LeftButton <> MouseButtonState.Pressed Then Return
        Try
            '交给 WPF 的窗口拖动循环：鼠标捕获、跨屏幕移动和松开收尾都由系统处理。
            DragMove()
        Catch ex As InvalidOperationException
            '按下与调用之间鼠标已经松开时 DragMove 会拒绝进入；忽略这一帧即可。
        End Try
        e.Handled = True
    End Sub

End Class
