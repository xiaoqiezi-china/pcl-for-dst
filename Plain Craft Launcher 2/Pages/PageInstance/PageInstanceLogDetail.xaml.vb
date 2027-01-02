Imports System.Text.RegularExpressions

Public Class PageInstanceLogDetail
    Implements IRefreshable

    Private ReadOnly Entry As DstGameLogs.LogEntry
    Private Reading As CancellationTokenSource
    Private Searching As CancellationTokenSource
    Private Original As String
    Private Description As String
    Private Current As Integer = -1
    Private Saving As Boolean
    Private FullText As Boolean
    Private PreparingAi As Boolean
    Private ReadOnly InstanceName As String

    Public Sub New(Item As DstGameLogs.LogEntry)
        InitializeComponent()
        Entry = Item
        InstanceName = PageInstanceLeft.Instance?.Name
        BtnAi.Visibility = (Not PageSetupUI.FeatureHidden("UiHiddenToolDeepseek")).ToVisibility()
        Highlights.Editor = Editor
        Editor.AddHandler(ScrollViewer.ScrollChangedEvent, New ScrollChangedEventHandler(Sub() Highlights.InvalidateVisual()))
    End Sub

    Private Sub Cleanup() Handles Me.Unloaded
        Reading?.Cancel()
        Searching?.Cancel()
    End Sub

    Friend Function CanDiscard() As Boolean
        If Saving Then
            Hint("正在保存日志，请稍候。", HintType.Blue)
            Return False
        End If
        If Original Is Nothing OrElse Editor.Text = Original Then Return True
        Return MyMsgBox("日志有尚未另存的修改。放弃这些修改吗？", "未保存的日志", "放弃修改", "继续编辑", IsWarn:=True) = 1
    End Function

    Public Sub Refresh() Implements IRefreshable.Refresh
        If CanDiscard() Then LoadLog()
    End Sub
    Private Sub Reload() Handles BtnReload.Click
        Refresh()
    End Sub
    Private Sub LoadFullText() Handles BtnFull.Click
        If Not CanDiscard() Then Return
        FullText = True
        LoadLog()
    End Sub
    Private Async Sub LoadLog() Handles Me.Loaded
        Cleanup()
        Original = Nothing
        Editor.IsReadOnly = True
        Editor.Clear()
        LabInfo.Text = ""
        LabPosition.Text = ""
        LabStatus.Text = "正在读取日志……"
        LabStatus.Visibility = Visibility.Visible
        BtnSave.IsEnabled = False
        BtnAi.IsEnabled = False
        BtnFull.Visibility = Visibility.Collapsed
        Using Pending As New CancellationTokenSource
            Reading = Pending
            Try
                Dim Snapshot = Await Task.Run(Function() DstGameLogs.ReadSnapshot(Entry.FullPath, Pending.Token, FullText))
                If Pending.IsCancellationRequested Then Return
                Editor.IsUndoEnabled = False
                Editor.Text = Snapshot.Text
                Editor.IsUndoEnabled = True
                Original = Editor.Text
                BtnFull.Visibility = Snapshot.CanLoadFull.ToVisibility()
                Description = If(Snapshot.Truncated, $"仅载入末尾 {If(FullText, 16, 2)} MiB · 完整原件请从列表另存   |   ", "") &
                              Snapshot.Charset & "   ·   " & If(Entry.IsCrash, "崩溃报告", "游戏日志")
                LabInfo.Text = Description
                Editor.IsReadOnly = False
                BtnSave.IsEnabled = Not Saving
                BtnAi.IsEnabled = Not PreparingAi AndAlso Editor.Text.Length > 0
                LabStatus.Visibility = Visibility.Collapsed
                Await Dispatcher.InvokeAsync(
                    Sub()
                        If Pending.IsCancellationRequested Then Return
                        Editor.CaretIndex = Editor.Text.Length
                        Editor.ScrollToEnd()
                        Editor.ScrollToHorizontalOffset(0)
                        UpdatePosition()
                        StartSearch()
                    End Sub, Windows.Threading.DispatcherPriority.Loaded)
            Catch ex As OperationCanceledException
                Return
            Catch ex As Exception
                If Not Pending.IsCancellationRequested Then
                    LabStatus.Text = "读取失败：" & ex.Message
                    LabStatus.Visibility = Visibility.Visible
                End If
            Finally
                If Reading Is Pending Then Reading = Nothing
            End Try
        End Using
    End Sub

    Private Sub OpenFolder() Handles BtnOpen.Click
        OpenExplorer(Entry.FullPath)
    End Sub

    Private Async Sub AskAi() Handles BtnAi.Click
        If PreparingAi OrElse Original Is Nothing Then Return
        If String.IsNullOrWhiteSpace(Editor.Text) Then
            Hint("日志没有可分析的内容。", HintType.Blue)
            Return
        End If
        PreparingAi = True
        BtnAi.IsEnabled = False
        Try
            Dim Version = If(InstanceName, DstAi.GameVersionText)
            Dim Kind = If(Entry.IsCrash, "崩溃报告", "游戏日志")
            Dim Prompt = $"我在游玩 {Version} 时遇到了问题。请分析附件中的{Kind}，找出可能的原因并给出解决办法。"
            If Not DstAi.IsEnabled OrElse Not DstDeepseekCe.IsInstalled Then
                '沿用统一入口的启用、安装引导，此时不生成日志副本。
                DstAi.Ask(Prompt)
                Return
            End If
            '传递点击时的文本快照，不能把用户已经删掉的信息从原日志里重新带回去。
            Dim Content = Editor.Text
            Dim Attachment = Await Task.Run(Function() WriteAiAttachment(RequestTaskTempFolder(), Content))
            If IsLoaded Then DstAi.Ask(Prompt, {Attachment}, Search:=True, Thinking:=True)
        Catch ex As Exception
            Logger.Error(ex, "询问 AI 失败", LogBehavior.Toast)
        Finally
            PreparingAi = False
            BtnAi.IsEnabled = Original IsNot Nothing AndAlso Editor.Text.Length > 0
        End Try
    End Sub

    Private Function WriteAiAttachment(Folder As String, Content As String) As String
        Dim Target = Path.Combine(Folder, If(Entry.IsCrash, "crash-report.txt", "game-log.txt"))
        FileUtils.Write(Target, Content, Encoding.UTF8)
        Return Target
    End Function

    Private Async Sub Save() Handles BtnSave.Click
        If Saving OrElse Original Is Nothing Then Return
        Dim Content = Editor.Text
        Saving = True
        BtnSave.IsEnabled = False
        BtnReload.IsEnabled = False
        If Await PageInstanceLogs.SaveCopy(Entry, Content) AndAlso Original IsNot Nothing Then
            Original = Content
            UpdateInfo()
        End If
        Saving = False
        BtnReload.IsEnabled = True
        BtnSave.IsEnabled = Original IsNot Nothing
    End Sub

    Private Sub UpdatePosition() Handles Editor.SelectionChanged
        If Original Is Nothing Then Return
        Dim Index = Editor.SelectionStart
        Dim Line = Editor.GetLineIndexFromCharacterIndex(Index)
        If Line < 0 Then Return
        LabPosition.Text = $"行 {Line + 1}，列 {Index - Editor.GetCharacterIndexFromLineIndex(Line) + 1}"
    End Sub
    Private Sub UpdateInfo()
        LabInfo.Text = If(Editor.Text = Original, "", "已修改 · 请另存为   |   ") & Description
    End Sub
    Private Sub Edited() Handles Editor.TextChanged
        If Original IsNot Nothing Then UpdateInfo()
        BtnAi.IsEnabled = Original IsNot Nothing AndAlso Not PreparingAi AndAlso Editor.Text.Length > 0
        StartSearch(False)
    End Sub
    Private Sub QueryChanged() Handles FindBox.TextChanged
        StartSearch()
    End Sub
    Private Async Sub StartSearch(Optional Jump As Boolean = True)
        Searching?.Cancel()
        Highlights.Hits = New List(Of Integer)
        Highlights.SelectedHit = -1
        Highlights.InvalidateVisual()
        Current = -1
        BtnPrev.IsEnabled = False
        BtnNext.IsEnabled = False
        LabMatches.Text = ""
        Dim Word = FindBox.Text
        If Original Is Nothing OrElse Word = "" Then Return
        Using Pending As New CancellationTokenSource
            Searching = Pending
            Try
                Await Task.Delay(150, Pending.Token)
                Dim Content = Editor.Text
                Dim Found = Await Task.Run(Function() DstGameLogs.FindAll(Content, Word, Pending.Token))
                If Pending.IsCancellationRequested Then Return
                Highlights.Hits = Found
                Highlights.WordLength = Word.Length
                Highlights.InvalidateVisual()
                BtnNext.IsEnabled = Found.Count > 0
                BtnPrev.IsEnabled = Found.Count > 0
                LabMatches.Text = If(Found.Count = 0, "无匹配", $"共 {Found.Count} 处")
                If Jump Then MoveMatch(1)
            Catch ex As OperationCanceledException
                Return
            Finally
                If Searching Is Pending Then Searching = Nothing
            End Try
        End Using
    End Sub
    Private Sub MoveMatch(Direction As Integer)
        Dim Found = Highlights.Hits
        If Found.Count = 0 Then Return
        If Current < 0 Then
            Current = If(Direction > 0, 0, Found.Count - 1)
        Else
            Current = (Current + Direction + Found.Count) Mod Found.Count
        End If
        Dim Index = Found(Current)
        Highlights.SelectedHit = Current
        Highlights.InvalidateVisual()
        LabMatches.Text = $"{Current + 1} / {Found.Count}"
        Editor.Select(Index, Highlights.WordLength)
        Dim Line = Editor.GetLineIndexFromCharacterIndex(Index)
        If Line < Editor.GetFirstVisibleLineIndex() OrElse Line > Editor.GetLastVisibleLineIndex() Then
            Editor.ScrollToLine(Math.Max(0, Line - 3))
        End If
        Dim Bounds = Editor.GetRectFromCharacterIndex(Index)
        If Not Bounds.IsEmpty AndAlso (Bounds.Left < 0 OrElse Bounds.Left > Editor.ViewportWidth - 60) Then
            Editor.ScrollToHorizontalOffset(Math.Max(0, Editor.HorizontalOffset + Bounds.Left - 60))
        End If
    End Sub
    Private Sub PreviousMatch() Handles BtnPrev.Click
        MoveMatch(-1)
    End Sub
    Private Sub NextMatch() Handles BtnNext.Click
        MoveMatch(1)
    End Sub
    Private Sub Shortcut(sender As Object, e As KeyEventArgs) Handles Me.PreviewKeyDown
        If e.Key = Key.F AndAlso Keyboard.Modifiers = ModifierKeys.Control Then
            FindBox.Focus()
            FindBox.SelectAll()
        ElseIf e.Key = Key.S AndAlso Keyboard.Modifiers = ModifierKeys.Control Then
            Save()
        ElseIf e.Key = Key.F3 OrElse (e.Key = Key.Enter AndAlso FindBox.IsKeyboardFocusWithin) Then
            MoveMatch(If(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift), -1, 1))
        Else
            Return
        End If
        e.Handled = True
    End Sub
