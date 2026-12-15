Option Strict On

Imports System.Drawing
Imports System.Runtime.InteropServices
Imports System.Text

'Finds the controls that Windows puts next to the Start button: the search box or button, Cortana
'and Task View. They belong to the Start segment, otherwise they are left outside of every segment.
Friend NotInheritable Class TaskbarControls

    Private Shared ReadOnly ControlClasses As String() = {"TrayDummySearchControl", "TrayButton"}
    Private Shared lastLogged As String
    Private Shared lastPeekLogged As String

    <StructLayout(LayoutKind.Sequential)>
    Private Structure RECT
        Public Left As Integer
        Public Top As Integer
        Public Right As Integer
        Public Bottom As Integer
    End Structure

    Private Delegate Function EnumProc(hWnd As IntPtr, lParam As IntPtr) As Boolean

    <DllImport("user32.dll")>
    Private Shared Function EnumChildWindows(parent As IntPtr, callback As EnumProc, lParam As IntPtr) As Boolean
    End Function

    <DllImport("user32.dll")>
    Private Shared Function GetParent(hWnd As IntPtr) As IntPtr
    End Function

    <DllImport("user32.dll")>
    Private Shared Function IsWindowVisible(hWnd As IntPtr) As Boolean
    End Function

    <DllImport("user32.dll")>
    Private Shared Function GetWindowRect(hWnd As IntPtr, ByRef rect As RECT) As Boolean
    End Function

    <DllImport("user32.dll", CharSet:=CharSet.Auto)>
    Private Shared Function GetClassName(hWnd As IntPtr, name As StringBuilder, count As Integer) As Integer
    End Function

    <DllImport("user32.dll", CharSet:=CharSet.Auto)>
    Private Shared Function FindWindow(className As String, windowName As String) As IntPtr
    End Function

    'Widens the horizontal range of the Start segment to the controls beside the Start button, in
    'coordinates of the taskbar window. Nothing changes when they are hidden, and False is returned.
    Public Shared Function ExtendStartRange(tray As IntPtr, notifyLeft As Integer, ByRef left As Integer, ByRef right As Integer) As Boolean
        Dim first As Integer, last As Integer
        Dim found As Boolean = TryGetRange(tray, notifyLeft, first, last)

        'For diagnosis: what the taskbar holds, written to the log when it changes
        Dim description As String = Describe(tray)
        If description <> lastLogged Then
            lastLogged = description
            SegmentHelper.Log("taskbar children: " & description & If(found, " -> controls beside Start " & first & ".." & last, " -> no controls beside Start"))
        End If

        If Not found Then Return False
        left = Math.Min(left, first)
        right = Math.Max(right, last)
        Return True
    End Function

    'The "show desktop" (peek) button at the end of the notification area, in coordinates of the
    'taskbar window. It is a child of the notification area, so it is searched among all descendants.
    Public Shared Function TryGetPeekRange(tray As IntPtr, ByRef left As Integer, ByRef right As Integer) As Boolean
        Dim trayRect As RECT
        If tray = IntPtr.Zero OrElse Not GetWindowRect(tray, trayRect) Then Return False

        Dim lowest As Integer = Integer.MaxValue
        Dim highest As Integer = Integer.MinValue
        Dim callback As New EnumProc(Function(window As IntPtr, lParam As IntPtr) As Boolean
                                         Dim rect As RECT
                                         If IsWindowVisible(window) AndAlso ClassOf(window) = "TrayShowDesktopButtonWClass" AndAlso
                                            GetWindowRect(window, rect) AndAlso rect.Right > rect.Left Then
                                             lowest = Math.Min(lowest, rect.Left - trayRect.Left)
                                             highest = Math.Max(highest, rect.Right - trayRect.Left)
                                         End If
                                         Return True
                                     End Function)
        EnumChildWindows(tray, callback, IntPtr.Zero)

        Dim found As Boolean = lowest <= highest
        Dim description As String = If(found, lowest & ".." & highest, "none")
        If description <> lastPeekLogged Then
            lastPeekLogged = description
            SegmentHelper.Log("peek button: " & description)
        End If

        left = lowest
        right = highest
        Return found
    End Function

    'Writes a line to the log when the text for the key changes
    Private Shared ReadOnly LastLines As New Dictionary(Of String, String)
    Public Shared Sub LogOnce(key As String, text As String)
        Dim previous As String = Nothing
        If LastLines.TryGetValue(key, previous) AndAlso previous = text Then Exit Sub
        LastLines(key) = text
        SegmentHelper.Log(text)
    End Sub

    'The peek button of a taskbar in coordinates of the screen
    Public Shared Function TryGetPeekScreenRect(tray As IntPtr, ByRef rect As Rectangle) As Boolean
        Dim result As Rectangle = Rectangle.Empty
        Dim callback As New EnumProc(Function(window As IntPtr, lParam As IntPtr) As Boolean
                                         Dim r As RECT
                                         If IsWindowVisible(window) AndAlso ClassOf(window) = "TrayShowDesktopButtonWClass" AndAlso GetWindowRect(window, r) Then
                                             result = Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom)
                                         End If
                                         Return True
                                     End Function)
        EnumChildWindows(tray, callback, IntPtr.Zero)
        rect = result
        Return Not result.IsEmpty
    End Function

    'Class and place of every visible direct child of the taskbar
    Private Shared Function Describe(tray As IntPtr) As String
        Dim trayRect As RECT
        GetWindowRect(tray, trayRect)

        Dim parts As New List(Of String)
        Dim callback As New EnumProc(Function(window As IntPtr, lParam As IntPtr) As Boolean
                                         Dim rect As RECT
                                         If GetParent(window) = tray AndAlso IsWindowVisible(window) AndAlso GetWindowRect(window, rect) Then
                                             parts.Add(ClassOf(window) & "[" & (rect.Left - trayRect.Left) & ".." & (rect.Right - trayRect.Left) & "]")
                                         End If
                                         Return True
                                     End Function)
        EnumChildWindows(tray, callback, IntPtr.Zero)
        Return String.Join(" ", parts)
    End Function

    'Changes when the controls beside the Start button appear, disappear or change their size
    Public Shared Function Signature() As String
        Dim tray As IntPtr = FindWindow("Shell_TrayWnd", Nothing)
        Dim first As Integer, last As Integer
        If tray <> IntPtr.Zero AndAlso TryGetRange(tray, Integer.MaxValue, first, last) Then
            Return first & ":" & last
        End If
        Return ""
    End Function

    'Visible controls that are direct children of the taskbar, left of the notification area
    Private Shared Function TryGetRange(tray As IntPtr, notifyLeft As Integer, ByRef first As Integer, ByRef last As Integer) As Boolean
        Dim trayRect As RECT
        If Not GetWindowRect(tray, trayRect) Then Return False

        Dim lowest As Integer = Integer.MaxValue
        Dim highest As Integer = Integer.MinValue
        Dim callback As New EnumProc(Function(window As IntPtr, lParam As IntPtr) As Boolean
                                         Dim rect As RECT
                                         If GetParent(window) = tray AndAlso IsWindowVisible(window) AndAlso
                                            Array.IndexOf(ControlClasses, ClassOf(window)) >= 0 AndAlso GetWindowRect(window, rect) AndAlso
                                            rect.Right > rect.Left AndAlso rect.Bottom > rect.Top Then
                                             Dim relativeLeft As Integer = rect.Left - trayRect.Left
                                             Dim relativeRight As Integer = rect.Right - trayRect.Left
                                             If relativeRight <= notifyLeft Then
                                                 lowest = Math.Min(lowest, relativeLeft)
                                                 highest = Math.Max(highest, relativeRight)
                                             End If
                                         End If
                                         Return True
                                     End Function)
        EnumChildWindows(tray, callback, IntPtr.Zero)

        first = lowest
        last = highest
        Return lowest <= highest
    End Function

    Private Shared Function ClassOf(window As IntPtr) As String
        Dim name As New StringBuilder(64)
        GetClassName(window, name, name.Capacity)
        Return name.ToString()
    End Function

End Class
