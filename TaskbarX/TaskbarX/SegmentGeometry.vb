Option Strict On

Imports System.Drawing
Imports System.Runtime.InteropServices

'One taskbar segment, in the coordinates of the taskbar window (Right and Bottom are exclusive)
Friend Structure SegmentShape
    Public ReadOnly Left As Integer
    Public ReadOnly Top As Integer
    Public ReadOnly Right As Integer
    Public ReadOnly Bottom As Integer
    Public ReadOnly Diameter As Integer 'of the rounded corners, 0 for square corners
    Public ReadOnly AllowPadding As Boolean

    Public Sub New(left As Integer, top As Integer, right As Integer, bottom As Integer, diameter As Integer, Optional allowPadding As Boolean = True)
        Me.AllowPadding = allowPadding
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
    Public Shape As Integer  'index of the segment
    Public Corner As Integer 'see CornerSpot: 0 top left, 1 top right, 2 bottom left, 3 bottom right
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

    'Smooth corners need the colour of the taskbar background: the colour of TaskbarX for blur,
    'acrylic, transparent gradient and opaque, and the colour that Windows gives the taskbar for
    'the default style. The clear style has no background, so there is nothing to smooth.
    Public Shared ReadOnly Property SmoothCorners As Boolean
        Get
            Return Settings.SegmentSmooth = 1 AndAlso (Settings.TaskbarStyle = 0 OrElse Settings.TaskbarStyle >= 2)
        End Get
    End Property

    'Gives every segment that allows it some extra room on the left and the right, and keeps all of
    'them within the taskbar window (a corner that sticks out of it would lose its roundness)
    Public Shared Function Pad(shapes As IEnumerable(Of SegmentShape), windowWidth As Integer, windowHeight As Integer) As SegmentShape()
        Dim padding As Integer = Math.Max(0, Math.Min(MaxPadding, Settings.SegmentPadding))
        Return shapes.Select(Function(s)
                                 Dim extra As Integer = If(s.AllowPadding, padding, 0)
                                 Return New SegmentShape(
                                     Math.Max(0, s.Left - extra), Math.Max(0, s.Top),
                                     Math.Min(windowWidth, s.Right + extra), Math.Min(windowHeight, s.Bottom),
                                     s.Diameter, s.AllowPadding)
                             End Function).ToArray()
    End Function

    'Number of pixels that a corner takes along both sides
    Public Shared Function CornerSize(shape As SegmentShape) As Integer
        Return CInt(Math.Ceiling(CornerRadius(shape)))
    End Function

    'A pixel of the taskbar background right next to a corner, along the edge of the segment, where
    'the colour of the background can be read. Corners are numbered 0 top left, 1 top right,
    '2 bottom left, 3 bottom right.
    Public Shared Function CornerSpot(shape As SegmentShape, corner As Integer) As Point
        Dim size As Integer = CornerSize(shape)
        Dim x As Integer = If(corner Mod 2 = 0, shape.Left + size, shape.Right - 1 - size)
        Dim y As Integer = If(corner < 2, shape.Top, shape.Bottom - 1)
        Return New Point(x, y)
    End Function

    'The region for all segments together. The caller hands it to SetWindowRgn.
    Public Shared Function CreateRegion(shapes As IEnumerable(Of SegmentShape)) As IntPtr
        Dim total As IntPtr = CreateRectRgn(0, 0, 0, 0)
        Dim temp As IntPtr = CreateRectRgn(0, 0, 0, 0)

        For Each shape In shapes
            If shape.Diameter <= 0 Then
                'A plain rectangle, exactly as large as it says, up to the last column of the window
                Dim plain As IntPtr = CreateRectRgn(shape.Left, shape.Top, shape.Right, shape.Bottom)
                CombineRgn(total, total, plain, RGN_OR)
                DeleteObject(plain)
            ElseIf SmoothCorners Then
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

        Dim all As SegmentShape() = shapes.ToArray()
        Dim index As Integer = -1
        For Each shape In all
            index += 1
            Dim radius As Double = CornerRadius(shape)
            If radius <= 0 Then Continue For

            Dim coverage As Integer(,) = CornerCoverage(radius)
            Dim insets As Integer() = RowInsets(coverage)
            Dim size As Integer = insets.Length

            For row As Integer = 0 To size - 1
                For column As Integer = 0 To insets(row) - 1
                    If coverage(column, row) = 0 Then Continue For
                    Dim alpha As Integer = coverage(column, row) * 255 \ FullCoverage

                    AddEdgePixel(pixels, all, index, 0, shape.Left + column, shape.Top + row, alpha)
                    AddEdgePixel(pixels, all, index, 1, shape.Right - 1 - column, shape.Top + row, alpha)
                    AddEdgePixel(pixels, all, index, 2, shape.Left + column, shape.Bottom - 1 - row, alpha)
                    AddEdgePixel(pixels, all, index, 3, shape.Right - 1 - column, shape.Bottom - 1 - row, alpha)
                Next
            Next
        Next

        Return pixels
    End Function

    'Pixels that a shape without rounded corners (the peek button) already fills completely need no
    'smoothing, it would only make them denser
    Private Shared Sub AddEdgePixel(pixels As List(Of EdgePixel), all As SegmentShape(), shape As Integer, corner As Integer, x As Integer, y As Integer, alpha As Integer)
        For i As Integer = 0 To all.Length - 1
            If i <> shape AndAlso all(i).Diameter <= 0 AndAlso x >= all(i).Left AndAlso x < all(i).Right AndAlso y >= all(i).Top AndAlso y < all(i).Bottom Then Exit Sub
        Next
        pixels.Add(New EdgePixel With {.X = x, .Y = y, .Shape = shape, .Corner = corner, .Alpha = alpha})
    End Sub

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
