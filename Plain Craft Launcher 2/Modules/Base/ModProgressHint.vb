''' <summary>
''' 左下角的常驻进度提示。给没有任务卡片、又要跑一阵子的流程（例如收藏夹安装的前置分析、后台删除）用。
''' 复用 PCL 自带的 <see cref="MyHint"/>，不另画控件。
''' </summary>
Public Module ModProgressHint

    ''' <summary>当前是否正在显示进度。</summary>
    Private Showing As Boolean
    ''' <summary>
    ''' 当前占用这个位置的调用方。
    ''' <para>
    ''' 只有一处进度提示，同一时刻可能有两件事都想用它（例如安装分析还没结束，
    ''' 用户又点了一次删除）。记下占用者，后来者接管显示，
    ''' 先来的收尾时也不会把别人的进度条一起关掉。
    ''' </para>
    ''' </summary>
    Private CurrentOwner As Object

    ''' <summary>
    ''' 显示或更新进度。Percent 为 0~1，传负数表示只显示文字、进度条走不确定动画。
    ''' 可在任意线程调用。
    ''' </summary>
    ''' <param name="ShowPercent">是否在文字后自动补上百分比。文字里已经写了分数时关掉它。</param>
    ''' <param name="Owner">占用者标识，用于判断收尾时该不该关掉其他人的进度。</param>
    Public Sub Show(Text As String, Optional Percent As Double = -1, Optional ShowPercent As Boolean = True,
                    Optional Owner As Object = Nothing)
        RunInUi(
        Sub()
            Try
                If FrmMain?.HintProgress Is Nothing Then Return
                CurrentOwner = Owner
                Dim Tip As String = If(Percent >= 0 AndAlso ShowPercent, $"{Text}  {Math.Round(Percent * 100)}%", Text)
                FrmMain.HintProgress.Text = Tip
                FrmMain.HintProgress.Progress = Percent
                FrmMain.HintProgress.HasProgress = True
                If Showing Then Return
                Showing = True
                FrmMain.HintProgress.Visibility = Visibility.Visible
                '提示条也在左下角，把它顶上去，免得和进度条叠在一起
                FrmMain.HintProgress.Measure(New Size(Double.PositiveInfinity, Double.PositiveInfinity))
                FrmMain.PanHint.Margin = New Thickness(0, 0, 0, 20 + FrmMain.HintProgress.DesiredSize.Height + 6)
            Catch ex As Exception
                Logger.Warn(ex, "显示进度提示失败")
            End Try
        End Sub)
    End Sub

    ''' <summary>隐藏进度提示。可在任意线程调用。</summary>
    ''' <param name="Owner">占用者标识。与当前占用者不同时不做任何事。</param>
    Public Sub Hide(Optional Owner As Object = Nothing)
        RunInUi(
        Sub()
            Try
                If FrmMain?.HintProgress Is Nothing Then Return
                If Not ReferenceEquals(CurrentOwner, Owner) Then Return
                CurrentOwner = Nothing
                Showing = False
                FrmMain.HintProgress.Visibility = Visibility.Collapsed
                FrmMain.HintProgress.HasProgress = False
                '收起时顺手停掉不确定动画，免得下次显示时条还没滑到位
                FrmMain.HintProgress.Progress = -1
                FrmMain.PanHint.Margin = New Thickness(0, 0, 0, 20)
            Catch ex As Exception
                Logger.Warn(ex, "隐藏进度提示失败")
            End Try
        End Sub)
    End Sub

End Module
