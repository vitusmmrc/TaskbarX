Option Strict On

Imports System.Drawing
Imports System.Runtime.InteropServices
Imports System.Text
Imports System.Threading

'Extra behaviour for taskbar segments (-tbsg=1) on a taskbar at the bottom of the screen.
'
' Auto-hide ON:  while the taskbar is hidden and the mouse touches the screen edge, a thin full
'                width strip is added to the window region, so the taskbar can be revealed from
'                anywhere along the edge and not only above the segments.
'
' Auto-hide OFF: the work area is extended to the bottom of the screen, so maximized windows are
'                drawn behind the gaps between the segments instead of showing the wallpaper.
'                Explorer would then take maximized windows with a custom title bar (Chromium,
'                Electron) for fullscreen windows and hide the taskbar behind them. To prevent
'                that, every window gets the NonRudeHWND property before it is maximized, which
'                is the documented way to say "not a fullscreen window". Windows that really are
'                fullscreen (a video, a game) still cover the taskbar.
Public Class SegmentHelper

#Region "Constants"

    Private Const TickMs As Integer = 30             'auto-hide strip, must react quickly
    Private Const SlowTickMs As Integer = 200        'window marking, work area, fullscreen
    Private Const StripHeight As Integer = 2         'height of the hover strip
    Private Const HiddenTolerance As Integer = 4     'pixels of an auto-hidden taskbar still on screen
    Private Const MaxLogLines As Integer = 600
    Private Const ThemeKey As String = "HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"

    'Windows that show a light line in the last pixel row of the screen when the theme is dark
    Private Shared ReadOnly EdgeFillClasses As String() = {"CabinetWClass"}

    Private Const RGN_OR As Integer = 2
    Private Const RGN_COPY As Integer = 5
    Private Const ABM_GETSTATE As UInteger = 4
    Private Const ABS_AUTOHIDE As Long = 1
    Private Const SPI_SETWORKAREA As UInteger = &H2F
    Private Const SPIF_SENDCHANGE As UInteger = 2
    Private Const MONITOR_DEFAULTTONEAREST As UInteger = 2
    Private Const WM_SETTINGCHANGE As UInteger = &H1A
    Private Const SMTO_ABORTIFHUNG As UInteger = 2
    Private Const MOUSEEVENTF_MOVE As UInteger = 1
    Private Const RDW_REFRESH As UInteger = &H485    'invalidate, erase, frame, all children
    Private Const GWL_STYLE As Integer = -16
    Private Const GWL_EXSTYLE As Integer = -20
    Private Const GA_ROOT As Integer = 2
    Private Const WS_EX_TOOLWINDOW As Integer = &H80
    Private Const DWMWA_CLOAKED As Integer = 14
    Private Const BlurRefreshMs As Integer = 1000    'least time between two refreshes of the blur
    Private Const BlurSettleMs As Integer = 60       'short wait, so that Explorer has set its own look first
    Private Const PeekPauseMs As Integer = 3000      'quiet time around the "show desktop" button
    Private Const WS_CAPTION As Integer = &HC00000
    Private Const WS_THICKFRAME As Integer = &H40000
    Private Const GW_HWNDPREV As UInteger = 3
    Private Const GW_HWNDNEXT As UInteger = 2
    Private Const SWP_NOSIZE As UInteger = 1
    Private Const SWP_NOMOVE As UInteger = 2
    Private Const SWP_NOACTIVATE As UInteger = &H10
    Private Const SWP_NOZORDER As UInteger = 4
    Private Const SWP_ASYNCWINDOWPOS As UInteger = &H4000
    Private Const NudgeIntervalMs As Integer = 3000 'least time between two corrections of the same kind
    Private Const NudgeShrink As Integer = 14        'more than the invisible border of a maximized window
    Private Const RaiseIntervalMs As Integer = 1000  'least time between two attempts to raise the taskbar
    Private Const MarkIntervalMs As Integer = 2000   'new windows are marked when they appear, this is for the rest

    Private Const NonRudeProp As String = "NonRudeHWND"      'read by Explorer
    Private Const OwnMarkProp As String = "TaskbarX.NonRude" 'tells which windows we marked

    Private Shared ReadOnly HWND_TOPMOST As New IntPtr(-1)

#End Region

