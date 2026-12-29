Imports System.Windows.Media

''' <summary>
''' 游戏悬浮窗设置子页：时长显示与个性化外观。改动写回 Settings，并通过 DstGameOverlay 的 OnChanged 立即作用到现有窗口。
''' </summary>
Public Class PageGameOverlaySetup

    Private Const SettingsEntranceName As String = "Overlay Settings Elements Enter"
    Private Const MetricsEntranceName As String = "Overlay Metrics Elements Enter"
    Private Const AppearanceEntranceName As String = "Overlay Appearance Elements Enter"

    Private Sub PageGameOverlaySetup_Loaded(sender As Object, e As RoutedEventArgs) Handles Me.Loaded
        SyncDurationSettings()
        SyncTimerSettings()
        SyncMetricSettings()
        SyncAppearanceSettings()
        AddHandler DstGameOverlay.DurationFormatChanged, AddressOf OverlayDurationFormatChanged
        PlaySettingsEntrance()
        PlayMetricsEntrance()
        PlayAppearanceEntrance()
    End Sub
    Private Sub PageGameOverlaySetup_Unloaded(sender As Object, e As RoutedEventArgs) Handles Me.Unloaded
        RemoveHandler DstGameOverlay.DurationFormatChanged, AddressOf OverlayDurationFormatChanged
    End Sub

#Region "时长显示"

    Private Sub SyncDurationSettings()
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
    End Sub

    ''' <summary>悬浮窗标签双击改了同一设置时，让仍打开的设置页下拉框立即同步。</summary>
    Private Sub OverlayDurationFormatChanged()
        If ComboOverlayDurationFormat Is Nothing Then Return
        Dim DurationFormat As Integer = DstGameOverlay.NormalizeDurationFormat(Settings.Get(Of Integer)("DstGameOverlayDurationFormat"))
        AniControlEnabled += 1
        Try
            ComboOverlayDurationFormat.SelectedIndex = DurationFormat
        Finally
            AniControlEnabled -= 1
        End Try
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
    End Sub

#End Region

#Region "纯计时器"

    Private Sub SyncTimerSettings()
        Dim ShowTimer As Boolean = Settings.Get(Of Boolean)("DstGameOverlayShowTimer")
        Dim TimerFormat As Integer = DstGameOverlay.NormalizeDurationFormat(Settings.Get(Of Integer)("DstGameOverlayTimerFormat"))
        AniControlEnabled += 1
        Try
            SwitchOverlayTimer.SetOn(ShowTimer, False)
            ComboOverlayTimerFormat.SelectedIndex = TimerFormat
        Finally
            AniControlEnabled -= 1
        End Try
    End Sub

    Private Sub SwitchOverlayTimer_Changed(sender As Object, user As Boolean) Handles SwitchOverlayTimer.Changed
        If Not user Then Return
        Settings.Set("DstGameOverlayShowTimer", SwitchOverlayTimer.IsOn)
        DstGameOverlay.RefreshDisplaySettings()
    End Sub

    Private Sub ComboOverlayTimerFormat_SelectionChanged(sender As Object, e As SelectionChangedEventArgs) Handles ComboOverlayTimerFormat.SelectionChanged
        If AniControlEnabled <> 0 OrElse Not IsLoaded Then Return
        Dim TimerFormat As Integer = ComboOverlayTimerFormat.SelectedIndex
        If TimerFormat < 0 OrElse TimerFormat > DstGameOverlay.GameOverlayDurationFormat.Milliseconds Then Return
        Settings.Set("DstGameOverlayTimerFormat", TimerFormat)
        DstGameOverlay.RefreshDisplaySettings()
    End Sub

#End Region

