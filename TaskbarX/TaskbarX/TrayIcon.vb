Option Strict On

Imports System.Globalization
Imports System.Threading

'The icon of TaskbarX in the notification area (under "Show hidden icons"), with a menu to open
'the Configurator, restart TaskbarX or stop it. It runs on a thread of its own with its own
'message loop, because the main thread has none.
Friend NotInheritable Class TrayIcon

    Private Shared icon As NotifyIcon

    Public Shared Sub Start()
        Dim worker As New Thread(AddressOf Run)
        worker.SetApartmentState(ApartmentState.STA)
        worker.IsBackground = True
        worker.Start()
    End Sub

    Private Shared Sub Run()
        Try
            Dim portuguese As Boolean = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName = "pt"
            Dim menu As New ContextMenuStrip
            menu.Items.Add(If(portuguese, "Abrir o Configurador", "Open Configurator"), Nothing, AddressOf OpenConfigurator)
            menu.Items.Add(If(portuguese, "Reiniciar o TaskbarX", "Restart TaskbarX"), Nothing, AddressOf Restart)
            menu.Items.Add(If(portuguese, "Parar o TaskbarX", "Stop TaskbarX"), Nothing, AddressOf [Stop])

            icon = New NotifyIcon With {
                .Icon = My.Resources.icon,
                .Text = "TaskbarX",
                .ContextMenuStrip = menu,
                .Visible = True
            }
            AddHandler icon.MouseDoubleClick, AddressOf OpenConfigurator

            Application.Run()
        Catch ex As Exception
            Console.WriteLine("@TrayIcon | " & ex.Message)
        End Try
    End Sub

    Private Shared Sub Hide()
        If icon IsNot Nothing Then icon.Visible = False
    End Sub

    Private Shared Sub OpenConfigurator(sender As Object, e As EventArgs)
        Try
            Process.Start("TaskbarX Configurator.exe")
        Catch
        End Try
    End Sub

    Private Shared Sub Restart(sender As Object, e As EventArgs)
        Hide()
        Application.Restart()
    End Sub

    Private Shared Sub [Stop](sender As Object, e As EventArgs)
        Hide()
        TaskbarCenter.RevertToZero()
        Main.ResetTaskbarStyle()
        SegmentHelper.Shutdown()
        Environment.Exit(0)
    End Sub

End Class