#Region "Native"

    <StructLayout(LayoutKind.Sequential)>
    Private Structure RECT
        Public Left As Integer
        Public Top As Integer
        Public Right As Integer
        Public Bottom As Integer
    End Structure

    <StructLayout(LayoutKind.Sequential)>
    Private Structure POINT
        Public X As Integer
        Public Y As Integer
    End Structure

    <StructLayout(LayoutKind.Sequential)>
    Private Structure APPBARDATA
        Public cbSize As Integer
        Public hWnd As IntPtr
        Public uCallbackMessage As UInteger
        Public uEdge As UInteger
        Public rc As RECT
        Public lParam As IntPtr
    End Structure

    <StructLayout(LayoutKind.Sequential)>
    Private Structure MONITORINFO
        Public cbSize As Integer
        Public rcMonitor As RECT
        Public rcWork As RECT
        Public dwFlags As UInteger
    End Structure

    Private Delegate Function EnumProc(hWnd As IntPtr, lParam As IntPtr) As Boolean

    <DllImport("shell32.dll")>
    Private Shared Function SHAppBarMessage(message As UInteger, ByRef data As APPBARDATA) As IntPtr
    End Function

    <DllImport("user32.dll")>
    Private Shared Function EnumWindows(callback As EnumProc, lParam As IntPtr) As Boolean
    End Function

    <DllImport("user32.dll")>
    Private Shared Function IsWindow(hWnd As IntPtr) As Boolean
    End Function

    <DllImport("user32.dll")>
    Private Shared Function GetTopWindow(window As IntPtr) As IntPtr
    End Function

    <DllImport("user32.dll")>
    Private Shared Function GetAncestor(window As IntPtr, flags As Integer) As IntPtr
    End Function

    <DllImport("user32.dll")>
    Private Shared Function WindowFromPoint(point As POINT) As IntPtr
    End Function

    <DllImport("user32.dll")>
    Private Shared Function IsIconic(hWnd As IntPtr) As Boolean
    End Function

    <DllImport("dwmapi.dll")>
    Private Shared Function DwmGetWindowAttribute(hWnd As IntPtr, attribute As Integer, ByRef value As Integer, size As Integer) As Integer
    End Function

    <DllImport("user32.dll")>
    Private Shared Function IsWindowVisible(hWnd As IntPtr) As Boolean
    End Function

    <DllImport("user32.dll")>
    Private Shared Function IsZoomed(hWnd As IntPtr) As Boolean
    End Function

    <DllImport("user32.dll")>
    Private Shared Function GetWindowRect(hWnd As IntPtr, ByRef rect As RECT) As Boolean
    End Function

    <DllImport("user32.dll", EntryPoint:="GetWindowLongW")>
    Private Shared Function GetStyle(hWnd As IntPtr, index As Integer) As Integer
    End Function

    <DllImport("user32.dll", CharSet:=CharSet.Unicode)>
    Private Shared Function GetClassName(hWnd As IntPtr, name As StringBuilder, max As Integer) As Integer
    End Function

    <DllImport("user32.dll")>
    Private Shared Function GetForegroundWindow() As IntPtr
    End Function

    <DllImport("user32.dll")>
    Private Shared Function GetWindow(hWnd As IntPtr, cmd As UInteger) As IntPtr
    End Function

    <DllImport("user32.dll")>
    Private Shared Function SetWindowPos(hWnd As IntPtr, after As IntPtr, x As Integer, y As Integer, cx As Integer, cy As Integer, flags As UInteger) As Boolean
    End Function

    <DllImport("user32.dll")>
    Private Shared Function SetWindowRgn(hWnd As IntPtr, region As IntPtr, redraw As Boolean) As Integer
    End Function

    <DllImport("user32.dll")>
    Private Shared Function GetWindowRgn(hWnd As IntPtr, region As IntPtr) As Integer
    End Function

    <DllImport("user32.dll")>
    Private Shared Function RedrawWindow(hWnd As IntPtr, rect As IntPtr, region As IntPtr, flags As UInteger) As Boolean
    End Function

    <DllImport("user32.dll")>
    Private Shared Function MonitorFromWindow(hWnd As IntPtr, flags As UInteger) As IntPtr
    End Function

    <DllImport("user32.dll")>
    Private Shared Function GetMonitorInfo(monitor As IntPtr, ByRef info As MONITORINFO) As Boolean
    End Function

    <DllImport("user32.dll")>
    Private Shared Function SystemParametersInfo(action As UInteger, param As UInteger, ByRef value As RECT, flags As UInteger) As Boolean
    End Function

    <DllImport("user32.dll")>
    Private Shared Function SendMessageTimeout(hWnd As IntPtr, msg As UInteger, wParam As IntPtr, lParam As IntPtr, flags As UInteger, timeout As UInteger, ByRef result As IntPtr) As IntPtr
    End Function

    <DllImport("user32.dll")>
    Private Shared Function GetCursorPos(ByRef point As POINT) As Boolean
    End Function

    <DllImport("user32.dll")>
    Private Shared Sub mouse_event(flags As UInteger, dx As Integer, dy As Integer, data As Integer, extra As IntPtr)
    End Sub

    <DllImport("user32.dll", CharSet:=CharSet.Unicode)>
    Private Shared Function SetProp(hWnd As IntPtr, name As String, data As IntPtr) As Boolean
    End Function

    <DllImport("user32.dll", CharSet:=CharSet.Unicode)>
    Private Shared Function GetProp(hWnd As IntPtr, name As String) As IntPtr
    End Function

    <DllImport("user32.dll", CharSet:=CharSet.Unicode)>
    Private Shared Function RemoveProp(hWnd As IntPtr, name As String) As IntPtr
    End Function

    <DllImport("gdi32.dll")>
    Private Shared Function CreateRectRgn(x1 As Integer, y1 As Integer, x2 As Integer, y2 As Integer) As IntPtr
    End Function

    <DllImport("gdi32.dll")>
    Private Shared Function CombineRgn(dest As IntPtr, src1 As IntPtr, src2 As IntPtr, mode As Integer) As Integer
    End Function

    <DllImport("gdi32.dll")>
    Private Shared Function EqualRgn(a As IntPtr, b As IntPtr) As Boolean
    End Function

    <DllImport("gdi32.dll")>
    Private Shared Function DeleteObject(handle As IntPtr) As Boolean
    End Function

#End Region