#Region "系统监控"

    Private Sub SyncMetricSettings()
        AniControlEnabled += 1
        Try
            SwitchOverlayCpu.SetOn(Settings.Get(Of Boolean)("DstGameOverlayShowCpu"), False)
            SwitchOverlayGpu.SetOn(Settings.Get(Of Boolean)("DstGameOverlayShowGpu"), False)
            SwitchOverlayMemory.SetOn(Settings.Get(Of Boolean)("DstGameOverlayShowMemory"), False)
            SwitchOverlayNetwork.SetOn(Settings.Get(Of Boolean)("DstGameOverlayShowNetwork"), False)
        Finally
            AniControlEnabled -= 1
        End Try
    End Sub

    Private Sub SwitchOverlayMetric_Changed(sender As Object, user As Boolean) Handles SwitchOverlayCpu.Changed, SwitchOverlayGpu.Changed, SwitchOverlayMemory.Changed, SwitchOverlayNetwork.Changed
        If Not user Then Return
        Select Case DirectCast(sender, MySwitch).Name
            Case "SwitchOverlayCpu" : Settings.Set("DstGameOverlayShowCpu", SwitchOverlayCpu.IsOn)
            Case "SwitchOverlayGpu" : Settings.Set("DstGameOverlayShowGpu", SwitchOverlayGpu.IsOn)
            Case "SwitchOverlayMemory" : Settings.Set("DstGameOverlayShowMemory", SwitchOverlayMemory.IsOn)
            Case "SwitchOverlayNetwork" : Settings.Set("DstGameOverlayShowNetwork", SwitchOverlayNetwork.IsOn)
        End Select
        DstGameOverlay.RefreshDisplaySettings()
    End Sub

#End Region

