Imports System.Windows.Media.Animation

''' <summary>
''' 聊天消息行宿主。配合 VirtualizingStackPanel 使用：只有真正滚到可见范围才会创建内容。
''' </summary>
Friend Class DstChatRow
    Inherits ContentControl

    Private Host As PageGroupInfo
    Private Message As DstBot.DstMessage
    Private MessageKey As String
    Private Tint, Indicator, Tick, Anchor As FrameworkElement
    Private RangeSlot As Grid
    Private RangeCount As TextBlock
    Private WithEvents SelectHit As Button
    Private WithEvents RangeAction As Button
    Private Selecting, Selected, IsAnchor As Boolean
    Private RangeLength As Integer

    Public Sub New()
        AddHandler DataContextChanged, Sub() BindMessage()
        AddHandler MouseEnter, Sub()
                                   If Selecting Then RefreshHover(True)
                               End Sub
        AddHandler MouseLeave, Sub()
                                   If Selecting Then RefreshHover(True)
                               End Sub
    End Sub

    Public Overrides Sub OnApplyTemplate()
        MyBase.OnApplyTemplate()
        Tint = GetTemplateChild("Tint")
        Indicator = GetTemplateChild("Indicator")
        Tick = GetTemplateChild("Tick")
        '模板中的 Freezable 可能已冻结，缩放动画必须使用每行自己的可写实例。
        Tick.RenderTransform = New ScaleTransform()
        Anchor = GetTemplateChild("Anchor")
        RangeSlot = GetTemplateChild("RangeSlot")
        SelectHit = GetTemplateChild("SelectHit")
        RangeAction = GetTemplateChild("RangeAction")
        RangeCount = GetTemplateChild("RangeCount")
        BindMessage()
    End Sub

    Friend Sub Attach(Page As PageGroupInfo)
        Host = Page
        BindMessage()
    End Sub

    '回收的容器不能继续持有旧消息、菜单或尚未抬起的鼠标手势。
    Private Sub BindMessage()
        If RangeSlot Is Nothing Then Return
        If SelectHit.IsMouseCaptured Then SelectHit.ReleaseMouseCapture()
        If RangeAction.IsMouseCaptured Then RangeAction.ReleaseMouseCapture()
        Message = If(Host Is Nothing, Nothing, TryCast(DataContext, DstBot.DstMessage))
        MessageKey = Message?.Key
        Content = Nothing
        ContextMenu = Nothing
        If Message Is Nothing Then Return
        Try
            Dim Mine = DstBot.IsSelfQq(Message.UserQq)
            Grid.SetColumn(RangeSlot, If(Mine, 1, 3))
            Content = Host.BuildMessageRow(Message, Mine)
            RefreshSelection(False)
        Catch ex As Exception
            Logger.Warn(ex, "渲染聊天消息失败")
        End Try
    End Sub

    Friend Sub RefreshSelection(Animate As Boolean)
        If Message Is Nothing Then Return
        Dim Mode = Host.IsSelecting
        Dim Checked = Mode AndAlso Host.Selection.Keys.Contains(MessageKey)
        Dim Start = Mode AndAlso MessageKey = Host.Selection.AnchorKey
        Dim Length = If(Mode, Host.Selection.RangeLength(MessageKey), 0)
        If Animate AndAlso Mode = Selecting AndAlso Checked = Selected AndAlso Start = IsAnchor AndAlso Length = RangeLength Then Return
        If Not Animate OrElse Selecting <> Mode Then
            ContextMenu = Host.BuildRowMenu(Message)
            SelectHit.Visibility = If(Mode, Visibility.Visible, Visibility.Collapsed)
            Fade(Indicator, If(Mode, 1.0, 0.0), Animate)
        End If
        If Not Animate OrElse Checked <> Selected Then
            Fade(Tick, If(Checked, 1.0, 0.0), Animate)
            Dim Scale = DirectCast(Tick.RenderTransform, ScaleTransform)
            Dim Target = If(Checked, 1.0, 0.65)
            Tween(Scale, ScaleTransform.ScaleXProperty, Target, Animate)
            Tween(Scale, ScaleTransform.ScaleYProperty, Target, Animate)
        End If
        Selecting = Mode
        Selected = Checked
        IsAnchor = Start
        RangeLength = Length
        Fade(Anchor, If(Start, 1.0, 0.0), Animate)
        RefreshHover(Animate)
    End Sub

    Private Sub RefreshHover(Animate As Boolean)
        If Message Is Nothing Then Return
        Dim Hover = Selecting AndAlso IsMouseOver
        Dim OfferRange = Hover AndAlso RangeLength > 1
        RangeAction.IsHitTestVisible = OfferRange
        If OfferRange Then RangeCount.Text = $"共 {RangeLength} 条"
        Fade(RangeAction, If(OfferRange, 1.0, 0.0), Animate)
        Fade(Tint, If(IsAnchor, 0.16, If(Selected, 0.105, If(Hover, 0.05, 0.0))), Animate)
    End Sub

    Private Sub Toggle(sender As Object, e As RoutedEventArgs) Handles SelectHit.Click, RangeAction.Click
        e.Handled = True
        If Not Selecting OrElse Message Is Nothing Then Return
        Host.PickMessage(Message, sender Is RangeAction OrElse Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
    End Sub

    Private Shared Sub Fade(Element As FrameworkElement, Target As Double, Animate As Boolean)
        Tween(Element, OpacityProperty, Target, Animate)
    End Sub

    '从当前正在显示的数值接续，反复点选不排队，也不更改行高或触发布局重算。
    Friend Shared Sub Tween(Target As DependencyObject, Prop As DependencyProperty, Value As Double, Animate As Boolean)
        Dim Current As Double = CDbl(Target.GetValue(Prop))
        Dim Motion As DoubleAnimation = Nothing
        If Animate AndAlso Current <> Value AndAlso AniControlEnabled = 0 AndAlso AniSpeed < 200 AndAlso SystemParameters.ClientAreaAnimation Then
            Motion = New DoubleAnimation(Current, Value, TimeSpan.FromMilliseconds(155 / AniSpeed)) With {
                .EasingFunction = New QuadraticEase With {.EasingMode = EasingMode.EaseOut}, .FillBehavior = FillBehavior.Stop}
        End If
        Target.SetValue(Prop, Value)
        DirectCast(Target, IAnimatable).BeginAnimation(Prop, Motion)
    End Sub

End Class
