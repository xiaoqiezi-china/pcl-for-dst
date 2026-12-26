''' <summary>
''' 游戏悬浮窗的生命周期入口。窗口单例由这里持有，开关只控制显示与隐藏。
''' 隐藏时保留窗口和用户拖到的位置；设置持久化由调用方负责，本模块不改配置。
''' </summary>
Friend Module DstGameOverlay

    Private _Window As WindowGameOverlay = Nothing

    ''' <summary>当前是否有一个正在显示的悬浮窗。</summary>
    Friend ReadOnly Property IsShown As Boolean
        Get
            Return _Window IsNot Nothing AndAlso _Window.IsVisible
        End Get
    End Property

    ''' <summary>按开关状态显示或隐藏悬浮窗；重复调用不会创建第二个窗口。</summary>
    Friend Sub SetEnabled(Enabled As Boolean)
        Dim App = System.Windows.Application.Current
        If App Is Nothing Then Return
        If Not App.Dispatcher.CheckAccess() Then
            App.Dispatcher.Invoke(Sub() SetEnabled(Enabled))
            Return
        End If
        Try
            If Enabled Then
                If _Window Is Nothing Then
                    _Window = New WindowGameOverlay
                    AddHandler _Window.Closed, AddressOf Window_Closed
                    _Window.Show()
                    Logger.Info("已显示游戏悬浮窗")
                ElseIf Not _Window.IsVisible Then
                    _Window.Show()
                    Logger.Info("已重新显示游戏悬浮窗")
                End If
            ElseIf _Window IsNot Nothing AndAlso _Window.IsVisible Then
                _Window.Hide()
                Logger.Info("已隐藏游戏悬浮窗")
            End If
        Catch ex As Exception
            Logger.Warn(ex, "切换游戏悬浮窗显示状态失败")
        End Try
    End Sub

    Private Sub Window_Closed(sender As Object, e As EventArgs)
        If _Window Is sender Then _Window = Nothing
    End Sub

    ''' <summary>关闭并释放悬浮窗；只用于启动器退出，不改变用户保存的开关状态。</summary>
    Friend Sub Shutdown()
        Dim Target = _Window
        _Window = Nothing
        If Target Is Nothing Then Return
        Try
            Target.Close()
        Catch ex As Exception
            Logger.Warn(ex, "关闭游戏悬浮窗失败")
        End Try
    End Sub

End Module
