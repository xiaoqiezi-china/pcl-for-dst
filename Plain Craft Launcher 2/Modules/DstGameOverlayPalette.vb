Imports System.Runtime.InteropServices
Imports System.Windows.Interop
Imports System.Windows.Media

''' <summary>悬浮窗调色盘：直接调用 comdlg32!ChooseColorW，以 COLORREF（0x00BBGGRR）持久化选择结果。</summary>
Friend Module DstGameOverlayPalette
    <StructLayout(LayoutKind.Sequential)>
    Private Structure ChooseColorInfo
        Public lStructSize As Integer
        Public hwndOwner As IntPtr
        Public hInstance As IntPtr
        Public rgbResult As Integer
        Public lpCustColors As IntPtr
        Public Flags As Integer
        Public lCustData As IntPtr
        Public lpfnHook As IntPtr
        Public lpTemplateName As IntPtr
    End Structure

    <DllImport("comdlg32.dll", EntryPoint:="ChooseColorW", CharSet:=CharSet.Unicode, SetLastError:=True)>
    Private Function ChooseColor(ByRef Info As ChooseColorInfo) As <MarshalAs(UnmanagedType.Bool)> Boolean
    End Function

    ''' <summary>弹出 WinAPI 原生调色盘；取消返回 False 且不修改当前色。调用方需在 UI 线程。</summary>
    Friend Function PickColor(Owner As Window, ByRef SelectedColorRef As Integer) As Boolean
        Dim CustomColors(15) As Integer
        Dim CustomPointer As IntPtr = Marshal.AllocHGlobal(16 * Marshal.SizeOf(GetType(Integer)))
        Try
            Marshal.Copy(CustomColors, 0, CustomPointer, CustomColors.Length)
            Dim Info As New ChooseColorInfo With {
                .lStructSize = Marshal.SizeOf(GetType(ChooseColorInfo)),
                .hwndOwner = If(Owner Is Nothing, IntPtr.Zero, New WindowInteropHelper(Owner).Handle),
                .rgbResult = SelectedColorRef And &HFFFFFF,
                .lpCustColors = CustomPointer,
                .Flags = &H1 Or &H2 Or &H100
            }
            If Not ChooseColor(Info) Then Return False
            SelectedColorRef = Info.rgbResult And &HFFFFFF
            Return True
        Finally
            Marshal.FreeHGlobal(CustomPointer)
        End Try
    End Function

    Friend Function ColorFromColorRef(ColorRef As Integer) As Color
        Dim Value As Integer = ColorRef And &HFFFFFF
        Return Color.FromRgb(CByte(Value And &HFF), CByte((Value >> 8) And &HFF), CByte((Value >> 16) And &HFF))
    End Function

    Friend Function ColorRefFromColor(Color As Color) As Integer
        Return CInt(Color.R) Or (CInt(Color.G) << 8) Or (CInt(Color.B) << 16)
    End Function
End Module