End Class

''' <summary>原生文本框负责排版和编辑，只给可见行绘制带颜色的字形，不创建整篇富文本。</summary>
Public Class LogHighlightLayer
    Inherits FrameworkElement
    Friend Editor As TextBox
    Friend Hits As New List(Of Integer)
    Friend WordLength As Integer
    Friend SelectedHit As Integer = -1
    Private Shared ReadOnly LightColors As New Dictionary(Of String, Brush) From {
        {"Time", Brushes.DimGray}, {"Info", Brushes.DarkGreen}, {"Warn", Brushes.SaddleBrown},
        {"Error", Brushes.Crimson}, {"Code", Brushes.SlateBlue}}
    Private Shared ReadOnly DarkColors As New Dictionary(Of String, Brush) From {
        {"Time", Brushes.LightSteelBlue}, {"Info", Brushes.MediumAquamarine}, {"Warn", Brushes.Orange},
        {"Error", Brushes.LightCoral}, {"Code", Brushes.Plum}}
    Private Shared ReadOnly MatchBrush As New SolidColorBrush(Color.FromArgb(85, 255, 208, 24))
    Private Shared ReadOnly ActiveMatch As New Pen(Brushes.DarkOrange, 1.5)

    Protected Overrides Sub OnRender(Dc As DrawingContext)
        MyBase.OnRender(Dc)
        If Editor Is Nothing OrElse Editor.Text.Length = 0 Then Return
        If Not Editor.IsArrangeValid Then
            Dispatcher.InvokeAsync(AddressOf InvalidateVisual, Windows.Threading.DispatcherPriority.Loaded)
            Return
        End If
        Dim First = Editor.GetFirstVisibleLineIndex(), Last = Editor.GetLastVisibleLineIndex()
        If First < 0 OrElse Last < First Then Return
        Dim Foreground = TextElement.GetForeground(Me)
        Dim Colors = If(ModTheme.IsHighContrast OrElse ModTheme.Appearance = AppearanceStyle.Indra OrElse DstDarkMode, DarkColors, LightColors)
        Dim Face As New Typeface(Editor.FontFamily, Editor.FontStyle, Editor.FontWeight, Editor.FontStretch)
        Dim Dpi = VisualTreeHelper.GetDpi(Editor).PixelsPerDip
        Dim Culture = Editor.Language.GetSpecificCulture()
        Dc.PushClip(New RectangleGeometry(New Rect(0, 0, Editor.ViewportWidth + 4, Editor.ViewportHeight + 2)))
        For Line = First To Last
            Dim Start = Editor.GetCharacterIndexFromLineIndex(Line)
            Dim Length = Editor.GetLineLength(Line)
            If Length <= 0 Then Continue For
            '极长的单行（例如转储的 NBT）只解析横向可见的部分。
            If Length > 4096 Then
                Dim Top = Editor.GetRectFromCharacterIndex(Start).Top
                Dim Left = Editor.GetCharacterIndexFromPoint(New Point(1, Math.Max(1, Top + 1)), True)
                Dim Offset = Math.Max(0, Math.Min(Length, Left - Start - 256))
                Start += Offset
                Length = Math.Min(Length - Offset, 4096)
            End If
            Dim Hit = Hits.BinarySearch(Start)
            If Hit < 0 Then Hit = Not Hit
            While Hit < Hits.Count AndAlso Hits(Hit) < Start + Length
                DrawSearchMatch(Dc, Hits(Hit), WordLength, If(Hit = SelectedHit, ActiveMatch, Nothing))
                Hit += 1
            End While
            '制表符宽度由 TextBox 决定，逐段使用原文的实际坐标以保持光标对齐。
            For Each Segment As String In Editor.Text.Substring(Start, Length).TrimEnd(ChrW(13), ChrW(10)).Split(ChrW(9))
                If Segment.Length > 0 Then
                    Dim Origin = Editor.GetRectFromCharacterIndex(Start)
                    If Origin.Left > ActualWidth Then Exit For
                    If Not Origin.IsEmpty Then
                        Dim Row As New FormattedText(Segment, Culture, Editor.FlowDirection,
                            Face, Editor.FontSize, Foreground, Nothing, TextFormattingMode.Display, Dpi)
                        For Each Part As Match In DstGameLogs.Tokens.Matches(Segment)
                            For Each TokenColor In Colors
                                If Not Part.Groups(TokenColor.Key).Success Then Continue For
                                Row.SetForegroundBrush(TokenColor.Value, Part.Index, Part.Length)
                                Exit For
                            Next
                        Next
                        Dc.DrawText(Row, Origin.TopLeft)
                    End If
                End If
                Start += Segment.Length + 1
            Next
        Next
        Dc.Pop()
    End Sub

    Private Sub DrawSearchMatch(Dc As DrawingContext, Index As Integer, Length As Integer, Outline As Pen)
        Dim A = Editor.GetRectFromCharacterIndex(Index)
        If A.IsEmpty OrElse A.Left > ActualWidth Then Return
        Dim B = Editor.GetRectFromCharacterIndex(Index + Length - 1, True)
        If B.IsEmpty OrElse B.Right < 0 OrElse B.Right <= A.Left Then Return
        Dc.DrawRoundedRectangle(MatchBrush, Outline, New Rect(A.Left, A.Top, B.Right - A.Left, A.Height), 2, 2)
    End Sub
End Class
