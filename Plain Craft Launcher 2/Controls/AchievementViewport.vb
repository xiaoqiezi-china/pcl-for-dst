Public NotInheritable Class AchievementView
    Public ReadOnly Property IsGtnh As Boolean
    Public ReadOnly Property IsAdmin As Boolean
    Public ReadOnly Property Entries As List(Of AchievementProgress)
    Public ReadOnly Property Counter As String
    Public ReadOnly Property Target As Achievement
    Public ReadOnly Property Heading As String
    Public ReadOnly Property BackgroundUri As String
    Public ReadOnly Property McTabUri As String
    Public ReadOnly Property GtnhTabUri As String

    Public Sub New(Gtnh As Boolean, Optional Target As Achievement = Nothing)
        IsGtnh = Gtnh
        IsAdmin = DstAchievements.IsAdmin
        Me.Target = Target
        Heading = If(Gtnh, "GTNH", "启动器")
        Const Art As String = "pack://application:,,,/Images/Achievements/"
        BackgroundUri = Art & If(Gtnh, "stone", "adventure") & ".png"
        McTabUri = Art & "tab_above_left" & If(Gtnh, "", "_selected") & ".png"
        GtnhTabUri = Art & "tab_above_middle" & If(Gtnh, "_selected", "") & ".png"
        Entries = DstAchievements.GetProgress().FindAll(Function(Entry) Entry.Item.IsGtnh = Gtnh)
        Counter = $"{Entries.FindAll(Function(Entry) Entry.IsUnlocked).Count} / {Entries.Count}"
    End Sub
End Class

