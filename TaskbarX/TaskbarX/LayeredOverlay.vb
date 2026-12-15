Option Strict On

Imports System.Runtime.InteropServices
Imports System.Threading

'A window that stays on top, never takes the focus, lets every click through and shows a bitmap
'with its own transparency. All overlays share one thread, which runs their message loop.
Friend NotInheritable Class LayeredOverlay

#Region "Native"

    Private Const ULW_ALPHA As UInteger = 2
    Private Const AC_SRC_ALPHA As Byte = 1
    Private Const SW_HIDE As Integer = 0
    Private Const SWP_NOSIZE As UInteger = 1
    Private Const SWP_NOMOVE As UInteger = 2
    Private Const SWP_NOACTIVATE As UInteger = &H10
    Private Const SWP_SHOWWINDOW As UInteger = &H40

    Private Const WS_POPUP As Integer = &H80000000
    Private Const WS_EX_TOPMOST As Integer = &H8
    Private Const WS_EX_TRANSPARENT As Integer = &H20 'clicks go to the window below
    Private Const WS_EX_TOOLWINDOW As Integer = &H80  'no taskbar button, no Alt+Tab entry
    Private Const WS_EX_LAYERED As Integer = &H80000
    Private Const WS_EX_NOACTIVATE As Integer = &H8000000

    <StructLayout(LayoutKind.Sequential)>
    Private Structure POINT
        Public X As Integer
        Public Y As Integer
    End Structure

    <StructLayout(LayoutKind.Sequential)>
    Private Structure SIZE
        Public Width As Integer
        Public Height As Integer
    End Structure

    <StructLayout(LayoutKind.Sequential)>
    Private Structure BLENDFUNCTION
        Public BlendOp As Byte
        Public BlendFlags As Byte
        Public SourceConstantAlpha As Byte
        Public AlphaFormat As Byte
    End Structure

    <DllImport("user32.dll")>
    Private Shared Function UpdateLayeredWindow(hWnd As IntPtr, hdcDst As IntPtr, ByRef pptDst As POINT, ByRef psize As SIZE, hdcSrc As IntPtr, ByRef pptSrc As POINT, key As Integer, ByRef blend As BLENDFUNCTION, flags As UInteger) As Boolean
    End Function

    <DllImport("user32.dll")>
    Private Shared Function ShowWindow(hWnd As IntPtr, command As Integer) As Boolean
    End Function

    <DllImport("user32.dll")>
    Private Shared Function SetWindowPos(hWnd As IntPtr, after As IntPtr, x As Integer, y As Integer, cx As Integer, cy As Integer, flags As UInteger) As Boolean
    End Function

#End Region

#Region "Window"

    Private NotInheritable Class OverlayForm
        Inherits Form

        Protected Overrides ReadOnly Property CreateParams As CreateParams
            Get
                Dim params As CreateParams = MyBase.CreateParams
                params.Style = WS_POPUP
                params.ExStyle = WS_EX_TOPMOST Or WS_EX_TRANSPARENT Or WS_EX_TOOLWINDOW Or WS_EX_LAYERED Or WS_EX_NOACTIVATE
                Return params
            End Get
        End Property

        Protected Overrides ReadOnly Property ShowWithoutActivation As Boolean
            Get
                Return True
            End Get
        End Property
    End Class

    Private Shared ReadOnly threadLock As New Object
    Private Shared ReadOnly threadReady As New ManualResetEvent(False)
    Private Shared threadStarted As Boolean
    Private Shared marshaler As Control 'creates and destroys the windows on the message loop thread

    Private form As OverlayForm
    Private handle As IntPtr

#End Region

#Region "Public"

    Public ReadOnly Property IsValid As Boolean
        Get
            Return handle <> IntPtr.Zero
        End Get
    End Property

    Public Property IsVisible As Boolean

    'Creates the window, still hidden. IsValid tells whether that worked.
    Public Sub New()
        If Not EnsureThread() Then Exit Sub

        marshaler.Invoke(New MethodInvoker(Sub()
                                               form = New OverlayForm
                                               handle = form.Handle 'creates the window without showing it
                                           End Sub))
    End Sub

    'Replaces the bitmap and puts the window at the given place. With perPixelAlpha the bitmap must
    'be 32 bit with premultiplied alpha, otherwise it is shown as it is.
    Public Sub Present(source As IntPtr, x As Integer, y As Integer, width As Integer, height As Integer, perPixelAlpha As Boolean)
        If Not IsValid Then Exit Sub

        Dim target As New POINT With {.X = x, .Y = y}
        Dim size As New SIZE With {.Width = width, .Height = height}
        Dim origin As New POINT
        Dim blend As New BLENDFUNCTION With {.SourceConstantAlpha = 255, .AlphaFormat = If(perPixelAlpha, AC_SRC_ALPHA, CByte(0))}
        UpdateLayeredWindow(handle, IntPtr.Zero, target, size, source, origin, 0, blend, ULW_ALPHA)
    End Sub

    'Shows the window directly below the window "after", or on top of everything topmost for HWND_TOPMOST
    Public Sub Show(after As IntPtr, x As Integer, y As Integer, width As Integer, height As Integer)
        If Not IsValid Then Exit Sub
        SetWindowPos(handle, after, x, y, width, height, SWP_NOACTIVATE Or SWP_SHOWWINDOW)
        IsVisible = True
    End Sub

    Public Sub MoveBelow(after As IntPtr)
        If IsValid Then SetWindowPos(handle, after, 0, 0, 0, 0, SWP_NOMOVE Or SWP_NOSIZE Or SWP_NOACTIVATE)
    End Sub

    Public Sub Hide()
        If IsValid AndAlso IsVisible Then
            ShowWindow(handle, SW_HIDE)
            IsVisible = False
        End If
    End Sub

    Public Sub Close()
        If Not IsValid Then Exit Sub
        Hide()
        Dim closing As OverlayForm = form
        handle = IntPtr.Zero
        marshaler.BeginInvoke(New MethodInvoker(Sub() closing.Dispose()))
    End Sub

#End Region

#Region "Message loop"

    Private Shared Function EnsureThread() As Boolean
        SyncLock threadLock
            If Not threadStarted Then
                threadStarted = True
                Dim worker As New Thread(AddressOf RunMessageLoop)
                worker.SetApartmentState(ApartmentState.STA)
                worker.IsBackground = True
                worker.Start()
            End If
        End SyncLock

        threadReady.WaitOne(2000)
        Return marshaler IsNot Nothing
    End Function

    Private Shared Sub RunMessageLoop()
        Try
            Dim loopControl As New Control
            If loopControl.Handle <> IntPtr.Zero Then marshaler = loopControl
            threadReady.Set()
            Application.Run()
        Catch ex As Exception
            Console.WriteLine("@LayeredOverlay | " & ex.Message)
            threadReady.Set()
        End Try
    End Sub

#End Region

End Class
