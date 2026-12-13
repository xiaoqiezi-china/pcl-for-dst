''' <summary>
''' 我的页面的左侧分类：账号、统计、衣柜。
''' </summary>
Public Class PageMyLeft

    ''' <summary>当前选中的分类：0 账号、1 统计、2 衣柜。</summary>
    Public PageID As Integer = 0

    Private Sub PageCheck(sender As FrameworkElement, e As RouteEventArgs) Handles ItemAccount.Check, ItemStatistics.Check, ItemWardrobe.Check
        '尚未初始化控件属性时 sender.Tag 为 Nothing
        If sender.Tag Is Nothing Then Return
        PageChange(Val(sender.Tag))
    End Sub

    ''' <summary>切换到某个分类。</summary>
    Public Sub PageChange(Id As Integer)
        PageID = Id
        If FrmMy IsNot Nothing Then FrmMy.SetSection(Id)
    End Sub

    ''' <summary>回到第一个分类（每次重新进入时调用）。</summary>
    Public Sub ResetSection()
        PageID = 0
        If ItemAccount IsNot Nothing Then
            ItemAccount.Checked = True
            ItemStatistics.Checked = False
            ItemWardrobe.Checked = False
        End If
        If FrmMy IsNot Nothing Then FrmMy.SetSection(0)
    End Sub

End Class