''' <summary>每个分支沿行排列，电压每五级折返；连接线绘制在节点下方。</summary>
Public Class AchievementTree
    Inherits Panel

    Private ReadOnly Links As New List(Of LineGeometry)
    Private Shared ReadOnly Outline As New Pen(Brushes.Black, 6) With {.StartLineCap = PenLineCap.Square, .EndLineCap = PenLineCap.Square}
    Private Shared ReadOnly Core As New Pen(Brushes.White, 2) With {.StartLineCap = PenLineCap.Square, .EndLineCap = PenLineCap.Square}

    Protected Overrides Sub OnVisualChildrenChanged(VisualAdded As DependencyObject, VisualRemoved As DependencyObject)
        MyBase.OnVisualChildrenChanged(VisualAdded, VisualRemoved)
        '首次生成项目时面板已有最终尺寸，WPF 不会因尺寸变化自动重绘连线。
        InvalidateVisual()
    End Sub

    Private Shared Function NodeCenter(Track As AchievementTrack, Index As Integer) As Point
        Select Case Track
            Case AchievementTrack.Boots : Return New Point(26 + 72 * Index, 26)
            Case AchievementTrack.McTotal : Return New Point(26 + 72 * Index, 98)
            Case AchievementTrack.McSession : Return New Point(26 + 72 * Index, 170)
            Case AchievementTrack.GtnhBoot : Return New Point(26, 98)
            Case AchievementTrack.GtnhTotal : Return New Point(98 + 72 * Index, 26)
            Case AchievementTrack.GtnhSession : Return New Point(98 + 72 * Index, 98)
            Case Else
                Dim Row = Index \ 5
                Dim Column = If(Row Mod 2 = 0, Index Mod 5, 4 - Index Mod 5)
                Return New Point(98 + 72 * Column, 170 + 72 * Row)
        End Select
    End Function

    Protected Overrides Function MeasureOverride(AvailableSize As Size) As Size
        For Each Node As UIElement In InternalChildren
            Node.Measure(New Size(52, 52))
        Next
        Dim View = TryCast(DataContext, AchievementView)
        Return New Size(412, If(View IsNot Nothing AndAlso View.IsGtnh, 340, 196))
    End Function

    Protected Overrides Function ArrangeOverride(FinalSize As Size) As Size
        Links.Clear()
        Dim Indices(AchievementTrack.Voltage) As Integer
        Dim Previous As Point
        For Each Node As FrameworkElement In InternalChildren
            Dim Entry = DirectCast(Node.DataContext, AchievementProgress)
            '星门在画布上接在 UXV 后，解锁条件仍然是独立的任务完成记录。
            Dim Track = If(Entry.Item.Track = AchievementTrack.Stargate, AchievementTrack.Voltage, Entry.Item.Track)
            Dim Center = NodeCenter(Track, Indices(Track))
            If Indices(Track) > 0 Then
                Links.Add(New LineGeometry(Previous, Center))
            ElseIf Track = AchievementTrack.McTotal OrElse Track = AchievementTrack.McSession Then
                Links.Add(New LineGeometry(New Point(Center.X, Center.Y - 72), Center))
            ElseIf Entry.Item.IsGtnh AndAlso Track <> AchievementTrack.GtnhBoot Then
                Dim Joint As New Point(62, Center.Y)
                Links.Add(New LineGeometry(New Point(62, 98), Joint))
                Links.Add(New LineGeometry(Joint, Center))
            ElseIf Track = AchievementTrack.GtnhBoot Then
                Links.Add(New LineGeometry(Center, New Point(62, 98)))
            End If
            Node.Arrange(New Rect(Center.X - 26, Center.Y - 26, 52, 52))
            Previous = Center
            Indices(Track) += 1
        Next
        Return FinalSize
    End Function

    Protected Overrides Sub OnRender(Dc As DrawingContext)
        For Each Stroke In {Outline, Core}
            For Each Link In Links
                Dc.DrawGeometry(Nothing, Stroke, Link)
            Next
        Next
    End Sub
End Class

''' <summary>成就窗口内的可拖动区域。外框和页签在此视口之外。</summary>
Public Class AchievementViewport
    Inherits Border

    '画布和底图共用一个视口坐标系，不把窗口 DPI 或外层 Viewbox 的缩放算两遍。
    Public ReadOnly Property PanTransform As New MatrixTransform()
    Private ReadOnly Positions As New Dictionary(Of Boolean, Matrix)
    Private ResetPending As Boolean = True
    Private LastPointer As Point?
    Private PressedItem As Achievement

    Protected Overrides Function MeasureOverride(Constraint As Size) As Size
        Child.Measure(New Size(Double.PositiveInfinity, Double.PositiveInfinity))
        Return New Size(Math.Min(Constraint.Width, Child.DesiredSize.Width), Math.Min(Constraint.Height, Child.DesiredSize.Height))
    End Function

    Protected Overrides Function ArrangeOverride(Size As Size) As Size
        Dim Content = Child.DesiredSize
        Child.Arrange(New Rect(New Point(), Content))
        If ResetPending Then
            ResetPending = False
            PanTransform.Matrix = New Matrix(1, 0, 0, 1, (Size.Width - Content.Width) / 2, 15)
        End If
        Return Size
    End Function

    Private Sub ChangeBoard(sender As Object, e As DependencyPropertyChangedEventArgs) Handles Me.DataContextChanged
        Dim OldView = TryCast(e.OldValue, AchievementView)
        Dim View = TryCast(e.NewValue, AchievementView)
        If View Is Nothing Then Return
        If OldView IsNot Nothing AndAlso Not ResetPending Then Positions(OldView.IsGtnh) = PanTransform.Matrix
        Dim Position As Matrix
        ResetPending = Not Positions.TryGetValue(View.IsGtnh, Position)
        If ResetPending Then
            InvalidateArrange()
        Else
            PanTransform.Matrix = Position
        End If
        If View.Target Is Nothing Then Return
        Dispatcher.BeginInvoke(
            Sub()
                If DataContext IsNot View OrElse Not IsVisible Then Return
                Dim Items = DirectCast(Child, ItemsControl)
                Dim Index = View.Entries.FindIndex(Function(Entry) Entry.Item Is View.Target)
                Dim Node = TryCast(Items.ItemContainerGenerator.ContainerFromIndex(Index), FrameworkElement)
                If Node Is Nothing Then Return
                Dim Pos = Node.TranslatePoint(New Point(26, 26), Me)
                Dim Padding = 26 * PanTransform.Matrix.M11 + 6
                If Pos.X < Padding OrElse Pos.X > ActualWidth - Padding OrElse Pos.Y < Padding OrElse Pos.Y > ActualHeight - Padding Then
                    PanBy(New Point(ActualWidth / 2, ActualHeight / 2) - Pos)
                End If
            End Sub, Windows.Threading.DispatcherPriority.Loaded)
    End Sub

    Protected Overrides Sub OnMouseWheel(e As MouseWheelEventArgs)
        MyBase.OnMouseWheel(e)
        If e.Handled OrElse e.Delta = 0 Then Return
        Dim Anchor = e.GetPosition(Me)
        PressedItem = Nothing
        If LastPointer.HasValue Then LastPointer = Anchor
        ZoomAt(Anchor, e.Delta)
        e.Handled = True
    End Sub

    Private Sub ZoomAt(Anchor As Point, Delta As Integer)
        Dim View = PanTransform.Matrix
        Dim Zoom = Math.Max(0.5, Math.Min(2.0, View.M11 * Math.Pow(1.15, Delta / 120.0)))
        If Zoom = View.M11 Then Return
        Dim Ratio = Zoom / View.M11
        View.ScaleAt(Ratio, Ratio, Anchor.X, Anchor.Y)
        SetView(View)
    End Sub

    Protected Overrides Sub OnMouseDown(e As MouseButtonEventArgs)
        MyBase.OnMouseDown(e)
        If e.ChangedButton <> MouseButton.Middle Then Return
        EndGesture()
        ResetPending = True
        InvalidateArrange()
        e.Handled = True
    End Sub

    Private Function ItemAt(Position As Point) As Achievement
        Dim Element = TryCast(InputHitTest(Position), FrameworkElement)
        While Element IsNot Nothing AndAlso Element IsNot Me
            Dim Entry = TryCast(Element.DataContext, AchievementProgress)
            If Entry IsNot Nothing Then Return Entry.Item
            Element = TryCast(VisualTreeHelper.GetParent(Element), FrameworkElement)
        End While
        Return Nothing
    End Function

    Private Function WithinDragThreshold(Position As Point) As Boolean
        Return Math.Abs(Position.X - LastPointer.Value.X) < SystemParameters.MinimumHorizontalDragDistance AndAlso
            Math.Abs(Position.Y - LastPointer.Value.Y) < SystemParameters.MinimumVerticalDragDistance
    End Function

    Protected Overrides Sub OnPreviewMouseLeftButtonDown(e As MouseButtonEventArgs)
        MyBase.OnPreviewMouseLeftButtonDown(e)
        '按下时不捕获鼠标，普通单击不会切换光标或收起悬停说明。
        LastPointer = e.GetPosition(Me)
        PressedItem = If(DstAchievements.IsAdmin, ItemAt(LastPointer.Value), Nothing)
        e.Handled = True
    End Sub

    Protected Overrides Sub OnMouseMove(e As MouseEventArgs)
        MyBase.OnMouseMove(e)
        If Not LastPointer.HasValue Then Return
        If e.LeftButton <> MouseButtonState.Pressed Then
            EndGesture()
            Return
        End If
        '用不随内容移动的视口坐标，Viewbox 缩放和 DPI 均由 WPF 换算。
        Dim Current = e.GetPosition(Me)
        If Not IsMouseCaptured AndAlso (WithinDragThreshold(Current) OrElse Not CaptureMouse()) Then Return
        '一旦拖动过，即使回到原点也不能在松手时切换成就。
        PressedItem = Nothing
        PanBy(Current - LastPointer.Value)
        LastPointer = Current
        e.Handled = True
    End Sub

    Protected Overrides Sub OnMouseLeftButtonUp(e As MouseButtonEventArgs)
        MyBase.OnMouseLeftButtonUp(e)
        If Not LastPointer.HasValue Then Return
        Dim Position = e.GetPosition(Me)
        Dim Clicked = If(DstAchievements.IsAdmin AndAlso PressedItem IsNot Nothing AndAlso
                         WithinDragThreshold(Position) AndAlso ItemAt(Position) Is PressedItem, PressedItem, Nothing)
        EndGesture()
        e.Handled = True
        If Clicked IsNot Nothing Then FrmMain.ToggleAchievement(Clicked)
    End Sub

    Private Sub EndGesture()
        LastPointer = Nothing
        PressedItem = Nothing
        If IsMouseCaptured Then ReleaseMouseCapture()
    End Sub

    Protected Overrides Sub OnMouseLeave(e As MouseEventArgs)
        If Not IsMouseCaptured Then EndGesture()
        MyBase.OnMouseLeave(e)
    End Sub

    Protected Overrides Sub OnLostMouseCapture(e As MouseEventArgs)
        If e.OriginalSource Is Me Then EndGesture()
        MyBase.OnLostMouseCapture(e)
    End Sub

    Private Sub VisibilityChanged(sender As Object, e As DependencyPropertyChangedEventArgs) Handles Me.IsVisibleChanged
        If Not IsVisible Then EndGesture()
    End Sub

    Private Sub PanBy(Delta As Vector)
        Dim View = PanTransform.Matrix
        View.Translate(Delta.X, Delta.Y)
        SetView(View)
    End Sub

    Private Sub SetView(View As Matrix)
        '即使放大到边角也保留至少一个节点，缩小后不允许拖到空白区域。
        Dim Zoom = View.M11
        Dim KeepX = Math.Min(ActualWidth / 2, 98 * Zoom + 8)
        '上下边缘存在不满一行的分支，放大后仍需保留相邻行的一部分。
        Dim KeepY = Math.Min(ActualHeight, 98 * Zoom + 8)
        View.OffsetX = Math.Max(KeepX - Child.RenderSize.Width * Zoom, Math.Min(ActualWidth - KeepX, View.OffsetX))
        View.OffsetY = Math.Max(KeepY - Child.RenderSize.Height * Zoom, Math.Min(ActualHeight - KeepY, View.OffsetY))
        PanTransform.Matrix = View
    End Sub
