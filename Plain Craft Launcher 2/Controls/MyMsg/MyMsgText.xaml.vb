Public Class MyMsgText

    Private ReadOnly MyConverter As MyMsgBoxConverter
    Private ReadOnly Uuid As Integer = GetUuid()

    Public Sub New(Converter As MyMsgBoxConverter)
        Try

            InitializeComponent()
            Btn1.Name = Btn1.Name & GetUuid()
            Btn2.Name = Btn2.Name & GetUuid()
            Btn3.Name = Btn3.Name & GetUuid()
            BtnAi.Name = BtnAi.Name & GetUuid()
            MyConverter = Converter
            LabTitle.Text = Converter.Title
            If Converter.RichContent IsNot Nothing Then
                '富文本需要 Inlines，只读 TextBox 承载不了；此时改用同位置的 TextBlock。
                LabCaption.Visibility = Visibility.Collapsed
                LabCaptionRich.Inlines.Clear()
                Converter.RichContent(LabCaptionRich)
                LabCaptionRich.Visibility = Visibility.Visible
            Else
                LabCaptionRich.Visibility = Visibility.Collapsed
                LabCaption.Visibility = Visibility.Visible
                LabCaption.Text = Converter.Text
            End If
            '报错弹窗才给「询问 AI」，普通提示给了也没有可问的内容；
            '总开关关掉后不再显示，避免点了只弹一条提示。
            BtnAi.Visibility = If(Converter.AiEnabled AndAlso DstAi.IsEnabled, Visibility.Visible, Visibility.Collapsed)
            Btn1.Text = Converter.Button1
            If Converter.IsWarn Then
                Btn1.ColorType = MyButton.ColorState.Red
                LabTitle.SetResourceReference(TextBlock.ForegroundProperty, "ColorBrushRedLight")
            End If
            Btn2.Text = Converter.Button2
            Btn3.Text = Converter.Button3
            Btn2.Visibility = If(Converter.Button2 = "", Visibility.Collapsed, Visibility.Visible)
            Btn3.Visibility = If(Converter.Button3 = "", Visibility.Collapsed, Visibility.Visible)
            ShapeLine.StrokeThickness = GetWPFSize(1)

        Catch ex As Exception
            Logger.Error(ex, "普通弹窗初始化失败", LogBehavior.Toast)
        End Try
    End Sub

    Private Sub Load(sender As Object, e As EventArgs) Handles MyBase.Loaded
        Try

            'UI 初始化
            If Btn2.IsVisible AndAlso Not Btn1.ColorType = MyButton.ColorState.Red Then Btn1.ColorType = MyButton.ColorState.Highlight
            Btn1.Focus()
            '动画
            Opacity = 0
            AniStart(AaColor(FrmMain.PanMsg, Grid.BackgroundProperty, If(MyConverter.IsWarn, New MyColor(140, 80, 0, 0), New MyColor(90, 0, 0, 0)) - FrmMain.PanMsg.Background, 200), "PanMsg Background")
            AniStart({
                AaOpacity(Me, 1, 120, 60),
                AaDouble(Sub(i) TransformPos.Y += i, -TransformPos.Y, 300, 60, New AniEaseOutBack(AniEasePower.Weak)),
                AaDouble(Sub(i) TransformRotate.Angle += i, -TransformRotate.Angle, 300, 60, New AniEaseOutFluent(AniEasePower.Weak))
            }, "MyMsgBox " & Uuid)
            '记录日志
            Logger.Info($"普通弹窗：{LabTitle.Text}{vbCrLf}{If(MyConverter.RichContent IsNot Nothing, MyConverter.Text, LabCaption.Text)}")

        Catch ex As Exception
            Logger.Error(ex, "普通弹窗加载失败", LogBehavior.Toast)
        End Try
    End Sub
    Private Sub Close()
        '结束线程阻塞
        If MyConverter.ForceWait OrElse Not MyConverter.Button2 = "" Then MyConverter.WaitFrame.Continue = False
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

    ''' <summary>
    ''' 把这条报错交给 AI 分析，弹窗本身不关：
    ''' 用户可能想先看一眼 AI 怎么说，再决定要不要继续操作。
    ''' </summary>
    Public Sub BtnAi_Click() Handles BtnAi.Click
        If MyConverter.IsExited Then Return
        '弹窗系统一次只显示一个，这里再弹提示会排在当前报错之后才出现，看起来就是点了没反应。
        '所以没装客户端时直接改按钮说明并跳到百宝箱，由用户自己装好再回来。
        If Not DstDeepseekCe.IsInstalled Then
            BtnAi.IsEnabled = False
            BtnAi.Text = "未安装 DeepseekCE"
            DstAi.GotoSettingPage()
            Return
        End If
        BtnAi.IsEnabled = False
        Try
            MyConverter.AiAction()
        Finally
            BtnAi.IsEnabled = True
        End Try
    End Sub

    Public Sub Btn1_Click() Handles Btn1.Click
        If MyConverter.IsExited Then Return
        If MyConverter.Button1Action IsNot Nothing Then
            MyConverter.Button1Action()
        Else
            MyConverter.IsExited = True
            MyConverter.Result = 1
            Close()
        End If
    End Sub
    Public Sub Btn2_Click() Handles Btn2.Click
        If MyConverter.IsExited Then Return
        If MyConverter.Button2Action IsNot Nothing Then
            MyConverter.Button2Action()
        Else
            MyConverter.IsExited = True
            MyConverter.Result = 2
            Close()
        End If
    End Sub
    Public Sub Btn3_Click() Handles Btn3.Click
        If MyConverter.IsExited Then Return
        If MyConverter.Button3Action IsNot Nothing Then
            MyConverter.Button3Action()
        Else
            MyConverter.IsExited = True
            MyConverter.Result = 3
            Close()
        End If
    End Sub

    Private Sub Drag(sender As Object, e As MouseButtonEventArgs) Handles PanBorder.MouseLeftButtonDown, LabTitle.MouseLeftButtonDown
        On Error Resume Next
        If e.GetPosition(ShapeLine).Y <= 2 Then FrmMain.DragMove()
    End Sub

    ''' <summary>
    ''' 回车等同于点第一个按钮；焦点停在「询问 AI」上时回车依然归它，免得顺手确认掉报错。
    ''' Esc 等同于点“取消/关闭”这类副选键，没有取消类按钮时不响应。
    ''' </summary>
    Private Sub MsgKeyDown(sender As Object, e As KeyEventArgs) Handles Me.PreviewKeyDown
        If e.Key = Key.Enter Then
            e.Handled = True
            If Keyboard.FocusedElement Is BtnAi AndAlso BtnAi.IsEnabled Then BtnAi_Click() Else Btn1_Click()
            Return
        End If
        If e.Key <> Key.Escape Then Return
        Dim CancelWords As String() = {"取消", "关闭", "否", "算了", "返回"}
        If Btn2.Visibility = Visibility.Visible AndAlso Btn2.IsEnabled AndAlso CancelWords.Any(Function(W) Btn2.Text.Contains(W)) Then
            e.Handled = True
            Btn2_Click()
        ElseIf Btn3.Visibility = Visibility.Visible AndAlso Btn3.IsEnabled AndAlso CancelWords.Any(Function(W) Btn3.Text.Contains(W)) Then
            e.Handled = True
            Btn3_Click()
        End If
    End Sub

End Class