#Region "State"

    Private Class TrayState
        Public ReadOnly Segments As IntPtr = CreateRectRgn(0, 0, 0, 0) 'region without the hover strip
        Public HasStrip As Boolean
        Public NeedsCheck As Boolean = True
        Public NextCheck As DateTime
        Public LastWindow As RECT
        Public Shapes As SegmentShape() = New SegmentShape() {}
        Public Smoother As CornerSmoother 'created when the corners are first smoothed
        Public SmoothWindow As RECT       'where the taskbar was at the last tick, it must hold still
    End Class

    Private Shared ReadOnly sync As New Object
    Private Shared ReadOnly trays As New Dictionary(Of IntPtr, TrayState)
    Private Shared ReadOnly monitorsToNotify As New HashSet(Of IntPtr)
    Private Shared ReadOnly markCallback As New EnumProc(AddressOf MarkWindow)
    Private Shared ReadOnly resets As New Queue(Of DateTime)

    Private Shared stopping As Boolean
    Private Shared markEnabled As Boolean
    Private Shared windowsMarked As Boolean
    Private Shared fullscreenActive As Boolean
    Private Shared nextSlowTick As DateTime
    Private Shared pausedUntil As DateTime
    Private Shared behindWindow As IntPtr   'maximized window that keeps the taskbar behind it
    Private Shared behindCount As Integer
    Private Shared nextNudge As DateTime
    Private Shared nextRaise As DateTime
    Private Shared nextMark As DateTime
    Private Shared peekPausedUntil As DateTime
    Private Shared blurDueAt As DateTime
    Private Shared blurSignature As String
    Private Shared lastEdgeText As String
    Private Shared nextBlurRefresh As DateTime

    Private Shared edgeFillActive As Boolean
    Private Shared edgeFillTray As IntPtr
    Private Shared edgeFillMonitor As RECT
    Private Shared darkMode As Boolean
    Private Shared nextThemeCheck As DateTime

    Private Shared logLines As Integer
    Private Shared foregroundKey As String = ""
    Private Shared foregroundSince As DateTime
    Private Shared foregroundLogged As Boolean

#End Region

#Region "Public"

    'Used by the position calculator instead of SetWindowRgn: keeps a copy of the segment region
    'and applies it under the same lock as the helper thread
    Friend Shared Sub ApplySegments(tray As IntPtr, region As IntPtr, shapes As SegmentShape())
        SyncLock sync
            Dim state As TrayState = Nothing
            If Not trays.TryGetValue(tray, state) Then
                state = New TrayState
                trays.Add(tray, state)
            End If

            CombineRgn(state.Segments, region, region, RGN_COPY)
            state.Shapes = shapes
            SetWindowRgn(tray, region, True) 'Windows owns the region from here on
            state.HasStrip = False
            state.NeedsCheck = True
        End SyncLock
    End Sub

    Public Shared Sub Start()
        Dim worker As New Thread(AddressOf Run)
        worker.IsBackground = True
        worker.Start()

        WindowWatcher.Start(AddressOf MarkNewWindow, AddressOf OnWindowChanged)
    End Sub

    'Stops the helper and gives everything back to Explorer
    Public Shared Sub Shutdown()
        SyncLock sync
            stopping = True
            MarkWindows(False)
            BottomEdgeFill.Hide()
            For Each state In trays.Values
                If state.Smoother IsNot Nothing Then state.Smoother.Hide()
            Next
            If fullscreenActive Then RaiseTaskbars()
        End SyncLock
        RestoreWorkArea()
    End Sub

    'Removes our window marks and gives the taskbar its reserved space back
    Public Shared Sub RestoreWorkArea()
        Try
            MarkWindows(False)
            If IsAutoHide() Then Exit Sub

            For Each className In {"Shell_TrayWnd", "Shell_SecondaryTrayWnd"}
                Dim tray As IntPtr = Win32.FindWindow(className, Nothing)
                Dim window As RECT, info As MONITORINFO, monitor As IntPtr
                If tray = IntPtr.Zero OrElse Not TryGetBottomTaskbar(tray, window, info, monitor) Then Continue For

                'Only undo our own extension
                If info.rcWork.Bottom >= info.rcMonitor.Bottom AndAlso window.Top < info.rcMonitor.Bottom - HiddenTolerance Then
                    Dim work As RECT = info.rcWork
                    work.Bottom = window.Top
                    SystemParametersInfo(SPI_SETWORKAREA, 0, work, SPIF_SENDCHANGE)
                End If
            Next
        Catch ex As Exception
            Log("restore failed: " & ex.Message)
        End Try
    End Sub

#End Region

#Region "Main loop"

    Private Shared Sub Run()
        Do
            Dim monitors As IntPtr() = Nothing
            Try
                SyncLock sync
                    If stopping Then Exit Sub
                    Tick()
                    If monitorsToNotify.Count > 0 Then
                        monitors = monitorsToNotify.ToArray()
                        monitorsToNotify.Clear()
                    End If
                End SyncLock

                If monitors IsNot Nothing Then NotifyMaximized(monitors)
            Catch ex As Exception
                Log("error: " & ex.Message)
            End Try

            Thread.Sleep(TickMs)
        Loop
    End Sub

    Private Shared Sub Tick()
        Dim autoHide As Boolean = IsAutoHide()

        For Each pair In trays.ToList()
            If IsWindow(pair.Key) Then
                UpdateRegion(pair.Key, pair.Value, autoHide)
                UpdateSmoothing(pair.Key, pair.Value)
            Else
                DeleteObject(pair.Value.Segments)
                If pair.Value.Smoother IsNot Nothing Then pair.Value.Smoother.Close()
                trays.Remove(pair.Key)
            End If
        Next

        Dim slowTick As Boolean = Not autoHide AndAlso DateTime.UtcNow >= nextSlowTick

        If autoHide Then
            If windowsMarked Then MarkWindows(False)
            If fullscreenActive Then
                RaiseTaskbars()
                fullscreenActive = False
            End If
            DeactivateEdgeFill()
        ElseIf slowTick Then
            nextSlowTick = DateTime.UtcNow.AddMilliseconds(SlowTickMs)
            'Before the work area grows, so windows resized by it are already marked. New windows are
            'marked by WindowWatcher while they appear, so a slow round is enough for the others.
            If Not windowsMarked OrElse DateTime.UtcNow >= nextMark Then
                nextMark = DateTime.UtcNow.AddMilliseconds(MarkIntervalMs)
                MarkWindows(True)
            End If
            ExtendWorkAreas()
            UpdatePeekPause()
            UpdateFullscreen()
            KeepTaskbarInFront()
            UpdateEdgeFillTarget()
            LogForeground()
        End If

        RefreshBlur()

        'The copy of the pixel row follows the window content, so it is refreshed on every tick
        If edgeFillActive Then
            BottomEdgeFill.Paint(edgeFillMonitor.Left, edgeFillMonitor.Bottom, edgeFillMonitor.Right - edgeFillMonitor.Left, edgeFillTray, slowTick)
        End If
    End Sub

