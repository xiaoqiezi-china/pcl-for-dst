Public Class MyScrollViewer
    Inherits ScrollViewer

    Public Property DeltaMult As Double = 1

    ''' <summary>
    ''' 标记该元素及其子元素自行处理滚轮；MyScrollViewer 在隧道阶段直接放行，不滚动页面也不标记已处理。
    ''' 供 3D 预览、地图等需要独占滚轮的交互区域使用。
    ''' </summary>
    Public Shared Function GetWheelPassthrough(obj As DependencyObject) As Boolean
        If obj Is Nothing Then Return False
        Return obj.GetValue(WheelPassthroughProperty)
    End Function
    Public Shared Sub SetWheelPassthrough(obj As DependencyObject, value As Boolean)
        obj.SetValue(WheelPassthroughProperty, value)
    End Sub
    Public Shared ReadOnly WheelPassthroughProperty As DependencyProperty =
        DependencyProperty.RegisterAttached("WheelPassthrough", GetType(Boolean), GetType(MyScrollViewer), New PropertyMetadata(False))

    Private RealOffset As Double
    Private Sub MyScrollViewer_PreviewMouseWheel(sender As Object, e As MouseWheelEventArgs) Handles Me.PreviewMouseWheel
        If e.Delta = 0 OrElse ActualHeight = 0 OrElse ScrollableHeight = 0 Then Return
        '滚轮浮在声明独占的区域上时，本控件既不能滚动，也不能先标 Handled，否则子元素收不到 bubbling 的 MouseWheel。
        If IsWheelPassthrough(e.OriginalSource) Then Return
        '鼠标在内层可滚动区域上时，把滚轮让给内层，否则页面会先把滚动事件吃掉
        Dim Inner As ScrollViewer = FindNearestScrollViewer(e.OriginalSource)
        If Inner IsNot Nothing AndAlso Inner IsNot Me AndAlso Inner.ScrollableHeight > 0 Then Return
        Dim SourceType = e.Source.GetType
        If Content.TemplatedParent Is Nothing AndAlso (
                (GetType(ComboBox).IsAssignableFrom(SourceType) AndAlso CType(e.Source, ComboBox).IsDropDownOpen) OrElse
                (GetType(TextBox).IsAssignableFrom(SourceType) AndAlso CType(e.Source, TextBox).AcceptsReturn) OrElse
                GetType(ComboBoxItem).IsAssignableFrom(SourceType) OrElse
                (TypeOf e.Source Is Visual AndAlso
                    PresentationSource.FromVisual(e.Source)?.RootVisual?.GetType().FullName = "System.Windows.Controls.Primitives.PopupRoot")) Then
            '如果当前是在对有滚动条的下拉框或文本框执行，则不接管操作
            Return
        End If
        e.Handled = True
        PerformVerticalOffsetDelta(-e.Delta)
    End Sub
    Public Sub PerformVerticalOffsetDelta(Delta As Double)
        AniStart(
            AaDouble(
            Sub(AnimDelta As Double)
                RealOffset = (RealOffset + AnimDelta).Clamp(0, ExtentHeight - ActualHeight)
                ScrollToVerticalOffset(RealOffset)
            End Sub, Delta * DeltaMult, 300,, New AniEaseOutFluent(6)))
    End Sub

    ''' <summary>事件源自身或其任一可视/逻辑父级是否声明了 WheelPassthrough。</summary>
    Private Shared Function IsWheelPassthrough(Source As Object) As Boolean
        Dim Current As DependencyObject = TryCast(Source, DependencyObject)
        Do While Current IsNot Nothing
            If GetWheelPassthrough(Current) Then Return True
            Dim VisualCurrent = TryCast(Current, Visual)
            If VisualCurrent IsNot Nothing Then
                Current = VisualTreeHelper.GetParent(VisualCurrent)
            Else
                Dim ContentCurrent = TryCast(Current, ContentElement)
                If ContentCurrent IsNot Nothing Then
                    Current = ContentOperations.GetParent(ContentCurrent)
                    If Current Is Nothing Then
                        Dim FrameworkContent = TryCast(ContentCurrent, FrameworkContentElement)
                        If FrameworkContent IsNot Nothing Then Current = FrameworkContent.Parent
                    End If
                Else
                    Current = Nothing
                End If
            End If
        Loop
        Return False
    End Function

    ''' <summary>
    ''' 从事件源向上查找最近的 ScrollViewer。
    ''' </summary>
    Private Shared Function FindNearestScrollViewer(Source As Object) As ScrollViewer
        Dim Current As DependencyObject = TryCast(Source, DependencyObject)
        Do While Current IsNot Nothing
            Dim Viewer As ScrollViewer = TryCast(Current, ScrollViewer)
            If Viewer IsNot Nothing Then Return Viewer
            Dim VisualCurrent = TryCast(Current, Visual)
            If VisualCurrent IsNot Nothing Then
                Current = VisualTreeHelper.GetParent(VisualCurrent)
            Else
                Dim ContentCurrent = TryCast(Current, ContentElement)
                If ContentCurrent IsNot Nothing Then
                    Current = ContentOperations.GetParent(ContentCurrent)
                    If Current Is Nothing Then
                        Dim FrameworkContent = TryCast(ContentCurrent, FrameworkContentElement)
                        If FrameworkContent IsNot Nothing Then Current = FrameworkContent.Parent
                    End If
                Else
                    Current = Nothing
                End If
            End If
        Loop
        Return Nothing
    End Function
    Private Sub MyScrollViewer_ScrollChanged(sender As Object, e As ScrollChangedEventArgs) Handles Me.ScrollChanged
        RealOffset = VerticalOffset
        If FrmMain IsNot Nothing AndAlso (e.VerticalChange OrElse e.ViewportHeightChange) Then FrmMain.BtnExtraBack.ShowRefresh()
    End Sub
    Private Sub MyScrollViewer_IsVisibleChanged(sender As Object, e As DependencyPropertyChangedEventArgs) Handles Me.IsVisibleChanged
        If FrmMain IsNot Nothing Then FrmMain.BtnExtraBack.ShowRefresh()
    End Sub

    Public ScrollBar As MyScrollBar
    Private Sub Load() Handles Me.Loaded
        ScrollBar = GetTemplateChild("PART_VerticalScrollBar")
    End Sub

    Private Sub MyScrollViewer_PreviewGotKeyboardFocus(sender As Object, e As KeyboardFocusChangedEventArgs) Handles Me.PreviewGotKeyboardFocus
        If e.NewFocus IsNot Nothing AndAlso TypeOf e.NewFocus Is MySlider Then e.Handled = True '#3854，阻止获得焦点时自动滚动
    End Sub
End Class