End Class

''' <summary>悬停说明不占用节点布局空间，在靠近右边或底边时改向展开。</summary>
Public Class AchievementDetail
    Inherits Canvas

    Private Board As AchievementViewport
    Private ReadOnly CounterScale As New ScaleTransform()

    Private Sub DetailShown(sender As Object, e As DependencyPropertyChangedEventArgs) Handles Me.IsVisibleChanged
        If Board IsNot Nothing Then RemoveHandler Board.PanTransform.Changed, AddressOf ViewChanged
        Board = Nothing
        If Not IsVisible Then Return
        Dim ParentElement As DependencyObject = VisualTreeHelper.GetParent(Me)
        While ParentElement IsNot Nothing AndAlso Not TypeOf ParentElement Is AchievementViewport
            ParentElement = VisualTreeHelper.GetParent(ParentElement)
        End While
        Board = TryCast(ParentElement, AchievementViewport)
        If Board Is Nothing Then Return
        AddHandler Board.PanTransform.Changed, AddressOf ViewChanged
        RenderTransform = CounterScale
        ViewChanged(Nothing, EventArgs.Empty)
    End Sub

    Private Sub ViewChanged(sender As Object, e As EventArgs)
        '节点随画布变大或变小，悬停文字保持原字号。滚轮停在同一节点上也要重算位置。
        CounterScale.ScaleX = 1 / Board.PanTransform.Matrix.M11
        CounterScale.ScaleY = CounterScale.ScaleX
        InvalidateMeasure()
    End Sub

    Private BodyWidth As Double
    Protected Overrides Function MeasureOverride(Constraint As Size) As Size
        Dim Result = MyBase.MeasureOverride(Constraint)
        If Board Is Nothing Then Return Result
        Dim Zoom = Board.PanTransform.Matrix.M11
        '放大时把正文让到图标旁边，不让大图标压住首行或末行文字。
        BodyWidth = If(Zoom <= 1, 230, 178)
        Children(1).Measure(New Size(Math.Max(0, BodyWidth), Double.PositiveInfinity))
        Return Result
    End Function

    Protected Overrides Function ArrangeOverride(ArrangeSize As Size) As Size
        If Board Is Nothing Then Return MyBase.ArrangeOverride(ArrangeSize)
        Dim Origin = TranslatePoint(New Point(), Board)
        Dim Shade = Children(0), Body = Children(1), Strip = Children(2), Title = Children(3)
        Dim NodeSize = ArrangeSize.Width * Board.PanTransform.Matrix.M11
        Dim FlipX = Origin.X + NodeSize / 2 > Board.ActualWidth / 2
        Dim AnchorX = If(FlipX, 0, NodeSize)
        Dim X = If(FlipX, 58 - Strip.DesiredSize.Width, AnchorX - 58)
        X = Math.Max(2 - Origin.X, Math.Min(Board.ActualWidth - Strip.DesiredSize.Width - 2 - Origin.X, X))
        Dim BodyX = If(FlipX, X, X + Strip.DesiredSize.Width - BodyWidth)
        Dim BodyHeight = Body.DesiredSize.Height
        Dim Below = Origin.Y + NodeSize / 2 + 16 + BodyHeight <= Board.ActualHeight
        Dim HeaderY = NodeSize / 2 - 26
        Dim MinY = If(Below, 0, BodyHeight - 10) - Origin.Y
        Dim MaxY = Board.ActualHeight - Origin.Y - If(Below, 42 + BodyHeight, 52)
        HeaderY = Math.Max(MinY, Math.Min(MaxY, HeaderY))
        Dim BodyY = HeaderY + If(Below, 42, 10 - BodyHeight)
        Shade.Arrange(New Rect(-Origin.X, -Origin.Y, Board.ActualWidth, Board.ActualHeight))
        Body.Arrange(New Rect(BodyX, BodyY, BodyWidth, BodyHeight))
        Strip.Arrange(New Rect(New Point(X, HeaderY), Strip.DesiredSize))
        Title.Arrange(New Rect(New Point(X + If(FlipX, 8, 64), HeaderY + 15), Title.DesiredSize))
        Return ArrangeSize
    End Function
End Class