#End Region

#Region "Auto-hide: hover strip"

    Private Shared Sub UpdateRegion(tray As IntPtr, state As TrayState, autoHide As Boolean)
        Dim window As RECT, info As MONITORINFO, monitor As IntPtr
        If Not TryGetBottomTaskbar(tray, window, info, monitor) Then Exit Sub

        Dim hidden As Boolean = window.Top >= info.rcMonitor.Bottom - HiddenTolerance
        Dim wantStrip As Boolean = autoHide AndAlso hidden AndAlso CursorAtEdge(window, info)

        'The region is only compared when something may have changed. Explorer can reset it when
        'the taskbar moves, so a slow periodic check catches a lost update as well.
        Dim now As DateTime = DateTime.UtcNow
        If Not (state.NeedsCheck OrElse wantStrip <> state.HasStrip OrElse now >= state.NextCheck OrElse Not SameRect(window, state.LastWindow)) Then Exit Sub
        state.NeedsCheck = False
        state.NextCheck = now.AddSeconds(1)
        state.LastWindow = window

        Dim wanted As IntPtr = CreateRectRgn(0, 0, 0, 0)
        CombineRgn(wanted, state.Segments, state.Segments, RGN_COPY)
        If wantStrip Then
            Dim strip As IntPtr = CreateRectRgn(0, 0, window.Right - window.Left, StripHeight)
            CombineRgn(wanted, wanted, strip, RGN_OR)
            DeleteObject(strip)
        End If

        Dim current As IntPtr = CreateRectRgn(0, 0, 0, 0)
        Dim differs As Boolean = GetWindowRgn(tray, current) = 0 OrElse Not EqualRgn(current, wanted)
        DeleteObject(current)

        If Not differs Then
            DeleteObject(wanted)
            state.HasStrip = wantStrip
        ElseIf SetWindowRgn(tray, wanted, True) = 0 Then
            DeleteObject(wanted) 'on success Windows owns the region, otherwise we have to free it
        Else
            If state.HasStrip AndAlso Not wantStrip Then RedrawWindow(tray, IntPtr.Zero, IntPtr.Zero, RDW_REFRESH)
            'An empty mouse move makes Explorer notice that the taskbar is now under the cursor
            If wantStrip AndAlso Not state.HasStrip Then mouse_event(MOUSEEVENTF_MOVE, 0, 0, 0, IntPtr.Zero)
            state.HasStrip = wantStrip
        End If
    End Sub

    Private Shared Function CursorAtEdge(window As RECT, info As MONITORINFO) As Boolean
        Dim cursor As POINT
        If Not GetCursorPos(cursor) Then Return False

        Return cursor.Y >= info.rcMonitor.Bottom - StripHeight AndAlso cursor.Y < info.rcMonitor.Bottom AndAlso
            cursor.X >= window.Left AndAlso cursor.X < window.Right
    End Function

#End Region

#Region "Fixed taskbar: work area"

    Private Shared Sub ExtendWorkAreas()
        If DateTime.UtcNow < pausedUntil Then Exit Sub

        For Each tray In trays.Keys
            Dim window As RECT, info As MONITORINFO, monitor As IntPtr
            If Not TryGetBottomTaskbar(tray, window, info, monitor) Then Continue For
            If window.Top >= info.rcMonitor.Bottom - HiddenTolerance OrElse info.rcWork.Bottom >= info.rcMonitor.Bottom Then Continue For

            If ExplorerKeepsResetting() Then Exit Sub

            Dim work As RECT = info.rcWork
            work.Bottom = info.rcMonitor.Bottom
            'No SPIF_SENDCHANGE: broadcasting it makes Explorer reserve the taskbar space again
            If SystemParametersInfo(SPI_SETWORKAREA, 0, work, 0) Then
                monitorsToNotify.Add(monitor)
                Log("work area extended to " & work.Bottom)
            End If
        Next
    End Sub

    'Gives up for a minute when Explorer keeps taking the work area back, instead of flickering
    Private Shared Function ExplorerKeepsResetting() As Boolean
        Dim now As DateTime = DateTime.UtcNow
        Do While resets.Count > 0 AndAlso (now - resets.Peek()).TotalSeconds > 10
            resets.Dequeue()
        Loop

        If resets.Count >= 4 Then
            resets.Clear()
            pausedUntil = now.AddSeconds(60)
            Log("work area keeps being reset, pausing for 60 s")
            Return True
        End If

        resets.Enqueue(now)
        Return False
    End Function

    'Already maximized windows only follow the new work area when they are told about it
    Private Shared Sub NotifyMaximized(monitors As IntPtr())
        Dim notified As Integer = 0
        EnumWindows(Function(hWnd, lParam)
                        If IsWindowVisible(hWnd) AndAlso IsZoomed(hWnd) AndAlso
                           Array.IndexOf(monitors, MonitorFromWindow(hWnd, MONITOR_DEFAULTTONEAREST)) >= 0 Then
                            Dim result As IntPtr
                            SendMessageTimeout(hWnd, WM_SETTINGCHANGE, New IntPtr(CInt(SPI_SETWORKAREA)), IntPtr.Zero, SMTO_ABORTIFHUNG, 200, result)
                            notified += 1
                        End If
                        Return True
                    End Function, IntPtr.Zero)
        Log("maximized windows notified: " & notified)
    End Sub

