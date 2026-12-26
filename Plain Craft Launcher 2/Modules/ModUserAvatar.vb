''' <summary>
''' 主界面“我的”入口的头像素材处理：只负责默认图、正版皮肤脸部裁切与 WPF 解码，不决定登录账号和界面状态。
''' </summary>
Public Module ModUserAvatar

    ''' <summary>主界面头像的来源优先级。</summary>
    Public Enum UserAvatarKind
        DefaultAvatar = 0
        Microsoft = 1
        Qq = 2
    End Enum

    ''' <summary>已登录正版（有账号名）时选正版；否则仅在 QQ 已绑定且有可用 QQ 号时选 QQ；其余用默认头像。</summary>
    Public Function UserAvatarSelectSource(MicrosoftName As String, QqBound As Boolean, Qq As String) As UserAvatarKind
        If Not String.IsNullOrWhiteSpace(MicrosoftName) Then Return UserAvatarKind.Microsoft
        If QqBound AndAlso Not String.IsNullOrWhiteSpace(Qq) Then Return UserAvatarKind.Qq
        Return UserAvatarKind.DefaultAvatar
    End Function

    ''' <summary>没有可用正版或 QQ 头像时使用的内置经典史蒂夫正脸。</summary>
    Public Function UserAvatarDefaultPath() As String
        Return PathImage & "Heads/Steve.png"
    End Function

    ''' <summary>
    ''' 从正版皮肤纹理裁出正脸（含 64×64/高清皮肤的帽子叠加层），最近邻放大到 64×64 PNG。
    ''' 支持旧版 64×32 单层皮肤。任何缺失、损坏或尺寸不符都返回 False，由调用方保留当前默认头像。
    ''' </summary>
    Public Function UserAvatarPrepareMicrosoftFace(TexturePath As String, TargetPath As String) As Boolean
        If String.IsNullOrWhiteSpace(TexturePath) OrElse String.IsNullOrWhiteSpace(TargetPath) Then Return False
        Try
            Dim Texture As New MyBitmap(TexturePath)
            Dim Pic As System.Drawing.Bitmap = Texture.Pic
            If Pic Is Nothing OrElse Pic.Width < 64 OrElse Pic.Height < 32 OrElse Pic.Width Mod 64 <> 0 Then Return False
            Dim Scale As Integer = Pic.Width \ 64
            If Pic.Height < Scale * 32 Then Return False
            Dim Folder As String = PathUtils.ForCompare(TargetPath).BeforeLast("\")
            DirectoryUtils.Create(Folder)
            Using Face As New System.Drawing.Bitmap(64, 64, System.Drawing.Imaging.PixelFormat.Format32bppArgb)
                Using Graphics As System.Drawing.Graphics = System.Drawing.Graphics.FromImage(Face)
                    Graphics.Clear(System.Drawing.Color.Transparent)
                    Graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor
                    Graphics.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half
                    Graphics.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceOver
                    Graphics.DrawImage(Pic, New System.Drawing.Rectangle(0, 0, 64, 64),
                                       New System.Drawing.Rectangle(8 * Scale, 8 * Scale, 8 * Scale, 8 * Scale), System.Drawing.GraphicsUnit.Pixel)
                    If Pic.Height >= Scale * 64 Then
                        '第二层有全透明像素时叠加不会改变脸部；原版与高清皮肤均按比例取帽子区域。
                        Graphics.DrawImage(Pic, New System.Drawing.Rectangle(0, 0, 64, 64),
                                           New System.Drawing.Rectangle(40 * Scale, 8 * Scale, 8 * Scale, 8 * Scale), System.Drawing.GraphicsUnit.Pixel)
                    End If
                End Using
                Face.Save(TargetPath, System.Drawing.Imaging.ImageFormat.Png)
            End Using
            Return FileUtils.Exists(TargetPath) AndAlso New IO.FileInfo(TargetPath).Length > 0
        Catch ex As Exception
            Logger.Warn(ex, "裁切正版头像失败")
            Return False
        End Try
    End Function

    ''' <summary>将本地缓存头像或内置资源解码为已冻结的 WPF 位图；由后台完成文件读取后可在 UI 直接使用。</summary>
    Public Function UserAvatarLoadImage(FilePath As String, Optional DecodeSize As Integer = 64) As ImageSource
        If String.IsNullOrWhiteSpace(FilePath) Then Return Nothing
        Try
            If FilePath.StartsWithF("pack://", True) Then
                '内置图由项目资源解码，显示时与 PCL 其他头像使用相同的冻结位图。
                Dim Resource As New MyBitmap(FilePath)
                Dim Result As ImageSource = Resource
                Return Result
            End If
            If Not FileUtils.Exists(FilePath) Then Return Nothing
            Dim Bmp As New Windows.Media.Imaging.BitmapImage()
            Bmp.BeginInit()
            Bmp.UriSource = New Uri(FilePath, UriKind.Absolute)
            Bmp.CacheOption = Windows.Media.Imaging.BitmapCacheOption.OnLoad
            If DecodeSize > 0 Then Bmp.DecodePixelWidth = DecodeSize
            Bmp.EndInit()
            Bmp.Freeze()
            Return Bmp
        Catch ex As Exception
            Logger.Warn(ex, "解码用户头像失败")
            Return Nothing
        End Try
    End Function

End Module
