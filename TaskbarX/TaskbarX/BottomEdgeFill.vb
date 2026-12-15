Option Strict On

Imports System.Runtime.InteropServices
Imports System.Threading

'Paints the last pixel row of a monitor with a live copy of the row above it.
'
'With the work area extended to the bottom of the screen some windows (File Explorer in dark mode)
'show a light line in the very last row, which is visible in the gaps between the taskbar segments.
'The copy lives in a 1 pixel high window that is transparent to the mouse and sits just below the
'taskbar, so the segments still cover it and only the gaps show it.
Friend NotInheritable Class BottomEdgeFill

#Region "Native"

    Private Const SRCCOPY As Integer = &HCC0020
    Private Const CAPTUREBLT As Integer = &H40000000 'include layered windows in the copy

    <DllImport("user32.dll")>
    Private Shared Function GetDC(hWnd As IntPtr) As IntPtr
    End Function

    <DllImport("gdi32.dll")>
    Private Shared Function CreateCompatibleDC(hdc As IntPtr) As IntPtr
    End Function

    <DllImport("gdi32.dll")>
    Private Shared Function CreateCompatibleBitmap(hdc As IntPtr, width As Integer, height As Integer) As IntPtr
    End Function

    <DllImport("gdi32.dll")>
    Private Shared Function SelectObject(hdc As IntPtr, handle As IntPtr) As IntPtr
    End Function

    <DllImport("gdi32.dll")>
    Private Shared Function BitBlt(hdcDst As IntPtr, x As Integer, y As Integer, width As Integer, height As Integer, hdcSrc As IntPtr, xSrc As Integer, ySrc As Integer, rop As Integer) As Boolean
    End Function

    <DllImport("gdi32.dll")>
    Private Shared Function DeleteObject(handle As IntPtr) As Boolean
    End Function

#End Region

#Region "State"

    Private Shared overlay As LayeredOverlay
    Private Shared screenDc As IntPtr
    Private Shared memoryDc As IntPtr
    Private Shared bitmap As IntPtr
    Private Shared bitmapWidth As Integer

#End Region

#Region "Public"

    'Copies the row above the last one of the monitor into the last one. The window is kept just
    'below the taskbar, when asked to, so that the segments stay in front of it.
    Public Shared Sub Paint(left As Integer, bottom As Integer, width As Integer, tray As IntPtr, keepOrder As Boolean)
        If width <= 0 OrElse Not EnsureOverlay() Then Exit Sub
        EnsureBitmap(width)

        BitBlt(memoryDc, 0, 0, width, 1, screenDc, left, bottom - 2, SRCCOPY Or CAPTUREBLT)
        overlay.Present(memoryDc, left, bottom - 1, width, 1, False)

        If Not overlay.IsVisible Then
            overlay.Show(tray, left, bottom - 1, width, 1)
        ElseIf keepOrder Then
            overlay.MoveBelow(tray)
        End If
    End Sub

    Public Shared Sub Hide()
        If overlay IsNot Nothing Then overlay.Hide()
    End Sub

#End Region

#Region "Helpers"

    Private Shared Function EnsureOverlay() As Boolean
        If overlay Is Nothing Then
            overlay = New LayeredOverlay
            screenDc = GetDC(IntPtr.Zero)
            memoryDc = CreateCompatibleDC(screenDc)
        End If
        Return overlay.IsValid
    End Function

    Private Shared Sub EnsureBitmap(width As Integer)
        If bitmap <> IntPtr.Zero AndAlso bitmapWidth = width Then Exit Sub

        Dim created As IntPtr = CreateCompatibleBitmap(screenDc, width, 1)
        SelectObject(memoryDc, created)
        If bitmap <> IntPtr.Zero Then DeleteObject(bitmap)
        bitmap = created
        bitmapWidth = width
    End Sub

#End Region

End Class