#Region "个性化外观"

    Private Shared Function ClampSetting(Key As String, Minimum As Integer, Maximum As Integer, Fallback As Integer) As Integer
        Dim Value As Integer
        Try
            Value = Settings.Get(Of Integer)(Key)
        Catch
            Value = Fallback
        End Try
        Return Math.Max(Minimum, Math.Min(Maximum, Value))
    End Function

    Private Sub SyncAppearanceSettings()
        AniControlEnabled += 1
        Try
            SwitchOverlayBackground.SetOn(Settings.Get(Of Boolean)("DstGameOverlayShowBackground"), False)
            SwitchOverlayTextRgb.SetOn(Settings.Get(Of Boolean)("DstGameOverlayTextRgbEnabled"), False)
            SwitchOverlayTextRgbGlow.SetOn(Settings.Get(Of Boolean)("DstGameOverlayTextRgbGlowEnabled"), False)
            SliderOverlayFontSize.Value = ClampSetting("DstGameOverlayFontSize", 8, 48, 18) - 8
            SliderOverlayOverallScale.Value = ClampSetting("DstGameOverlayOverallScale", 50, 200, 100) - 50
            SliderOverlayBackgroundScaleX.Value = ClampSetting("DstGameOverlayBackgroundScale", 15, 150, 65) - 15
            SliderOverlayBackgroundScaleY.Value = ClampSetting("DstGameOverlayBackgroundScaleY", 15, 150, 65) - 15
            EnsureFontFamilies()
            SelectSavedFont(Settings.Get(Of String)("DstGameOverlayFontFamily"))
        Finally
            AniControlEnabled -= 1
        End Try
        RefreshOverlayColorSwatches()
        DstGameOverlay.RefreshAppearanceSettings()
    End Sub

    ''' <summary>同步两个 WinAPI COLORREF 色块与十六进制提示。</summary>
    Private Sub RefreshOverlayColorSwatches()
        Dim TextColor = DstGameOverlayPalette.ColorFromColorRef(Settings.Get(Of Integer)("DstGameOverlayTextColor"))
        SwatchOverlayTextColor.Background = New SolidColorBrush(TextColor)
        SwatchOverlayTextColor.ToolTip = String.Format("#{0:X2}{1:X2}{2:X2}", TextColor.R, TextColor.G, TextColor.B)
        Dim BackgroundColor = DstGameOverlayPalette.ColorFromColorRef(Settings.Get(Of Integer)("DstGameOverlayBackgroundColor"))
        SwatchOverlayBackgroundColor.Background = New SolidColorBrush(BackgroundColor)
        SwatchOverlayBackgroundColor.ToolTip = String.Format("#{0:X2}{1:X2}{2:X2}", BackgroundColor.R, BackgroundColor.G, BackgroundColor.B)
    End Sub

    Private Sub BtnOverlayTextColor_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnOverlayTextColor.Click
        Dim Chosen As Integer = Settings.Get(Of Integer)("DstGameOverlayTextColor")
        If Not DstGameOverlayPalette.PickColor(Window.GetWindow(Me), Chosen) Then Return
        Settings.Set("DstGameOverlayTextColor", Chosen)
        RefreshOverlayColorSwatches()
    End Sub

    Private Sub BtnOverlayBackgroundColor_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnOverlayBackgroundColor.Click
        Dim Chosen As Integer = Settings.Get(Of Integer)("DstGameOverlayBackgroundColor")
        If Not DstGameOverlayPalette.PickColor(Window.GetWindow(Me), Chosen) Then Return
        Settings.Set("DstGameOverlayBackgroundColor", Chosen)
        RefreshOverlayColorSwatches()
    End Sub

    Private Sub EnsureFontFamilies()
        If ComboOverlayFontFamily.Items.Count > 0 Then Return
        For Each Family As FontFamily In Fonts.SystemFontFamilies.OrderBy(Function(f) f.Source, StringComparer.CurrentCultureIgnoreCase)
            ComboOverlayFontFamily.Items.Add(New MyComboBoxItem With {.Content = Family.Source, .Tag = Family.Source})
        Next
    End Sub
    Private Sub SelectSavedFont(FontName As String)
        If String.IsNullOrWhiteSpace(FontName) Then FontName = "Consolas"
        For i = 0 To ComboOverlayFontFamily.Items.Count - 1
            Dim Item = TryCast(ComboOverlayFontFamily.Items(i), MyComboBoxItem)
            If Item IsNot Nothing AndAlso String.Equals(TryCast(Item.Tag, String), FontName, StringComparison.OrdinalIgnoreCase) Then
                ComboOverlayFontFamily.SelectedIndex = i
                Return
            End If
        Next
        ComboOverlayFontFamily.SelectedIndex = 0
    End Sub

    Private Sub SwitchOverlayBackground_Changed(sender As Object, user As Boolean) Handles SwitchOverlayBackground.Changed
        If Not user Then Return
        Settings.Set("DstGameOverlayShowBackground", SwitchOverlayBackground.IsOn)
        RefreshOverlayColorSwatches()
    End Sub
    Private Sub SwitchOverlayTextRgb_Changed(sender As Object, user As Boolean) Handles SwitchOverlayTextRgb.Changed
        If Not user Then Return
        Settings.Set("DstGameOverlayTextRgbEnabled", SwitchOverlayTextRgb.IsOn)
    End Sub
    Private Sub SwitchOverlayTextRgbGlow_Changed(sender As Object, user As Boolean) Handles SwitchOverlayTextRgbGlow.Changed
        If Not user Then Return
        Settings.Set("DstGameOverlayTextRgbGlowEnabled", SwitchOverlayTextRgbGlow.IsOn)
    End Sub

    Private Sub ComboOverlayFontFamily_SelectionChanged(sender As Object, e As SelectionChangedEventArgs) Handles ComboOverlayFontFamily.SelectionChanged
        If AniControlEnabled <> 0 OrElse Not IsLoaded Then Return
        Dim Item = TryCast(ComboOverlayFontFamily.SelectedItem, MyComboBoxItem)
        Dim FontName As String = TryCast(Item?.Tag, String)
        If String.IsNullOrWhiteSpace(FontName) Then Return
        Settings.Set("DstGameOverlayFontFamily", FontName)
    End Sub

    Private Sub ResetOverlayNumber(Slider As MySlider, RawDefault As Integer, Key As String, ActualDefault As Integer)
        AniControlEnabled += 1
        Try
            Slider.Value = RawDefault
        Finally
            AniControlEnabled -= 1
        End Try
        Settings.Set(Key, ActualDefault)
    End Sub
    Private Sub BtnResetOverlayFontSize_Click(sender As Object, e As EventArgs) Handles BtnResetOverlayFontSize.Click
        ResetOverlayNumber(SliderOverlayFontSize, 10, "DstGameOverlayFontSize", 18)
    End Sub
    Private Sub BtnResetOverlayOverallScale_Click(sender As Object, e As EventArgs) Handles BtnResetOverlayOverallScale.Click
        ResetOverlayNumber(SliderOverlayOverallScale, 50, "DstGameOverlayOverallScale", 100)
    End Sub
    Private Sub BtnResetOverlayBackgroundScaleX_Click(sender As Object, e As EventArgs) Handles BtnResetOverlayBackgroundScaleX.Click
        ResetOverlayNumber(SliderOverlayBackgroundScaleX, 50, "DstGameOverlayBackgroundScale", 65)
    End Sub
    Private Sub BtnResetOverlayBackgroundScaleY_Click(sender As Object, e As EventArgs) Handles BtnResetOverlayBackgroundScaleY.Click
        ResetOverlayNumber(SliderOverlayBackgroundScaleY, 50, "DstGameOverlayBackgroundScaleY", 65)
    End Sub

    ''' <summary>字号、整体缩放与背景横纵缩放都用 PCL 原生滑块；背景两个方向分别映射到 15..150，默认/重置65%。</summary>
    Private Sub MappedSlider_Change(sender As Object, user As Boolean) Handles SliderOverlayFontSize.Change, SliderOverlayOverallScale.Change, SliderOverlayBackgroundScaleX.Change, SliderOverlayBackgroundScaleY.Change
        If AniControlEnabled <> 0 Then Return
        Select Case DirectCast(sender, MySlider).Name
            Case "SliderOverlayFontSize" : Settings.Set("DstGameOverlayFontSize", SliderOverlayFontSize.Value + 8)
            Case "SliderOverlayOverallScale" : Settings.Set("DstGameOverlayOverallScale", SliderOverlayOverallScale.Value + 50)
            Case "SliderOverlayBackgroundScaleX" : Settings.Set("DstGameOverlayBackgroundScale", SliderOverlayBackgroundScaleX.Value + 15)
            Case "SliderOverlayBackgroundScaleY" : Settings.Set("DstGameOverlayBackgroundScaleY", SliderOverlayBackgroundScaleY.Value + 15)
        End Select
    End Sub

#End Region

#Region "入场动画"

    Private Sub PlaySettingsEntrance()
        PlayStagger({LabOverlayShowDuration, SwitchOverlayDuration, LabOverlayDurationFormat, ComboOverlayDurationFormat,
                     LabOverlayShowTimer, SwitchOverlayTimer, LabOverlayTimerFormat, ComboOverlayTimerFormat, LabOverlayTimerTip}, SettingsEntranceName)
    End Sub
    Private Sub PlayMetricsEntrance()
        Dim Rows = PanOverlayMetrics.Children.OfType(Of FrameworkElement)().ToArray()
        PlayStagger(Rows, MetricsEntranceName)
    End Sub
    Private Sub PlayAppearanceEntrance()
        Dim Rows = PanOverlayAppearance.Children.OfType(Of FrameworkElement)().ToArray()
        PlayStagger(Rows, AppearanceEntranceName)
    End Sub
    ''' <summary>每一行（标签连同控件）依次淡入并回弹；原生控件仍保留自己的交互/下拉动画。</summary>
    Private Sub PlayStagger(Controls As FrameworkElement(), AniName As String)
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
        If Animations.Count > 0 Then AniStart(Animations, AniName, True)
    End Sub

#End Region

End Class
