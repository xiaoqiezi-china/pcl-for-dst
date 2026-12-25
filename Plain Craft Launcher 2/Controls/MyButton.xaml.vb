Imports System.Windows.Markup

<ContentProperty("Inlines")>
Public Class MyButton

    '声明
    Public Event Click(sender As Object, e As MouseButtonEventArgs) '自定义事件

    '自定义属性
    Public Uuid As Integer = GetUuid()
    Public ReadOnly Property Inlines As InlineCollection
        Get
            Return LabText.Inlines
        End Get
    End Property
    Public Property Text As String
        Get
            Return GetValue(TextProperty)
        End Get
        Set(value As String)
            SetValue(TextProperty, value)
        End Set
    End Property '显示文本
    Public Shared ReadOnly TextProperty As DependencyProperty = DependencyProperty.Register("Text", GetType(String), GetType(MyButton), New PropertyMetadata(New PropertyChangedCallback(
    Sub(sender As DependencyObject, e As DependencyPropertyChangedEventArgs)
        If sender IsNot Nothing Then CType(sender, MyButton).LabText.Text = e.NewValue
    End Sub)))
    Public Property TextPadding As Thickness
        Get
            Return LabText.Padding
        End Get
        Set(value As Thickness)
            LabText.Padding = value
        End Set
    End Property
    Private _ColorType As ColorState = ColorState.Normal  '配色方案
    Public Property ColorType As ColorState
        Get
            Return _ColorType
        End Get
        Set(value As ColorState)
            _ColorType = value
            RefreshColor()
        End Set
    End Property
    Public Enum ColorState
        Normal = 0
        Highlight = 1
        Red = 2
    End Enum
    '属性穿透
    Public Shared Shadows ReadOnly PaddingProperty As DependencyProperty = DependencyProperty.Register("Padding", GetType(Thickness), GetType(MyButton), New PropertyMetadata(New PropertyChangedCallback(
        Sub(sender As MyButton, e As DependencyPropertyChangedEventArgs) If sender IsNot Nothing Then sender.PanFore.Padding = e.NewValue)))
    Public Overloads Property Padding As Thickness
        Get
            Return PanFore.Padding
        End Get
        Set(value As Thickness)
            PanFore.Padding = value
        End Set
    End Property
    Public Property RealRenderTransform As Transform
        Get
            Return PanFore.RenderTransform
        End Get
        Set(value As Transform)
            PanFore.RenderTransform = value
        End Set
    End Property

    'DPCL Indra 是独立的外观皮肤：它沿用原先的实心圆角按钮。
    'PCL 外观则继续使用 XAML 中恢复的 PCL 原版边线模板与原版 RefreshColor。
    Private ReadOnly Property UsesIndraSkin As Boolean
        Get
            Return ModTheme.Appearance = AppearanceStyle.Indra
        End Get
    End Property

    Private _IndraSkinPrepared As Boolean = False

    ''' <summary>
    ''' 把上游模板的描边形状切成 DPCL Indra 原来的实心圆角形状。
    ''' PanFore 的 BorderBrush 同时绑定了文字前景色，因此即使边框不绘制，也仍承担文字着色。
    ''' 首次调用先落回旧模板的初始中性面，避免加载动画从 PCL 的描边底开始过渡。
    ''' </summary>
    Private Sub ApplyIndraGeometry()
        If _IndraSkinPrepared Then Return
        _IndraSkinPrepared = True
        PanBack.Background = Brushes.Transparent
        PanFore.CornerRadius = New CornerRadius(10)
        PanFore.BorderThickness = New Thickness(0)
        PanFore.SetResourceReference(Border.BackgroundProperty, "ColorBrushGray7")
        PanFore.SetResourceReference(Border.BorderBrushProperty, "ColorBrushGray2")
    End Sub

    ''' <summary>
    ''' DPCL Indra 专用的原有实心配色与交互动画。
    ''' </summary>
    Private Sub RefreshColorIndra()
        Try
            ApplyIndraGeometry()
            Dim BackRes As String
            Dim ForeRes As String
            If Not IsEnabled Then
                BackRes = "ColorBrushGray8"
                ForeRes = "ColorBrushGray4"
            Else
                Select Case ColorType
                    Case ColorState.Highlight
                        '主按钮：强调色实心，文字固定纯白
                        BackRes = If(IsMouseOver, "ColorBrush3", "ColorBrush2")
                        ForeRes = "ColorBrushWhite"
                    Case ColorState.Red
                        BackRes = If(IsMouseOver, "ColorBrushRedLight", "ColorBrushRedDark")
                        ForeRes = "ColorBrushWhite"
                    Case Else
                        '次按钮：中性面 + 主文字色
                        BackRes = If(IsMouseOver, "ColorBrushGray6", "ColorBrushGray7")
                        ForeRes = "ColorBrush1"
                End Select
            End If
            If IsLoaded AndAlso AniControlEnabled = 0 AndAlso PanFore.Background IsNot Nothing Then
                AniStart({
                    AaColor(PanFore, Border.BackgroundProperty, BackRes, AnimationColorIn),
                    AaColor(PanFore, Border.BorderBrushProperty, ForeRes, AnimationColorIn)
                }, "MyButton Color " & Uuid)
            Else
                AniStop("MyButton Color " & Uuid)
                PanFore.SetResourceReference(Border.BackgroundProperty, BackRes)
                PanFore.SetResourceReference(Border.BorderBrushProperty, ForeRes)
            End If
        Catch ex As Exception
            Logger.Warn(ex, "刷新 Indra 按钮颜色出错")
        End Try
    End Sub

    '自定义事件
    Private Const AnimationColorIn As Integer = 100
    Private Const AnimationColorOut As Integer = 200
    Private Sub RefreshColor(Optional obj = Nothing, Optional e = Nothing) Handles Me.MouseEnter, Me.MouseLeave, Me.Loaded, Me.IsEnabledChanged
        Try
            If UsesIndraSkin Then
                RefreshColorIndra()
                Return
            End If
            If IsLoaded AndAlso AniControlEnabled = 0 Then '防止默认属性变更触发动画

                If IsEnabled Then
                    Select Case ColorType
                        Case ColorState.Normal
                            If IsMouseOver Then
                                '指向（Main 3）
                                AniStart({AaColor(PanFore, Border.BorderBrushProperty, "ColorBrush3", AnimationColorIn)}, "MyButton Color " & Uuid)
                            Else
                                '普通（Main 1）
                                AniStart({AaColor(PanFore, Border.BorderBrushProperty, "ColorBrush1", AnimationColorOut)}, "MyButton Color " & Uuid)
                            End If
                        Case ColorState.Highlight
                            If IsMouseOver Then
                                '指向（Main 3）
                                AniStart({AaColor(PanFore, Border.BorderBrushProperty, "ColorBrush3", AnimationColorIn)}, "MyButton Color " & Uuid)
                            Else
                                '高亮（Main 2）
                                AniStart({AaColor(PanFore, Border.BorderBrushProperty, "ColorBrush2", AnimationColorOut)}, "MyButton Color " & Uuid)
                            End If
                        Case ColorState.Red
                            If IsMouseOver Then
                                '红色指向
                                AniStart({AaColor(PanFore, Border.BorderBrushProperty, "ColorBrushRedLight", AnimationColorIn)}, "MyButton Color " & Uuid)
                            Else
                                '红色
                                AniStart({AaColor(PanFore, Border.BorderBrushProperty, "ColorBrushRedDark", AnimationColorOut)}, "MyButton Color " & Uuid)
                            End If
                    End Select
                Else
                    '不可用（Gray 4）
                    AniStart({AaColor(PanFore, Border.BorderBrushProperty, ColorGray4 - PanFore.BorderBrush, AnimationColorOut)}, "MyButton Color " & Uuid)
                End If
            Else

                AniStop("MyButton Color " & Uuid)
                If IsEnabled Then
                    Select Case ColorType
                        Case ColorState.Normal
                            If IsMouseOver Then
                                PanFore.SetResourceReference(Border.BorderBrushProperty, "ColorBrush3")
                            Else
                                PanFore.SetResourceReference(Border.BorderBrushProperty, "ColorBrush1")
                            End If
                        Case ColorState.Highlight
                            If IsMouseOver Then
                                PanFore.SetResourceReference(Border.BorderBrushProperty, "ColorBrush3")
                            Else
                                PanFore.SetResourceReference(Border.BorderBrushProperty, "ColorBrush2")
                            End If
                        Case ColorState.Red
                            If IsMouseOver Then
                                PanFore.SetResourceReference(Border.BorderBrushProperty, "ColorBrushRedLight")
                            Else
                                PanFore.SetResourceReference(Border.BorderBrushProperty, "ColorBrushRedDark")
                            End If
                    End Select
                Else
                    PanFore.BorderBrush = ColorGray4
                End If

            End If
        Catch ex As Exception
            Logger.Warn(ex, "刷新按钮颜色出错")
        End Try
    End Sub

    '鼠标点击判定（务必放在点击事件之后，以使得 Button_MouseUp 先于 Button_MouseLeave 执行）
    Private IsMouseDown As Boolean = False
    Private Sub Button_MouseUp(sender As Object, e As MouseButtonEventArgs) Handles Me.MouseLeftButtonUp
        If Not IsMouseDown Then Return
        Logger.Info($"按下按钮：{Text}")
        RaiseEvent Click(sender, e)
        RaiseCustomEvent() '自定义事件
    End Sub
    Private Sub Button_MouseDown(sender As Object, e As MouseButtonEventArgs) Handles Me.MouseLeftButtonDown
        IsMouseDown = True
        Focus()
        AniStart({
                 AaScaleTransform(PanFore, 0.955 - CType(PanFore.RenderTransform, ScaleTransform).ScaleX, 80,, New AniEaseOutFluent(AniEasePower.ExtraStrong)),
                 AaScaleTransform(PanFore, -0.01, 700,, New AniEaseOutFluent(AniEasePower.Middle))
                 }, "MyButton Scale " & Uuid)
    End Sub
    Private Sub Button_MouseEnter() Handles Me.MouseEnter
        'Indra 的背景与文字色都由 RefreshColorIndra 按 IsMouseOver 一次算好；
        'PCL 才在这里叠加原版的背景悬停动画。
        If Not UsesIndraSkin Then
            AniStart(AaColor(PanFore, BackgroundProperty, If(_ColorType = ColorState.Red, "ColorBrushRedBack", "ColorBrush7"), AnimationColorIn), "MyButton Background " & Uuid)
        End If
    End Sub
    Private Sub Button_MouseUp() Handles Me.MouseLeftButtonUp
        If Not IsMouseDown Then Return
        IsMouseDown = False
        AniStart({
               AaScaleTransform(PanFore, 1 - CType(PanFore.RenderTransform, ScaleTransform).ScaleX, 300, 10, New AniEaseOutFluent(AniEasePower.Middle))
           }, "MyButton Scale " & Uuid)
    End Sub
    Private Sub Button_MouseLeave() Handles Me.MouseLeave
        If Not UsesIndraSkin Then
            AniStart(AaColor(PanFore, BackgroundProperty, "ColorBrushHalfWhite", AnimationColorOut), "MyButton Background " & Uuid)
        End If
        If Not IsMouseDown Then Return
        IsMouseDown = False
        AniStart(AaScaleTransform(PanFore, 1 - CType(PanFore.RenderTransform, ScaleTransform).ScaleX, 800,, New AniEaseOutFluent(AniEasePower.Strong)), "MyButton Scale " & Uuid)
    End Sub

End Class
