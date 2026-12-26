Imports System.Windows.Media.Media3D
Imports System.Windows.Threading
Imports Drawing = System.Drawing
Imports Drawing2D = System.Drawing.Drawing2D

''' <summary>
''' 皮肤 3D 预览控件。
''' <para>
''' 用 Viewport3D 拼出 Minecraft 的方块人：头、身体、双臂、双腿，并绘制第二层（帽子、外套等）。
''' 每个面单独使用一张 ImageBrush，把它裁到皮肤图集对应的区域。
''' 鼠标左键拖动旋转，滚轮缩放；支持站立、走路、跑步、挥手等动作。
''' </para>
''' </summary>
Public Class MySkin3D
    Inherits Grid

    Private ReadOnly View As New Viewport3D
    Private ReadOnly ModelRoot As New ModelVisual3D
    Private ReadOnly YawRotation As New AxisAngleRotation3D(New Vector3D(0, 1, 0), -24)
    Private ReadOnly PitchRotation As New AxisAngleRotation3D(New Vector3D(1, 0, 0), 6)
    Private ReadOnly Camera As New PerspectiveCamera

    Private _yaw As Double = -24
    Private _pitch As Double = 6
    Private _distance As Double = 58
    '相机距离：默认 58，缩到 32 可查看脸部/贴图细节，退到 120 可完整观察放大后的姿态。
    Private Const MinZoomDistance As Double = 32
    Private Const MaxZoomDistance As Double = 120
    Private Const ZoomFactorPerNotch As Double = 0.88

    ''' <summary>
    ''' 贴图先按最近邻放大若干倍再交给 3D 采样，避免线性过滤把像素皮肤糊成一团。
    ''' </summary>
    Private Const PreviewTextureScale As Integer = 8

    '骨骼分组：每个部位单独变换，才能做出摆臂、迈步等动作
    Private ReadOnly RootGroup As New Model3DGroup
    Private ReadOnly LeanGroup As New Model3DGroup
    Private ReadOnly PoseRoot As New Model3DGroup
    Private ReadOnly HeadGroup As New Model3DGroup
    Private ReadOnly BodyGroup As New Model3DGroup
    Private ReadOnly RightArmGroup As New Model3DGroup
    Private ReadOnly LeftArmGroup As New Model3DGroup
    Private ReadOnly RightLegGroup As New Model3DGroup
    Private ReadOnly LeftLegGroup As New Model3DGroup

    '第二层（帽子、外套等）单独成组，便于整体开关
    Private ReadOnly HeadOverlayGroup As New Model3DGroup
    Private ReadOnly BodyOverlayGroup As New Model3DGroup
    Private ReadOnly RightArmOverlayGroup As New Model3DGroup
    Private ReadOnly LeftArmOverlayGroup As New Model3DGroup
    Private ReadOnly RightLegOverlayGroup As New Model3DGroup
    Private ReadOnly LeftLegOverlayGroup As New Model3DGroup
    ''' <summary>被关闭的外层部位。</summary>
    Private ReadOnly HiddenOverlayParts As New HashSet(Of OverlayPart)

    '各关节的旋转
    Private ReadOnly HeadNod As New AxisAngleRotation3D(New Vector3D(1, 0, 0), 0)
    Private ReadOnly RightArmSwing As New AxisAngleRotation3D(New Vector3D(1, 0, 0), 0)
    Private ReadOnly LeftArmSwing As New AxisAngleRotation3D(New Vector3D(1, 0, 0), 0)
    Private ReadOnly RightArmLift As New AxisAngleRotation3D(New Vector3D(0, 0, 1), 0)
    Private ReadOnly RightLegSwing As New AxisAngleRotation3D(New Vector3D(1, 0, 0), 0)
    Private ReadOnly LeftLegSwing As New AxisAngleRotation3D(New Vector3D(1, 0, 0), 0)
    Private ReadOnly BodyLean As New AxisAngleRotation3D(New Vector3D(1, 0, 0), 0)
    Private ReadOnly PoseTranslate As New TranslateTransform3D()

    '动作驱动
    Private ReadOnly ActionTimer As New DispatcherTimer With {.Interval = TimeSpan.FromMilliseconds(16)}
    Private ReadOnly ActionClock As Stopwatch = Stopwatch.StartNew()
    Private LastActionTick As TimeSpan = TimeSpan.Zero
    Private _action As PreviewAction = PreviewAction.Idle

    '平滑后的当前姿态角度
    Private _rightArmAngle As Double
    Private _leftArmAngle As Double
    Private _rightLegAngle As Double
    Private _leftLegAngle As Double
    Private _rightArmLiftAngle As Double
    Private _headAngle As Double
    Private _leanAngle As Double
    Private _bobOffset As Double

    ''' <summary>
    ''' 预览动作。
    ''' </summary>
    Public Enum PreviewAction
        ''' <summary>站立。</summary>
        Idle
        ''' <summary>走路。</summary>
        Walk
        ''' <summary>跑步。</summary>
        Run
        ''' <summary>挥手。</summary>
        Wave
    End Enum

    ''' <summary>
    ''' 可以单独开关的外层部位。
    ''' </summary>
    Public Enum OverlayPart
        Head
        Body
        RightArm
        LeftArm
        RightLeg
        LeftLeg
    End Enum

    Private IsDragging As Boolean
    Private DragStart As Point
    Private StartYaw As Double
    Private StartPitch As Double

    ''' <summary>
    ''' 当前是否没有加载皮肤。
    ''' </summary>
    Public ReadOnly Property IsEmpty As Boolean
        Get
            Return ModelRoot.Content Is Nothing
        End Get
    End Property

    Public Sub New()
        ClipToBounds = True
        Background = Brushes.Transparent

        View.IsHitTestVisible = False
        View.Camera = Camera
        Children.Add(View)

        '模型：先绕 Y 轴旋转，再绕屏幕 X 轴俯仰
        Dim Transform As New Transform3DGroup
        Transform.Children.Add(New RotateTransform3D(YawRotation))
        Transform.Children.Add(New RotateTransform3D(PitchRotation))
        ModelRoot.Transform = Transform
        View.Children.Add(ModelRoot)

        '灯光：环境光保证暗面不会全黑，两盏平行光让各个方向都有层次
        Dim Lights As New Model3DGroup
        Lights.Children.Add(New AmbientLight(Color.FromRgb(70, 70, 70)))
        Lights.Children.Add(New DirectionalLight(Color.FromRgb(220, 220, 220), New Vector3D(-0.45, -0.6, -1)))
        Lights.Children.Add(New DirectionalLight(Color.FromRgb(70, 70, 70), New Vector3D(0.7, 0.2, 1)))
        View.Children.Add(New ModelVisual3D With {.Content = Lights})

        '骨骼层级：Root → 前倾 → 上下浮动 → 各部位
        RootGroup.Children.Add(LeanGroup)
        LeanGroup.Transform = New RotateTransform3D(BodyLean, New Point3D(0, -16, 0))
        LeanGroup.Children.Add(PoseRoot)
        PoseRoot.Transform = PoseTranslate
        PoseRoot.Children.Add(HeadGroup)
        PoseRoot.Children.Add(BodyGroup)
        PoseRoot.Children.Add(RightArmGroup)
        PoseRoot.Children.Add(LeftArmGroup)
        PoseRoot.Children.Add(RightLegGroup)
        PoseRoot.Children.Add(LeftLegGroup)
        HeadGroup.Transform = New RotateTransform3D(HeadNod, New Point3D(0, 8, 0))
        RightArmGroup.Transform = MakeLimbTransform(RightArmSwing, RightArmLift, -4, 8)
        LeftArmGroup.Transform = MakeLimbTransform(LeftArmSwing, Nothing, 4, 8)
        RightLegGroup.Transform = New RotateTransform3D(RightLegSwing, New Point3D(-2, -4, 0))
        LeftLegGroup.Transform = New RotateTransform3D(LeftLegSwing, New Point3D(2, -4, 0))

        UpdateCamera()
        Cursor = Cursors.Hand

        AddHandler MouseLeftButtonDown, AddressOf SkinMouseDown
        AddHandler MouseMove, AddressOf SkinMouseMove
        AddHandler MouseLeftButtonUp, AddressOf SkinMouseUp
        AddHandler LostMouseCapture, Sub()
                                         IsDragging = False
                                         Cursor = Cursors.Hand
                                     End Sub
        AddHandler MouseWheel, AddressOf SkinMouseWheel

        '动作计时器：只在可见时运行
        AddHandler ActionTimer.Tick, AddressOf ActionTick
        AddHandler Loaded, Sub()
                               If IsVisible Then ActionTimer.Start()
                           End Sub
        AddHandler Unloaded, Sub() ActionTimer.Stop()
        AddHandler IsVisibleChanged, Sub()
                                         If IsVisible AndAlso IsLoaded Then
                                             ActionTimer.Start()
                                         Else
                                             ActionTimer.Stop()
                                         End If
                                     End Sub
    End Sub

    Private Shared Function MakeLimbTransform(Swing As AxisAngleRotation3D, Lift As AxisAngleRotation3D,
                                              X As Double, Y As Double) As Transform3DGroup
        Dim Result As New Transform3DGroup
        Result.Children.Add(New RotateTransform3D(Swing, New Point3D(X, Y, 0)))
        If Lift IsNot Nothing Then Result.Children.Add(New RotateTransform3D(Lift, New Point3D(X, Y, 0)))
        Return Result
    End Function

    ''' <summary>
    ''' 设置预览动作。切换时会自动平滑过渡。
    ''' </summary>
    Public Sub SetAction(Value As PreviewAction)
        _action = Value
    End Sub

    ''' <summary>
    ''' 某个部位的外层当前是否显示。
    ''' </summary>
    Public Function IsOverlayVisible(Part As OverlayPart) As Boolean
        Return Not HiddenOverlayParts.Contains(Part)
    End Function

    ''' <summary>
    ''' 显示或隐藏某个部位的外层。
    ''' </summary>
    Public Sub SetOverlayVisible(Part As OverlayPart, Visible As Boolean)
        If Visible Then
            HiddenOverlayParts.Remove(Part)
        Else
            HiddenOverlayParts.Add(Part)
        End If
        ApplyOverlayVisibility()
    End Sub

    ''' <summary>
    ''' 一次性显示或隐藏所有外层。
    ''' </summary>
    Public Sub SetAllOverlayVisible(Visible As Boolean)
        HiddenOverlayParts.Clear()
        If Not Visible Then
            For Each Part As OverlayPart In {OverlayPart.Head, OverlayPart.Body, OverlayPart.RightArm,
                                             OverlayPart.LeftArm, OverlayPart.RightLeg, OverlayPart.LeftLeg}
                HiddenOverlayParts.Add(Part)
            Next
        End If
        ApplyOverlayVisibility()
    End Sub

    ''' <summary>
    ''' 按当前开关状态，把第二层挂到对应部位上或摘下来。
    ''' </summary>
    Private Sub ApplyOverlayVisibility()
        SetOverlayAttached(HeadGroup, HeadOverlayGroup, IsOverlayVisible(OverlayPart.Head))
        SetOverlayAttached(BodyGroup, BodyOverlayGroup, IsOverlayVisible(OverlayPart.Body))
        SetOverlayAttached(RightArmGroup, RightArmOverlayGroup, IsOverlayVisible(OverlayPart.RightArm))
        SetOverlayAttached(LeftArmGroup, LeftArmOverlayGroup, IsOverlayVisible(OverlayPart.LeftArm))
        SetOverlayAttached(RightLegGroup, RightLegOverlayGroup, IsOverlayVisible(OverlayPart.RightLeg))
        SetOverlayAttached(LeftLegGroup, LeftLegOverlayGroup, IsOverlayVisible(OverlayPart.LeftLeg))
    End Sub

    Private Shared Sub SetOverlayAttached(Parent As Model3DGroup, Child As Model3DGroup, Visible As Boolean)
        If Visible Then
            If Parent.Children.IndexOf(Child) < 0 Then Parent.Children.Add(Child)
        ElseIf Parent.Children.IndexOf(Child) >= 0 Then
            Parent.Children.Remove(Child)
        End If
    End Sub

