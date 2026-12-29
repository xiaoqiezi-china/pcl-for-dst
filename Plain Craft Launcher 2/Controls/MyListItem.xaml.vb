Imports System.Windows.Markup

<ContentProperty("Inlines")>
Public Class MyListItem
    Implements IMyRadio

    Public Event Click(sender As Object, e As MouseButtonEventArgs)
    Public Event LogoClick(sender As Object, e As MouseButtonEventArgs)
    Public Event Check(sender As Object, e As RouteEventArgs) Implements IMyRadio.Check
    Public Event Changed(sender As Object, e As RouteEventArgs) Implements IMyRadio.Changed

#Region "后加载控件"

    '指向背景
    Private _RectBack As Border = Nothing
    Public ReadOnly Property RectBack As Border
        Get
            If _RectBack Is Nothing Then
                Dim Rect As New Border With {
                    .Name = "RectBack",
                    .CornerRadius = New CornerRadius(If(IsScaleAnimationEnabled OrElse Height > 40, 8, 0)),
                    .RenderTransform = If(IsScaleAnimationEnabled, New ScaleTransform(0.8, 0.8), Nothing),
                    .RenderTransformOrigin = New Point(0.5, 0.5),
                    .BorderThickness = New Thickness(GetWPFSize(1)),
                    .SnapsToDevicePixels = True,
                    .IsHitTestVisible = False,
                    .Opacity = 0
                }
                Rect.SetResourceReference(Border.BackgroundProperty, "ColorBrush7")
                Rect.SetResourceReference(Border.BorderBrushProperty, "ColorBrush6")
                SetColumnSpan(Rect, 999)
                SetRowSpan(Rect, 999)
                Children.Insert(0, Rect)
                _RectBack = Rect
                '<!--<Border x:Name = "RectBack" CornerRadius="3" RenderTransformOrigin="0.5,0.5" SnapsToDevicePixels="True" 
                'IsHitTestVisible = "False" Opacity="0" BorderThickness="1" 
                'Grid.ColumnSpan = "4" Background="{DynamicResource ColorBrush7}" BorderBrush="{DynamicResource ColorBrush6}"/>-->
            End If
            Return _RectBack
        End Get
    End Property

    '按钮
    Public ButtonStack As FrameworkElement

    '图标
    Public PathLogo As FrameworkElement

    '勾选条
    Public RectCheck As Border

    '副文本
    Private _LabInfo As TextBlock = Nothing
    Public ReadOnly Property LabInfo As TextBlock
        Get
            If _LabInfo Is Nothing Then
                Dim Lab As New TextBlock With {
                    .Name = "LabInfo",
                    .SnapsToDevicePixels = False,
                    .UseLayoutRounding = False,
                    .HorizontalAlignment = HorizontalAlignment.Left,
                    .IsHitTestVisible = False,
                    .TextTrimming = TextTrimming.CharacterEllipsis,
                    .Visibility = Visibility.Collapsed,
                    .FontSize = 12,
                    .Margin = New Thickness(4, 0, 0, 0),
                    .Opacity = 0.6
                }
                SetColumn(Lab, 3)
                SetRow(Lab, 2)
                Children.Add(Lab)
                _LabInfo = Lab
                '<TextBlock Grid.Row="2" SnapsToDevicePixels="False" UseLayoutRounding="False" HorizontalAlignment="Left" x:Name = "LabInfo" IsHitTestVisible="False" Grid.Column="2" 
                'TextTrimming = "CharacterEllipsis" Visibility="Collapsed" FontSize="12" Foreground="{StaticResource ColorBrushGray2}" Margin="4,0,0,0" />
            End If
            Return _LabInfo
        End Get
    End Property

#End Region

