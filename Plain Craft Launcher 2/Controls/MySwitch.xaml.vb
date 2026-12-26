Imports System.Windows.Shapes

''' <summary>
''' 滑动开关。外观和交互动画与 PCL 自带控件一致，只保存开关状态，不直接实现业务功能。
''' </summary>
Public Class MySwitch

    Public Uuid As Integer = GetUuid()
    ''' <summary>用户拨动开关后触发。程序回填状态不会触发。</summary>
    Public Event Changed(sender As Object, user As Boolean)

    Private _IsOn As Boolean
    ''' <summary>当前是否开启。用 <see cref="SetOn"/> 赋值可避免回填时播放交互动画。</summary>
    Public Property IsOn As Boolean
        Get
            Return _IsOn
        End Get
        Set(value As Boolean)
            SetOn(value, False)
        End Set
    End Property

    ''' <summary>设置开关状态；user 为 True 表示来自用户操作。</summary>
    Public Sub SetOn(value As Boolean, user As Boolean)
        If _IsOn = value Then Return
        _IsOn = value
        SyncUI()
        If user Then RaiseEvent Changed(Me, True)
    End Sub

    ''' <summary>空格或回车与点击开关等效。</summary>
    Private Sub MySwitch_KeyDown(sender As Object, e As KeyEventArgs) Handles Me.KeyDown
        If Not IsEnabled Then Return
        Select Case e.Key
            Case Key.Space, Key.Enter
                SetOn(Not IsOn, True)
                e.Handled = True
        End Select
    End Sub

    ''' <summary>播放滑块位移与轨道换色；在初次载入或禁用动画时直接落到终态。</summary>
    Private Sub SyncUI(Optional AllowAnimation As Boolean = True)
        Dim TargetX As Double = If(IsOn, 18.0, 0.0)
        If AllowAnimation AndAlso IsLoaded AndAlso AniControlEnabled = 0 Then
            AniStart(AaTranslateX(Knob, TargetX - KnobMove.X, 180, , New AniEaseOutBack(AniEasePower.Weak)), "MySwitch Knob " & Uuid)
            AnimateTrack(180)
        Else
            AniStop("MySwitch Knob " & Uuid)
            AniStop("MySwitch Track " & Uuid)
            KnobMove.X = TargetX
            PanBack.SetResourceReference(Border.BackgroundProperty, GetTrackResource())
        End If
    End Sub

    Private Function GetTrackResource() As String
        If Not IsEnabled Then Return "ColorBrushGray5"
        If IsOn Then Return If(IsMouseOver, "ColorBrush4", "ColorBrush3")
        Return If(IsMouseOver, "ColorBrushGray3", "ColorBrushGray4")
    End Function
    Private Sub AnimateTrack(Time As Integer)
        If Not IsLoaded OrElse AniControlEnabled <> 0 Then
            AniStop("MySwitch Track " & Uuid)
            PanBack.SetResourceReference(Border.BackgroundProperty, GetTrackResource())
            Return
        End If
        AniStart(AaColor(PanBack, Border.BackgroundProperty, GetTrackResource(), Time), "MySwitch Track " & Uuid)
    End Sub

    Private Sub MySwitch_Loaded(sender As Object, e As RoutedEventArgs) Handles Me.Loaded
        '重新载入时按当前主题恢复资源引用，避免上一次动画留下的本地画刷不随主题变化。
        SyncUI(AllowAnimation:=False)
    End Sub

    '鼠标交互与 PCL 自带 MyCheckBox 一样按下即聚焦；抬起只在控件内完成切换，不把点击冒泡给卡片。
    Private MouseDowned As Boolean = False
    Private Sub MySwitch_MouseLeftButtonDown(sender As Object, e As MouseButtonEventArgs) Handles Me.MouseLeftButtonDown
        If Not IsEnabled Then Return
        MouseDowned = True
        Focus()
        AniStart(AaScaleTransform(KnobDisc, 0.86 - CType(KnobDisc.RenderTransform, ScaleTransform).ScaleX, 90, , New AniEaseOutFluent(AniEasePower.Strong)), "MySwitch Press " & Uuid)
    End Sub
    Private Sub MySwitch_MouseLeftButtonUp(sender As Object, e As MouseButtonEventArgs) Handles Me.MouseLeftButtonUp
        If Not IsEnabled OrElse Not MouseDowned Then Return
        MouseDowned = False
        AniStart(AaScaleTransform(KnobDisc, 1 - CType(KnobDisc.RenderTransform, ScaleTransform).ScaleX, 180, , New AniEaseOutBack(AniEasePower.Weak)), "MySwitch Press " & Uuid)
        SetOn(Not IsOn, True)
        e.Handled = True
    End Sub
    Private Sub MySwitch_MouseLeave(sender As Object, e As MouseEventArgs) Handles Me.MouseLeave
        If MouseDowned Then
            MouseDowned = False
            AniStart(AaScaleTransform(KnobDisc, 1 - CType(KnobDisc.RenderTransform, ScaleTransform).ScaleX, 180, , New AniEaseOutFluent), "MySwitch Press " & Uuid)
        End If
        AnimateTrack(180)
    End Sub
    Private Sub MySwitch_MouseEnter(sender As Object, e As MouseEventArgs) Handles Me.MouseEnter
        AnimateTrack(100)
    End Sub
    Private Sub MySwitch_IsEnabledChanged(sender As Object, e As DependencyPropertyChangedEventArgs) Handles Me.IsEnabledChanged
        AnimateTrack(180)
    End Sub

End Class