#Region "视角"

    Private Sub UpdateCamera()
        Camera.Position = New Point3D(0, 0, _distance)
        Camera.LookDirection = New Vector3D(0, 0, -1)
        Camera.UpDirection = New Vector3D(0, 1, 0)
        Camera.FieldOfView = 36
    End Sub

    Private Sub SkinMouseDown(sender As Object, e As MouseButtonEventArgs)
        IsDragging = True
        DragStart = e.GetPosition(Me)
        StartYaw = _yaw
        StartPitch = _pitch
        CaptureMouse()
        Cursor = Cursors.SizeAll
        e.Handled = True
    End Sub

    Private Sub SkinMouseMove(sender As Object, e As MouseEventArgs)
        If Not IsDragging Then Return
        Dim Position As Point = e.GetPosition(Me)
        _yaw = StartYaw + (Position.X - DragStart.X) * 0.55
        _pitch = Math.Max(-35, Math.Min(35, StartPitch - (Position.Y - DragStart.Y) * 0.35))
        YawRotation.Angle = _yaw
        PitchRotation.Angle = _pitch
    End Sub

    Private Sub SkinMouseUp(sender As Object, e As MouseButtonEventArgs)
        If Not IsDragging Then Return
        IsDragging = False
        ReleaseMouseCapture()
        Cursor = Cursors.Hand
    End Sub

    ''' <summary>
    ''' 按滚轮增量缩放 3D 预览。向上滚每格拉近约 12%，向下滚等比例推远；支持高精度滚轮的细小增量。
    ''' </summary>
    Public Sub ZoomByWheel(Delta As Integer)
        If Delta = 0 Then Return
        Dim Notches As Double = Math.Max(-20, Math.Min(20, Delta / 120.0))
        _distance = Math.Max(MinZoomDistance, Math.Min(MaxZoomDistance, _distance * Math.Pow(ZoomFactorPerNotch, Notches)))
        UpdateCamera()
    End Sub

    Private Sub SkinMouseWheel(sender As Object, e As MouseWheelEventArgs)
        If e.Handled Then Return
        ZoomByWheel(e.Delta)
        e.Handled = True
    End Sub

#End Region

#Region "动作"

    ''' <summary>
    ''' 逐帧计算目标姿态，再平滑逼近，避免切换动作时突然跳变。
    ''' </summary>
    Private Sub ActionTick(sender As Object, e As EventArgs)
        Dim NowTime As TimeSpan = ActionClock.Elapsed
        Dim Delta As Double = Math.Min(0.05, (NowTime - LastActionTick).TotalSeconds)
        LastActionTick = NowTime
        If ModelRoot.Content Is Nothing Then Return

        Dim T As Double = NowTime.TotalSeconds
        Dim RightArm As Double = 0, LeftArm As Double = 0
        Dim RightLeg As Double = 0, LeftLeg As Double = 0
        Dim ArmLift As Double = 0
        Dim Head As Double = 0
        Dim Lean As Double = 0
        Dim Bob As Double = 0

        Select Case _action
            Case PreviewAction.Idle
                RightArm = Math.Sin(T * 1.6) * 3
                LeftArm = Math.Sin(T * 1.6 + 0.6) * 2.5
                Head = Math.Sin(T * 0.9) * 1.2
                Bob = Math.Sin(T * 1.6) * 0.06
            Case PreviewAction.Walk
                Dim Phase As Double = T * 6.0
                RightLeg = Math.Sin(Phase) * 30
                LeftLeg = -RightLeg
                RightArm = -RightLeg * 0.8
                LeftArm = -RightArm
                Head = 1.5
                Bob = 0.12 - Math.Abs(Math.Sin(Phase)) * 0.24
            Case PreviewAction.Run
                Dim Phase As Double = T * 9.0
                RightLeg = Math.Sin(Phase) * 48
                LeftLeg = -RightLeg
                RightArm = -Math.Sin(Phase) * 42
                LeftArm = -RightArm
                Head = -4
                Lean = 8
                Bob = 0.2 - Math.Abs(Math.Sin(Phase)) * 0.4
            Case PreviewAction.Wave
                ArmLift = -145 + Math.Sin(T * 7) * 10
                RightArm = -8
                LeftArm = Math.Sin(T * 1.6) * 3
                Head = Math.Sin(T * 2.2) * 3
                Bob = Math.Sin(T * 3) * 0.05
        End Select

        Dim K As Double = Math.Min(1, Delta * 12)
        _rightArmAngle += (RightArm - _rightArmAngle) * K
        _leftArmAngle += (LeftArm - _leftArmAngle) * K
        _rightLegAngle += (RightLeg - _rightLegAngle) * K
        _leftLegAngle += (LeftLeg - _leftLegAngle) * K
        _rightArmLiftAngle += (ArmLift - _rightArmLiftAngle) * K
        _headAngle += (Head - _headAngle) * K
        _leanAngle += (Lean - _leanAngle) * K
        _bobOffset += (Bob - _bobOffset) * K

        RightArmSwing.Angle = _rightArmAngle
        LeftArmSwing.Angle = _leftArmAngle
        RightLegSwing.Angle = _rightLegAngle
        LeftLegSwing.Angle = _leftLegAngle
        RightArmLift.Angle = _rightArmLiftAngle
        HeadNod.Angle = _headAngle
        BodyLean.Angle = _leanAngle
        PoseTranslate.OffsetY = _bobOffset
    End Sub

