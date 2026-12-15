Option Strict On

Imports System.Runtime.InteropServices
Imports System.Threading

'Tells when a top level window is created or shown, as early as possible.
'
'Explorer decides whether a window is a fullscreen window when the window is shown, and it does not
'look at the NonRudeHWND property again afterwards. A window can only be marked in time if it is
'marked while it is being created, so waiting for the next round of a timer is too late.
Friend NotInheritable Class WindowWatcher

    Private Const EVENT_OBJECT_CREATE As UInteger = &H8000UI
    Private Const EVENT_OBJECT_SHOW As UInteger = &H8002UI
    Private Const WINEVENT_OUTOFCONTEXT As UInteger = 0
    Private Const WINEVENT_SKIPOWNPROCESS As UInteger = 2
    Private Const OBJID_WINDOW As Integer = 0
    Private Const GA_ROOT As UInteger = 2

    Private Delegate Sub WinEventProc(hook As IntPtr, eventType As UInteger, window As IntPtr, idObject As Integer, idChild As Integer, thread As UInteger, time As UInteger)

    <DllImport("user32.dll")>
    Private Shared Function SetWinEventHook(eventMin As UInteger, eventMax As UInteger, moduleHandle As IntPtr, callback As WinEventProc, processId As UInteger, threadId As UInteger, flags As UInteger) As IntPtr
    End Function

    <DllImport("user32.dll")>
    Private Shared Function GetAncestor(hWnd As IntPtr, flags As UInteger) As IntPtr
    End Function

    Private Shared ReadOnly callback As New WinEventProc(AddressOf OnEvent) 'must stay referenced
    Private Shared onWindow As Action(Of IntPtr)

    'Calls the action for every top level window that is created or shown from now on
    Public Shared Sub Start(action As Action(Of IntPtr))
        onWindow = action

        Dim worker As New Thread(AddressOf RunMessageLoop)
        worker.SetApartmentState(ApartmentState.STA)
        worker.IsBackground = True
        worker.Start()
    End Sub

    'The events are delivered to the thread that asked for them, so it needs a message loop
    Private Shared Sub RunMessageLoop()
        Try
            SetWinEventHook(EVENT_OBJECT_CREATE, EVENT_OBJECT_SHOW, IntPtr.Zero, callback, 0, 0, WINEVENT_OUTOFCONTEXT Or WINEVENT_SKIPOWNPROCESS)
            Application.Run()
        Catch ex As Exception
            Console.WriteLine("@WindowWatcher | " & ex.Message)
        End Try
    End Sub

    Private Shared Sub OnEvent(hook As IntPtr, eventType As UInteger, window As IntPtr, idObject As Integer, idChild As Integer, thread As UInteger, time As UInteger)
        Try
            If idObject = OBJID_WINDOW AndAlso idChild = 0 AndAlso window <> IntPtr.Zero AndAlso GetAncestor(window, GA_ROOT) = window Then
                onWindow(window)
            End If
        Catch
        End Try
    End Sub

End Class
