Option Strict On

Imports System.Runtime.InteropServices

'One taskbar segment, in the coordinates of the taskbar window (Right and Bottom are exclusive)
Friend Structure SegmentShape
    Public ReadOnly Left As Integer
    Public ReadOnly Top As Integer
    Public ReadOnly Right As Integer
    Public ReadOnly Bottom As Integer
    Public ReadOnly Diameter As Integer 'of the rounded corners, 0 for square corners

    Public Sub New(left As Integer, top As Integer, right As Integer, bottom As Integer, diameter As Integer)
        Me.Left = left
        Me.Top = top
        Me.Right = right
        Me.Bottom = bottom
        Me.Diameter = diameter
    End Sub

    Public Function IsSameAs(other As SegmentShape) As Boolean
        Return Left = other.Left AndAlso Top = other.Top AndAlso Right = other.Right AndAlso
               Bottom = other.Bottom AndAlso Diameter = other.Diameter
    End Function
End Structure

'A pixel on a rounded corner that is only partly covered by the segment
Friend Structure EdgePixel
    Public X As Integer
    Public Y As Integer
    Public Alpha As Integer 'how much of the pixel belongs to the segment, 1 to 254
End Structure

'Builds the window region of the segments and finds the pixels that a smooth corner needs.
'
'A window region is either in or out for every pixel, so rounded corners come out with hard edges.
'For smooth corners the pixels that the corner only partly covers are left out of the region, and
'CornerSmoother draws them over the taskbar in the colour of the taskbar background, with a
'transparency that matches how much of the pixel the corner covers.
Friend NotInheritable Class SegmentGeometry

    Public Const MaxPadding As Integer = 100

    Private Const RGN_OR As Integer = 2
    Private Const SubSamples As Integer = 8 'per pixel and direction, to measure how much a corner covers
    Private Const FullCoverage As Integer = SubSamples * SubSamples

#Region "Native"

    <DllImport("gdi32.dll")>
    Private Shared Function CreateRectRgn(left As Integer, top As Integer, right As Integer, bottom As Integer) As IntPtr
    End Function

    <DllImport("gdi32.dll")>
    Private Shared Function SetRectRgn(region As IntPtr, left As Integer, top As Integer, right As Integer, bottom As Integer) As Boolean
    End Function

    <DllImport("gdi32.dll")>
    Private Shared Function CreateRoundRectRgn(left As Integer, top As Integer, right As Integer, bottom As Integer, width As Integer, height As Integer) As IntPtr
    End Function

    <DllImport("gdi32.dll")>
    Private Shared Function CombineRgn(destination As IntPtr, source1 As IntPtr, source2 As IntPtr, mode As Integer) As Integer
    End Function

    <DllImport("gdi32.dll")>
    Private Shared Function DeleteObject(handle As IntPtr) As Boolean
    End Function

#End Region

#Region "Public"

    'Smooth corners need a colour for the taskbar background, which only the styles with a colour
    'of their own have: blur, acrylic, transparent gradient and opaque
    Public Shared ReadOnly Property SmoothCorners As Boolean
        Get
            Return Settings.SegmentSmooth = 1 AndAlso Settings.TaskbarStyle >= 2
        End Get
    End Property

    'Gives every segment some extra room on the left and the right, within the taskbar window
    Public Shared Function Pad(shapes As IEnumerable(Of SegmentShape), windowWidth As Integer) As SegmentShape()
        Dim padding As Integer = Math.Max(0, Math.Min(MaxPadding, Settings.SegmentPadding))
        Return shapes.Select(Function(s) New SegmentShape(
                                 Math.Min(s.Left, Math.Max(0, s.Left - padding)), s.Top,
                                 Math.Max(s.Right, Math.Min(windowWidth, s.Right + padding)), s.Bottom,
                                 s.Diameter)).ToArray()
    End Function

    'The region for all segments together. The caller hands it to SetWindowRgn.
    Public Shared Function CreateRegion(shapes As IEnumerable(Of SegmentShape)) As IntPtr
        Dim total As IntPtr = CreateRectRgn(0, 0, 0, 0)
        Dim temp As IntPtr = CreateRectRgn(0, 0, 0, 0)

        For Each shape In shapes
            If SmoothCorners AndAlso shape.Diameter > 0 Then
                AddSmoothShape(total, temp, shape)
            Else
                Dim plain As IntPtr = CreateRoundRectRgn(shape.Left, shape.Top, shape.Right, shape.Bottom, shape.Diameter, shape.Diameter)
                CombineRgn(total, total, plain, RGN_OR)
                DeleteObject(plain)
            End If
        Next

        DeleteObject(temp)
        Return total
    End Function

    'The partly covered pixels of all rounded corners, for the smooth corners
    Public Shared Function EdgePixels(shapes As IEnumerable(Of SegmentShape)) As List(Of EdgePixel)
        Dim pixels As New List(Of EdgePixel)

        For Each shape In shapes
            Dim radius As Double = CornerRadius(shape)
            If radius <= 0 Then Continue For

            Dim coverage As Integer(,) = CornerCoverage(radius)
            Dim insets As Integer() = RowInsets(coverage)
            Dim size As Integer = insets.Length

            For row As Integer = 0 To size - 1
                For column As Integer = 0 To insets(row) - 1
                    If coverage(column, row) = 0 Then Continue For
                    Dim alpha As Integer = coverage(column, row) * 255 \ FullCoverage

                    pixels.Add(New EdgePixel With {.X = shape.Left + column, .Y = shape.Top + row, .Alpha = alpha})
                    pixels.Add(New EdgePixel With {.X = shape.Right - 1 - column, .Y = shape.Top + row, .Alpha = alpha})
                    pixels.Add(New EdgePixel With {.X = shape.Left + column, .Y = shape.Bottom - 1 - row, .Alpha = alpha})
                    pixels.Add(New EdgePixel With {.X = shape.Right - 1 - column, .Y = shape.Bottom - 1 - row, .Alpha = alpha})
                Next
            Next
        Next

        Return pixels
    End Function

