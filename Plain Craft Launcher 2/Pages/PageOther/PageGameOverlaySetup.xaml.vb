''' <summary>
''' 游戏悬浮窗的设置子页。当前提供运行时长显示开关与显示方式，保存后立即应用到已存在的悬浮窗。
''' </summary>
Public Class PageGameOverlaySetup

    Private Const SettingsEntranceName As String = "Overlay Settings Elements Enter"

    Private Sub PageGameOverlaySetup_Loaded(sender As Object, e As RoutedEventArgs) Handles Me.Loaded
        Dim ShowDuration As Boolean = Settings.Get(Of Boolean)("DstGameOverlayShowDuration")
        Dim DurationFormat As Integer = DstGameOverlay.NormalizeDurationFormat(Settings.Get(Of Integer)("DstGameOverlayDurationFormat"))
        '程序回填不播放开关动画，也不把回填当作一次用户修改。
        AniControlEnabled += 1
        Try
            SwitchOverlayDuration.SetOn(ShowDuration, False)
            ComboOverlayDurationFormat.SelectedIndex = DurationFormat
        Finally
            AniControlEnabled -= 1
        End Try
        DstGameOverlay.RefreshDisplaySettings()
        PlaySettingsEntrance()
    End Sub

    Private Sub SwitchOverlayDuration_Changed(sender As Object, user As Boolean) Handles SwitchOverlayDuration.Changed
        If Not user Then Return
        Settings.Set("DstGameOverlayShowDuration", SwitchOverlayDuration.IsOn)
        DstGameOverlay.RefreshDisplaySettings()
    End Sub

    Private Sub ComboOverlayDurationFormat_SelectionChanged(sender As Object, e As SelectionChangedEventArgs) Handles ComboOverlayDurationFormat.SelectionChanged
        If AniControlEnabled <> 0 OrElse Not IsLoaded Then Return
        Dim DurationFormat As Integer = ComboOverlayDurationFormat.SelectedIndex
        If DurationFormat < 0 OrElse DurationFormat > DstGameOverlay.GameOverlayDurationFormat.Milliseconds Then Return
        Settings.Set("DstGameOverlayDurationFormat", DurationFormat)
        DstGameOverlay.RefreshDisplaySettings()
    End Sub

    ''' <summary>让新设置卡片里的两个标签、开关和下拉框按顺序淡入并回弹到原位。</summary>
    Private Sub PlaySettingsEntrance()
        Dim Controls As FrameworkElement() = {LabOverlayShowDuration, SwitchOverlayDuration, LabOverlayDurationFormat, ComboOverlayDurationFormat}
        Dim Animations As New List(Of AniData)
        Dim Delay As Integer = 40
        For Each Control In Controls
            Control.Opacity = 0
            Control.RenderTransform = New TranslateTransform(0, -10)
            Animations.Add(AaOpacity(Control, 1, 120, Delay, New AniEaseOutFluent(AniEasePower.Weak)))
            Animations.Add(AaTranslateY(Control, 4, 220, Delay, New AniEaseOutFluent))
            Animations.Add(AaTranslateY(Control, 6, 300, Delay, New AniEaseOutBack(AniEasePower.Weak)))
            Delay += 24
        Next
        AniStart(Animations, SettingsEntranceName, True)
    End Sub

End Class
