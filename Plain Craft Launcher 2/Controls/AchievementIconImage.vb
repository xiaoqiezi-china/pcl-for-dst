Imports System.Windows.Media.Animation

''' <summary>成就节点与右上角提示共用。资源只解码一次，每个可见实例独立播放。</summary>
Public NotInheritable Class AchievementIconImage
    Inherits Image

    Private Shared ReadOnly Assets As New Dictionary(Of String, IconAsset)
    Private Current As IconAsset

    Private Sub ChangeIcon(sender As Object, e As DependencyPropertyChangedEventArgs) Handles Me.DataContextChanged
        If Current?.Motion IsNot Nothing Then BeginAnimation(SourceProperty, Nothing)
        Current = Nothing
        Source = Nothing
        Dim Item = TryCast(e.NewValue, DstAchievements.Achievement)
        If Item Is Nothing Then Return
        Try
            If Not Assets.TryGetValue(Item.Icon, Current) Then
                Current = New IconAsset(Item.Icon)
                Assets.Add(Item.Icon, Current)
            End If
            Source = Current.Still
            RenderOptions.SetBitmapScalingMode(Me, If(Current.Still.PixelWidth = 16,
                BitmapScalingMode.NearestNeighbor, BitmapScalingMode.HighQuality))
            If IsVisible AndAlso Current.Motion IsNot Nothing Then BeginAnimation(SourceProperty, Current.Motion)
        Catch ex As Exception
            Logger.Warn(ex, "读取成就图标失败：" & Item.Id)
        End Try
    End Sub

    Private Sub UpdatePlayback(sender As Object, e As DependencyPropertyChangedEventArgs) Handles Me.IsVisibleChanged
        If Current?.Motion Is Nothing Then Return
        BeginAnimation(SourceProperty, If(IsVisible, Current.Motion, Nothing))
    End Sub

    Private NotInheritable Class IconAsset
        Public ReadOnly Still As BitmapSource
        Public ReadOnly Motion As ObjectAnimationUsingKeyFrames

        Public Sub New(Path As String)
            Dim Location As New Uri(Path, UriKind.Absolute)
            Select Case IO.Path.GetExtension(Path).ToLowerInvariant()
                Case ".ico"
                    'ICO 第一帧只有 16×16，保留启动器的高清图标。
                    Dim Icon As New IconBitmapDecoder(Location, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad)
                    Still = Icon.Frames.OrderByDescending(Function(F) F.PixelWidth * F.PixelHeight).First()
                Case ".gif"
                    '内嵌 GIF 在打包前已转成全幅帧，不需要在 UI 线程合成差分图。
                    Dim Gif As New GifBitmapDecoder(Location, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad)
                    Still = Gif.Frames(0)
                    Dim Clock As New ObjectAnimationUsingKeyFrames With {.RepeatBehavior = RepeatBehavior.Forever}
                    Dim Elapsed = TimeSpan.Zero
                    For Each Frame In Gif.Frames
                        Dim Metadata = DirectCast(Frame.Metadata, BitmapMetadata)
                        Dim Delay = CInt(Metadata.GetQuery("/grctlext/Delay"))
                        Clock.KeyFrames.Add(New DiscreteObjectKeyFrame(Frame, KeyTime.FromTimeSpan(Elapsed)))
                        Elapsed += TimeSpan.FromMilliseconds(Math.Max(1, Delay) * 10)
                    Next
                    Clock.Duration = New Duration(Elapsed)
                    Timeline.SetDesiredFrameRate(Clock, 20)
                    Clock.Freeze()
                    Motion = Clock
                Case Else
                    Still = BitmapFrame.Create(Location)
            End Select
        End Sub
    End Class
End Class