#End Region

#Region "Smooth corners"

    'Keeps the smooth corners of a taskbar drawn, or hides them when they would be in the way: a
    'fullscreen window, a taskbar that is hidden or still sliding in or out
    Private Shared Sub UpdateSmoothing(tray As IntPtr, state As TrayState)
        Dim window As RECT, info As MONITORINFO, monitor As IntPtr
        Dim onScreen As Boolean = TryGetBottomTaskbar(tray, window, info, monitor) AndAlso window.Top < info.rcMonitor.Bottom - HiddenTolerance
        Dim settled As Boolean = onScreen AndAlso SameRect(window, state.SmoothWindow)
        state.SmoothWindow = window

        If settled AndAlso SegmentGeometry.SmoothCorners AndAlso Not fullscreenActive AndAlso state.Shapes.Length > 0 Then
            If state.Smoother Is Nothing Then state.Smoother = New CornerSmoother
            state.Smoother.Refresh(window.Left, window.Top, window.Right - window.Left, window.Bottom - window.Top, state.Shapes)
        ElseIf state.Smoother IsNot Nothing Then
            state.Smoother.Hide()
        End If
    End Sub

#End Region

#Region "Fixed taskbar: last pixel row"

    'Decides whether the last pixel row has to be filled: dark theme, a visible taskbar and a window
    'of a listed class as the topmost maximized window of the monitor. Other windows on top of it,
    'that are not maximized, do not change that, the row is still visible next to them.
    Private Shared Sub UpdateEdgeFillTarget()
        edgeFillActive = False

        If IsDarkMode() Then
            For Each tray In trays.Keys
                Dim window As RECT, info As MONITORINFO, trayMonitor As IntPtr
                If TryGetBottomTaskbar(tray, window, info, trayMonitor) AndAlso window.Top < info.rcMonitor.Bottom - HiddenTolerance AndAlso
                   info.rcWork.Bottom >= info.rcMonitor.Bottom Then
                    Dim top As IntPtr = TopMaximizedWindow(trayMonitor)

                    If top <> IntPtr.Zero AndAlso Array.IndexOf(EdgeFillClasses, ClassOf(top)) >= 0 Then
                        edgeFillTray = tray
                        edgeFillMonitor = info.rcMonitor
                        edgeFillActive = True
                        Exit For
                    End If
                End If
            Next
        End If

        If Not edgeFillActive Then BottomEdgeFill.Hide()
    End Sub

    'The maximized window that is in front of all others on the monitor, if there is one
    Private Shared Function TopMaximizedWindow(monitor As IntPtr) As IntPtr
        Dim found As IntPtr = IntPtr.Zero
        Dim callback As New EnumProc(Function(window As IntPtr, lParam As IntPtr) As Boolean
                                         If IsWindowVisible(window) AndAlso Not IsIconic(window) AndAlso IsZoomed(window) AndAlso
                                            (GetStyle(window, GWL_EXSTYLE) And WS_EX_TOOLWINDOW) = 0 AndAlso
                                            Not IsShellWindow(window) AndAlso Not IsCloaked(window) AndAlso
                                            MonitorFromWindow(window, MONITOR_DEFAULTTONEAREST) = monitor Then
                                             found = window
                                             Return False 'the windows come in z-order, the first one is in front
                                         End If
                                         Return True
                                     End Function)
        EnumWindows(callback, IntPtr.Zero)
        Return found
    End Function

    'Windows of other virtual desktops and hidden store apps are still "visible" but cloaked
    Private Shared Function IsCloaked(window As IntPtr) As Boolean
        Dim cloaked As Integer = 0
        Return DwmGetWindowAttribute(window, DWMWA_CLOAKED, cloaked, 4) = 0 AndAlso cloaked <> 0
    End Function

    Private Shared Sub DeactivateEdgeFill()
        If edgeFillActive Then
            edgeFillActive = False
            BottomEdgeFill.Hide()
        End If
    End Sub

    Private Shared Function IsDarkMode() As Boolean
        If DateTime.UtcNow >= nextThemeCheck Then
            nextThemeCheck = DateTime.UtcNow.AddSeconds(2)
            Dim value As Object = Microsoft.Win32.Registry.GetValue(ThemeKey, "AppsUseLightTheme", 1)
            darkMode = TypeOf value Is Integer AndAlso CInt(value) = 0
        End If
        Return darkMode
    End Function

#End Region

