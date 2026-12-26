Imports System.Windows.Media.Effects

''' <summary>
''' 游戏悬浮窗的最小窗口：无边框、透明底的置顶 WPF 窗口，中央是一张圆角卡片。
''' 按住卡片任意位置即可通过系统拖动循环移动窗口；内容留给后续功能逐步加入。
''' </summary>
Public Class WindowGameOverlay
    Inherits Window

    Public Const CardWidth As Double = 180
    Public Const CardHeight As Double = 56
    Private Const CardRadius As Double = 16
    Private Const ShadowPadding As Double = 14

    ''' <summary>承载可见卡片的圆角矩形，后续悬浮窗内容也放在这个边界内。</summary>
    Public ReadOnly Property Card As Border

    Public Sub New()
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

        Content = New Grid With {.Background = Brushes.Transparent}
        CType(Content, Grid).Children.Add(Card)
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