#Region "自定义属性"

    'Uuid
    Public Uuid As Integer = GetUuid()

    ''' <summary>
    ''' 是否启用缩放动画。
    ''' </summary>
    Public Property IsScaleAnimationEnabled As Boolean
        Get
            Return _IsScaleAnimationEnabled
        End Get
        Set
            _IsScaleAnimationEnabled = Value
            If _RectBack IsNot Nothing Then RectBack.CornerRadius = New CornerRadius(If(Value, 8, 0))
        End Set
    End Property
    Private _IsScaleAnimationEnabled As Boolean = True

    '边距
    Public Property PaddingLeft As Integer
        Get
            Return ColumnPaddingLeft.Width.Value
        End Get
        Set(value As Integer)
            ColumnPaddingLeft.Width = New GridLength(value)
        End Set
    End Property
    ''' <summary>
    ''' 右边距的最小值。
    ''' 在存在右侧按钮时，右边距会被自动设置为 5 + 按钮数 * 25。
    ''' </summary>
    Public Property MinPaddingRight As Integer = 4

    '按钮
    Private _Buttons As IEnumerable(Of MyIconButton)
    Public Property Buttons As IEnumerable(Of MyIconButton)
        Get
            Return _Buttons
        End Get
        Set(value As IEnumerable(Of MyIconButton))
            _Buttons = value
            '没有特殊按钮，移除原 Stack
            If ButtonStack IsNot Nothing Then
                Children.Remove(ButtonStack)
                ButtonStack = Nothing
            End If
            '添加新 Stack
            Select Case value.Count
                Case 0
                    '没有按钮，不添加新的
                Case 1
                    '只有一个按钮
                    For Each Btn As MyIconButton In value
                        If Btn.Height.Equals(Double.NaN) Then Btn.Height = 25
                        If Btn.Width.Equals(Double.NaN) Then Btn.Width = 25
                        With Btn
                            .Opacity = 0
                            .Margin = New Thickness(0, 0, 5, 0)
                            .SnapsToDevicePixels = False
                            .HorizontalAlignment = HorizontalAlignment.Right
                            .VerticalAlignment = VerticalAlignment.Center
                            .SnapsToDevicePixels = False
                            .UseLayoutRounding = False
                        End With
                        SetColumnSpan(Btn, 10) : SetRowSpan(Btn, 10)
                        Dim OldParent As Panel = TryCast(Btn.Parent, Panel)
                        OldParent?.Children.Remove(Btn)
                        Children.Add(Btn)
                        ButtonStack = Btn
                    Next
                Case Else
                    '有复数按钮，使用 StackPanel
                    ButtonStack = New StackPanel With {.Opacity = 0, .Margin = New Thickness(0, 0, 5, 0), .SnapsToDevicePixels = False, .Orientation = Orientation.Horizontal, .HorizontalAlignment = HorizontalAlignment.Right, .VerticalAlignment = VerticalAlignment.Center, .UseLayoutRounding = False}
                    SetColumnSpan(ButtonStack, 10) : SetRowSpan(ButtonStack, 10)
                    '构造按钮
                    For Each Btn As MyIconButton In value
                        If Btn.Height.Equals(Double.NaN) Then Btn.Height = 25
                        If Btn.Width.Equals(Double.NaN) Then Btn.Width = 25
                        '同一个按钮对象可能因为重复设置而被加两次，加之前先从原父级摘掉
                        Dim OldParent As Panel = TryCast(Btn.Parent, Panel)
                        OldParent?.Children.Remove(Btn)
                        CType(ButtonStack, StackPanel).Children.Add(Btn)
                    Next
                    Children.Add(ButtonStack)
            End Select
        End Set
    End Property

    '右侧常驻区域
    ''' <summary>
    ''' 标题行右侧的常驻区域，按从左到右排列：版本标识、常驻按钮。
    ''' <para>
    ''' 与悬停才出现的图标按钮分开：那组按钮会随着悬停加宽右边距滑出来，
    ''' 常驻的东西挤在一起会被反复顶开。
    ''' </para>
    ''' </summary>
    Private ReadOnly Property RightArea As StackPanel
        Get
            If _RightArea Is Nothing Then
                Dim Panel As New StackPanel With {
                    .Orientation = Orientation.Horizontal,
                    .VerticalAlignment = VerticalAlignment.Center,
                    .HorizontalAlignment = HorizontalAlignment.Right,
                    .Margin = New Thickness(0, 0, 2, 0)
                }
                SetColumn(Panel, 4)
                SetRow(Panel, 1)
                SetRowSpan(Panel, 2)
                Children.Add(Panel)
                _RightArea = Panel
            End If
            Return _RightArea
        End Get
    End Property
    Private _RightArea As StackPanel = Nothing

    '标识
    ''' <summary>
    ''' 紧跟标题右侧的小标识，例如整合包的「整合包」/「可更新」。
    ''' </summary>
    Public Property Badge As String
        Get
            Return _Badge
        End Get
        Set(value As String)
            If _Badge = value Then Return
            _Badge = value
            UpdateBadge()
        End Set
    End Property
    Private _Badge As String = ""

    ''' <summary>
    ''' 标识文字左侧的 14 像素位图图标，例如 GTNH 的站点图标。留空时只显示文字。
    ''' </summary>
    Public Property BadgeIcon As String
        Get
            Return _BadgeIcon
        End Get
        Set(value As String)
            If _BadgeIcon = value Then Return
            _BadgeIcon = If(value, "")
            UpdateBadge()
        End Set
    End Property
    Private _BadgeIcon As String = ""
    Private _BadgePanel As Border = Nothing
    Private _BadgeImage As MyImage = Nothing
    Private _BadgeLabel As TextBlock = Nothing

    ''' <summary>同步文字和图标；两者都为空时移除标识，让标题恢复完整的自适应宽度。</summary>
    Private Sub UpdateBadge()
        Dim HasText As Boolean = Not String.IsNullOrWhiteSpace(_Badge)
        Dim HasIcon As Boolean = Not String.IsNullOrWhiteSpace(_BadgeIcon)
        If Not HasText AndAlso Not HasIcon Then
            If _BadgePanel IsNot Nothing Then
                PanTitleRow.Children.Remove(_BadgePanel)
                _BadgePanel = Nothing
                _BadgeImage = Nothing
                _BadgeLabel = Nothing
            End If
            ColumnBadge.Width = New GridLength(0)
            UpdateTitleLimit()
            Return
        End If
        If _BadgePanel Is Nothing Then
            _BadgeLabel = New TextBlock With {
                .FontSize = 10.5,
                .IsHitTestVisible = False,
                .VerticalAlignment = VerticalAlignment.Center
            }
            _BadgeLabel.SetResourceReference(TextBlock.ForegroundProperty, "ColorBrushWhite")
            Dim Content As New StackPanel With {
                .Orientation = Orientation.Horizontal,
                .VerticalAlignment = VerticalAlignment.Center
            }
            Content.Children.Add(_BadgeLabel)
            Dim Panel As New Border With {
                .CornerRadius = New CornerRadius(4),
                .Padding = New Thickness(6, 0, 6, 1),
                .VerticalAlignment = VerticalAlignment.Center,
                .Margin = New Thickness(6, 0, 0, 0),
                .IsHitTestVisible = False,
                .Child = Content
            }
            Panel.SetResourceReference(Border.BackgroundProperty, "ColorBrush3")
            SetColumn(Panel, 1)
            PanTitleRow.Children.Add(Panel)
            _BadgePanel = Panel
        End If
        Dim Stack = CType(_BadgePanel.Child, StackPanel)
        If HasIcon Then
            If _BadgeImage Is Nothing Then
                _BadgeImage = New MyImage With {
                    .Width = 14, .Height = 14,
                    .Stretch = Stretch.Uniform,
                    .VerticalAlignment = VerticalAlignment.Center,
                    .IsHitTestVisible = False,
                    .Source = _BadgeIcon
                }
                RenderOptions.SetBitmapScalingMode(_BadgeImage, BitmapScalingMode.HighQuality)
                Stack.Children.Insert(0, _BadgeImage)
            Else
                _BadgeImage.Source = _BadgeIcon
            End If
            _BadgeImage.Visibility = Visibility.Visible
        ElseIf _BadgeImage IsNot Nothing Then
            _BadgeImage.Visibility = Visibility.Collapsed
        End If
        _BadgeLabel.Text = _Badge
        _BadgeLabel.Visibility = If(HasText, Visibility.Visible, Visibility.Collapsed)
        _BadgeLabel.Margin = If(HasIcon, New Thickness(4, 0, 0, 0), New Thickness(0))
        UpdateTitleLimit()
    End Sub

    ''' <summary>
    ''' 限制标题宽度，给标识让位。
    ''' <para>
    ''' 标题行是「标题 + 标识」两个 Auto 列并且左对齐，标识要贴着标题；
    ''' 但 Auto 列不限制标题自身宽度，长标题会把标识顶出可视区。
    ''' 所以按本列可用宽度反推标题上限。
    ''' </para>
    ''' </summary>
    Private Sub UpdateTitleLimit()
        If LabTitle Is Nothing OrElse PanTitleRow Is Nothing Then Return
        '只有带标识的行才需要限制标题宽度（防止长标题把标识顶出可视区）。
        '没有标识的列表项——侧边栏、菜单等——必须保持原来的自适应行为，
        '否则这里算出的宽度会把「启动」压成「启...」。
        If _BadgePanel Is Nothing Then
            If Not Double.IsNaN(LabTitle.MaxWidth) Then LabTitle.ClearValue(MaxWidthProperty)
            Return
        End If
        Try
            '按本控件的实际宽度反推，不依赖 ColumnMain.ActualWidth：
            '后者在首次布局、以及尺寸还没算出来的时候是 0，
            '照着 0 去算会把标题压成「启...」这种两三个字。
            Dim Total As Double = ActualWidth
            If Total <= 0 Then
                LabTitle.ClearValue(MaxWidthProperty)
                Return
            End If
            Dim Used As Double = ColumnCheck.Width.Value + ColumnPaddingLeft.Width.Value + ColumnLogo.Width.Value +
                                 ColumnPaddingRight.Width.Value + PanTitleRow.Margin.Left + PanTitleRow.Margin.Right
            If _RightArea IsNot Nothing Then Used += _RightArea.ActualWidth
            Dim BadgeWidth As Double = 0
            If _BadgePanel IsNot Nothing Then
                If _BadgePanel.ActualWidth > 0 Then
                    BadgeWidth = _BadgePanel.ActualWidth + _BadgePanel.Margin.Left + _BadgePanel.Margin.Right
                Else
                    '标识刚创建还没布局，先按字号与图标宽度估算
                    Dim HasIcon As Boolean = _BadgeImage IsNot Nothing AndAlso _BadgeImage.Visibility = Visibility.Visible
                    BadgeWidth = GetBadgeReserve(_BadgeLabel.Text, HasIcon)
                End If
            End If
            Dim Limit As Double = Total - Used - BadgeWidth
            '算出的宽度不合理（布局还没完成等）就先不限制，宁可让这一帧不省略也不要压扁标题
            If Limit < 16 Then
                LabTitle.ClearValue(MaxWidthProperty)
            Else
                LabTitle.MaxWidth = Limit
            End If
        Catch ex As Exception
            Logger.Warn(ex, "计算标题可用宽度失败")
        End Try
    End Sub

    ''' <summary>按文字估算标识宽度（字体 10.5，中文字宽约等于字号），存在图标时加上图标与间距。</summary>
    Private Shared Function GetBadgeReserve(Text As String, HasIcon As Boolean) As Double
        Dim Width As Double = 0
        If Not String.IsNullOrEmpty(Text) Then
            For Each C As Char In Text
                Width += If(AscW(C) > 255, 10.5, 6.2)
            Next
        End If
        Return Width + 18 + If(HasIcon, 18.0, 0.0)
    End Function

    '常驻按钮
    ''' <summary>
    ''' 一直显示在右侧的图标按钮（不受悬停影响），排在版本标识的右边。
    ''' </summary>
    Public Property PersistentButtons As IEnumerable(Of MyIconButton)
        Get
            Return _PersistentButtons
        End Get
        Set(value As IEnumerable(Of MyIconButton))
            _PersistentButtons = value
            If _PersistentButtonsArea IsNot Nothing Then
                RightArea.Children.Remove(_PersistentButtonsArea)
                _PersistentButtonsArea = Nothing
            End If
            If value Is Nothing Then Return
            Dim Buttons As List(Of MyIconButton) = value.Where(Function(B) B IsNot Nothing).ToList()
            If Not Buttons.Any() Then Return
            Dim Stack As New StackPanel With {
                .Orientation = Orientation.Horizontal,
                .VerticalAlignment = VerticalAlignment.Center,
                .Margin = New Thickness(4, 0, 0, 0)
            }
            For Each Btn In Buttons
                If Btn.Height.Equals(Double.NaN) Then Btn.Height = 25
                If Btn.Width.Equals(Double.NaN) Then Btn.Width = 25
                Btn.Margin = New Thickness(2, 0, 2, 0)
                Btn.VerticalAlignment = VerticalAlignment.Center
                '同一个按钮对象可能被重复设置，加之前先从原父级摘掉
                Dim OldParent As Panel = TryCast(Btn.Parent, Panel)
                OldParent?.Children.Remove(Btn)
                Stack.Children.Add(Btn)
            Next
            RightArea.Children.Add(Stack)
            _PersistentButtonsArea = Stack
        End Set
    End Property
    Private _PersistentButtons As IEnumerable(Of MyIconButton) = Nothing
    Private _PersistentButtonsArea As StackPanel = Nothing

    '标题
    Public ReadOnly Property Inlines As InlineCollection
        Get
            Return LabTitle.Inlines
        End Get
    End Property
    Public Property Title As String
        Get
            Return GetValue(TitleProperty)
        End Get
        Set(value As String)
            SetValue(TitleProperty, value.ReplaceLineEndings(""))
        End Set
    End Property
    Public Shared ReadOnly TitleProperty As DependencyProperty = DependencyProperty.Register("Title", GetType(String), GetType(MyListItem))

    '字号
    Public Property FontSize As Double
        Get
            Return GetValue(FontSizeProperty)
        End Get
        Set(value As Double)
            SetValue(FontSizeProperty, value)
        End Set
    End Property
    Public Shared ReadOnly FontSizeProperty As DependencyProperty = DependencyProperty.Register("FontSize", GetType(Double), GetType(MyListItem), New PropertyMetadata(CType(14, Double)))

    '信息
    Private _Info As String = ""
    Public Property Info As String
        Get
            Return _Info
        End Get
        Set(value As String)
            If _Info = value Then Return
            value = value.ReplaceLineEndings("")
            _Info = value
            LabInfo.Text = value
            LabInfo.Visibility = If(value = "", Visibility.Collapsed, Visibility.Visible)
        End Set
    End Property

    '图片
    Private _Logo As String = ""
    Public Property Logo As String
        Get
            Return _Logo
        End Get
        Set(value As String)
            If _Logo = value Then Return
            _Logo = value
            '删除旧 Logo
            If Not IsNothing(PathLogo) Then Children.Remove(PathLogo)
            '添加新 Logo
            If Not _Logo = "" Then
                If _Logo.StartsWithF("http", True) Then
                    '网络图片
                    PathLogo = New MyImage With {
                            .Tag = Me,
                            .IsHitTestVisible = LogoClickable,
                            .Source = _Logo,
                            .RenderTransformOrigin = New Point(0.5, 0.5),
                            .RenderTransform = New ScaleTransform With {.ScaleX = LogoScale, .ScaleY = LogoScale},
                            .SnapsToDevicePixels = True, .UseLayoutRounding = False}
                    RenderOptions.SetBitmapScalingMode(PathLogo, BitmapScalingMode.Linear)
                ElseIf _Logo.EndsWithF(".png", True) OrElse _Logo.EndsWithF(".jpg", True) OrElse _Logo.EndsWithF(".webp", True) Then
                    '位图
                    '等比例完整显示，避免像 GTNH 这种 370×220 的宽图标被 ImageBrush 默认的 Fill 压扁/拉长
                    Dim LogoBrush As ImageBrush = New MyBitmap(_Logo)
                    LogoBrush.Stretch = Stretch.Uniform
                    LogoBrush.AlignmentX = AlignmentX.Center
                    LogoBrush.AlignmentY = AlignmentY.Center
                    PathLogo = New Canvas With {
                            .Tag = Me,
                            .IsHitTestVisible = LogoClickable,
                            .Background = LogoBrush,
                            .RenderTransformOrigin = New Point(0.5, 0.5),
                            .RenderTransform = New ScaleTransform With {.ScaleX = LogoScale, .ScaleY = LogoScale},
                            .SnapsToDevicePixels = True, .UseLayoutRounding = False,
                            .HorizontalAlignment = HorizontalAlignment.Stretch, .VerticalAlignment = VerticalAlignment.Stretch
                    }
                    RenderOptions.SetBitmapScalingMode(PathLogo, BitmapScalingMode.Linear)
                Else
                    '矢量图
                    PathLogo = New Shapes.Path With {
                        .Tag = Me,
                        .IsHitTestVisible = LogoClickable, .HorizontalAlignment = HorizontalAlignment.Center, .VerticalAlignment = VerticalAlignment.Center, .Stretch = Stretch.Uniform,
                        .Data = (New GeometryConverter).ConvertFromString(_Logo),
                        .RenderTransformOrigin = New Point(0.5, 0.5),
                        .RenderTransform = New ScaleTransform With {.ScaleX = LogoScale, .ScaleY = LogoScale},
                        .SnapsToDevicePixels = False, .UseLayoutRounding = False}
                    PathLogo.SetBinding(Shapes.Path.FillProperty, New Binding("Foreground") With {.Source = Me})
                End If
                SetColumn(PathLogo, 2)
                SetRowSpan(PathLogo, 4)
                OnSizeChanged() '设置边距
                Children.Add(PathLogo)
                '图标的点击事件
                If LogoClickable Then
                    AddHandler PathLogo.MouseLeave, Sub(sender, e) IsLogoDown = False
                    AddHandler PathLogo.MouseLeftButtonDown, Sub(sender, e) IsLogoDown = True
                    AddHandler PathLogo.MouseLeftButtonUp, Sub(sender, e) If IsLogoDown Then IsLogoDown = False : RaiseEvent LogoClick(sender.Tag, e)
                End If
            End If
            '改变行距
            ColumnLogo.Width = New GridLength(If(_Logo = "" AndAlso _AvatarFrame Is Nothing, 0, 34) + If(Height < 40, 0, 4))
        End Set
    End Property
    Private _LogoScale As Double = 1
    Public Property LogoScale() As Double
        Get
            Return _LogoScale
        End Get
        Set(value As Double)
            _LogoScale = value
            If Not IsNothing(PathLogo) Then PathLogo.RenderTransform = New ScaleTransform With {.ScaleX = LogoScale, .ScaleY = LogoScale}
        End Set
    End Property

    '圆形头像（可选）：为普通列表项在原有图标列显示真实头像；不设置时 Logo 矢量/位图行为保持不变。
    Private _AvatarSource As System.Windows.Media.ImageSource = Nothing
    Private _AvatarFrame As Border = Nothing
    Private _AvatarImage As Image = Nothing
    ''' <summary>圆形裁剪的位图头像，显示在原 Logo 所在的列；设为 Nothing 恢复为无头像，不改变标题、点击与悬停行为。</summary>
    Public Property AvatarSource As System.Windows.Media.ImageSource
        Get
            Return _AvatarSource
        End Get
        Set(value As System.Windows.Media.ImageSource)
            If ReferenceEquals(_AvatarSource, value) Then Return
            _AvatarSource = value
            If value Is Nothing Then
                If _AvatarFrame IsNot Nothing Then Children.Remove(_AvatarFrame)
                _AvatarFrame = Nothing
                _AvatarImage = Nothing
            Else
                If _AvatarFrame Is Nothing Then
                    _AvatarImage = New Image With {
                        .Stretch = Stretch.UniformToFill,
                        .IsHitTestVisible = False,
                        .SnapsToDevicePixels = True,
                        .UseLayoutRounding = True
                    }
                    RenderOptions.SetBitmapScalingMode(_AvatarImage, System.Windows.Media.BitmapScalingMode.HighQuality)
                    _AvatarFrame = New Border With {
                        .Width = 28, .Height = 28,
                        .CornerRadius = New CornerRadius(14),
                        .ClipToBounds = True,
                        .HorizontalAlignment = HorizontalAlignment.Center,
                        .VerticalAlignment = VerticalAlignment.Center,
                        .IsHitTestVisible = False,
                        .Child = _AvatarImage
                    }
                    _AvatarFrame.SetResourceReference(Border.BackgroundProperty, "ColorBrush5")
                    SetColumn(_AvatarFrame, 2)
                    SetRowSpan(_AvatarFrame, 4)
                    Children.Add(_AvatarFrame)
                End If
                _AvatarImage.Source = value
            End If
            OnSizeChanged()
        End Set
    End Property

    '图标的点击
    ''' <summary>
    ''' 该 Logo 是否可用点击触发事件。需要在 Logo 属性之前设置。
    ''' </summary>
    Public Property LogoClickable As Boolean = False
    Private IsLogoDown As Boolean = False

    '勾选选项
    Public Enum CheckType
        None
        Clickable
        RadioBox
        CheckBox
    End Enum
    Private _Type As CheckType = CheckType.None
    Public Property Type As CheckType
        Get
            Return _Type
        End Get
        Set(value As CheckType)
            If _Type = value Then Return
            _Type = value
            '切换左栏大小
            ColumnCheck.Width = New GridLength(If(_Type = CheckType.None OrElse _Type = CheckType.Clickable, If(Height < 40, 4, 2), 6))
            '切换竖条控件
            If _Type = CheckType.None OrElse _Type = CheckType.Clickable Then
                '移除竖条控件
                If Not IsNothing(RectCheck) Then
                    Children.Remove(RectCheck)
                    RectCheck = Nothing
                End If
                SetChecked(False, False, False)
            Else
                '添加竖条控件
                If IsNothing(RectCheck) Then
                    RectCheck = New Border With {
                        .Width = 5, .Height = If(Checked, Double.NaN, 0), .CornerRadius = New CornerRadius(2, 2, 2, 2),
                        .VerticalAlignment = If(Checked, VerticalAlignment.Stretch, VerticalAlignment.Center),
                        .HorizontalAlignment = HorizontalAlignment.Left, .UseLayoutRounding = False, .SnapsToDevicePixels = False,
                        .Margin = If(Checked, New Thickness(-1, 6, 0, 6), New Thickness(-1, 0, 0, 0))}
                    RectCheck.SetResourceReference(Border.BackgroundProperty, "ColorBrush3")
                    SetRowSpan(RectCheck, 4)
                    Children.Add(RectCheck)
                End If
            End If
        End Set
    End Property

    '适应尺寸
    Private Sub OnSizeChanged() Handles Me.SizeChanged
        ColumnCheck.Width = New GridLength(If(_Type = CheckType.None OrElse _Type = CheckType.Clickable, If(Height < 40, 4, 2), 6))
        ColumnLogo.Width = New GridLength(If(_Logo = "" AndAlso _AvatarFrame Is Nothing, 0, 34) + If(Height < 40, 0, 4))
        If PathLogo IsNot Nothing Then
            If _Logo.EndsWithF(".png", True) OrElse _Logo.EndsWithF(".jpg", True) OrElse _Logo.EndsWithF(".webp", True) Then
                PathLogo.Margin = New Thickness(4, 5, 3, 5)
            Else
                PathLogo.Margin = New Thickness(If(Height < 40, 6, 8), 8, If(Height < 40, 4, 6), 8)
            End If
        End If
        LabTitle.Margin = New Thickness(0, 0, 0, If(Height < 40, 0, 2))
        UpdateTitleLimit()
    End Sub

    '勾选状态
    Private _Checked As Boolean = False
    Public Property Checked As Boolean
        Get
            Return _Checked
        End Get
        Set(value As Boolean)
            SetChecked(value, False, value <> _Checked) '仅在值发生变化时触发动画 (#4596)
        End Set
    End Property
    ''' <summary>
    ''' 手动设置 Checked 属性。
    ''' </summary>
    ''' <param name="value">新的 Checked 属性。</param>
    ''' <param name="user">是否由用户引发。</param>
    ''' <param name="anime">是否执行动画。</param>
    Public Sub SetChecked(value As Boolean, user As Boolean, anime As Boolean)
        Try

            '自定义属性基础

            Dim ChangedEventArgs As New RouteEventArgs(user)
            Dim RawValue = _Checked
            If Type = CheckType.RadioBox Then
                If IsInitialized AndAlso Not value = _Checked Then
                    _Checked = value
                    RaiseEvent Changed(Me, ChangedEventArgs)
                    If ChangedEventArgs.Handled Then
                        _Checked = RawValue
                        Return
                    End If
                End If
                _Checked = value
            Else
                If value = _Checked Then Return
                _Checked = value
                If IsInitialized Then
                    RaiseEvent Changed(Me, ChangedEventArgs)
                    If ChangedEventArgs.Handled Then
                        _Checked = RawValue
                        Return
                    End If
                End If
            End If
            If value Then
                Dim CheckEventArgs As New RouteEventArgs(user)
                RaiseEvent Check(Me, CheckEventArgs)
                If CheckEventArgs.Handled Then Return
            End If

            '保证只有一个单选 ListItem 选中

            If Type = CheckType.RadioBox Then
                If IsNothing(Parent) Then Return
                Dim RadioboxList As New List(Of MyListItem)
                Dim CheckedCount As Integer = 0
                '收集控件列表与选中个数
                For Each Control In CType(Parent, Object).Children
                    Control = MyVirtualizingElement.TryInit(Control)
                    If TypeOf Control Is MyListItem AndAlso CType(Control, MyListItem).Type = CheckType.RadioBox Then
                        RadioboxList.Add(Control)
                        If Control.Checked Then CheckedCount += 1
                    End If
                Next
                '判断选中情况
                Select Case CheckedCount
                    Case 0
                        '没有任何单选框被选中，选择第一个
                        RadioboxList(0).Checked = True
                    Case Is > 1
                        '选中项目多于 1 个
                        If Me.Checked Then
                            '如果本控件选中，则取消其他所有控件的选中
                            For Each Control As MyListItem In RadioboxList
                                If Control.Checked AndAlso Not Control.Equals(Me) Then Control.Checked = False
                            Next
                        Else
                            '如果本控件未选中，则只保留第一个选中的控件
                            Dim FirstChecked = False
                            For Each Control As MyListItem In RadioboxList
                                If Control.Checked Then
                                    If FirstChecked Then
                                        Control.Checked = False '修改 Checked 会自动触发 Change 事件，所以不用额外触发
                                    Else
                                        FirstChecked = True
                                    End If
                                End If
                            Next
                        End If
                End Select
            End If

            '更改动画

            If IsLoaded AndAlso AniControlEnabled = 0 AndAlso anime Then '防止默认属性变更触发动画
                Dim Anim As New List(Of AniData)
                If Checked Then
                    '由无变有
                    If Not IsNothing(RectCheck) Then
                        Dim Delta = ActualHeight - RectCheck.ActualHeight - 12
                        Anim.Add(AaHeight(RectCheck, Delta * 0.4, 200,, New AniEaseOutFluent(AniEasePower.Weak)))
                        Anim.Add(AaHeight(RectCheck, Delta * 0.6, 300,, New AniEaseOutBack(AniEasePower.Weak)))
                        Anim.Add(AaOpacity(RectCheck, 1 - RectCheck.Opacity, 30))
                        RectCheck.VerticalAlignment = VerticalAlignment.Center
                        RectCheck.Margin = New Thickness(-1, 0, 0, 0)
                    End If
                    Anim.Add(AaColor(Me, ForegroundProperty, If(Height < 40, "ColorBrush3", "ColorBrush2"), 200))
                Else
                    '由有变无
                    If Not IsNothing(RectCheck) Then
                        'Anim.Add(AaWidth(RectCheck, -RectCheck.Width, 120,, New AniEaseInFluent))
                        Anim.Add(AaHeight(RectCheck, -RectCheck.ActualHeight, 120,, New AniEaseInFluent(AniEasePower.Weak)))
                        Anim.Add(AaOpacity(RectCheck, -RectCheck.Opacity, 70, 40))
                        RectCheck.VerticalAlignment = VerticalAlignment.Center
                    End If
                    Anim.Add(AaColor(Me, ForegroundProperty, "ColorBrush1", 120))
                End If
                AniStart(Anim, "MyListItem Checked " & Uuid)
            Else
                '不使用动画
                AniStop("MyListItem Checked " & Uuid)
                If Checked Then
                    If Not IsNothing(RectCheck) Then
                        RectCheck.Height = Double.NaN
                        RectCheck.Margin = New Thickness(-1, 6, 0, 6)
                        RectCheck.Opacity = 1
                        RectCheck.VerticalAlignment = VerticalAlignment.Stretch
                    End If
                    SetResourceReference(ForegroundProperty, If(Height < 40, "ColorBrush3", "ColorBrush2"))
                Else
                    If Not IsNothing(RectCheck) Then
                        RectCheck.Height = 0
                        RectCheck.Margin = New Thickness(-1, 0, 0, 0)
                        RectCheck.Opacity = 0
                        RectCheck.VerticalAlignment = VerticalAlignment.Center
                    End If
                    SetResourceReference(ForegroundProperty, "ColorBrush1")
                End If
            End If

        Catch ex As Exception
            Logger.Warn(ex, "设置 Checked 失败")
        End Try
    End Sub

    '前景色绑定
    Public Property Foreground As Brush
        Get
            Return GetValue(ForegroundProperty)
        End Get
        Set(value As Brush)
            SetValue(ForegroundProperty, value)
        End Set
    End Property
    Public Shared ReadOnly ForegroundProperty As DependencyProperty = DependencyProperty.Register("Foreground", GetType(Brush), GetType(MyListItem), New PropertyMetadata(CType(Color1, SolidColorBrush)))

    '菜单与按钮绑定
    Public ContentHandler As Action(Of MyListItem, EventArgs)

#End Region

#Region "点击"

    '触发点击事件
    Private Sub Button_MouseUp(sender As Object, e As MouseButtonEventArgs) Handles Me.PreviewMouseLeftButtonUp
        If Not IsMouseDown Then Return
        RaiseEvent Click(sender, e)
        If e.Handled Then Return
        '触发自定义事件
        If CustomEventService.GetEventType(sender) <> CustomEvent.EventType.None OrElse
           CustomEventService.GetEvents(sender).Events.Count > 0 Then
            RaiseCustomEvent()
            e.Handled = True
        End If
        If e.Handled Then Return
        '实际的单击处理
        Select Case Type
            Case CheckType.Clickable
                Logger.Info($"按下单击列表项：{Title}")
            Case CheckType.RadioBox
                Logger.Info($"按下单选列表项：{Title}")
                If Not Checked Then SetChecked(True, True, True)
            Case CheckType.CheckBox
                Logger.Info($"按下复选列表项（{Not Checked}）：{Title}")
                SetChecked(Not Checked, True, True)
        End Select
    End Sub

    '鼠标点击判定
    Private IsMouseDown As Boolean = False
    Private Sub Button_MouseDown(sender As Object, e As MouseButtonEventArgs) Handles Me.PreviewMouseLeftButtonDown
        If IsMouseDirectlyOver AndAlso Not Type = CheckType.None Then
            IsMouseDown = True
            If ButtonStack IsNot Nothing Then ButtonStack.IsHitTestVisible = False
        End If
    End Sub
    Private Sub Button_MouseLeave(sender As Object, e As Object) Handles Me.MouseLeave, Me.PreviewMouseLeftButtonUp
        IsMouseDown = False
        If ButtonStack IsNot Nothing Then ButtonStack.IsHitTestVisible = True
    End Sub

#End Region

    Private StateLast As String
    Public IsMouseOverAnimationEnabled As Boolean = True
    Public Sub RefreshColor(sender As Object, e As EventArgs) Handles Me.MouseEnter, Me.MouseLeave, Me.PreviewMouseLeftButtonDown, Me.PreviewMouseLeftButtonUp
        '菜单虚拟化检测
        '先清空再调用：ContentHandler 里会改 Children，可能连锁触发本方法重入，
        '若此刻还没清空，同一批按钮会被加进 Children 两次，WPF 直接抛“已经是另一个元素的逻辑子元素”。
        If ContentHandler IsNot Nothing Then
            Dim Handler As Action(Of MyListItem, EventArgs) = ContentHandler
            ContentHandler = Nothing
            Handler(Me, e)
        End If
        '判断当前颜色
        Dim StateNew As String, Time As Integer
        If IsMouseDown AndAlso Not (Type = CheckType.RadioBox AndAlso Checked) Then
            StateNew = "MouseDown"
            Time = 120
        Else
            If IsMouseOver AndAlso IsMouseOverAnimationEnabled Then
                StateNew = "MouseOver"
                Time = 120
            Else
                StateNew = "Idle"
                Time = 180
            End If
        End If
        If StateLast = StateNew Then Return
        StateLast = StateNew
        '触发颜色动画
        If IsLoaded AndAlso AniControlEnabled = 0 Then '防止默认属性变更触发动画
            '有动画
            Dim Ani As New List(Of AniData)
            If IsMouseOver AndAlso IsMouseOverAnimationEnabled Then
                If ButtonStack IsNot Nothing Then
                    Ani.Add(AaOpacity(ButtonStack, 1 - ButtonStack.Opacity, Time * 0.7, Time * 0.3))
                    Ani.Add(AaDouble(Sub(i) ColumnPaddingRight.Width = New GridLength(Math.Max(0, ColumnPaddingRight.Width.Value + i)),
                                     Math.Max(MinPaddingRight, 5 + Buttons.Count * 25) - ColumnPaddingRight.Width.Value, Time * 0.3, Time * 0.7))
                End If
                Ani.AddRange({
                             AaColor(RectBack, Border.BackgroundProperty, If(IsMouseDown, "ColorBrush6", "ColorBrushBg1"), Time),
                             AaOpacity(RectBack, 1 - RectBack.Opacity, Time,, New AniEaseOutFluent)
                         })
                If IsScaleAnimationEnabled Then
                    Ani.Add(AaScaleTransform(RectBack, 1 - CType(RectBack.RenderTransform, ScaleTransform).ScaleX, Time * 1.6,, New AniEaseOutFluent))
                    If IsMouseDown Then
                        Ani.Add(AaScaleTransform(Me, 0.98 - CType(Me.RenderTransform, ScaleTransform).ScaleX, Time * 0.9,, New AniEaseOutFluent))
                    Else
                        Ani.Add(AaScaleTransform(Me, 1 - CType(Me.RenderTransform, ScaleTransform).ScaleX, Time * 1.2,, New AniEaseOutFluent))
                    End If
                End If
            Else
                If ButtonStack IsNot Nothing Then
                    Ani.Add(AaOpacity(ButtonStack, -ButtonStack.Opacity, Time * 0.4))
                    Ani.Add(AaDouble(Sub(i) ColumnPaddingRight.Width = New GridLength(Math.Max(0, ColumnPaddingRight.Width.Value + i)),
                                     MinPaddingRight - ColumnPaddingRight.Width.Value, Time * 0.4))
                End If
                Ani.Add(AaOpacity(RectBack, -RectBack.Opacity, Time))
                If IsScaleAnimationEnabled Then
                    Ani.AddRange({
                        AaColor(RectBack, Border.BackgroundProperty, If(IsMouseDown, "ColorBrush6", "ColorBrush7"), Time),
                        AaScaleTransform(Me, 1 - CType(RenderTransform, ScaleTransform).ScaleX, Time * 3,, New AniEaseOutFluent),
                        AaScaleTransform(RectBack, 0.996 - CType(RectBack.RenderTransform, ScaleTransform).ScaleX, Time,, New AniEaseOutFluent),
                        AaScaleTransform(RectBack, -0.246, 1,,, True)
                    })
                End If
            End If
            AniStart(Ani, "ListItem Color " & Uuid)
        Else
            '无动画
            If IsMouseOver AndAlso IsMouseOverAnimationEnabled Then
                If ButtonStack IsNot Nothing Then
                    ButtonStack.Opacity = 1
                    ColumnPaddingRight.Width = New GridLength(Math.Max(MinPaddingRight, 5 + Buttons.Count * 25))
                End If
                '由于鼠标已经移入，所以直接实例化 RectBack
                RectBack.Background = ColorBg1
                RectBack.Opacity = 1
                RectBack.RenderTransform = New ScaleTransform(1, 1)
                Me.RenderTransform = New ScaleTransform(1, 1)
            Else
                If ButtonStack IsNot Nothing Then
                    ButtonStack.Opacity = 0
                    ColumnPaddingRight.Width = New GridLength(MinPaddingRight)
                End If
                Me.RenderTransform = New ScaleTransform(1, 1)
                If _RectBack IsNot Nothing Then
                    If IsScaleAnimationEnabled Then RectBack.RenderTransform = New ScaleTransform(0.75, 0.75)
                    RectBack.Background = Color7
                    RectBack.Opacity = 0
                End If
            End If
            AniStop("ListItem Color " & Uuid)
        End If
    End Sub

    Private Sub MyListItem_Loaded(sender As Object, e As RoutedEventArgs) Handles Me.Loaded
        If Checked Then
            SetResourceReference(ForegroundProperty, If(Height < 40, "ColorBrush3", "ColorBrush2"))
        Else
            SetResourceReference(ForegroundProperty, "ColorBrush1")
        End If
        ColumnPaddingRight.Width = New GridLength(MinPaddingRight)
        If CustomEventService.GetEventType(Me) = CustomEvent.EventType.打开帮助 AndAlso Not (Title <> "" AndAlso Info <> "") Then '#3266
            Try
                Dim Entry As New HelpEntry(CustomEvent.GetAbsoluteUrls(CustomEventService.GetEventData(Me), CustomEventService.GetEventType(Me))(0))
                Entry.SetToListItem(Me)
            Catch ex As Exception
                Logger.Error(ex, "设置帮助 MyListItem 失败", LogBehavior.Alert)
                CustomEventService.SetEventType(Me, CustomEvent.EventType.None)
                CustomEventService.SetEventData(Me, "")
            End Try
        End If
    End Sub
    Public Overrides Function ToString() As String
        Return Title
    End Function

End Class
