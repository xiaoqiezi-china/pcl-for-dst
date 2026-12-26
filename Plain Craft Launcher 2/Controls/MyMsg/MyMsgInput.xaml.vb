Public Class MyMsgInput

    Private ReadOnly MyConverter As MyMsgBoxConverter
    Private ReadOnly Uuid As Integer = GetUuid()
    Private ReadOnly CustomValidator As Func(Of String, String)
    Private BusinessCheckArmed As Boolean = False
    Private Const CustomErrorAnimation As String = "MyMsgInput Business Error"

    Public Sub New(Converter As MyMsgBoxConverter)
        Try

            InitializeComponent()
            Btn1.Name = Btn1.Name & GetUuid()
            Btn2.Name = Btn2.Name & GetUuid()
            MyConverter = Converter
            LabTitle.Text = Converter.Title
            LabText.Text = Converter.Text
            PanText.Visibility = If(Converter.Text = "", Visibility.Collapsed, Visibility.Visible)
            TextArea.HintText = Converter.HintText
            TextArea.ValidateRules = Converter.ValidateRules
            CustomValidator = Converter.CustomInputValidator
            If CustomValidator IsNot Nothing Then
                '业务检查只在按下确定时启用，输入过程中仍使用 MyTextBox 原有的普通校验与颜色。
                TextArea.ShowValidateResult = False
                TextArea.ValidateRules.Add(New ValidateFunc(Function(Value)
                                                                   If BusinessCheckArmed Then Return CustomValidator(Value)
                                                                   Return ""
                                                               End Function))
            End If
            Btn1.Text = Converter.Button1
            If Converter.IsWarn Then
                Btn1.ColorType = MyButton.ColorState.Red
                LabTitle.SetResourceReference(TextBlock.ForegroundProperty, "ColorBrushRedLight")
            End If
            Btn2.Text = Converter.Button2
            Btn2.Visibility = If(Converter.Button2 = "", Visibility.Collapsed, Visibility.Visible)
            ShapeLine.StrokeThickness = GetWPFSize(1)

        Catch ex As Exception
            Logger.Error(ex, "输入弹窗初始化失败", LogBehavior.Toast)
        End Try
    End Sub

    Private IsLoad As Boolean = False
    Private Sub Load(sender As Object, e As EventArgs) Handles MyBase.Loaded
        Try

            'UI 初始化
            If Not IsLoad Then
                IsLoad = True
                TextArea.Text = MyConverter.Content '加载后填入默认值，使无效名称能显示校验提示
            End If
            If Btn2.IsVisible AndAlso Not Btn1.ColorType = MyButton.ColorState.Red Then Btn1.ColorType = MyButton.ColorState.Highlight
            TextArea.Focus()
            TextArea.SelectionStart = TextArea.Text.Length
            '动画
            Opacity = 0
            AniStart(AaColor(FrmMain.PanMsg, Grid.BackgroundProperty, If(MyConverter.IsWarn, New MyColor(140, 80, 0, 0), New MyColor(90, 0, 0, 0)) - FrmMain.PanMsg.Background, 200), "PanMsg Background")
            AniStart({
                AaOpacity(Me, 1, 120, 60),
                AaDouble(Sub(i) TransformPos.Y += i, -TransformPos.Y, 300, 60, New AniEaseOutBack(AniEasePower.Weak)),
                AaDouble(Sub(i) TransformRotate.Angle += i, -TransformRotate.Angle, 300, 60, New AniEaseOutFluent(AniEasePower.Weak))
            }, "MyMsgBox " & Uuid)
            '记录日志
            Logger.Info($"输入弹窗：{LabTitle.Text}")

        Catch ex As Exception
            Logger.Error(ex, "输入弹窗加载失败", LogBehavior.Toast)
        End Try
    End Sub
    Private Sub Close()
        AniStop(CustomErrorAnimation)
        '结束线程阻塞
        MyConverter.WaitFrame.Continue = False
        Interop.ComponentDispatcher.PopModal()
        '动画
        AniStart({
            AaCode(
            Sub()
                If Not WaitingMyMsgBox.Any() Then
                    AniStart(AaColor(FrmMain.PanMsg, Grid.BackgroundProperty, New MyColor(0, 0, 0, 0) - FrmMain.PanMsg.Background, 200, Ease:=New AniEaseOutFluent(AniEasePower.Weak)))
                End If
            End Sub, 30),
            AaOpacity(Me, -Opacity, 80, 20),
            AaDouble(Sub(i) TransformPos.Y += i, 20 - TransformPos.Y, 150, 0, New AniEaseOutFluent),
            AaDouble(Sub(i) TransformRotate.Angle += i, 6 - TransformRotate.Angle, 150, 0, New AniEaseInFluent(AniEasePower.Weak)),
            AaCode(Sub() CType(Parent, Grid).Children.Remove(Me), , True)
        }, "MyMsgBox " & Uuid)
    End Sub

    Public Sub Btn1_Click() Handles Btn1.Click
        If MyConverter.IsExited Then Return
        If CustomValidator IsNot Nothing Then
            '由 MyTextBox 自己完成失败态切换，边框才会走原有的颜色渐变动画；业务错误正文单独在下方播放入场效果。
            BusinessCheckArmed = True
            Try
                TextArea.Validate()
            Finally
                BusinessCheckArmed = False
            End Try
            If Not TextArea.IsValidated Then
                ShowCustomError(TextArea.ValidateResult)
                Return
            End If
        Else
            TextArea.Validate() '#5773
            If Not TextArea.IsValidated Then Return
        End If
        MyConverter.IsExited = True
        MyConverter.Result = TextArea.Text
        Close()
    End Sub
    Public Sub Btn2_Click() Handles Btn2.Click
        If MyConverter.IsExited Then Return
        MyConverter.IsExited = True
        MyConverter.Result = Nothing
        Close()
    End Sub

    Private Sub TextCaption_ValidateChanged(sender As Object, e As EventArgs) Handles TextArea.ValidateChanged
        If CustomValidator Is Nothing Then Btn1.IsEnabled = TextArea.IsValidated
    End Sub

    ''' <summary>输入变化才使业务校验的旧错误失效；边框和文案同时恢复，等待下一次确定重新检查。</summary>
    Private Sub TextArea_TextChanged(sender As Object, e As TextChangedEventArgs) Handles TextArea.TextChanged
        If CustomValidator IsNot Nothing Then DismissCustomError()
    End Sub

    ''' <summary>错误文案从透明逐步显现，按从左到右揭开，并在显现后短促水平颤动。边框红渐变由 MyTextBox 的失败态负责。</summary>
    Private Sub ShowCustomError(ErrorText As String)
        AniStop(CustomErrorAnimation)
        LabCustomError.Text = ErrorText
        LabCustomError.Visibility = Visibility.Visible
        LabCustomError.Opacity = 0
        LabCustomError.UpdateLayout()
        Dim Width As Double = Math.Max(1, LabCustomError.ActualWidth)
        Dim Height As Double = Math.Max(1, LabCustomError.ActualHeight)
        LabCustomError.RenderTransform = New TranslateTransform(0, 0)
        LabCustomError.Clip = New RectangleGeometry(New Rect(0, 0, 0, Height))
        Dim Reveal As Double = 0
        AniStart({
            AaOpacity(LabCustomError, 1, 300, 0, New AniEaseOutFluent(AniEasePower.Weak)),
            AaDouble(Sub(Delta As Object)
                         Reveal = Math.Min(1, Reveal + CDbl(Delta))
                         LabCustomError.Clip = New RectangleGeometry(New Rect(0, 0, Width * Reveal, Height))
                     End Sub, 1, 380, 0, New AniEaseOutFluent(AniEasePower.Weak)),
            AaTranslateX(LabCustomError, -6, 55, 390, New AniEaseInFluent(AniEasePower.Weak)),
            AaTranslateX(LabCustomError, 11, 55, 445, New AniEaseOutFluent(AniEasePower.Weak)),
            AaTranslateX(LabCustomError, -9, 55, 500, New AniEaseInFluent(AniEasePower.Weak)),
            AaTranslateX(LabCustomError, 7, 55, 555, New AniEaseOutFluent(AniEasePower.Weak)),
            AaTranslateX(LabCustomError, -3, 55, 610, New AniEaseInFluent(AniEasePower.Weak)),
            AaTranslateX(LabCustomError, 0, 55, 665, New AniEaseOutFluent(AniEasePower.Weak))
        }, CustomErrorAnimation)
    End Sub

    Private Sub DismissCustomError()
        If LabCustomError Is Nothing OrElse LabCustomError.Visibility <> Visibility.Visible Then Return
        AniStop(CustomErrorAnimation)
        LabCustomError.Visibility = Visibility.Collapsed
        LabCustomError.Opacity = 0
        LabCustomError.Clip = Nothing
        LabCustomError.RenderTransform = Nothing
    End Sub

    Private Sub Drag(sender As Object, e As MouseButtonEventArgs) Handles PanBorder.MouseLeftButtonDown, LabTitle.MouseLeftButtonDown
        On Error Resume Next
        If e.GetPosition(ShapeLine).Y <= 2 Then FrmMain.DragMove()
    End Sub

End Class
