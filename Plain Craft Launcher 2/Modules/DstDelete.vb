''' <summary>
''' 删除操作的后台执行。
''' <para>
''' 删除一个存档、一个版本目录动辄要处理成百上千个文件，走回收站时还要等 Shell 完成；
''' 直接写在事件处理里会把 UI 线程占住，窗口连重绘都做不了，用户看到的就是「卡死」。
''' 这里统一把它们丢到工作线程，删完再回 UI 线程通知调用方。
''' </para>
''' <para>
''' 因为界面不再卡住，删除期间没有任何可见反馈，用户会以为刚才那下没点中。
''' 所以期间在左下角挂一条进度提示，结束时再撤掉。
''' </para>
''' </summary>
Public Module DstDelete

    ''' <summary>
    ''' 在后台删除一个文件或文件夹，完成后回 UI 线程回调（参数为是否成功）。
    ''' <para>
    ''' 路径不存在视为成功；删除过程中抛出的异常记日志后回报失败，
    ''' 不会把异常甩到工作线程外面。
    ''' </para>
    ''' </summary>
    ''' <param name="Caption">进度提示里显示的宾语名，留空则用目标路径的最后一级。</param>
    Public Sub DeleteAsync(Target As String, Optional ToRecycleBin As Boolean = False,
                           Optional OnDone As Action(Of Boolean) = Nothing, Optional Caption As String = Nothing)
        If String.IsNullOrWhiteSpace(Target) Then
            If OnDone IsNot Nothing Then OnDone(False)
            Return
        End If
        Dim Token As New Object
        ModProgressHint.Show("正在删除 " & DisplayName(Target, Caption), Owner:=Token)
        RunInThread(
        Sub()
            Dim Ok As Boolean = DeleteCore(Target, ToRecycleBin)
            ModProgressHint.Hide(Token)
            If OnDone IsNot Nothing Then RunInUi(Sub() OnDone(Ok))
        End Sub)
    End Sub

    ''' <summary>
    ''' 在后台依次删除多个目标，全部处理完后回 UI 线程回调。
    ''' </summary>
    ''' <param name="OnDone">参数为成功删除的数量与失败的目标列表。</param>
    ''' <param name="Caption">进度提示里显示的宾语名，留空则用「选中项」。</param>
    Public Sub DeleteBatchAsync(Targets As IEnumerable(Of String), Optional ToRecycleBin As Boolean = False,
                                Optional OnDone As Action(Of Integer, List(Of String)) = Nothing,
                                Optional Caption As String = Nothing)
        Dim List As List(Of String) = If(Targets Is Nothing, New List(Of String), Targets.Where(Function(T) Not String.IsNullOrWhiteSpace(T)).ToList())
        If List.Count = 0 Then
            If OnDone IsNot Nothing Then OnDone(0, New List(Of String))
            Return
        End If
        Dim Token As New Object
        '条目数已知，可以显示确定的进度：一条一条删，进度会真实往前走
        ModProgressHint.Show($"正在删除 {If(Caption, "选中项")} 0 / {List.Count}", 0, ShowPercent:=False, Owner:=Token)
        RunInThread(
        Sub()
            Dim Done As Integer = 0
            Dim Failed As New List(Of String)
            For Each Target In List
                If DeleteCore(Target, ToRecycleBin) Then
                    Done += 1
                Else
                    Failed.Add(Target)
                End If
                Dim Processed As Integer = Done + Failed.Count
                ModProgressHint.Show($"正在删除 {If(Caption, "选中项")} {Processed} / {List.Count}",
                                     Processed / List.Count, ShowPercent:=False, Owner:=Token)
            Next
            ModProgressHint.Hide(Token)
            If OnDone IsNot Nothing Then RunInUi(Sub() OnDone(Done, Failed))
        End Sub)
    End Sub

    ''' <summary>
    ''' 同步删除，供已经处在工作线程的代码调用。
    ''' 返回是否成功；路径不存在视为成功。
    ''' </summary>
    Public Function DeleteCore(Target As String, Optional ToRecycleBin As Boolean = False) As Boolean
        If String.IsNullOrWhiteSpace(Target) Then Return False
        Try
            If DirectoryUtils.Exists(Target) Then
                DirectoryUtils.Delete(Target, ToRecycleBin)
            ElseIf FileUtils.Exists(Target) Then
                FileUtils.Delete(Target, ToRecycleBin)
            End If
            Return True
        Catch ex As OperationCanceledException
            Logger.Warn(ex, $"删除被主动取消：{Target}")
            Return False
        Catch ex As Exception
            Logger.Warn(ex, $"删除失败：{Target}")
            Return False
        End Try
    End Function

    ''' <summary>进度提示里显示的宾语名：优先用调用方给的，其次用路径最后一级。</summary>
    Private Function DisplayName(Target As String, Caption As String) As String
        If Not String.IsNullOrWhiteSpace(Caption) Then Return Caption
        Dim Name As String = PathUtils.GetLastPart(Target)
        Return If(String.IsNullOrWhiteSpace(Name), Target, Name)
    End Function

End Module
