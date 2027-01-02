''' <summary>
''' 我的页面的左侧分类：账号、统计、成就、衣柜，以及安装过 GTNH 后出现的独立 GTNH 页。
''' </summary>
Public Class PageMyLeft

    ''' <summary>当前选中的分类：0 账号、1 统计、2 衣柜、3 GTNH、4 成就。</summary>
    Public PageID As Integer = 0

    ''' <summary>代码同步左侧勾选状态时，抑制单选框联动触发 PageChange。</summary>
    Private SyncingSelection As Boolean = False

    ''' <summary>GTNH 标签当前是否显示；只取决于一次性持久激活状态。</summary>
    Public ReadOnly Property IsGtnhTabVisible As Boolean
        Get
            Return ItemGtnh IsNot Nothing AndAlso ItemGtnh.Visibility = Visibility.Visible
        End Get
    End Property

    Private Sub PageMyLeft_Loaded(sender As Object, e As RoutedEventArgs) Handles Me.Loaded
        RefreshGtnhTabVisibility()
    End Sub

    ''' <summary>按持久激活状态显示或隐藏 GTNH 导航项，并让它使用与卡片相同的站点图标。</summary>
    Public Sub RefreshGtnhTabVisibility()
        If ItemGtnh Is Nothing Then Return
        ItemGtnh.Logo = GetGtnhIconPath()
        ItemGtnh.Visibility = If(GtnhStatisticsIsActivated(), Visibility.Visible, Visibility.Collapsed)
    End Sub

    Private Sub PageCheck(sender As FrameworkElement, e As RouteEventArgs) Handles ItemAccount.Check, ItemStatistics.Check, ItemWardrobe.Check, ItemGtnh.Check, ItemAchievements.Check
        '尚未初始化控件属性时 sender.Tag 为 Nothing
        If sender.Tag Is Nothing Then Return
        If SyncingSelection Then Return
        PageChange(Val(sender.Tag))
    End Sub

    ''' <summary>
    ''' 在页面切换前立即关闭指定入口的气泡，并在它重新进入界面或再次悬停时恢复，避免浮层跟随旧坐标闪动。
    ''' </summary>
    Public Shared Sub DismissToolTipBeforeNavigation(Element As FrameworkElement)
        If Element Is Nothing Then Return
        Dim Original As Object = Element.ToolTip
        If Original Is Nothing Then Return
        Dim Tip As ToolTip = TryCast(Original, ToolTip)
        If Tip IsNot Nothing Then Tip.IsOpen = False
        Dim WasEnabled As Boolean = ToolTipService.GetIsEnabled(Element)
        Element.ToolTip = Nothing
        ToolTipService.SetIsEnabled(Element, False)
        Dim RestoreHandler As RoutedEventHandler = Nothing
        Dim EnterHandler As MouseEventHandler = Nothing
        Dim Restore As Action =
            Sub()
                RemoveHandler Element.Loaded, RestoreHandler
                RemoveHandler Element.MouseEnter, EnterHandler
                If Element.ToolTip Is Nothing Then Element.ToolTip = Original
                ToolTipService.SetIsEnabled(Element, WasEnabled)
            End Sub
        RestoreHandler = Sub(sender As Object, e As RoutedEventArgs) Restore()
        EnterHandler = Sub(sender As Object, e As MouseEventArgs) Restore()
        AddHandler Element.Loaded, RestoreHandler
        AddHandler Element.MouseEnter, EnterHandler
    End Sub

    ''' <summary>
    ''' 进入「我的」并落在账号分类。遵循功能隐藏开关，是主界面各头像入口共用的导航方式。
    ''' </summary>
    Public Shared Function OpenMyPage() As Boolean
        If FrmMain Is Nothing OrElse PageSetupUI.FeatureHidden("UiHiddenFunctionMy") Then Return False
        FrmMain.PageChange(FormMain.PageType.My)
        Return True
    End Function

    ''' <summary>
    ''' 从启动页头像进入「我的 → 统计」。通过现有页面切换建立实例，再选择统计分类。
    ''' </summary>
    Public Shared Sub OpenStatisticsPage()
        If Not OpenMyPage() Then Return
        If FrmMyLeft IsNot Nothing Then FrmMyLeft.PageChange(1)
    End Sub

    ''' <summary>切换到某个分类。</summary>
    Public Sub PageChange(Id As Integer)
        If Id = 3 AndAlso Not GtnhStatisticsIsActivated() Then Return
        PageID = Id
        SyncSelection(Id)
        If FrmMy IsNot Nothing Then FrmMy.SetSection(Id)
    End Sub

    ''' <summary>回到第一个分类（每次重新进入时调用）。</summary>
    Public Sub ResetSection()
        PageID = 0
        SyncSelection(0)
        If FrmMy IsNot Nothing Then FrmMy.SetSection(0)
    End Sub

    ''' <summary>
    ''' 让左侧单选框与当前分类保持一致。统计等入口会由代码直接切页，
    ''' 不经过鼠标点击单选框，必须在切页时主动同步，避免右侧已换页而左侧仍勾着旧项。
    ''' </summary>
    Private Sub SyncSelection(Id As Integer)
        SyncingSelection = True
        Try
            If ItemAccount IsNot Nothing Then ItemAccount.Checked = Id = 0
            If ItemStatistics IsNot Nothing Then ItemStatistics.Checked = Id = 1
            If ItemWardrobe IsNot Nothing Then ItemWardrobe.Checked = Id = 2
            If ItemGtnh IsNot Nothing Then ItemGtnh.Checked = Id = 3
            If ItemAchievements IsNot Nothing Then ItemAchievements.Checked = Id = 4
        Finally
            SyncingSelection = False
        End Try
    End Sub

End Class
