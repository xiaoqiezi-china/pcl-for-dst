Imports System.Windows.Media

''' <summary>
''' 游戏悬浮窗设置子页：时长显示与个性化外观。改动写回 Settings，并通过 DstGameOverlay 的 OnChanged 立即作用到现有窗口。
''' </summary>
Public Class PageGameOverlaySetup

    Private Const SettingsEntranceName As String = "Overlay Settings Elements Enter"
    Private Const AppearanceEntranceName As String = "Overlay Appearance Elements Enter"

    Private Sub PageGameOverlaySetup_Loaded(sender As Object, e As RoutedEventArgs) Handles Me.Loaded
        SyncDurationSettings()
        SyncAppearanceSettings()
        AddHandler DstGameOverlay.DurationFormatChanged, AddressOf OverlayDurationFormatChanged
        PlaySettingsEntrance()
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
            SwitchOverlayBackgroundBlur.SetOn(Settings.Get(Of Boolean)("DstGameOverlayBackgroundBlur"), False)
            SliderOverlayTextR.Value = ClampSetting("DstGameOverlayTextR", 0, 255, 52)
            SliderOverlayTextG.Value = ClampSetting("DstGameOverlayTextG", 0, 255, 61)
            SliderOverlayTextB.Value = ClampSetting("DstGameOverlayTextB", 0, 255, 74)
            SliderOverlayBackgroundR.Value = ClampSetting("DstGameOverlayBackgroundR", 0, 255, 255)
            SliderOverlayBackgroundG.Value = ClampSetting("DstGameOverlayBackgroundG", 0, 255, 255)
            SliderOverlayBackgroundB.Value = ClampSetting("DstGameOverlayBackgroundB", 0, 255, 255)
            SliderOverlayFontSize.Value = ClampSetting("DstGameOverlayFontSize", 8, 48, 18) - 8
            SliderOverlayOverallScale.Value = ClampSetting("DstGameOverlayOverallScale", 50, 200, 100) - 50
            SliderOverlayBackgroundScale.Value = ClampSetting("DstGameOverlayBackgroundScale", 50, 150, 100) - 50
            EnsureFontFamilies()
            SelectSavedFont(Settings.Get(Of String)("DstGameOverlayFontFamily"))
        Finally
            AniControlEnabled -= 1
        End Try
        UpdateRgbSlidersEnabled()
        DstGameOverlay.RefreshAppearanceSettings()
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

    Private Sub UpdateRgbSlidersEnabled()
        Dim Enabled As Boolean = SwitchOverlayTextRgb.IsOn
        SliderOverlayTextR.IsEnabled = Enabled
        SliderOverlayTextG.IsEnabled = Enabled
        SliderOverlayTextB.IsEnabled = Enabled
    End Sub

    Private Sub SwitchOverlayBackground_Changed(sender As Object, user As Boolean) Handles SwitchOverlayBackground.Changed
        If Not user Then Return
        Settings.Set("DstGameOverlayShowBackground", SwitchOverlayBackground.IsOn)
    End Sub
    Private Sub SwitchOverlayTextRgb_Changed(sender As Object, user As Boolean) Handles SwitchOverlayTextRgb.Changed
        If Not user Then Return
        UpdateRgbSlidersEnabled()
        Settings.Set("DstGameOverlayTextRgbEnabled", SwitchOverlayTextRgb.IsOn)
    End Sub
    Private Sub SwitchOverlayBackgroundBlur_Changed(sender As Object, user As Boolean) Handles SwitchOverlayBackgroundBlur.Changed
        If Not user Then Return
        Settings.Set("DstGameOverlayBackgroundBlur", SwitchOverlayBackgroundBlur.IsOn)
    End Sub

    ''' <summary>RGB 滑块直接保存 0..255 颜色通道，由 Settings.OnChanged 逐次刷新颜色。</summary>
    Private Sub RgbSlider_Change(sender As Object, user As Boolean) Handles SliderOverlayTextR.Change, SliderOverlayTextG.Change, SliderOverlayTextB.Change, SliderOverlayBackgroundR.Change, SliderOverlayBackgroundG.Change, SliderOverlayBackgroundB.Change
        If AniControlEnabled <> 0 Then Return
        Dim Slider = DirectCast(sender, MySlider)
        Select Case Slider.Name
            Case "SliderOverlayTextR" : Settings.Set("DstGameOverlayTextR", Slider.Value)
            Case "SliderOverlayTextG" : Settings.Set("DstGameOverlayTextG", Slider.Value)
            Case "SliderOverlayTextB" : Settings.Set("DstGameOverlayTextB", Slider.Value)
            Case "SliderOverlayBackgroundR" : Settings.Set("DstGameOverlayBackgroundR", Slider.Value)
            Case "SliderOverlayBackgroundG" : Settings.Set("DstGameOverlayBackgroundG", Slider.Value)
            Case "SliderOverlayBackgroundB" : Settings.Set("DstGameOverlayBackgroundB", Slider.Value)
        End Select
    End Sub

    Private Sub ComboOverlayFontFamily_SelectionChanged(sender As Object, e As SelectionChangedEventArgs) Handles ComboOverlayFontFamily.SelectionChanged
        If AniControlEnabled <> 0 OrElse Not IsLoaded Then Return
        Dim Item = TryCast(ComboOverlayFontFamily.SelectedItem, MyComboBoxItem)
        Dim FontName As String = TryCast(Item?.Tag, String)
        If String.IsNullOrWhiteSpace(FontName) Then Return
        Settings.Set("DstGameOverlayFontFamily", FontName)
    End Sub

    ''' <summary>字号与两个缩放用 PCL 原生滑块（从 0 起）；存储值分别为 8..48、50..200、50..150。</summary>
    Private Sub MappedSlider_Change(sender As Object, user As Boolean) Handles SliderOverlayFontSize.Change, SliderOverlayOverallScale.Change, SliderOverlayBackgroundScale.Change
        If AniControlEnabled <> 0 Then Return
        Select Case DirectCast(sender, MySlider).Name
            Case "SliderOverlayFontSize" : Settings.Set("DstGameOverlayFontSize", SliderOverlayFontSize.Value + 8)
            Case "SliderOverlayOverallScale" : Settings.Set("DstGameOverlayOverallScale", SliderOverlayOverallScale.Value + 50)
            Case "SliderOverlayBackgroundScale" : Settings.Set("DstGameOverlayBackgroundScale", SliderOverlayBackgroundScale.Value + 50)
        End Select
    End Sub

#End Region

#Region "入场动画"

    Private Sub PlaySettingsEntrance()
        PlayStagger({LabOverlayShowDuration, SwitchOverlayDuration, LabOverlayDurationFormat, ComboOverlayDurationFormat}, SettingsEntranceName)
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