#End Region

#Region "加载模型"

    ''' <summary>
    ''' 清空预览。
    ''' </summary>
    Public Sub ClearSkin()
        ModelRoot.Content = Nothing
    End Sub

    ''' <summary>
    ''' 加载并显示一张皮肤。
    ''' </summary>
    Public Sub SetSkin(FilePath As String, Slim As Boolean)
        Try
            Dim Bitmap As New MyBitmap(FilePath)
            BuildModel(Bitmap.Pic, Slim)
        Catch ex As Exception
            Logger.Warn(ex, "载入皮肤 3D 预览失败")
            ClearSkin()
        End Try
    End Sub

    Private Sub BuildModel(Bitmap As Drawing.Bitmap, Slim As Boolean)
        Dim IsOld As Boolean = Bitmap.Height < 64
        Dim ArmX As Double = If(Slim, 7, 8)
        Dim ArmWidth As Double = If(Slim, 3, 4)
        '放大贴图，让 3D 的线性采样仍能保持像素边缘清晰
        Dim Texture As ImageSource = UpscaleNearest(Bitmap, PreviewTextureScale)

        '先清空上一次模型的各个部位
        HeadGroup.Children.Clear()
        BodyGroup.Children.Clear()
        RightArmGroup.Children.Clear()
        LeftArmGroup.Children.Clear()
        RightLegGroup.Children.Clear()
        LeftLegGroup.Children.Clear()
        HeadOverlayGroup.Children.Clear()
        BodyOverlayGroup.Children.Clear()
        RightArmOverlayGroup.Children.Clear()
        LeftArmOverlayGroup.Children.Clear()
        RightLegOverlayGroup.Children.Clear()
        LeftLegOverlayGroup.Children.Clear()

        '内层
        AddBox(BodyGroup, Texture, Bitmap, -4, -4, -2, 4, 8, 2, BodyRects(), False)
        AddBox(HeadGroup, Texture, Bitmap, -4, 8, -4, 4, 16, 4, HeadRects(), False)
        AddBox(RightArmGroup, Texture, Bitmap, -ArmX, -4, -2, -ArmWidth, 8, 2, RightArmRects(), False)
        AddBox(LeftArmGroup, Texture, Bitmap, ArmWidth, -4, -2, ArmX, 8, 2, LeftArmRects(IsOld), False)
        AddBox(RightLegGroup, Texture, Bitmap, -4, -16, -2, 0, -4, 2, RightLegRects(), False)
        AddBox(LeftLegGroup, Texture, Bitmap, 0, -16, -2, 4, -4, 2, LeftLegRects(IsOld), False)

        '第二层（帽子、外套、袖子、裤腿）。旧版 64×32 只有帽子层。
        AddBox(HeadOverlayGroup, Texture, Bitmap, -4.5, 7.5, -4.5, 4.5, 16.5, 4.5, HatRects(), True)
        If Not IsOld Then
            AddBox(BodyOverlayGroup, Texture, Bitmap, -4.5, -4.5, -2.5, 4.5, 8.5, 2.5, BodyOverlayRects(), True)
            AddBox(RightArmOverlayGroup, Texture, Bitmap, -ArmX - 0.5, -4.5, -2.5, -ArmWidth + 0.5, 8.5, 2.5, RightArmOverlayRects(), True)
            AddBox(LeftArmOverlayGroup, Texture, Bitmap, ArmWidth - 0.5, -4.5, -2.5, ArmX + 0.5, 8.5, 2.5, LeftArmOverlayRects(), True)
            AddBox(RightLegOverlayGroup, Texture, Bitmap, -4.5, -16.5, -2.5, 0.5, -3.5, 2.5, RightLegOverlayRects(), True)
            AddBox(LeftLegOverlayGroup, Texture, Bitmap, -0.5, -16.5, -2.5, 4.5, -3.5, 2.5, LeftLegOverlayRects(), True)
        End If
        ApplyOverlayVisibility()

        ModelRoot.Content = RootGroup
    End Sub

    ''' <summary>
    ''' 用像素复制把皮肤放大，保持像素风。
    ''' <para>
    ''' 不用 RenderTargetBitmap：它在高 DPI 下会做一次重采样，反而把像素糊掉。
    ''' 这里交给 GDI+ 做严格最近邻放大，再转成 WPF 图片。
    ''' </para>
    ''' </summary>
    Private Shared Function UpscaleNearest(Bitmap As Drawing.Bitmap, Scale As Integer) As ImageSource
        Dim DstWidth As Integer = Bitmap.Width * Scale
        Dim DstHeight As Integer = Bitmap.Height * Scale
        Using Dst As New Drawing.Bitmap(DstWidth, DstHeight, Drawing.Imaging.PixelFormat.Format32bppArgb)
            Dst.SetResolution(96, 96)
            Using G As Drawing.Graphics = Drawing.Graphics.FromImage(Dst)
                G.CompositingMode = Drawing2D.CompositingMode.SourceCopy
                G.InterpolationMode = Drawing2D.InterpolationMode.NearestNeighbor
                G.PixelOffsetMode = Drawing2D.PixelOffsetMode.Half
                G.SmoothingMode = Drawing2D.SmoothingMode.None
                G.DrawImage(Bitmap, New Drawing.Rectangle(0, 0, DstWidth, DstHeight),
                            New Drawing.Rectangle(0, 0, Bitmap.Width, Bitmap.Height), Drawing.GraphicsUnit.Pixel)
            End Using
            Dim Result As ImageSource = New MyBitmap(Dst)
            Return Result
        End Using
    End Function

    ''' <summary>
    ''' 生成一张静态 3D 缩略图并保存为 PNG，用于衣柜卡片。
    ''' <para>必须在 UI 线程调用；缩略图不会播放动作，也不会实时更新。</para>
    ''' </summary>
    Public Shared Sub SaveThumbnail(FilePath As String, Slim As Boolean, CachePath As String,
                                    Optional Width As Integer = 150, Optional Height As Integer = 180)
        Dim Preview As New MySkin3D With {.Width = Width, .Height = Height}
        Preview.SetSkin(FilePath, Slim)
        If Preview.IsEmpty Then Throw New Exception("无法生成皮肤预览")
        Dim Host As New Border With {
            .Width = Width,
            .Height = Height,
            .Background = Brushes.Transparent,
            .Child = Preview
        }
        Host.Measure(New Size(Width, Height))
        Host.Arrange(New Rect(0, 0, Width, Height))
        Host.UpdateLayout()

        '按 2 倍分辨率渲染，卡片里缩小显示时更清晰
        Dim Target As New RenderTargetBitmap(Width * 2, Height * 2, 192, 192, PixelFormats.Pbgra32)
        Target.Render(Host)
        Target.Freeze()

        DirectoryUtils.Create(IO.Path.GetDirectoryName(CachePath))
        Dim Encoder As New PngBitmapEncoder()
        Encoder.Frames.Add(BitmapFrame.Create(Target))
        Using Stream = FileUtils.CreateAsStream(CachePath)
            Encoder.Save(Stream)
        End Using
    End Sub

    ''' <summary>
    ''' 添加一个长方体。每个面单独成模型，以便分别裁切皮肤图集的不同区域。
    ''' </summary>
    Private Sub AddBox(Group As Model3DGroup, Source As ImageSource, Bitmap As Drawing.Bitmap,
                       MinX As Double, MinY As Double, MinZ As Double,
                       MaxX As Double, MaxY As Double, MaxZ As Double,
                       Rects As SkinFaceRects, IsOverlay As Boolean)
        '外层中完全透明的面必须跳过：透明面仍会写入深度，会把里面的模型挡成一块空白
        If Not IsOverlay OrElse HasOpaquePixel(Bitmap, Rects.Top) Then
            Group.Children.Add(MakeFace(Source, Rects.Top,
                New Point3D(MinX, MaxY, MaxZ), New Point3D(MaxX, MaxY, MaxZ),
                New Point3D(MaxX, MaxY, MinZ), New Point3D(MinX, MaxY, MinZ)))
        End If
        If Not IsOverlay OrElse HasOpaquePixel(Bitmap, Rects.Bottom) Then
            '底面贴图相对顶面旋转 180°，并翻转绕序，保证正面朝外
            Group.Children.Add(MakeFace(Source, Rects.Bottom,
                New Point3D(MaxX, MinY, MinZ), New Point3D(MinX, MinY, MinZ),
                New Point3D(MinX, MinY, MaxZ), New Point3D(MaxX, MinY, MaxZ), FlipWinding:=True))
        End If
        If Not IsOverlay OrElse HasOpaquePixel(Bitmap, Rects.Right) Then
            Group.Children.Add(MakeFace(Source, Rects.Right,
                New Point3D(MinX, MinY, MinZ), New Point3D(MinX, MinY, MaxZ),
                New Point3D(MinX, MaxY, MaxZ), New Point3D(MinX, MaxY, MinZ)))
        End If
        If Not IsOverlay OrElse HasOpaquePixel(Bitmap, Rects.Left) Then
            Group.Children.Add(MakeFace(Source, Rects.Left,
                New Point3D(MaxX, MinY, MaxZ), New Point3D(MaxX, MinY, MinZ),
                New Point3D(MaxX, MaxY, MinZ), New Point3D(MaxX, MaxY, MaxZ)))
        End If
        If Not IsOverlay OrElse HasOpaquePixel(Bitmap, Rects.Front) Then
            Group.Children.Add(MakeFace(Source, Rects.Front,
                New Point3D(MinX, MinY, MaxZ), New Point3D(MaxX, MinY, MaxZ),
                New Point3D(MaxX, MaxY, MaxZ), New Point3D(MinX, MaxY, MaxZ)))
        End If
        If Not IsOverlay OrElse HasOpaquePixel(Bitmap, Rects.Back) Then
            Group.Children.Add(MakeFace(Source, Rects.Back,
                New Point3D(MaxX, MinY, MinZ), New Point3D(MinX, MinY, MinZ),
                New Point3D(MinX, MaxY, MinZ), New Point3D(MaxX, MaxY, MinZ)))
        End If
    End Sub

    ''' <summary>
    ''' 用皮肤图集中的一块区域生成一个面。
    ''' <para>四个点依次对应贴图的左下、右下、右上、左上。</para>
    ''' </summary>
    Private Shared Function MakeFace(Source As ImageSource, Region As Rect,
                                     P0 As Point3D, P1 As Point3D, P2 As Point3D, P3 As Point3D,
                                     Optional FlipWinding As Boolean = False) As GeometryModel3D
        Dim Indices As Integer() = If(FlipWinding, {0, 3, 2, 0, 2, 1}, {0, 1, 2, 0, 2, 3})
        Dim Mesh As New MeshGeometry3D With {
            .Positions = New Point3DCollection({P0, P1, P2, P3}),
            .TextureCoordinates = New PointCollection({
                New Point(0, 1), New Point(1, 1), New Point(1, 0), New Point(0, 0)}),
            .TriangleIndices = New Int32Collection(Indices)
        }
        Dim Brush As New ImageBrush(Source) With {
            .ViewboxUnits = BrushMappingMode.Absolute,
            .Viewbox = New Rect(Region.X * PreviewTextureScale, Region.Y * PreviewTextureScale,
                                Region.Width * PreviewTextureScale, Region.Height * PreviewTextureScale),
            .ViewportUnits = BrushMappingMode.Absolute,
            .Viewport = New Rect(0, 0, 1, 1),
            .Stretch = Stretch.Fill,
            .TileMode = TileMode.None,
            .AlignmentX = AlignmentX.Left,
            .AlignmentY = AlignmentY.Top
        }
        Brush.Freeze()
        Dim Material As New DiffuseMaterial(Brush)
        Return New GeometryModel3D(Mesh, Material) With {.BackMaterial = Material}
    End Function

    Private Shared Function HasOpaquePixel(Bitmap As Drawing.Bitmap, Region As Rect) As Boolean
        Dim X0 As Integer = Math.Max(0, CInt(Region.X))
        Dim Y0 As Integer = Math.Max(0, CInt(Region.Y))
        Dim X1 As Integer = Math.Min(Bitmap.Width - 1, CInt(Region.X + Region.Width) - 1)
        Dim Y1 As Integer = Math.Min(Bitmap.Height - 1, CInt(Region.Y + Region.Height) - 1)
        For X As Integer = X0 To X1
            For Y As Integer = Y0 To Y1
                If Bitmap.GetPixel(X, Y).A > 8 Then Return True
            Next
        Next
        Return False
    End Function

