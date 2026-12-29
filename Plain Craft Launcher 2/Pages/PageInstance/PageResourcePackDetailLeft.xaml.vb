''' <summary>
''' 资源包管理详情的左侧导航。右侧是独立子页面，这里只负责在“材质”和“语言”之间切换。
''' </summary>
Public Class PageResourcePackDetailLeft
    Implements IRefreshable

    ''' <summary>当前选中的分类：0 材质、1 语言。</summary>
    Public PageID As Integer = 0

    Private Sub PageCheck(sender As FrameworkElement, e As RouteEventArgs) Handles ItemTexture.Check, ItemLanguage.Check
        If sender.Tag Is Nothing Then Return
        PageChange(Val(sender.Tag))
    End Sub

    ''' <summary>切换到指定分类。</summary>
    Public Sub PageChange(Id As Integer)
        If Id < 0 OrElse Id > 1 Then Return
        PageID = Id
        If FrmInstanceResourcePackDetail IsNot Nothing Then FrmInstanceResourcePackDetail.SetSection(Id)
    End Sub

    ''' <summary>每次从资源包列表重新进入详情页时，默认回到“材质”。</summary>
    Public Sub ResetSection()
        PageID = 0
        If ItemTexture IsNot Nothing Then
            ItemTexture.Checked = True
            ItemLanguage.Checked = False
        End If
        If FrmInstanceResourcePackDetail IsNot Nothing Then FrmInstanceResourcePackDetail.SetSection(0)
    End Sub

    Public Sub Refresh() Implements IRefreshable.Refresh
        If FrmInstanceResourcePackDetail IsNot Nothing Then FrmInstanceResourcePackDetail.RefreshContent()
    End Sub

End Class
