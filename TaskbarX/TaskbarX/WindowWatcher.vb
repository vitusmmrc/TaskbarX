Option Strict On

Imports System.Runtime.InteropServices
Imports System.Threading

'Tells when windows come, go, change their title or get the focus, as early as possible.
'
'Explorer decides whether a window is a fullscreen window when the window is shown, and it does not
'look at the NonRudeHWND property again afterwards. A window can only be marked in time if it is
'marked while it is being created, so waiting for the next round of a timer is too late.
Friend NotInheritable Class WindowWatcher

    Private Const EVENT_SYSTEM_FOREGROUND As UInteger = 3
    Private Const EVENT_SYSTEM_MOVESIZEEND As UInteger = &HB
    Private Const EVENT_SYSTEM_MINIMIZESTART As UInteger = &H16
    Private Const EVENT_SYSTEM_MINIMIZEEND As UInteger = &H17
    Private Const EVENT_OBJECT_CREATE As UInteger = &H8000UI
    Private Const EVENT_OBJECT_SHOW As UInteger = &H8002UI
    Private Const EVENT_OBJECT_HIDE As UInteger = &H8003UI
    Private Const EVENT_OBJECT_NAMECHANGE As UInteger = &H800CUI
    Private Const WINEVENT_OUTOFCONTEXT As UInteger = 0
    Private Const WINEVENT_SKIPOWNPROCESS As UInteger = 2
    Private Const OBJID_WINDOW As Integer = 0
    Private Const GA_ROOT As UInteger = 2

    Private Delegate Sub WinEventProc(hook As IntPtr, eventType As UInteger, window As IntPtr, idObject As Integer, idChild As Integer, thread As UInteger, time As UInteger)

    <DllImport("user32.dll")>
    Private Shared Function SetWinEventHook(eventMin As UInteger, eventMax As UInteger, moduleHandle As IntPtr, callback As WinEventProc, processId As UInteger, threadId As UInteger, flags As UInteger) As IntPtr
    End Function

    <DllImport("user32.dll")>
    Private Shared Function GetForegroundWindow() As IntPtr
    End Function

    <DllImport("user32.dll")>
    Private Shared Function GetAncestor(hWnd As IntPtr, flags As UInteger) As IntPtr
    End Function

    Private Shared ReadOnly callback As New WinEventProc(AddressOf OnEvent) 'must stay referenced
    Private Shared onNewWindow As Action(Of IntPtr)
    Private Shared onChange As Action(Of IntPtr)

    'Calls newWindow for every top level window that is created or shown from now on, and changed
    'for everything that changes what is behind the taskbar
    Public Shared Sub Start(newWindow As Action(Of IntPtr), changed As Action(Of IntPtr))
        onNewWindow = newWindow
        onChange = changed

        Dim worker As New Thread(AddressOf RunMessageLoop)
        worker.SetApartmentState(ApartmentState.STA)
        worker.IsBackground = True
        worker.Start()
    End Sub

    'The events are delivered to the thread that asked for them, so it needs a message loop
    Private Shared Sub RunMessageLoop()
        Try
            Const flags As UInteger = WINEVENT_OUTOFCONTEXT Or WINEVENT_SKIPOWNPROCESS
            SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, callback, 0, 0, flags)
            SetWinEventHook(EVENT_SYSTEM_MOVESIZEEND, EVENT_SYSTEM_MOVESIZEEND, IntPtr.Zero, callback, 0, 0, flags)
            SetWinEventHook(EVENT_SYSTEM_MINIMIZESTART, EVENT_SYSTEM_MINIMIZEEND, IntPtr.Zero, callback, 0, 0, flags)
            SetWinEventHook(EVENT_OBJECT_CREATE, EVENT_OBJECT_HIDE, IntPtr.Zero, callback, 0, 0, flags)
            SetWinEventHook(EVENT_OBJECT_NAMECHANGE, EVENT_OBJECT_NAMECHANGE, IntPtr.Zero, callback, 0, 0, flags)
            Application.Run()
        Catch ex As Exception
            Console.WriteLine("@WindowWatcher | " & ex.Message)
        End Try
    End Sub

    Private Shared Sub OnEvent(hook As IntPtr, eventType As UInteger, window As IntPtr, idObject As Integer, idChild As Integer, thread As UInteger, time As UInteger)
        Try
            If idObject <> OBJID_WINDOW OrElse idChild <> 0 OrElse window = IntPtr.Zero OrElse GetAncestor(window, GA_ROOT) <> window Then Exit Sub

            If eventType = EVENT_OBJECT_CREATE OrElse eventType = EVENT_OBJECT_SHOW Then onNewWindow(window)

            'A title that changes somewhere in the background does not change what is behind the taskbar
            If eventType <> EVENT_OBJECT_NAMECHANGE OrElse window = GetForegroundWindow() Then onChange(window)
        Catch
        End Try
    End Sub

End Class