#Region "Fixed taskbar: fullscreen handling"

    'Marks every window as "not fullscreen" for Explorer, or removes the marks again
    Private Shared Sub MarkWindows(enable As Boolean)
        markEnabled = enable
        windowsMarked = enable
        EnumWindows(markCallback, IntPtr.Zero)
    End Sub

    'Called while a window is being created or shown, before Explorer has judged it
    Friend Shared Sub MarkNewWindow(window As IntPtr)
        If Not markEnabled OrElse stopping Then Exit Sub
        If GetProp(window, OwnMarkProp) <> IntPtr.Zero OrElse GetProp(window, NonRudeProp) <> IntPtr.Zero Then Exit Sub
        If IsShellWindow(window) Then Exit Sub

        SetProp(window, NonRudeProp, New IntPtr(1))
        SetProp(window, OwnMarkProp, New IntPtr(1))
    End Sub

    Private Shared Function MarkWindow(hWnd As IntPtr, lParam As IntPtr) As Boolean
        Dim monitor As IntPtr

        If GetProp(hWnd, OwnMarkProp) <> IntPtr.Zero Then
            'A window of ours that became fullscreen has to behave like one
            If Not markEnabled OrElse IsRealFullscreen(hWnd, monitor) Then
                RemoveProp(hWnd, NonRudeProp)
                RemoveProp(hWnd, OwnMarkProp)
            End If
        ElseIf markEnabled AndAlso IsWindowVisible(hWnd) AndAlso GetProp(hWnd, NonRudeProp) = IntPtr.Zero AndAlso
               Not IsShellWindow(hWnd) AndAlso Not IsRealFullscreen(hWnd, monitor) Then
            SetProp(hWnd, NonRudeProp, New IntPtr(1))
            SetProp(hWnd, OwnMarkProp, New IntPtr(1))
        End If

        Return True
    End Function

    'A real fullscreen window covers the taskbar, like Explorer does when nothing interferes
    Private Shared Sub UpdateFullscreen()
        Dim foreground As IntPtr = GetForegroundWindow()
        Dim monitor As IntPtr
        Dim isFullscreen As Boolean = IsRealFullscreen(foreground, monitor)

        If isFullscreen Then
            For Each tray In trays.Keys
                If MonitorFromWindow(tray, MONITOR_DEFAULTTONEAREST) = monitor AndAlso IsInFront(tray, foreground) Then
                    SetWindowPos(tray, foreground, 0, 0, 0, 0, SWP_NOMOVE Or SWP_NOSIZE Or SWP_NOACTIVATE)
                    Log("fullscreen window: taskbar sent behind it")
                End If
            Next
        ElseIf fullscreenActive Then
            RaiseTaskbars()
            Log("fullscreen ended: taskbar brought back")
        End If

        fullscreenActive = isFullscreen
    End Sub

    'Safety net for a window that Explorer still takes for fullscreen although it is not one, for
    'example one that was shown before it could be marked. The taskbar is put back in front of it.
    'When Explorer pushes it back again, the window is made to resize for a moment, which is when
    'Explorer looks at the window again and finds the mark.
    Private Shared Sub KeepTaskbarInFront()
        Dim foreground As IntPtr = GetForegroundWindow()
        Dim monitor As IntPtr

        'Not while the desktop is shown or peeked at, and only for a real window of an app
        If DateTime.UtcNow < peekPausedUntil OrElse foreground = IntPtr.Zero OrElse IsShellWindow(foreground) OrElse
           Not IsWindowVisible(foreground) OrElse IsIconic(foreground) OrElse IsCloaked(foreground) OrElse
           IsRealFullscreen(foreground, monitor) OrElse Not (IsZoomed(foreground) OrElse CoversMonitor(foreground, monitor)) Then
            behindCount = 0
            Exit Sub
        End If
        monitor = MonitorFromWindow(foreground, MONITOR_DEFAULTTONEAREST)

        Dim behind As Boolean = False
        For Each tray In trays.Keys
            If MonitorFromWindow(tray, MONITOR_DEFAULTTONEAREST) = monitor AndAlso Not IsInFront(tray, foreground) Then
                behind = True
            End If
        Next

        If Not behind Then
            behindCount = 0
            Exit Sub
        End If

        If foreground <> behindWindow Then
            behindWindow = foreground
            behindCount = 0
            nextRaise = DateTime.MinValue
            Log("taskbar behind " & ClassOf(foreground) & ", windows in front: " & DescribeZOrder())
        End If

        'Explorer may take the taskbar back again, so raising it over and over would only make it
        'flicker: it is raised at once, and after that at most once a second
        If DateTime.UtcNow >= nextRaise Then
            nextRaise = DateTime.UtcNow.AddMilliseconds(RaiseIntervalMs)
            For Each tray In trays.Keys
                If MonitorFromWindow(tray, MONITOR_DEFAULTTONEAREST) = monitor Then
                    SetWindowPos(tray, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE Or SWP_NOSIZE Or SWP_NOACTIVATE)
                End If
            Next
            Log("safety net: taskbar raised over " & ClassOf(foreground))
        End If
        behindCount += 1

        If behindCount >= 3 AndAlso DateTime.UtcNow >= nextNudge Then
            behindCount = 0
            nextNudge = DateTime.UtcNow.AddMilliseconds(NudgeIntervalMs)
            MarkNewWindow(foreground)
            MakeExplorerLookAgain(foreground)
        End If
    End Sub

    'Shrinks the window until it no longer covers the whole monitor (a maximized window reaches a few
    'pixels beyond it) and restores it, without waiting for the window to answer. Explorer looks at
    'a window again when its position changes.
    Private Shared Sub MakeExplorerLookAgain(window As IntPtr)
        Dim rect As RECT
        If Not GetWindowRect(window, rect) Then Exit Sub

        Dim width As Integer = rect.Right - rect.Left
        Dim height As Integer = rect.Bottom - rect.Top
        Dim flags As UInteger = SWP_NOZORDER Or SWP_NOACTIVATE Or SWP_ASYNCWINDOWPOS
        SetWindowPos(window, IntPtr.Zero, rect.Left, rect.Top, width, height - NudgeShrink, flags)
        SetWindowPos(window, IntPtr.Zero, rect.Left, rect.Top, width, height, flags)
        Log("window resized once so that Explorer looks at it again: " & ClassOf(window))
    End Sub

    'The first windows of the z-order with their class and whether they are topmost, for the log
    Private Shared Function DescribeZOrder() As String
        Dim text As New System.Text.StringBuilder
        Dim current As IntPtr = GetTopWindow(IntPtr.Zero)
        Dim shown As Integer = 0
        Do While current <> IntPtr.Zero AndAlso shown < 6
            If IsWindowVisible(current) Then
                text.Append(ClassOf(current)).Append(If((GetStyle(current, GWL_EXSTYLE) And &H8) <> 0, "(top) ", " "))
                shown += 1
            End If
            current = GetWindow(current, GW_HWNDNEXT)
        Loop
        Return text.ToString().Trim()
    End Function

    Private Shared Sub RaiseTaskbars()
        For Each tray In trays.Keys
            SetWindowPos(tray, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE Or SWP_NOSIZE Or SWP_NOACTIVATE)
        Next
    End Sub

    'Real fullscreen: exactly the monitor, without title bar and without resize border. Maximized
    'windows keep their resize border, even when they draw their own title bar.
    Private Shared Function IsRealFullscreen(window As IntPtr, ByRef monitor As IntPtr) As Boolean
        If window = IntPtr.Zero OrElse Not IsWindowVisible(window) Then Return False

        Dim style As Integer = GetStyle(window, GWL_STYLE)
        If (style And WS_CAPTION) = WS_CAPTION OrElse (style And WS_THICKFRAME) <> 0 Then Return False
        If IsShellWindow(window) Then Return False

        Return CoversMonitor(window, monitor)
    End Function

    'True when the window covers the whole monitor it is on
    Private Shared Function CoversMonitor(window As IntPtr, ByRef monitor As IntPtr) As Boolean
        Dim rect As RECT
        Dim info As New MONITORINFO
        monitor = MonitorFromWindow(window, MONITOR_DEFAULTTONEAREST)
        info.cbSize = Marshal.SizeOf(info)
        If Not GetWindowRect(window, rect) OrElse Not GetMonitorInfo(monitor, info) Then Return False

        Return rect.Left <= info.rcMonitor.Left AndAlso rect.Top <= info.rcMonitor.Top AndAlso
            rect.Right >= info.rcMonitor.Right AndAlso rect.Bottom >= info.rcMonitor.Bottom
    End Function

    'The desktop and the taskbars must never be marked or treated as fullscreen
    Private Shared Function IsShellWindow(window As IntPtr) As Boolean
        Dim className As String = ClassOf(window)

        Return className = "Progman" OrElse className = "WorkerW" OrElse
            className = "Shell_TrayWnd" OrElse className = "Shell_SecondaryTrayWnd"
    End Function

    'True when the taskbar is in front of the window. The z-order is only touched when it is
    'wrong, so there is no endless back and forth with Explorer.
    Private Shared Function IsInFront(tray As IntPtr, window As IntPtr) As Boolean
        Dim current As IntPtr = GetWindow(window, GW_HWNDPREV)
        Dim steps As Integer = 0
        Do While current <> IntPtr.Zero AndAlso steps < 3000
            If current = tray Then Return True
            current = GetWindow(current, GW_HWNDPREV)
            steps += 1
        Loop
        Return False
    End Function