#End Region

#Region "皮肤图集区域"

    Private Structure SkinFaceRects
        Public Top As Rect
        Public Bottom As Rect
        Public Right As Rect
        Public Front As Rect
        Public Left As Rect
        Public Back As Rect
    End Structure

    Private Shared Function HeadRects() As SkinFaceRects
        Return New SkinFaceRects With {
            .Top = New Rect(8, 0, 8, 8), .Bottom = New Rect(16, 0, 8, 8),
            .Right = New Rect(0, 8, 8, 8), .Front = New Rect(8, 8, 8, 8),
            .Left = New Rect(16, 8, 8, 8), .Back = New Rect(24, 8, 8, 8)}
    End Function

    Private Shared Function BodyRects() As SkinFaceRects
        Return New SkinFaceRects With {
            .Top = New Rect(20, 16, 8, 4), .Bottom = New Rect(28, 16, 8, 4),
            .Right = New Rect(16, 20, 4, 12), .Front = New Rect(20, 20, 8, 12),
            .Left = New Rect(28, 20, 4, 12), .Back = New Rect(32, 20, 8, 12)}
    End Function

    Private Shared Function RightArmRects() As SkinFaceRects
        Return New SkinFaceRects With {
            .Top = New Rect(44, 16, 4, 4), .Bottom = New Rect(48, 16, 4, 4),
            .Right = New Rect(40, 20, 4, 12), .Front = New Rect(44, 20, 4, 12),
            .Left = New Rect(48, 20, 4, 12), .Back = New Rect(52, 20, 4, 12)}
    End Function

    Private Shared Function LeftArmRects(IsOld As Boolean) As SkinFaceRects
        If IsOld Then Return RightArmRects()
        Return New SkinFaceRects With {
            .Top = New Rect(36, 48, 4, 4), .Bottom = New Rect(40, 48, 4, 4),
            .Right = New Rect(32, 52, 4, 12), .Front = New Rect(36, 52, 4, 12),
            .Left = New Rect(40, 52, 4, 12), .Back = New Rect(44, 52, 4, 12)}
    End Function

    Private Shared Function RightLegRects() As SkinFaceRects
        Return New SkinFaceRects With {
            .Top = New Rect(4, 16, 4, 4), .Bottom = New Rect(8, 16, 4, 4),
            .Right = New Rect(0, 20, 4, 12), .Front = New Rect(4, 20, 4, 12),
            .Left = New Rect(8, 20, 4, 12), .Back = New Rect(12, 20, 4, 12)}
    End Function

    Private Shared Function LeftLegRects(IsOld As Boolean) As SkinFaceRects
        If IsOld Then Return RightLegRects()
        Return New SkinFaceRects With {
            .Top = New Rect(20, 48, 4, 4), .Bottom = New Rect(24, 48, 4, 4),
            .Right = New Rect(16, 52, 4, 12), .Front = New Rect(20, 52, 4, 12),
            .Left = New Rect(24, 52, 4, 12), .Back = New Rect(28, 52, 4, 12)}
    End Function

    Private Shared Function HatRects() As SkinFaceRects
        Return New SkinFaceRects With {
            .Top = New Rect(40, 0, 8, 8), .Bottom = New Rect(48, 0, 8, 8),
            .Right = New Rect(32, 8, 8, 8), .Front = New Rect(40, 8, 8, 8),
            .Left = New Rect(48, 8, 8, 8), .Back = New Rect(56, 8, 8, 8)}
    End Function

    Private Shared Function BodyOverlayRects() As SkinFaceRects
        Return New SkinFaceRects With {
            .Top = New Rect(36, 32, 8, 4), .Bottom = New Rect(44, 32, 8, 4),
            .Right = New Rect(32, 36, 4, 12), .Front = New Rect(36, 36, 8, 12),
            .Left = New Rect(44, 36, 4, 12), .Back = New Rect(48, 36, 8, 12)}
    End Function

    Private Shared Function RightArmOverlayRects() As SkinFaceRects
        Return New SkinFaceRects With {
            .Top = New Rect(44, 32, 4, 4), .Bottom = New Rect(48, 32, 4, 4),
            .Right = New Rect(40, 36, 4, 12), .Front = New Rect(44, 36, 4, 12),
            .Left = New Rect(48, 36, 4, 12), .Back = New Rect(52, 36, 4, 12)}
    End Function

    Private Shared Function LeftArmOverlayRects() As SkinFaceRects
        Return New SkinFaceRects With {
            .Top = New Rect(52, 48, 4, 4), .Bottom = New Rect(56, 48, 4, 4),
            .Right = New Rect(48, 52, 4, 12), .Front = New Rect(52, 52, 4, 12),
            .Left = New Rect(56, 52, 4, 12), .Back = New Rect(60, 52, 4, 12)}
    End Function

    Private Shared Function RightLegOverlayRects() As SkinFaceRects
        Return New SkinFaceRects With {
            .Top = New Rect(4, 32, 4, 4), .Bottom = New Rect(8, 32, 4, 4),
            .Right = New Rect(0, 36, 4, 12), .Front = New Rect(4, 36, 4, 12),
            .Left = New Rect(8, 36, 4, 12), .Back = New Rect(12, 36, 4, 12)}
    End Function

    Private Shared Function LeftLegOverlayRects() As SkinFaceRects
        Return New SkinFaceRects With {
            .Top = New Rect(4, 48, 4, 4), .Bottom = New Rect(8, 48, 4, 4),
            .Right = New Rect(0, 52, 4, 12), .Front = New Rect(4, 52, 4, 12),
            .Left = New Rect(8, 52, 4, 12), .Back = New Rect(12, 52, 4, 12)}
    End Function

#End Region

End Class