#End Region

#Region "Corners"

    'Same size as the corners of CreateRoundRectRgn, which limits them to the size of the shape
    Private Shared Function CornerRadius(shape As SegmentShape) As Double
        Dim width As Integer = shape.Right - shape.Left
        Dim height As Integer = shape.Bottom - shape.Top
        Return Math.Max(0.0, Math.Min(shape.Diameter / 2.0, Math.Min(width, height) / 2.0))
    End Function

    'How much of every pixel of the top left corner is inside the segment, from 0 to FullCoverage.
    'Indexed by (column, row), the corner circle has its centre at (radius, radius).
    Private Shared Function CornerCoverage(radius As Double) As Integer(,)
        Dim size As Integer = CInt(Math.Ceiling(radius))
        Dim coverage(size - 1, size - 1) As Integer
        Dim radiusSquared As Double = radius * radius

        For row As Integer = 0 To size - 1
            For column As Integer = 0 To size - 1
                Dim inside As Integer = 0
                For sampleY As Integer = 0 To SubSamples - 1
                    Dim dy As Double = Math.Max(0.0, radius - (row + (sampleY + 0.5) / SubSamples))
                    For sampleX As Integer = 0 To SubSamples - 1
                        Dim dx As Double = Math.Max(0.0, radius - (column + (sampleX + 0.5) / SubSamples))
                        If dx * dx + dy * dy <= radiusSquared Then inside += 1
                    Next
                Next
                coverage(column, row) = inside
            Next
        Next

        Return coverage
    End Function

    'Per row of the corner: how many pixels from the edge are not fully inside the segment
    Private Shared Function RowInsets(coverage As Integer(,)) As Integer()
        Dim size As Integer = coverage.GetLength(0)
        Dim insets(size - 1) As Integer

        For row As Integer = 0 To size - 1
            Dim inset As Integer = 0
            While inset < size AndAlso coverage(inset, row) < FullCoverage
                inset += 1
            End While
            insets(row) = inset
        Next

        Return insets
    End Function

    'A shape whose corners only contain the pixels that they fully cover
    Private Shared Sub AddSmoothShape(total As IntPtr, temp As IntPtr, shape As SegmentShape)
        Dim radius As Double = CornerRadius(shape)
        Dim insets As Integer() = RowInsets(CornerCoverage(radius))
        Dim size As Integer = insets.Length

        'The part between the corners (SetRectRgn would swap the sides of an empty one)
        If shape.Bottom - size > shape.Top + size Then
            SetRectRgn(temp, shape.Left, shape.Top + size, shape.Right, shape.Bottom - size)
            CombineRgn(total, total, temp, RGN_OR)
        End If

        'The rows of the corners, one by one
        For row As Integer = 0 To size - 1
            Dim left As Integer = shape.Left + insets(row)
            Dim right As Integer = shape.Right - insets(row)
            If right <= left Then Continue For

            SetRectRgn(temp, left, shape.Top + row, right, shape.Top + row + 1)
            CombineRgn(total, total, temp, RGN_OR)
            SetRectRgn(temp, left, shape.Bottom - 1 - row, right, shape.Bottom - row)
            CombineRgn(total, total, temp, RGN_OR)
        Next
    End Sub

#End Region

End Class