#End Region

#Region "Peek and blur"

    'While the mouse is on the "show desktop" button, or the desktop is in front, Explorer is busy
    'with hiding and restoring the windows, and nothing of ours may touch them in that time
    Private Shared Sub UpdatePeekPause()
        Dim cursor As POINT
        Dim foreground As IntPtr = GetForegroundWindow()
        Dim paused As Boolean = foreground <> IntPtr.Zero AndAlso IsShellWindow(foreground)

        If Not paused AndAlso GetCursorPos(cursor) Then
            For Each tray In trays.Keys
                Dim peek As Rectangle
                If TaskbarControls.TryGetPeekScreenRect(tray, peek) Then
                    peek.Inflate(2, 2)
                    If peek.Contains(cursor.X, cursor.Y) Then
                        paused = True
                        Exit For
                    End If
                End If
            Next
        End If

        If paused Then peekPausedUntil = DateTime.UtcNow.AddMilliseconds(PeekPauseMs)
        LogRightEdge()
    End Sub

    'For diagnosis: which window is under the mouse when it is at the right edge of the screen, in
    'the rows of the taskbar. Written to the log when it changes.
    Private Shared Sub LogRightEdge()
        Dim cursor As POINT
        If Not GetCursorPos(cursor) Then Exit Sub

        For Each tray In trays.Keys
            Dim window As RECT, info As MONITORINFO, monitor As IntPtr
            If TryGetBottomTaskbar(tray, window, info, monitor) AndAlso cursor.X >= window.Right - 8 AndAlso cursor.X < window.Right AndAlso
               cursor.Y >= window.Top AndAlso cursor.Y < window.Bottom Then
                Dim under As IntPtr = WindowFromPoint(cursor)
                Dim rect As RECT
                GetWindowRect(under, rect)
                Dim beside As IntPtr = WindowFromPoint(New POINT With {.X = cursor.X - 3, .Y = cursor.Y})
                Dim text As String = "over " & ClassOf(under) & " " & rect.Left & ".." & rect.Right & " x " & rect.Top & ".." & rect.Bottom &
                    ", 3 px to the left it is " & ClassOf(beside) & ", taskbar topmost=" & ((GetStyle(tray, GWL_EXSTYLE) And &H8) <> 0)
                If text <> lastEdgeText Then
                    lastEdgeText = text
                    Log("mouse " & cursor.X & "," & cursor.Y & ": " & text)
                End If
                Exit For
            End If
        Next
    End Sub

    'The blur of the taskbar is made of what is behind it. Windows only makes it again when the style
    'changes, so TaskbarStyle is asked to do that when the windows behind the taskbar changed (see
    'WindowWatcher). It waits for the window to settle, and happens once for a whole series of
    'events, and not more often than once a second, because every change of the style makes
    'Windows blur again.
    Friend Shared Sub OnWindowChanged(window As IntPtr)
        If Settings.TaskbarStyle <> 2 AndAlso Settings.TaskbarStyle <> 3 Then Exit Sub

        'Every change of the blur shows as a flash, so it is only made when another window comes to
        'the front or the window gets maximized, minimized or restored. Switching tabs, popups of the
        'same app and moving a window leave this the same.
        Dim root As IntPtr = GetAncestor(window, GA_ROOT)
        If root = IntPtr.Zero Then root = window
        Dim signature As String = root.ToString() & "/" & IsZoomed(root) & "/" & IsIconic(root)
        If signature = blurSignature Then Exit Sub
        blurSignature = signature

        If blurDueAt = DateTime.MinValue Then blurDueAt = DateTime.UtcNow.AddMilliseconds(BlurSettleMs)
    End Sub

    Private Shared Sub RefreshBlur()
        If blurDueAt = DateTime.MinValue Then Exit Sub

        Dim now As DateTime = DateTime.UtcNow
        If now < blurDueAt OrElse now < nextBlurRefresh Then Exit Sub

        blurDueAt = DateTime.MinValue
        nextBlurRefresh = now.AddMilliseconds(BlurRefreshMs)
        TaskbarStyle.RefreshRequested = True
        Log("blur refreshed")
    End Sub

