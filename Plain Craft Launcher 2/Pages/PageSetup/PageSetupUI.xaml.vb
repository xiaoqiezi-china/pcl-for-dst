Public Class PageSetupUI

    Private Sub PageSetupUI_Loaded(sender As Object, e As RoutedEventArgs) Handles Me.Loaded
        '重复加载部分
        PanBack.ScrollToHome()
        ThemeCheckAll(True)
        CheckDarkMode.Checked = Settings.Get(Of Boolean)("DstDarkMode")
        '滑稽彩（12）是随机配色，由主时钟持续刷新，这里只给一个贴切的显示名
        If ThemeDontClick = 2 Then ApplySpecialThemeText("真·滑稽彩")

        AniControlEnabled += 1
        Refresh() '#4826
        RefreshAppearanceDependentControls()
        CheckOfflineMode.Checked = DstBot.IsOffline
        CheckOfflineShowServers.Checked = Settings.Get(Of Boolean)("DstOfflineShowServers")
        RefreshOfflineServerToggle()
        AniControlEnabled -= 1
        PopupModeReady = True

        '非重复加载部分
        Static Reloaded As Boolean = False
        If Reloaded Then Return
        Reloaded = True

        SliderLoad()

    End Sub
    Public Sub Refresh()
        Try
            SettingService.RefreshSettings(Me)
            BackgroundRefresh(False, False)

            '标题栏
            CheckLogoLeft.Visibility = If(RadioLogoType0.Checked, Visibility.Visible, Visibility.Collapsed)
            PanLogoText.Visibility = If(RadioLogoType2.Checked, Visibility.Visible, Visibility.Collapsed)
            PanLogoChange.Visibility = If(RadioLogoType3.Checked, Visibility.Visible, Visibility.Collapsed)

            '主页
            OnMainPageTypeChanged()
            UpdateSkinType()
            RefreshPopupModeCombo()
        Catch ex As NullReferenceException
            Logger.Error(ex, "个性化设置项存在异常，已被自动重置", LogBehavior.Alert)
            Reset()
        Catch ex As Exception
            Logger.Error(ex, "重载个性化设置时出错")
        End Try
    End Sub
    '弹窗模式的下拉框在 Loaded 里初始化前会触发一次 SelectionChanged，
    '那时还没读到设置值，不能拿它去覆盖设置
    Private PopupModeReady As Boolean = False

    ''' <summary>把下拉框拨到设置里的当前值。</summary>
    Private Sub RefreshPopupModeCombo()
        If ComboPopupMode Is Nothing Then Return
        Dim Index As Integer = DstPopup.CurrentMode
        If ComboPopupMode.SelectedIndex = Index Then Return
        AniControlEnabled += 1
        Try
            ComboPopupMode.SelectedIndex = Index
        Finally
            AniControlEnabled -= 1
        End Try
    End Sub

    ''' <summary>
    ''' 弹窗模式切换。选「无弹窗」要先让用户确认，
    ''' 因为这一档连报错弹窗都会被屏蔽，出问题时界面上不会有任何提示；
    ''' 确认与输入类弹窗不受影响，不会替用户做决定。
    ''' </summary>
    Private Sub ComboPopupMode_SelectionChanged(sender As Object, e As SelectionChangedEventArgs) Handles ComboPopupMode.SelectionChanged
        If AniControlEnabled <> 0 Then Return
        If Not PopupModeReady Then Return
        Dim Index As Integer = ComboPopupMode.SelectedIndex
        If Index < DstPopup.ModeNone OrElse Index > DstPopup.ModeAll Then Return
        If Index = DstPopup.ModeNone Then
            If MyMsgBox("开启后报错弹窗等通知类弹窗都会被屏蔽", "无弹窗", "确定", "取消", IsWarn:=True) <> 1 Then
                '取消就退回原来的选项，不改设置
                If e.RemovedItems.Count > 0 Then
                    AniControlEnabled += 1
                    Try
                        ComboPopupMode.SelectedItem = e.RemovedItems(0)
                    Finally
                        AniControlEnabled -= 1
                    End Try
                End If
                Return
            End If
        End If
        Settings.Set("DstPopupMode", Index)
        Logger.Info($"弹窗模式已切换为：{ComboPopupMode.SelectedItem?.ToString}")
    End Sub

    ''' <summary>把当前可用的主题选项统一显示成指定文字（仅用于滑稽彩这类动态主题）。</summary>
    Private Sub ApplySpecialThemeText(NewText As String)
        If NewText = "" OrElse PanLauncherTheme Is Nothing Then Return
        For Each Control In PanLauncherTheme.Children
            Dim Radio = TryCast(Control, MyRadioBox)
            If Radio IsNot Nothing AndAlso Radio.IsEnabled Then Radio.Text = NewText
        Next
    End Sub

    ''' <summary>
    ''' 外观切换：整套配色与窗口骨架立即刷新，无需重启。
    ''' </summary>
    Private Sub RadioAppearance_Changed(sender As Object, e As RouteEventArgs) Handles RadioAppearance0.Changed, RadioAppearance1.Changed
        Dim Radio = TryCast(sender, MyRadioBox)
        Logger.Info($"[外观点击] sender={If(Radio Is Nothing, "null", Radio.Name)} checked={If(Radio Is Nothing, "?", Radio.Checked.ToString())} ani={AniControlEnabled}")
        If Radio Is Nothing OrElse Not Radio.Checked Then Return
        SetAppearance(If(RadioAppearance1.Checked, AppearanceStyle.Indra, AppearanceStyle.Pcl))
        RefreshAppearanceDependentControls()
    End Sub

    ''' <summary>
    ''' Indra 下强调色已经跟随主题，所以主题选项两种外观下都保持可用；
    ''' 深浅开关仍然只对 PCL 外观有意义——Indra 是一整套写死的深色，
    ''' 放开它只会让用户以为改了没反应，所以继续置灰。
    ''' </summary>
    Private Sub RefreshAppearanceDependentControls()
        If PanLauncherTheme IsNot Nothing Then PanLauncherTheme.IsEnabled = True
        If CheckDarkMode IsNot Nothing Then CheckDarkMode.IsEnabled = (Appearance = AppearanceStyle.Pcl)
    End Sub

    ''' <summary>
    ''' 深浅色切换：只是换一整套配色，就地刷新即可。
    ''' <para>
    ''' 颜色资源都是就地改 Color（见 ModTheme.SetColorBrush），所有引用会同时生效，
    ''' 不需要重建界面。只有切换外观（窗口骨架都变了）才需要重启。
    ''' </para>
    ''' </summary>
    Private Sub CheckDarkMode_Change(sender As Object, user As Boolean) Handles CheckDarkMode.Change
        If AniControlEnabled > 0 OrElse Not user Then Return
        Settings.Set("DstDarkMode", CheckDarkMode.Checked)
        ConfigUtils.SaveAll()
        ThemeRefresh(Force:=True)
    End Sub

    Public Sub Reset()
        Try
            SettingService.ResetSettings(Me)
            '弹窗模式没挂 SettingService.Key（它要先确认再存），得自己重置
            Settings.Reset("DstPopupMode")
            Logger.Info("已初始化个性化设置！")
            Hint("已初始化个性化设置", HintType.Green, False)
        Catch ex As Exception
            Logger.Error(ex, "初始化个性化设置失败", LogBehavior.Alert)
        End Try
        Refresh()
    End Sub

    '背景图片
    Private Sub BtnUIBgOpen_Click(sender As Object, e As EventArgs) Handles BtnBackgroundOpen.Click
        OpenExplorer(Paths.Base & "PCL\Pictures\")
    End Sub
    Private Sub BtnBackgroundRefresh_Click(sender As Object, e As EventArgs) Handles BtnBackgroundRefresh.Click
        BackgroundRefresh(True, True)
    End Sub
    Public Sub BackgroundRefreshUI(Show As Boolean, Count As Integer)
        If IsNothing(PanBackgroundOpacity) Then Return
        If Show Then
            PanBackgroundOpacity.Visibility = Visibility.Visible
            PanBackgroundBlur.Visibility = Visibility.Visible
            PanBackgroundSuit.Visibility = Visibility.Visible
            BtnBackgroundClear.Visibility = Visibility.Visible
            CardBackground.Title = "背景图片（" & Count & " 张）"
        Else
            PanBackgroundOpacity.Visibility = Visibility.Collapsed
            PanBackgroundBlur.Visibility = Visibility.Collapsed
            PanBackgroundSuit.Visibility = Visibility.Collapsed
            BtnBackgroundClear.Visibility = Visibility.Collapsed
            CardBackground.Title = "背景图片"
        End If
        CardBackground.TriggerForceResize()
    End Sub
    Private Sub BtnBackgroundClear_Click(sender As Object, e As EventArgs) Handles BtnBackgroundClear.Click
        If MyMsgBox("即将删除背景图片文件夹中的所有文件。" & vbCrLf & "此操作不可撤销，是否确定？", "警告",, "取消", IsWarn:=True) = 1 Then
            '图片可能很多、单张也很大，删除放到后台做
            DstDelete.DeleteAsync(Paths.Base & "PCL\Pictures", Caption:="背景图片",
                OnDone:=Sub(Ok As Boolean)
                            BackgroundRefresh(False, True)
                            Hint(If(Ok, "背景图片已清空！", "清空背景图片失败，详情见日志"),
                                 If(Ok, HintType.Green, HintType.Red))
                        End Sub)
        End If
    End Sub
    ''' <summary>
    ''' 刷新背景图片及设置页 UI。
    ''' </summary>
    ''' <param name="IsHint">是否显示刷新提示。</param>
    ''' <param name="Refresh">是否刷新图片显示。</param>
    Public Shared Sub BackgroundRefresh(IsHint As Boolean, Refresh As Boolean)
        Try

            '获取可用的图片文件
            DirectoryUtils.Create(Paths.Base & "PCL\Pictures\")
            Dim Pic As New List(Of String)
            For Each File In DirectoryUtils.EnumerateFiles(Paths.Base & "PCL\Pictures\", True)
                Dim Extension As String = PathUtils.GetExtension(File)
                If Extension <> "ini" AndAlso Extension <> "db" Then Pic.Add(File) '文件夹可能会被加入 .ini 和 thumbs.db
            Next
            '加载
            If Not Pic.Any() Then
                If Refresh Then
                    If FrmMain.ImgBack.Visibility = Visibility.Collapsed Then
                        If IsHint Then Hint("未检测到可用背景图片！", HintType.Red)
                    Else
                        FrmMain.ImgBack.Visibility = Visibility.Collapsed
                        If IsHint Then Hint("背景图片已清除！", HintType.Green)
                    End If
                End If
                If Not IsNothing(FrmSetupUI) Then FrmSetupUI.BackgroundRefreshUI(False, 0)
            Else
                If Refresh Then
                    Dim Address As String = RandomOne(Pic)
                    Try
                        Logger.Info($"加载背景图片：{Address}")
                        FrmMain.ImgBack.Background = New MyBitmap(Address)
                        FrmMain.ImgBack.Visibility = Visibility.Visible
                        FrmMain.UpdateBackgroundAndTitleBar()
                        If IsHint Then Hint("背景图片已刷新：" & PathUtils.GetLastPart(Address), HintType.Green, False)
                    Catch ex As Exception
                        If ex.Message.Contains("参数无效") Then
                            Logger.Error($"刷新背景图片失败，该图片文件可能并非标准格式。{vbCrLf}你可以尝试使用画图打开该文件并重新保存，这会让图片变为标准格式。{vbCrLf}文件：{Address}", LogBehavior.Alert)
                        Else
                            Logger.Error(ex, $"刷新背景图片失败（{Address}）", LogBehavior.Alert)
                        End If
                    End Try
                End If
                If Not IsNothing(FrmSetupUI) Then FrmSetupUI.BackgroundRefreshUI(True, Pic.Count)
            End If

        Catch ex As Exception
            Logger.Error(ex, "刷新背景图片时出现未知错误")
        End Try
    End Sub

    '顶部栏
    Private Sub BtnLogoChange_Click(sender As Object, e As EventArgs) Handles BtnLogoChange.Click
        Dim FileName As String = Dialogs.SelectFile("选择图片", False, filter:={({"png", "jpg", "jpeg", "gif", "webp"}, "常用图片文件")}).FirstOrDefault()
        If String.IsNullOrEmpty(FileName) Then Return
        Dim TargetPath As String = Paths.Base & "PCL\Logo.png"
        Try
            '复制文件
            FileUtils.Copy(FileName, TargetPath)
            '设置当前显示
            FrmMain.ImageTitleLogo.Source = Nothing '防止因为 Source 属性前后的值相同而不更新 (#5628)
            FrmMain.ImageTitleLogo.Source = TargetPath
        Catch ex As Exception
            If ex.Message.Contains("参数无效") Then
                Logger.Error($"改变标题栏图片失败，该图片文件可能并非标准格式。{vbCrLf}你可以尝试使用画图打开该文件并重新保存，这会让图片变为标准格式。{vbCrLf}文件：{TargetPath}", LogBehavior.Alert)
            Else
                Logger.Error(ex, "设置标题栏图片失败", LogBehavior.Alert)
            End If
            FrmMain.ImageTitleLogo.Source = Nothing
        End Try
    End Sub
    Private Sub RadioLogoType3_Check(sender As Object, e As RouteEventArgs) Handles RadioLogoType3.PreviewCheck
        If Not (AniControlEnabled = 0 AndAlso e.RaiseByMouse) Then Return
Refresh:
        '已有图片则不再选择
        Dim TargetPath As String = Paths.Base & "PCL\Logo.png"
        If FileUtils.Exists(TargetPath) Then
            Try
                FrmMain.ImageTitleLogo.Source = Nothing '防止因为 Source 属性前后的值相同而不更新 (#5628)
                FrmMain.ImageTitleLogo.Source = TargetPath
            Catch ex As Exception
                If ex.Message.Contains("参数无效") Then
                    Logger.Error($"改变标题栏图片失败，该图片文件可能并非标准格式。{vbCrLf}你可以尝试使用画图打开该文件并重新保存，这会让图片变为标准格式。{vbCrLf}文件：{TargetPath}", LogBehavior.Alert)
                Else
                    Logger.Error(ex, "调整标题栏图片失败", LogBehavior.Alert)
                End If
                FrmMain.ImageTitleLogo.Source = Nothing
                e.Handled = True
                Try
                    FileUtils.Delete(TargetPath)
                Catch exx As Exception
                    Logger.Error(exx, "清理错误的标题栏图片失败", LogBehavior.Alert)
                End Try
            End Try
            Return
        End If
        '没有图片则要求选择
        Dim FileName As String = Dialogs.SelectFile("选择图片", False, filter:={({"png", "jpeg", "jpg", "gif", "webp"}, "常用图片文件")}).FirstOrDefault()
        If String.IsNullOrEmpty(FileName) Then
            FrmMain.ImageTitleLogo.Source = Nothing
            e.Handled = True
        Else
            Try
                FileUtils.Copy(FileName, TargetPath)
                GoTo Refresh
            Catch ex As Exception
                Logger.Error(ex, "复制标题栏图片失败", LogBehavior.Alert)
            End Try
        End If
    End Sub
    Private Sub BtnLogoDelete_Click(sender As Object, e As EventArgs) Handles BtnLogoDelete.Click
        Try
            FileUtils.Delete(Paths.Base & "PCL\Logo.png")
            RadioLogoType1.SetChecked(True, True)
            Hint("标题栏图片已清空！", HintType.Green)
        Catch ex As Exception
            Logger.Error(ex, "清空标题栏图片失败", LogBehavior.Alert)
        End Try
    End Sub

    '主页
    Private Sub BtnCustomFile_Click(sender As Object, e As EventArgs) Handles BtnCustomFile.Click
        Try
            If FileUtils.Exists(Paths.Base & "PCL\Custom.xaml") Then
                If MyMsgBox("当前已存在布局文件，继续生成教学文件将会覆盖现有布局文件！", "覆盖确认", "继续", "取消", IsWarn:=True) = 2 Then Return
            End If
            ExtractResources(Paths.Base & "PCL\Custom.xaml", "Custom")
            Hint("教学文件已生成！", HintType.Green)
            OpenExplorer(Paths.Base & "PCL\Custom.xaml")
        Catch ex As Exception
            Logger.Error(ex, "生成教学文件失败")
        End Try
    End Sub
    Private Sub BtnCustomRefresh_Click() Handles BtnCustomRefresh.Click
        FrmLaunchRight.ForceRefresh()
        Hint("已刷新主页！", HintType.Green)
    End Sub
    Private Sub BtnCustomTutorial_Click(sender As Object, e As EventArgs) Handles BtnCustomTutorial.Click
        MyMsgBox("1. 点击 生成教学文件 按钮，这会在 PCL 文件夹下生成 Custom.xaml 布局文件。" & vbCrLf &
                 "2. 使用记事本等工具打开这个文件并进行修改，修改完记得保存。" & vbCrLf &
                 "3. 点击 刷新主页 按钮，查看主页现在长啥样了。" & vbCrLf &
                 vbCrLf &
                 "你可以在生成教学文件后直接刷新主页，对照着进行修改，更有助于理解。" & vbCrLf &
                 "直接将主页文件拖进 DPCL 窗口也可以快捷加载。", "主页自定义教程")
    End Sub
    Public Shared Sub OnMainPageTypeChanged()
        If FrmSetupUI Is Nothing Then Return
        Select Case CInt(Settings.Get(Of Integer)("UiCustomType"))
            Case 0 '无
                FrmSetupUI.PanCustomPreset.Visibility = Visibility.Collapsed
                FrmSetupUI.PanCustomLocal.Visibility = Visibility.Collapsed
                FrmSetupUI.PanCustomNet.Visibility = Visibility.Collapsed
                FrmSetupUI.HintCustom.Visibility = Visibility.Collapsed
                FrmSetupUI.HintCustomWarn.Visibility = Visibility.Collapsed
            Case 1 '本地
                FrmSetupUI.PanCustomPreset.Visibility = Visibility.Collapsed
                FrmSetupUI.PanCustomLocal.Visibility = Visibility.Visible
                FrmSetupUI.PanCustomNet.Visibility = Visibility.Collapsed
                FrmSetupUI.HintCustom.Visibility = Visibility.Visible
                FrmSetupUI.HintCustomWarn.Visibility = If(Settings.Get(Of Boolean)("HintCustomWarn"), Visibility.Collapsed, Visibility.Visible)
                FrmSetupUI.HintCustom.Text = $"从 PCL 文件夹下的 Custom.xaml 读取主页内容。{vbCrLf}你可以手动编辑该文件，向主页添加文本、图片、常用网站、快捷启动等功能。"
                CustomEventService.SetEventType(FrmSetupUI.HintCustom, CustomEvent.EventType.None)
            Case 2 '联网
                FrmSetupUI.PanCustomPreset.Visibility = Visibility.Collapsed
                FrmSetupUI.PanCustomLocal.Visibility = Visibility.Collapsed
                FrmSetupUI.PanCustomNet.Visibility = Visibility.Visible
                FrmSetupUI.HintCustom.Visibility = Visibility.Visible
                FrmSetupUI.HintCustomWarn.Visibility = If(Settings.Get(Of Boolean)("HintCustomWarn"), Visibility.Collapsed, Visibility.Visible)
                FrmSetupUI.HintCustom.Text = $"从指定网址联网获取主页内容。服主也可以用于动态更新服务器公告。{vbCrLf}如果你制作了稳定运行的联网主页，可以点击这条提示投稿，若合格即可加入预设！"
                CustomEventService.SetEventType(FrmSetupUI.HintCustom, CustomEvent.EventType.打开网页)
                CustomEventService.SetEventData(FrmSetupUI.HintCustom, "https://github.com/Meloong-Git/PCL/discussions/2528")
            Case 3 '预设
                FrmSetupUI.PanCustomPreset.Visibility = Visibility.Visible
                FrmSetupUI.PanCustomLocal.Visibility = Visibility.Collapsed
                FrmSetupUI.PanCustomNet.Visibility = Visibility.Collapsed
                FrmSetupUI.HintCustom.Visibility = Visibility.Collapsed
                FrmSetupUI.HintCustomWarn.Visibility = Visibility.Collapsed
        End Select
        FrmSetupUI.CardCustom.TriggerForceResize()
    End Sub
    Private Sub BtnCustomFolder_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnCustomFolder.Click
        Dim CustomPath As String = Paths.Base & "PCL\Custom.xaml"
        If FileUtils.Exists(CustomPath) Then
            OpenExplorer(CustomPath)
        Else
            OpenExplorer(Paths.Base & "PCL\")
        End If
    End Sub

    '主题
    '解锁/赞助入口整块移除，主题一律直接可选

    '主题自定义
    Private Sub RadioLauncherTheme14_Change(sender As Object, e As RouteEventArgs) Handles RadioLauncherTheme14.Changed
        If RadioLauncherTheme14.Checked Then
            If LabLauncherHue.Visibility = Visibility.Visible Then Return
            LabLauncherHue.Visibility = Visibility.Visible
            SliderLauncherHue.Visibility = Visibility.Visible
            LabLauncherSat.Visibility = Visibility.Visible
            SliderLauncherSat.Visibility = Visibility.Visible
            LabLauncherDelta.Visibility = Visibility.Visible
            SliderLauncherDelta.Visibility = Visibility.Visible
            LabLauncherLight.Visibility = Visibility.Visible
            SliderLauncherLight.Visibility = Visibility.Visible
            If PanCustomColors IsNot Nothing Then PanCustomColors.Visibility = Visibility.Collapsed
        Else
            If LabLauncherHue.Visibility = Visibility.Collapsed Then Return
            LabLauncherHue.Visibility = Visibility.Collapsed
            SliderLauncherHue.Visibility = Visibility.Collapsed
            LabLauncherSat.Visibility = Visibility.Collapsed
            SliderLauncherSat.Visibility = Visibility.Collapsed
            LabLauncherDelta.Visibility = Visibility.Collapsed
            SliderLauncherDelta.Visibility = Visibility.Collapsed
            LabLauncherLight.Visibility = Visibility.Collapsed
            SliderLauncherLight.Visibility = Visibility.Collapsed
            If PanCustomColors IsNot Nothing Then PanCustomColors.Visibility = Visibility.Collapsed
        End If
        CardLauncher.TriggerForceResize()
    End Sub
    '定制主题：只有它在选中时显示 9 个主题色色块
    Private Sub RadioLauncherTheme16_Change(sender As Object, e As RouteEventArgs) Handles RadioLauncherTheme16.Changed
        If RadioLauncherTheme16.Checked Then
            If PanCustomColors IsNot Nothing Then PanCustomColors.Visibility = Visibility.Visible
            '定制主题不看色相滑块，那三个滑块对它没有意义
            LabLauncherHue.Visibility = Visibility.Collapsed
            SliderLauncherHue.Visibility = Visibility.Collapsed
            LabLauncherSat.Visibility = Visibility.Collapsed
            SliderLauncherSat.Visibility = Visibility.Collapsed
            LabLauncherDelta.Visibility = Visibility.Collapsed
            SliderLauncherDelta.Visibility = Visibility.Collapsed
            LabLauncherLight.Visibility = Visibility.Collapsed
            SliderLauncherLight.Visibility = Visibility.Collapsed
            RefreshCustomColorBoxes()
            CardLauncher.TriggerForceResize()
        ElseIf PanCustomColors IsNot Nothing Then
            PanCustomColors.Visibility = Visibility.Collapsed
            CardLauncher.TriggerForceResize()
        End If
    End Sub

    Private Sub HSL_Change() Handles SliderLauncherHue.Change, SliderLauncherLight.Change, SliderLauncherSat.Change, SliderLauncherDelta.Change
        If AniControlEnabled <> 0 OrElse SliderLauncherSat Is Nothing OrElse Not SliderLauncherSat.IsLoaded Then Return
        ThemeRefresh()
    End Sub

    '个性化包
    Private Sub BtnPersonalExport_Click(sender As Object, e As EventArgs) Handles BtnPersonalExport.Click
        Try
            Dim DefaultName As String = "个性化包_" & Date.Now.ToString("yyyyMMdd_HHmm") & ModPersonalPack.PackExtension
            Dim Target As String = Dialogs.SaveFile("导出个性化包", DefaultName,
                                                    filter:={ (ModPersonalPack.PackExtension.TrimStart("."c), "个性化包") })
            If String.IsNullOrWhiteSpace(Target) Then Return
            If Not Target.EndsWith(ModPersonalPack.PackExtension, StringComparison.OrdinalIgnoreCase) Then
                Target &= ModPersonalPack.PackExtension
            End If
            Hint("正在打包……", HintType.Blue, False)
            RunInThread(
            Sub()
                Dim R = ModPersonalPack.Export(Target)
                RunInUi(
                Sub()
                    If R.Ok Then
                        Hint($"已导出个性化包（{R.FileCount} 个文件）", HintType.Green)
                    Else
                        Hint(R.Reason, HintType.Red)
                    End If
                End Sub)
            End Sub)
        Catch ex As Exception
            Logger.Error(ex, "导出个性化包失败", LogBehavior.Alert)
        End Try
    End Sub

    Private Sub BtnPersonalImport_Click(sender As Object, e As EventArgs) Handles BtnPersonalImport.Click
        Try
            Dim Picked = Dialogs.SelectFile("选择个性化包", False,
                                            filter:={ ({ModPersonalPack.PackExtension.TrimStart("."c)}, "个性化包") })
            Dim File As String = Picked.FirstOrDefault()
            If String.IsNullOrWhiteSpace(File) Then Return
            Dim R = ModPersonalPack.Import(File)
            If Not R.Ok Then
                If R.Reason <> "已取消" Then Hint(R.Reason, HintType.Red)
                Return
            End If
            Hint($"已导入个性化包（{R.FileCount} 个文件），正在刷新界面……", HintType.Green)
            '把界面上的控件同步到刚导入的设置：主题单选、色块、配色、背景图
            SyncUiAfterImport()
        Catch ex As Exception
            Logger.Error(ex, "导入个性化包失败", LogBehavior.Alert)
        End Try
    End Sub

    ''' <summary>
    ''' 导入个性化包之后，把界面上的控件同步成包里带来的设置。
    ''' <para>
    ''' 光调 ThemeRefresh 是不够的：主题单选按钮还停在原来那项，
    ''' 用户会看到「明明导入的是定制主题，界面却选着别的」。
    ''' 定制主题还要把 9 个色块刷成导入的颜色。
    ''' </para>
    ''' </summary>
    Private Sub SyncUiAfterImport()
        Try
            Dim Theme As Integer = Settings.Get(Of Integer)("UiLauncherTheme")
            Dim Radios As New Dictionary(Of Integer, MyRadioBox) From {
                {0, RadioLauncherTheme0}, {1, RadioLauncherTheme1}, {2, RadioLauncherTheme2},
                {3, RadioLauncherTheme3}, {4, RadioLauncherTheme4}, {5, RadioLauncherTheme5},
                {6, RadioLauncherTheme6}, {7, RadioLauncherTheme7}, {8, RadioLauncherTheme8},
                {9, RadioLauncherTheme9}, {10, RadioLauncherTheme10}, {11, RadioLauncherTheme11},
                {12, RadioLauncherTheme12}, {13, RadioLauncherTheme13}, {14, RadioLauncherTheme14},
                {15, RadioLauncherTheme15}, {16, RadioLauncherTheme16}
            }
            AniControlEnabled += 1
            Try
                Dim Target As MyRadioBox = Nothing
                If Radios.TryGetValue(Theme, Target) AndAlso Target IsNot Nothing Then Target.Checked = True
                If CheckDarkMode IsNot Nothing Then CheckDarkMode.Checked = Settings.Get(Of Boolean)("DstDarkMode")
                If RadioAppearance1 IsNot Nothing Then
                    RadioAppearance1.Checked = Settings.Get(Of Integer)("DstAppearance") = 1
                    RadioAppearance0.Checked = Settings.Get(Of Integer)("DstAppearance") <> 1
                End If
            Finally
                AniControlEnabled -= 1
            End Try

            If PanCustomColors IsNot Nothing Then
                PanCustomColors.Visibility = If(Theme = ThemeCustom, Visibility.Visible, Visibility.Collapsed)
            End If
            RefreshCustomColorBoxes()
            ThemeRefresh(Force:=True)
            BackgroundRefresh(False, True)
            If CardLauncher IsNot Nothing Then CardLauncher.TriggerForceResize()
        Catch ex As Exception
            Logger.Error(ex, "同步个性化包导入后的界面失败")
        End Try
    End Sub

    '定制主题：9 个主题色色块
    Private CustomColorSwatches As Border()

    ''' <summary>第一次显示时把 9 个色块建出来。</summary>
    Private Sub EnsureCustomColorControls()
        If CustomColorSwatches IsNot Nothing Then Return
        Dim Swatches(9) As Border
        For I = 1 To 9
            Dim Index As Integer = I '闭包捕获
            Dim Sw As New Border With {
                .Width = 34, .Height = 34, .CornerRadius = New CornerRadius(5),
                .Margin = New Thickness(0, 0, 10, 10), .BorderThickness = New Thickness(1),
                .Cursor = Cursors.Hand,
                .ToolTip = "第 " & I & " 号主题色：点击选颜色，右键恢复自动"
            }
            Sw.SetResourceReference(Border.BorderBrushProperty, "ColorBrushGray5")
            AddHandler Sw.MouseLeftButtonUp, Sub() PickCustomColor(Index)
            AddHandler Sw.MouseRightButtonUp, Sub() ResetCustomColor(Index)
            PanCustomColorList.Children.Add(Sw)
            Swatches(I) = Sw
        Next
        CustomColorSwatches = Swatches
    End Sub

    ''' <summary>把 9 个色块刷成当前生效的颜色。</summary>
    Private Sub RefreshCustomColorBoxes()
        EnsureCustomColorControls()
        If CustomColorSwatches Is Nothing Then Return
        For I = 1 To 9
            RefreshCustomColorSwatch(I)
        Next
    End Sub

    ''' <summary>刷新某一块色块。没指定就显示算法算出来的颜色。</summary>
    Private Sub RefreshCustomColorSwatch(Index As Integer)
        If CustomColorSwatches Is Nothing OrElse CustomColorSwatches(Index) Is Nothing Then Return
        Try
            Dim Picked As MyColor = GetCustomColor(Index)
            Dim Shown As MyColor
            If Picked IsNot Nothing Then
                Shown = Picked
            Else
                Select Case Index
                    Case 1 : Shown = Color1
                    Case 2 : Shown = Color2
                    Case 3 : Shown = Color3
                    Case 4 : Shown = Color4
                    Case 5 : Shown = Color5
                    Case 6 : Shown = Color6
                    Case 7 : Shown = Color7
                    Case 8 : Shown = Color8
                    Case Else : Shown = Color9
                End Select
            End If
            CustomColorSwatches(Index).Background = New SolidColorBrush(CType(Shown, Color))
        Catch ex As Exception
            Logger.Warn(ex, $"刷新主题色块 {Index} 失败")
        End Try
    End Sub

    ''' <summary>
    ''' 高对比度主题右键：使用独立的 WinUI 3 ColorPicker 组件选择强调亮色。
    ''' 主程序是 .NET Framework WPF，无法直接承载 WinUI 3 控件，因此由随程序附带的 x64 小进程展示。
    ''' </summary>
    Private Sub RadioLauncherTheme15_MouseRightButtonUp(sender As Object, e As MouseButtonEventArgs) Handles RadioLauncherTheme15.MouseRightButtonUp
        e.Handled = True
        Try
            Dim Picked As String = PickHighContrastAccent()
            If String.IsNullOrEmpty(Picked) Then Return
            '与初始预设完全一致时保留空串，继续使用内置的三档金黄配色，而不是统一成单一亮色。
            Settings.Set(HighContrastAccentSettingKey,
                         If(Picked.Equals(DefaultHighContrastAccentHex, StringComparison.OrdinalIgnoreCase), "", Picked))
            ThemeRefresh(Force:=True)
        Catch ex As Exception
            Logger.Error(ex, "调整高对比度亮色失败")
        End Try
    End Sub

    ''' <summary>启动 WinUI 调色板并读取选定颜色；组件不可用时回退到系统自带的 Win32 调色对话框。</summary>
    Private Function PickHighContrastAccent() As String
        Dim HelperPath As String = Paths.Base & "ColorPicker\DpclColorPicker.exe"
        If Not FileUtils.Exists(HelperPath) Then
            Logger.Warn("找不到 WinUI 调色板组件，回退到传统颜色对话框：" & HelperPath)
            Return PickHighContrastAccentLegacy()
        End If
        Dim OutputPath As String = IO.Path.Combine(IO.Path.GetTempPath(), "DPCL_HighContrast_" & Guid.NewGuid().ToString("N") & ".txt")
        Try
            Dim Effective As System.Drawing.Color = CType(ModTheme.GetEffectiveHighContrastAccent(), System.Drawing.Color)
            Dim InitialHex As String = $"0x{Effective.R:X2}{Effective.G:X2}{Effective.B:X2}"
            Dim Info As New System.Diagnostics.ProcessStartInfo(HelperPath) With {
                .WorkingDirectory = IO.Path.GetDirectoryName(HelperPath),
                .UseShellExecute = False,
                .CreateNoWindow = True,
                .Arguments = $"""{OutputPath}"" {InitialHex}"
            }
            Logger.Info($"打开 WinUI 高对比度调色板：{HelperPath} {Info.Arguments}")
            Dim ExitCode As Integer
            Using PickerProcess As System.Diagnostics.Process = System.Diagnostics.Process.Start(Info)
                If PickerProcess Is Nothing Then Throw New InvalidOperationException("无法启动 WinUI 调色板进程")
                PickerProcess.WaitForExit()
                ExitCode = PickerProcess.ExitCode
            End Using
            If ExitCode <> 0 Then
                Logger.Warn($"WinUI 调色板进程异常退出（{ExitCode}），回退到传统颜色对话框")
                Return PickHighContrastAccentLegacy()
            End If
            If Not FileUtils.Exists(OutputPath) Then Return Nothing '用户取消或直接关闭窗口
            Dim Raw As String = FileUtils.ReadAsString(OutputPath).Trim()
            If Raw.StartsWith("0x", StringComparison.OrdinalIgnoreCase) Then Raw = Raw.Substring(2)
            If Raw.Length <> 6 OrElse Not Integer.TryParse(Raw, Globalization.NumberStyles.HexNumber, Globalization.CultureInfo.InvariantCulture, Nothing) Then
                Throw New FormatException("WinUI 调色板返回了无法识别的颜色值")
            End If
            Return "0x" & Raw.ToUpperInvariant()
        Catch ex As Exception
            Logger.Warn(ex, "WinUI 调色板不可用，回退到传统颜色对话框")
            Return PickHighContrastAccentLegacy()
        Finally
            Try
                If FileUtils.Exists(OutputPath) Then FileUtils.Delete(OutputPath)
            Catch ex As Exception
                Logger.Warn(ex, "清理高对比度调色板临时文件失败")
            End Try
        End Try
    End Function

    ''' <summary>环境没有 WinUI 运行时时的备用原生系统调色对话框。</summary>
    Private Function PickHighContrastAccentLegacy() As String
        Dim Effective As System.Drawing.Color = CType(ModTheme.GetEffectiveHighContrastAccent(), System.Drawing.Color)
        Using Dlg As New System.Windows.Forms.ColorDialog
            Dlg.FullOpen = True
            Dlg.AnyColor = True
            Dlg.Color = Effective
            If Dlg.ShowDialog() <> System.Windows.Forms.DialogResult.OK Then Return Nothing
            Return $"0x{Dlg.Color.R:X2}{Dlg.Color.G:X2}{Dlg.Color.B:X2}"
        End Using
    End Function

    ''' <summary>点色块：打开系统调色板。</summary>
    Private Sub PickCustomColor(Index As Integer)
        Try
            Dim Current As MyColor = GetCustomColor(Index)
            If Current Is Nothing Then
                '还没指定过，就从当前算出来的颜色起步
                Select Case Index
                    Case 1 : Current = Color1
                    Case 2 : Current = Color2
                    Case 3 : Current = Color3
                    Case 4 : Current = Color4
                    Case 5 : Current = Color5
                    Case 6 : Current = Color6
                    Case 7 : Current = Color7
                    Case 8 : Current = Color8
                    Case Else : Current = Color9
                End Select
            End If
            Using Dlg As New System.Windows.Forms.ColorDialog
                Dlg.FullOpen = True
                Dlg.AnyColor = True
                Dlg.Color = CType(Current, System.Drawing.Color)
                If Dlg.ShowDialog() <> System.Windows.Forms.DialogResult.OK Then Return
                Dim Picked As New MyColor(Dlg.Color.R, Dlg.Color.G, Dlg.Color.B)
                Settings.Set("UiLauncherCustomColor" & Index, "0x" & CInt(Picked.R).ToString("X2") & CInt(Picked.G).ToString("X2") & CInt(Picked.B).ToString("X2"))
            End Using
            RefreshCustomColorSwatch(Index)
            ThemeRefresh(Force:=True)
        Catch ex As Exception
            Logger.Error(ex, "选择主题色失败")
        End Try
    End Sub

    ''' <summary>右键色块：恢复成算法算出来的颜色。</summary>
    Private Sub ResetCustomColor(Index As Integer)
        Try
            Settings.Set("UiLauncherCustomColor" & Index, "")
            RefreshCustomColorSwatch(Index)
            ThemeRefresh(Force:=True)
        Catch ex As Exception
            Logger.Warn(ex, "恢复主题色失败")
        End Try
    End Sub


#Region "功能隐藏"

    Private Shared _HiddenForceShow As Boolean = False
    ''' <summary>
    ''' 是否强制显示被禁用的功能。
    ''' </summary>
    Public Shared Property HiddenForceShow As Boolean
        Get
            Return _HiddenForceShow
        End Get
        Set(value As Boolean)
            _HiddenForceShow = value
            HiddenRefresh()
        End Set
    End Property

    ''' <summary>
    ''' 某个功能当前是否被隐藏。按 F12 临时显示期间一律返回 False，恢复其入口或能力。
    ''' </summary>
    Public Shared Function FeatureHidden(Key As String) As Boolean
        Try
            Return Not HiddenForceShow AndAlso Settings.Get(Of Boolean)(Key)
        Catch ex As Exception
            Return False
        End Try
    End Function

    ''' <summary>
    ''' 更新功能隐藏带来的显示变化。
    ''' </summary>
    Public Shared Sub HiddenRefresh() Handles Me.Loaded
        If FrmMain.PanTitleSelect Is Nothing OrElse Not FrmMain.PanTitleSelect.IsLoaded Then Return
        Try
            If Not HiddenForceShow AndAlso Settings.Get(Of Boolean)("UiHiddenPageDownload") AndAlso Settings.Get(Of Boolean)("UiHiddenPageLink") AndAlso Settings.Get(Of Boolean)("UiHiddenPageSetup") AndAlso Settings.Get(Of Boolean)("UiHiddenPageOther") Then
                '顶部栏已被全部隐藏
                FrmMain.PanTitleSelect.Visibility = Visibility.Collapsed
            Else
                '顶部栏未被全部隐藏
                FrmMain.BtnTitleSelect1.Visibility = If(Not HiddenForceShow AndAlso Settings.Get(Of Boolean)("UiHiddenPageDownload"), Visibility.Collapsed, Visibility.Visible)
                FrmMain.BtnTitleSelect2.Visibility = If(Not HiddenForceShow AndAlso Settings.Get(Of Boolean)("UiHiddenPageLink"), Visibility.Collapsed, Visibility.Visible)
                FrmMain.BtnTitleSelect3.Visibility = If(Not HiddenForceShow AndAlso Settings.Get(Of Boolean)("UiHiddenPageSetup"), Visibility.Collapsed, Visibility.Visible)
                FrmMain.BtnTitleSelect4.Visibility = If(Not HiddenForceShow AndAlso Settings.Get(Of Boolean)("UiHiddenPageOther"), Visibility.Collapsed, Visibility.Visible)
            End If
            '功能
            FrmLaunchLeft.RefreshButtonsUI()
            If FrmSetupUI IsNot Nothing Then
                FrmSetupUI.CardSwitch.Visibility = If(FeatureHidden("UiHiddenFunctionHidden"), Visibility.Collapsed, Visibility.Visible)
            End If
            '版本设置子页面：修改是原版入口，其余六项是 DPCL 新增的管理能力
            If FrmInstanceLeft IsNot Nothing Then
                FrmInstanceLeft.ItemModify.Visibility = If(FeatureHidden("UiHiddenFunctionInstanceModify"), Visibility.Collapsed, Visibility.Visible)
                FrmInstanceLeft.ItemModpackVersion.Visibility = If(FeatureHidden("UiHiddenInstanceModpackVersion"), Visibility.Collapsed, Visibility.Visible)
                FrmInstanceLeft.ItemSaves.Visibility = If(FeatureHidden("UiHiddenInstanceSaves"), Visibility.Collapsed, Visibility.Visible)
                FrmInstanceLeft.ItemResourcePack.Visibility = If(FeatureHidden("UiHiddenInstanceResourcePack"), Visibility.Collapsed, Visibility.Visible)
                FrmInstanceLeft.ItemShaderPack.Visibility = If(FeatureHidden("UiHiddenInstanceShaderPack"), Visibility.Collapsed, Visibility.Visible)
                FrmInstanceLeft.ItemFavorites.Visibility = If(FeatureHidden("UiHiddenInstanceFavorites"), Visibility.Collapsed, Visibility.Visible)
                FrmInstanceLeft.ItemScreenshot.Visibility = If(FeatureHidden("UiHiddenInstanceScreenshot"), Visibility.Collapsed, Visibility.Visible)
            End If
            '设置子页面（联机与机器人是 DPCL 恢复/新增的可用入口）
            If FrmSetupLeft IsNot Nothing Then
                FrmSetupLeft.ItemLaunch.Visibility = If(FeatureHidden("UiHiddenSetupLaunch"), Visibility.Collapsed, Visibility.Visible)
                FrmSetupLeft.ItemUI.Visibility = If(FeatureHidden("UiHiddenSetupUi"), Visibility.Collapsed, Visibility.Visible)
                FrmSetupLeft.ItemLink.Visibility = If(FeatureHidden("UiHiddenSetupLink"), Visibility.Collapsed, Visibility.Visible)
                FrmSetupLeft.ItemSystem.Visibility = If(FeatureHidden("UiHiddenSetupSystem"), Visibility.Collapsed, Visibility.Visible)
                FrmSetupLeft.ItemDst.Visibility = If(FeatureHidden("UiHiddenSetupDst"), Visibility.Collapsed, Visibility.Visible)
                '隐藏左边选择卡
                Dim AvaliableCount As Integer = 0
                For Each Key In {"UiHiddenSetupLaunch", "UiHiddenSetupUi", "UiHiddenSetupLink", "UiHiddenSetupSystem", "UiHiddenSetupDst"}
                    If Not FeatureHidden(Key) Then AvaliableCount += 1
                Next
                FrmSetupLeft.PanItem.Visibility = If(AvaliableCount < 2 AndAlso Not HiddenForceShow, Visibility.Collapsed, Visibility.Visible)
            End If
            '更多子页面
            Dim OtherAvaliableCount As Integer = 0
            For Each Key In {"UiHiddenOtherHelp", "UiHiddenOtherAbout", "UiHiddenOtherTest", "UiHiddenOtherFeedback", "UiHiddenOtherVote"}
                If Not FeatureHidden(Key) Then OtherAvaliableCount += 1
            Next
            'DPCL 云页面只有在存在远程服务时才是可用入口；现在也受各自的隐藏开关控制
            Dim ShowChatPage As Boolean = DstBot.HasService AndAlso Not FeatureHidden("UiHiddenOtherChat")
            Dim ShowReportPage As Boolean = DstBot.HasService AndAlso Not FeatureHidden("UiHiddenOtherReport")
            If ShowChatPage Then OtherAvaliableCount += 1
            If ShowReportPage Then OtherAvaliableCount += 1
            If FrmOtherLeft IsNot Nothing Then
                FrmOtherLeft.ItemHelp.Visibility = If(FeatureHidden("UiHiddenOtherHelp"), Visibility.Collapsed, Visibility.Visible)
                FrmOtherLeft.ItemFeedback.Visibility = If(FeatureHidden("UiHiddenOtherFeedback"), Visibility.Collapsed, Visibility.Visible)
                FrmOtherLeft.ItemVote.Visibility = If(FeatureHidden("UiHiddenOtherVote"), Visibility.Collapsed, Visibility.Visible)
                FrmOtherLeft.ItemAbout.Visibility = If(FeatureHidden("UiHiddenOtherAbout"), Visibility.Collapsed, Visibility.Visible)
                FrmOtherLeft.ItemTest.Visibility = If(FeatureHidden("UiHiddenOtherTest"), Visibility.Collapsed, Visibility.Visible)
                FrmOtherLeft.ItemChat.Visibility = If(ShowChatPage, Visibility.Visible, Visibility.Collapsed)
                FrmOtherLeft.ItemReport.Visibility = If(ShowReportPage, Visibility.Visible, Visibility.Collapsed)
                '隐藏左边选择卡
                FrmOtherLeft.PanItem.Visibility = If(OtherAvaliableCount < 2 AndAlso Not HiddenForceShow, Visibility.Collapsed, Visibility.Visible)
            End If
            If OtherAvaliableCount = 1 AndAlso Not HiddenForceShow Then
                If Not FeatureHidden("UiHiddenOtherHelp") Then
                    FrmMain.BtnTitleSelect4.Text = "帮助"
                ElseIf Not FeatureHidden("UiHiddenOtherAbout") Then
                    FrmMain.BtnTitleSelect4.Text = "关于"
                ElseIf Not FeatureHidden("UiHiddenOtherTest") Then
                    FrmMain.BtnTitleSelect4.Text = "百宝箱"
                ElseIf ShowChatPage Then
                    FrmMain.BtnTitleSelect4.Text = "消息"
                ElseIf ShowReportPage Then
                    FrmMain.BtnTitleSelect4.Text = "公告"
                Else
                    FrmMain.BtnTitleSelect4.Text = "百宝箱"
                End If
            Else
                FrmMain.BtnTitleSelect4.Text = "更多"
            End If
            'DPCL 独有工具与入口：隐藏后仍可通过 F12 临时恢复显示
            If FrmOtherTest IsNot Nothing Then FrmOtherTest.ApplyFeatureVisibility()
            If FrmInstanceOverall IsNot Nothing Then FrmInstanceOverall.BtnCreateI18n.Visibility = If(FeatureHidden("UiHiddenToolI18n"), Visibility.Collapsed, Visibility.Visible)
            If FrmLinkMain IsNot Nothing Then FrmLinkMain.BtnLinkSettings.Visibility = If(FeatureHidden("UiHiddenLinkSettings"), Visibility.Collapsed, Visibility.Visible)
            If FrmSetupLaunch IsNot Nothing Then
                Dim HideHanhua As Boolean = FeatureHidden("UiHiddenFunctionAutoHanhua")
                FrmSetupLaunch.LabArgumentHanhua.Visibility = If(HideHanhua, Visibility.Collapsed, Visibility.Visible)
                FrmSetupLaunch.ComboArgumentHanhua.Visibility = If(HideHanhua, Visibility.Collapsed, Visibility.Visible)
                FrmSetupLaunch.CheckArgumentRam.Visibility = If(FeatureHidden("UiHiddenToolMemory"), Visibility.Collapsed, Visibility.Visible)
            End If
            '各个页面的入口
            If FrmMain.PageCurrent = FormMain.PageType.InstanceSelect Then FrmSelectRight.BtnEmptyDownload_Loaded()
            If FrmMain.PageCurrent = FormMain.PageType.Launch Then FrmLaunchLeft.RefreshButtonsUI()
            If FrmMain.PageCurrent = FormMain.PageType.InstanceSetup AndAlso FrmInstanceModDisabled IsNot Nothing Then FrmInstanceModDisabled.BtnDownload_Loaded()
            '备注
            If FrmSetupUI IsNot Nothing Then FrmSetupUI.CardSwitch.Title = If(HiddenForceShow, "功能隐藏（已暂时关闭，按 F12 以重新启用）", "功能隐藏")
        Catch ex As Exception
            Logger.Error(ex, "刷新功能隐藏项目失败")
        End Try
    End Sub

    'UI 协同改变
    Private Sub HiddenSetupMain() Handles CheckHiddenPageSetup.Change
        '设置主页面
        If CheckHiddenPageSetup.Checked Then
            '开启
            CheckHiddenSetupLaunch.Checked = True
            CheckHiddenSetupSystem.Checked = True
            CheckHiddenSetupLink.Checked = True
            CheckHiddenSetupUI.Checked = True
            CheckHiddenSetupDst.Checked = True
        Else
            '关闭
            If Settings.Get(Of Boolean)("UiHiddenSetupLaunch") AndAlso Settings.Get(Of Boolean)("UiHiddenSetupUi") AndAlso Settings.Get(Of Boolean)("UiHiddenSetupSystem") AndAlso Settings.Get(Of Boolean)("UiHiddenSetupLink") AndAlso Settings.Get(Of Boolean)("UiHiddenSetupDst") Then
                CheckHiddenSetupLaunch.Checked = False
                CheckHiddenSetupSystem.Checked = False
                CheckHiddenSetupLink.Checked = False
                CheckHiddenSetupUI.Checked = False
                CheckHiddenSetupDst.Checked = False
            End If
        End If
    End Sub
    Private Sub HiddenSetupSub() Handles CheckHiddenSetupLaunch.Change, CheckHiddenSetupSystem.Change, CheckHiddenSetupLink.Change, CheckHiddenSetupUI.Change, CheckHiddenSetupDst.Change
        '设置子页面
        If Settings.Get(Of Boolean)("UiHiddenSetupLaunch") AndAlso Settings.Get(Of Boolean)("UiHiddenSetupUi") AndAlso Settings.Get(Of Boolean)("UiHiddenSetupSystem") AndAlso Settings.Get(Of Boolean)("UiHiddenSetupLink") AndAlso Settings.Get(Of Boolean)("UiHiddenSetupDst") Then
            '已被全部隐藏
            CheckHiddenPageSetup.Checked = True
        Else
            '未被全部隐藏
            CheckHiddenPageSetup.Checked = False
        End If
    End Sub
    Private Sub HiddenOtherMain() Handles CheckHiddenPageOther.Change
        '更多主页面
        If CheckHiddenPageOther.Checked Then
            '开启
            CheckHiddenOtherAbout.Checked = True
            CheckHiddenOtherTest.Checked = True
            CheckHiddenOtherFeedback.Checked = True
            CheckHiddenOtherVote.Checked = True
            CheckHiddenOtherHelp.Checked = True
            CheckHiddenOtherChat.Checked = True
            CheckHiddenOtherReport.Checked = True
        Else
            '关闭
            If Settings.Get(Of Boolean)("UiHiddenOtherHelp") AndAlso Settings.Get(Of Boolean)("UiHiddenOtherAbout") AndAlso Settings.Get(Of Boolean)("UiHiddenOtherTest") AndAlso
                Settings.Get(Of Boolean)("UiHiddenOtherVote") AndAlso Settings.Get(Of Boolean)("UiHiddenOtherFeedback") AndAlso
                Settings.Get(Of Boolean)("UiHiddenOtherChat") AndAlso Settings.Get(Of Boolean)("UiHiddenOtherReport") Then
                CheckHiddenOtherAbout.Checked = False
                CheckHiddenOtherTest.Checked = False
                CheckHiddenOtherFeedback.Checked = False
                CheckHiddenOtherVote.Checked = False
                CheckHiddenOtherHelp.Checked = False
                CheckHiddenOtherChat.Checked = False
                CheckHiddenOtherReport.Checked = False
            End If
        End If
    End Sub
    Private Sub HiddenOtherSub(sender As Object, user As Boolean) Handles CheckHiddenOtherHelp.Change, CheckHiddenOtherAbout.Change, CheckHiddenOtherTest.Change
        '更多子页面（有具体内容的）
        If Settings.Get(Of Boolean)("UiHiddenOtherHelp") AndAlso Settings.Get(Of Boolean)("UiHiddenOtherAbout") AndAlso Settings.Get(Of Boolean)("UiHiddenOtherTest") Then
            '已被全部隐藏
            CheckHiddenPageOther.Checked = True
        Else
            '未被全部隐藏
            CheckHiddenPageOther.Checked = False
        End If
        '修改无具体内容的项
        If Not user Then Return
        If Settings.Get(Of Boolean)("UiHiddenOtherHelp") AndAlso Settings.Get(Of Boolean)("UiHiddenOtherAbout") AndAlso Settings.Get(Of Boolean)("UiHiddenOtherTest") Then
            CheckHiddenOtherFeedback.Checked = True
            CheckHiddenOtherVote.Checked = True
        End If
    End Sub
    Private Sub HiddenOtherNet(sender As Object, user As Boolean) Handles CheckHiddenOtherFeedback.Change, CheckHiddenOtherVote.Change
        '更多子页面（无具体内容的）
        If Not user Then Return
        If Settings.Get(Of Boolean)("UiHiddenOtherHelp") AndAlso Settings.Get(Of Boolean)("UiHiddenOtherAbout") AndAlso Settings.Get(Of Boolean)("UiHiddenOtherTest") AndAlso
            (Not Settings.Get(Of Boolean)("UiHiddenOtherFeedback") OrElse Not Settings.Get(Of Boolean)("UiHiddenOtherVote")) Then
            CheckHiddenOtherAbout.Checked = False
            CheckHiddenOtherTest.Checked = False
            CheckHiddenOtherHelp.Checked = False
        End If
    End Sub

    '常规模式
    ''' <summary>只显示给常规模式用：勾选框仅在启用常规模式时出现。</summary>
    Private Sub RefreshOfflineServerToggle()
        If CheckOfflineShowServers Is Nothing Then Return
        CheckOfflineShowServers.Visibility = If(CheckOfflineMode.Checked, Visibility.Visible, Visibility.Collapsed)
    End Sub

    ''' <summary>常规模式下是否仍展示服务器列表卡片（默认开启）。</summary>
    Private Sub CheckOfflineShowServers_Change(sender As Object, user As Boolean) Handles CheckOfflineShowServers.Change
        If Not user Then Return
        Settings.Set("DstOfflineShowServers", CheckOfflineShowServers.Checked)
        '卡片要不要出现、显示哪份数据都变了，走整段重排
        If FrmLaunchRight IsNot Nothing Then FrmLaunchRight.ReloadForOfflineSettingChange()
    End Sub

    ''' <summary>切换常规（离线）模式：写配置后立刻刷新主页、登录方式与「额外」页。</summary>
    Private Sub CheckOfflineMode_Change(sender As Object, user As Boolean) Handles CheckOfflineMode.Change
        If Not user Then Return
        Settings.Set("DstOfflineMode", CheckOfflineMode.Checked)
        RefreshOfflineServerToggle()
        If CheckOfflineMode.Checked Then
            Hint("已切换到常规模式", HintType.Blue, False)
            If FrmLaunchLeft IsNot Nothing Then FrmLaunchLeft.RefreshDependentViewsAfterModeChange()
        Else
            '取消离线：必须先探测成功才允许关闭。
            '常规模式的意义就是「没有远程服务也能正常用」，如果探测失败还放行，
            '界面会停在有入口但没数据的状态，比直接退回更难理解。
            RunInThread(
            Sub()
                Dim Ok As Boolean = DstBot.ProbeOnline()
                RunInUi(
                Sub()
                    If Ok Then
                        Hint("已回到在线模式", HintType.Green, False)
                    Else
                        Hint("远程服务不可用，继续保持常规模式", HintType.Red)
                        CheckOfflineMode.Checked = True
                        Settings.Set("DstOfflineMode", True)
                    End If
                    If FrmLaunchLeft IsNot Nothing Then FrmLaunchLeft.RefreshDependentViewsAfterModeChange()
                End Sub)
            End Sub)
        End If
    End Sub

    '警告提示
    Private Sub HiddenHint(sender As Object, user As Boolean) Handles CheckHiddenFunctionHidden.Change, CheckHiddenPageSetup.Change, CheckHiddenSetupUI.Change
        If AniControlEnabled = 0 AndAlso sender.Checked Then Hint("按 F12 即可暂时关闭功能隐藏设置。千万别忘了，要不然设置就改不回来了……")
    End Sub

#End Region

    '滑动条
    Private Sub SliderLoad()
        SliderLauncherTransparent.GetHintText = Function(v) Math.Round(40 + v * 0.1) & "%"
        SliderLauncherHue.GetHintText = Function(v) v & "°"
        SliderLauncherSat.GetHintText = Function(v) v & "%"
        SliderLauncherDelta.GetHintText =
        Function(Value As Integer) As String
            If Value > 90 Then
                Return "+" & (Value - 90)
            ElseIf Value = 90 Then
                Return 0
            Else
                Return Value - 90
            End If
        End Function
        SliderLauncherLight.GetHintText =
        Function(Value As Integer) As String
            If Value > 20 Then
                Return "+" & (Value - 20)
            ElseIf Value = 20 Then
                Return 0
            Else
                Return Value - 20
            End If
        End Function
        SliderBackgroundOpacity.GetHintText = Function(v) Math.Round(v * 0.1) & "%"
        SliderBackgroundBlur.GetHintText = Function(v) v & " 像素"
    End Sub

#Region "离线皮肤"

    Private Sub BtnSkinChange_Click(sender As Object, e As EventArgs) Handles BtnSkinChange.Click
        Dim SkinInfo As McSkinInfo = McSkinSelect()
        If Not SkinInfo.IsVaild Then Return
        ChangeSkin(SkinInfo)
    End Sub
    Private Sub RadioSkinType3_Check(sender As Object, e As RouteEventArgs) Handles RadioSkinType4.PreviewCheck
        If Not (AniControlEnabled = 0 AndAlso e.RaiseByMouse) Then Return
        '已有图片则不再选择
        If FileUtils.Exists(Paths.AppDataThenName & "CustomSkin.png") Then Return
        '没有图片则要求选择
        Dim SkinInfo As McSkinInfo = McSkinSelect()
        If Not SkinInfo.IsVaild Then
            e.Handled = True
            Return
        End If
        '正式改变
        If Not ChangeSkin(SkinInfo) Then e.Handled = True
    End Sub
    '返回是否成功改变
    Private Function ChangeSkin(SkinInfo As McSkinInfo) As Boolean
        Try
            '复制文件
            FileUtils.Copy(SkinInfo.LocalFile, Paths.AppDataThenName & "CustomSkin.png")
            '将单层皮肤扩展到双层
            Dim Bitmap As New MyBitmap(Paths.AppDataThenName & "CustomSkin.png")
            If Bitmap.Pic.Width = 64 AndAlso Bitmap.Pic.Height = 32 Then
                Dim Img As System.Drawing.Image = Bitmap
                Dim NewBitmap As New System.Drawing.Bitmap(64, 64)
                Using g As System.Drawing.Graphics = System.Drawing.Graphics.FromImage(NewBitmap)
                    g.DrawImageUnscaled(Img, New System.Drawing.Point(0, 0))
                End Using
                FileUtils.Delete(Paths.AppDataThenName & "CustomSkin.png")
                NewBitmap.Save(Paths.AppDataThenName & "CustomSkin.png")
            End If
            '更新设置
            Settings.Set("LaunchSkinSlim", SkinInfo.IsSlim)
            Return True
        Catch ex As Exception
            Logger.Error(ex, "改变离线皮肤失败", LogBehavior.Alert)
            Return False
        Finally
            '设置当前显示
            PageLaunchLeft.SkinLegacy.Start(IsForceRestart:=True)
        End Try
    End Function
    Private Sub BtnSkinDelete_Click(sender As Object, e As EventArgs) Handles BtnSkinDelete.Click
        Try
            FileUtils.Delete(Paths.AppDataThenName & "CustomSkin.png")
            RadioSkinType0.SetChecked(True, True)
            Hint("离线皮肤已清空！", HintType.Green)
        Catch ex As Exception
            Logger.Error(ex, "清空离线皮肤失败", LogBehavior.Alert)
        End Try
    End Sub
    Private Sub BtnSkinSave_Click(sender As Object, e As EventArgs) Handles BtnSkinSave.Click
        MySkin.Save(PageLaunchLeft.SkinLegacy)
    End Sub
    Private Sub BtnSkinCache_Click(sender As Object, e As EventArgs) Handles BtnSkinCache.Click
        MySkin.RefreshCache(Nothing)
    End Sub

    Public Shared Sub UpdateSkinType()
        PageLaunchLeft.SkinLegacy.Start()
        '设置 UI 改变
        If FrmSetupUI Is Nothing Then Return
        Select Case Settings.Get(Of Integer)("LaunchSkinType")
            Case 0, 1, 2 '默认
                FrmSetupUI.PanSkinID.Visibility = Visibility.Collapsed
                FrmSetupUI.PanSkinChange.Visibility = Visibility.Collapsed
            Case 3 '正版
                FrmSetupUI.PanSkinID.Visibility = Visibility.Visible
                FrmSetupUI.PanSkinChange.Visibility = Visibility.Collapsed
            Case 4 '自定义
                FrmSetupUI.PanSkinID.Visibility = Visibility.Collapsed
                FrmSetupUI.PanSkinChange.Visibility = Visibility.Visible
        End Select
        FrmSetupUI.CardSkin.TriggerForceResize()
    End Sub

#End Region

End Class
