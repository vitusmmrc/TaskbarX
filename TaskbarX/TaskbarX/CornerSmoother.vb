Option Strict On

Imports System.Drawing
Imports System.Runtime.InteropServices

'Smooth corners for the taskbar segments.
'
'The corner pixels that a segment only partly covers are not part of the window region (see
'SegmentGeometry). They are drawn here instead, on top of the taskbar, in the colour and opacity of
'the taskbar background (the colour settings of TaskbarX), scaled by how much of the pixel the
'corner covers. What is behind them shines through the rest, like it does for the edge of any
'antialiased shape. The bitmap is only drawn again when the shapes change.
Friend NotInheritable Class CornerSmoother

    Private Const DIB_RGB_COLORS As UInteger = 0
    Private Shared ReadOnly HWND_TOPMOST As New IntPtr(-1)
    Private Const ColorCheckMs As Integer = 1500
    Private Const ColorTolerance As Integer = 6 'summed difference of the three channels that is ignored

#Region "Native"

    <StructLayout(LayoutKind.Sequential)>
    Private Structure BITMAPINFOHEADER
        Public Size As Integer
        Public Width As Integer
        Public Height As Integer
        Public Planes As Short
        Public BitCount As Short
        Public Compression As Integer
        Public SizeImage As Integer
        Public XPelsPerMeter As Integer
        Public YPelsPerMeter As Integer
        Public ColorsUsed As Integer
        Public ColorsImportant As Integer
    End Structure

    <DllImport("gdi32.dll")>
    Private Shared Function CreateCompatibleDC(hdc As IntPtr) As IntPtr
    End Function

    <DllImport("gdi32.dll")>
    Private Shared Function CreateDIBSection(hdc As IntPtr, ByRef info As BITMAPINFOHEADER, usage As UInteger, ByRef bits As IntPtr, section As IntPtr, offset As UInteger) As IntPtr
    End Function

    <DllImport("gdi32.dll")>
    Private Shared Function SelectObject(hdc As IntPtr, handle As IntPtr) As IntPtr
    End Function

    <DllImport("gdi32.dll")>
    Private Shared Function DeleteObject(handle As IntPtr) As Boolean
    End Function

    <DllImport("gdi32.dll")>
    Private Shared Function DeleteDC(hdc As IntPtr) As Boolean
    End Function

    <DllImport("user32.dll")>
    Private Shared Function GetDC(hWnd As IntPtr) As IntPtr
    End Function

    <DllImport("user32.dll")>
    Private Shared Function ReleaseDC(hWnd As IntPtr, hdc As IntPtr) As Integer
    End Function

    <DllImport("gdi32.dll")>
    Private Shared Function GetPixel(hdc As IntPtr, x As Integer, y As Integer) As UInteger
    End Function

#End Region

#Region "State"

    Private ReadOnly overlay As New LayeredOverlay
    Private shapes As SegmentShape() = New SegmentShape() {}
    Private bitmapDc As IntPtr
    Private bitmapHandle As IntPtr
    Private previousBitmap As IntPtr
    Private bufferWidth As Integer
    Private bufferHeight As Integer
    Private shownLeft As Integer
    Private shownTop As Integer
    Private cornerColors As Integer() = New Integer() {}
    Private nextColorCheck As DateTime

#End Region

#Region "Public"

    'Puts the corners of the shapes on the taskbar window at the given place on the screen. It is
    'meant to be called often and only does the work when something has changed.
    Public Sub Refresh(left As Integer, top As Integer, width As Integer, height As Integer, newShapes As SegmentShape())
        If Not overlay.IsValid OrElse width <= 0 OrElse height <= 0 Then Exit Sub

        Dim changed As Boolean = Not (bitmapDc <> IntPtr.Zero AndAlso width = bufferWidth AndAlso height = bufferHeight AndAlso SameShapes(newShapes, shapes))

        'The default style has no colour in the settings. It is read next to the corners every now
        'and then (a few pixels, not the corners), because it follows the theme and the wallpaper.
        If Settings.TaskbarStyle = 0 AndAlso (changed OrElse DateTime.UtcNow >= nextColorCheck) Then
            nextColorCheck = DateTime.UtcNow.AddMilliseconds(ColorCheckMs)
            Dim colors As Integer() = ReadCornerColors(newShapes, left, top, width, height)
            If Not SameColors(colors, cornerColors) Then
                cornerColors = colors
                changed = True
            End If
        End If

        If changed Then Draw(newShapes, width, height)

        If changed OrElse left <> shownLeft OrElse top <> shownTop OrElse Not overlay.IsVisible Then
            overlay.Present(bitmapDc, left, top, width, height, True)
            If Not overlay.IsVisible Then overlay.Show(HWND_TOPMOST, left, top, width, height)
            shownLeft = left
            shownTop = top
        End If
    End Sub

    Public Sub Hide()
        overlay.Hide()
    End Sub

    Public Sub Close()
        overlay.Close()
        ReleaseBitmap()
    End Sub

#End Region