#End Region

#Region "Helpers"

    Private Shared Function IsAutoHide() As Boolean
        Dim data As New APPBARDATA
        data.cbSize = Marshal.SizeOf(data)
        Return (SHAppBarMessage(ABM_GETSTATE, data).ToInt64() And ABS_AUTOHIDE) <> 0
    End Function

    'Gives the geometry of a taskbar, but only when it is a horizontal one on the lower half
    Private Shared Function TryGetBottomTaskbar(tray As IntPtr, ByRef window As RECT, ByRef info As MONITORINFO, ByRef monitor As IntPtr) As Boolean
        If Not GetWindowRect(tray, window) Then Return False

        monitor = MonitorFromWindow(tray, MONITOR_DEFAULTTONEAREST)
        info.cbSize = Marshal.SizeOf(info)
        If Not GetMonitorInfo(monitor, info) Then Return False

        Dim horizontal As Boolean = window.Right - window.Left > window.Bottom - window.Top
        Dim lowerHalf As Boolean = window.Top > (info.rcMonitor.Top + info.rcMonitor.Bottom) \ 2
        Return horizontal AndAlso lowerHalf
    End Function

    Private Shared Function ClassOf(window As IntPtr) As String
        Dim name As New StringBuilder(64)
        GetClassName(window, name, name.Capacity)
        Return name.ToString()
    End Function

    Private Shared Function SameRect(a As RECT, b As RECT) As Boolean
        Return a.Left = b.Left AndAlso a.Top = b.Top AndAlso a.Right = b.Right AndAlso a.Bottom = b.Bottom
    End Function

#End Region

#Region "Diagnostics"

    'Logs the window in front once it has been stable for a moment, with the taskbar position
    'relative to it. Written next to the executable and capped in size.
    Private Shared Sub LogForeground()
        Dim foreground As IntPtr = GetForegroundWindow()
        Dim rect As RECT
        GetWindowRect(foreground, rect)

        Dim key As String = ClassOf(foreground) & " rect=" & rect.Left & "," & rect.Top & "," & rect.Right & "," & rect.Bottom &
            " maximized=" & IsZoomed(foreground) & " style=" & GetStyle(foreground, GWL_STYLE).ToString("X")
        Dim now As DateTime = DateTime.UtcNow

        If key <> foregroundKey Then
            foregroundKey = key
            foregroundSince = now
            foregroundLogged = False
        ElseIf Not foregroundLogged AndAlso (now - foregroundSince).TotalMilliseconds >= 400 Then
            foregroundLogged = True
            Dim inFront As String = "n/a"
            For Each tray In trays.Keys
                inFront = IsInFront(tray, foreground).ToString()
                Exit For
            Next
            Log("foreground " & key & " taskbarInFront=" & inFront)
        End If
    End Sub

    Friend Shared Sub Log(text As String)
        If logLines >= MaxLogLines Then Exit Sub

        Try
            Dim path As String = IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "segment-log.txt")
            Dim line As String = DateTime.Now.ToString("HH:mm:ss.fff") & " " & text & Environment.NewLine
            If logLines = 0 Then
                IO.File.WriteAllText(path, line)
            Else
                IO.File.AppendAllText(path, line)
            End If
            logLines += 1
        Catch
        End Try
    End Sub

#End Region

End Class