#Region "Helpers"

    Private Sub Draw(newShapes As SegmentShape(), width As Integer, height As Integer)
        ReleaseBitmap()

        Dim info As New BITMAPINFOHEADER With {.Size = Marshal.SizeOf(GetType(BITMAPINFOHEADER)), .Width = width, .Height = -height, .Planes = 1, .BitCount = 32}
        Dim bits As IntPtr
        bitmapHandle = CreateDIBSection(IntPtr.Zero, info, DIB_RGB_COLORS, bits, IntPtr.Zero, 0)
        bitmapDc = CreateCompatibleDC(IntPtr.Zero)
        previousBitmap = SelectObject(bitmapDc, bitmapHandle)
        bufferWidth = width
        bufferHeight = height
        shapes = newShapes

        'The colour of the taskbar background with the opacity that TaskbarX gives it
        Dim opacity As Integer = If(Settings.TaskbarStyle = 5, 255, Math.Max(0, Math.Min(255, CInt(Settings.TaskbarStyleAlpha * 2.55))))
        Dim red As Integer = Settings.TaskbarStyleRed And &HFF
        Dim green As Integer = Settings.TaskbarStyleGreen And &HFF
        Dim blue As Integer = Settings.TaskbarStyleBlue And &HFF

        For Each edge In SegmentGeometry.EdgePixels(shapes)
            If edge.X < 0 OrElse edge.X >= width OrElse edge.Y < 0 OrElse edge.Y >= height Then Continue For

            If Settings.TaskbarStyle = 0 Then
                'The colour that Windows gives the taskbar, as it was read next to this corner
                Dim index As Integer = edge.Shape * 4 + edge.Corner
                If index >= cornerColors.Length OrElse cornerColors(index) < 0 Then Continue For
                red = (cornerColors(index) >> 16) And &HFF
                green = (cornerColors(index) >> 8) And &HFF
                blue = cornerColors(index) And &HFF
                opacity = 255
            End If

            'Premultiplied, as a bitmap with its own transparency wants it: 0xAARRGGBB
            Dim alpha As Integer = opacity * edge.Alpha \ 255
            Dim value As Integer = (alpha << 24) Or ((red * alpha \ 255) << 16) Or ((green * alpha \ 255) << 8) Or (blue * alpha \ 255)
            Marshal.WriteInt32(bits, (edge.Y * width + edge.X) * 4, value)
        Next
    End Sub

    'The colour of the taskbar next to every corner (four per shape, -1 where it can not be read)
    Private Shared Function ReadCornerColors(shapes As SegmentShape(), left As Integer, top As Integer, width As Integer, height As Integer) As Integer()
        Dim colors(shapes.Length * 4 - 1) As Integer
        Dim screen As IntPtr = GetDC(IntPtr.Zero)

        Try
            For i As Integer = 0 To shapes.Length - 1
                For corner As Integer = 0 To 3
                    Dim spot As Point = SegmentGeometry.CornerSpot(shapes(i), corner)
                    colors(i * 4 + corner) = -1
                    If shapes(i).Diameter <= 0 OrElse spot.X < 0 OrElse spot.X >= width OrElse spot.Y < 0 OrElse spot.Y >= height Then Continue For

                    Dim value As UInteger = GetPixel(screen, left + spot.X, top + spot.Y) 'CLR_INVALID is &HFFFFFFFF
                    If value <> &HFFFFFFFFUI Then
                        'COLORREF is 0x00BBGGRR
                        colors(i * 4 + corner) = CInt(((value And &HFFUI) << 16) Or (value And &HFF00UI) Or ((value >> 16) And &HFFUI))
                    End If
                Next
            Next
        Finally
            ReleaseDC(IntPtr.Zero, screen)
        End Try

        Return colors
    End Function

    Private Shared Function SameColors(a As Integer(), b As Integer()) As Boolean
        If a.Length <> b.Length Then Return False
        For i As Integer = 0 To a.Length - 1
            If a(i) < 0 OrElse b(i) < 0 Then
                If a(i) <> b(i) Then Return False
            ElseIf Math.Abs(((a(i) >> 16) And &HFF) - ((b(i) >> 16) And &HFF)) + Math.Abs(((a(i) >> 8) And &HFF) - ((b(i) >> 8) And &HFF)) + Math.Abs((a(i) And &HFF) - (b(i) And &HFF)) > ColorTolerance Then
                Return False
            End If
        Next
        Return True
    End Function

    Private Sub ReleaseBitmap()
        If bitmapDc = IntPtr.Zero Then Exit Sub

        SelectObject(bitmapDc, previousBitmap)
        DeleteObject(bitmapHandle)
        DeleteDC(bitmapDc)
        bitmapDc = IntPtr.Zero
    End Sub

    Private Shared Function SameShapes(a As SegmentShape(), b As SegmentShape()) As Boolean
        If a.Length <> b.Length Then Return False
        For i As Integer = 0 To a.Length - 1
            If Not a(i).IsSameAs(b(i)) Then Return False
        Next
        Return True
    End Function

#End Region

End Class
