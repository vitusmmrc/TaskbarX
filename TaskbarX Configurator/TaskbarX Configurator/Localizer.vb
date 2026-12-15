Option Strict On

Imports System.Globalization
Imports System.IO
Imports System.Runtime.CompilerServices
Imports System.Windows
Imports System.Windows.Controls
Imports System.Windows.Documents
Imports System.Windows.Media

'Translates the texts of the Configurator. The texts are written in English in the window, so the
'translation looks them up in a list and puts the Portuguese text in their place. English stays the
'fallback for every text that is not in the list. The language follows Windows, unless the choice
'in the About tab says otherwise.
Friend NotInheritable Class Localizer

    Public Const AutoLanguage As String = "auto"
    Public Const EnglishLanguage As String = "en"
    Public Const PortugueseLanguage As String = "pt"

    Private Shared ReadOnly SettingFile As String = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TaskbarX", "language.txt")
    Private Shared ReadOnly Originals As New ConditionalWeakTable(Of DependencyObject, OriginalTexts)
    Private Shared choice As String = Nothing

    Private NotInheritable Class OriginalTexts
        Public Text As String
        Public Content As String
        Public ToolTip As String
        Public FontSize As Double
    End Class

    Private Const MinFontSize As Double = 10

#Region "Language"

    'What the user chose: auto, en or pt
    Public Shared Property Language As String
        Get
            If choice Is Nothing Then
                Try
                    choice = If(File.Exists(SettingFile), File.ReadAllText(SettingFile).Trim(), AutoLanguage)
                Catch
                    choice = AutoLanguage
                End Try
                If choice <> EnglishLanguage AndAlso choice <> PortugueseLanguage Then choice = AutoLanguage
            End If
            Return choice
        End Get
        Set(value As String)
            choice = value
            Try
                Directory.CreateDirectory(Path.GetDirectoryName(SettingFile))
                File.WriteAllText(SettingFile, value)
            Catch
            End Try
        End Set
    End Property

    'The language that is really used
    Public Shared ReadOnly Property IsPortuguese As Boolean
        Get
            Dim language As String = Localizer.Language
            If language = AutoLanguage Then Return CultureInfo.CurrentUICulture.TwoLetterISOLanguageName = "pt"
            Return language = PortugueseLanguage
        End Get
    End Property

    'The text in the language in use, for texts that are made in code
    Public Shared Function T(text As String) As String
        Return If(IsPortuguese, Translate(text), text)
    End Function

#End Region

#Region "Window"

    'Puts the texts of the element and everything inside it in the language in use
    Public Shared Sub Apply(root As DependencyObject)
        Dim portuguese As Boolean = IsPortuguese
        Visit(root, portuguese)
    End Sub

    Private Shared Sub Visit(element As DependencyObject, portuguese As Boolean)
        Dim saved As OriginalTexts = Originals.GetValue(element, Function(key) New OriginalTexts With {.Text = Nothing, .Content = Nothing, .ToolTip = Nothing, .FontSize = TextElement.GetFontSize(key)})

        Dim block As TextBlock = TryCast(element, TextBlock)
        If block IsNot Nothing Then
            If saved.Text Is Nothing Then saved.Text = block.Text
            If saved.Text <> "" Then
                SetIfChanged(block, saved.Text, portuguese)
                Fit(block, saved, saved.Text, block.Text, portuguese)
            End If
        End If

        Dim control As ContentControl = TryCast(element, ContentControl)
        If control IsNot Nothing Then
            Dim content As String = TryCast(control.Content, String)
            If saved.Content Is Nothing AndAlso content IsNot Nothing Then saved.Content = content
            Dim wanted As String = If(portuguese, Translate(saved.Content), saved.Content)
            If saved.Content IsNot Nothing AndAlso Not Object.Equals(control.Content, wanted) Then control.Content = wanted
            If saved.Content IsNot Nothing Then Fit(control, saved, saved.Content, wanted, portuguese)
        End If

        Dim frame As FrameworkElement = TryCast(element, FrameworkElement)
        If frame IsNot Nothing Then
            Dim tip As String = TryCast(frame.ToolTip, String)
            If saved.ToolTip Is Nothing AndAlso tip IsNot Nothing Then saved.ToolTip = tip
            Dim wantedTip As String = If(saved.ToolTip IsNot Nothing AndAlso portuguese, Translate(saved.ToolTip), saved.ToolTip)
            If saved.ToolTip IsNot Nothing AndAlso Not Object.Equals(frame.ToolTip, wantedTip) Then frame.ToolTip = wantedTip
        End If

        For Each child As Object In LogicalTreeHelper.GetChildren(element)
            Dim childElement As DependencyObject = TryCast(child, DependencyObject)
            If childElement IsNot Nothing Then Visit(childElement, portuguese)
        Next
    End Sub

    'Portuguese texts are longer than English ones, and the controls have a fixed place. A text that
    'would not fit gets a smaller font, down to a minimum, and the normal one again in English.
    Private Shared Sub Fit(element As FrameworkElement, saved As OriginalTexts, english As String, shown As String, portuguese As Boolean)
        Dim size As Double = saved.FontSize

        If portuguese AndAlso shown <> english Then
            Dim block As TextBlock = TryCast(element, TextBlock)
            Dim wraps As Boolean = block IsNot Nothing AndAlso block.TextWrapping <> TextWrapping.NoWrap

            If wraps Then
                'Fixed width, so the height must not grow
                If Not Double.IsNaN(element.Width) Then
                    Dim limit As Double = Measure(english, element, saved.FontSize, element.Width).Height
                    While size > MinFontSize AndAlso Measure(shown, element, size, element.Width).Height > limit + 0.5
                        size -= 0.5
                    End While
                End If
            Else
                Dim englishWidth As Double = Measure(english, element, saved.FontSize, 0).Width
                Dim budget As Double = englishWidth * 1.2
                If Not Double.IsNaN(element.Width) Then
                    Dim overhead As Double = If(block IsNot Nothing, 0, If(TypeOf element Is Primitives.ToggleButton, 32, 24))
                    budget = Math.Max(englishWidth, element.Width - overhead)
                End If
                While size > MinFontSize AndAlso Measure(shown, element, size, 0).Width > budget
                    size -= 0.5
                End While
            End If
        End If

        If Math.Abs(TextElement.GetFontSize(element) - size) > 0.01 Then element.SetValue(TextElement.FontSizeProperty, size)
    End Sub

    'Size of a text in the font of the element. A wrap width of 0 means one line.
    Private Shared Function Measure(text As String, element As FrameworkElement, size As Double, wrapWidth As Double) As Size
        Dim dpi As Double = 1.0
        Try
            dpi = VisualTreeHelper.GetDpi(element).PixelsPerDip
        Catch
        End Try

        Dim typeface As New Typeface(TextElement.GetFontFamily(element), TextElement.GetFontStyle(element), TextElement.GetFontWeight(element), TextElement.GetFontStretch(element))
        Dim formatted As New FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface, size, Brushes.Black, dpi)
        If wrapWidth > 0 Then formatted.MaxTextWidth = wrapWidth
        Return New Size(formatted.WidthIncludingTrailingWhitespace, formatted.Height)
    End Function

    Private Shared Sub SetIfChanged(block As TextBlock, original As String, portuguese As Boolean)
        Dim wanted As String = If(portuguese, Translate(original), original)
        If block.Text <> wanted Then block.Text = wanted
    End Sub

    'Translates a text, with the spaces around it kept. Unknown texts stay as they are.
    Private Shared Function Translate(text As String) As String
        If String.IsNullOrWhiteSpace(text) Then Return text

        Dim trimmed As String = text.Trim()
        Dim translated As String = Nothing
        If Not Portuguese.TryGetValue(trimmed, translated) Then Return text

        Dim leading As String = text.Substring(0, text.Length - text.TrimStart().Length)
        Dim trailing As String = text.Substring(text.TrimEnd().Length)
        Return leading & translated & trailing
    End Function

#End Region

#Region "Portuguese"

    Private Shared ReadOnly Portuguese As New Dictionary(Of String, String) From {
        {"Style", "Estilo"},
        {"Animation", "Animação"},
        {"Position", "Posição"},
        {"Startup", "Inicialização"},
        {"Extra", "Extra"},
        {"Mechanics", "Mecânica"},
        {"Start Button", "Botão Iniciar"},
        {"About", "Sobre"},
        {"Uninstall", "Desinstalar"},
        {"Keep the taskbar background as it has always been.", "Mantém o fundo da barra de tarefas como sempre foi."},
        {"Default", "Padrão"},
        {"Make the taskbar background fully Transparent.", "Deixa o fundo da barra de tarefas totalmente transparente."},
        {"Transparent", "Transparente"},
        {"Make the taskbar background Blurred with a gradient color.", "Deixa o fundo da barra de tarefas desfocado, com uma cor em gradiente."},
        {"Blur", "Desfoque"},
        {"Make the taskbar background Acrylic/Fluent with a gradient color.", "Deixa o fundo da barra de tarefas em acrílico/Fluent, com uma cor em gradiente."},
        {"Acrylic (can flicker)", "Acrílico (pode piscar)"},
        {"Revert the taskbar to the default background when a window is maximized.", "Volta a barra de tarefas ao fundo padrão quando uma janela é maximizada."},
        {"Switch back to Default on maximized window", "Padrão com janela maximizada"},
        {"Red", "Vermelho"},
        {"Green", "Verde"},
        {"Blue", "Azul"},
        {"Alpha", "Opacidade"},
        {"Pick a color from the screen. (Left click to pick a color on the screen from your mouse cursor.)", "Escolhe uma cor da tela. (Clique com o botão esquerdo para pegar a cor sob o cursor do mouse.)"},
        {"Make the taskbar background Transparent with a gradient color.", "Deixa o fundo da barra de tarefas transparente, com uma cor em gradiente."},
        {"Transparent Gradient", "Gradiente transparente"},
        {"Make the taskbar background Opaque with a gradient color.", "Deixa o fundo da barra de tarefas opaco, com uma cor em gradiente."},
        {"Opaque", "Opaco"},
        {"Primary taskbar", "Barra principal"},
        {"Secondary taskbar", "Barra secundária"},
        {"Total Opacity", "Opacidade total"},
        {"Set the radius of the taskbar(s) corners in pixels.", "Define o raio dos cantos da(s) barra(s) de tarefas, em pixels."},
        {"Corner Radius", "Raio dos cantos"},
        {"Only show taskbar background on taskbar icons.", "Mostra o fundo da barra de tarefas só atrás dos ícones."},
        {"Taskbar Segments", "Segmentos da barra"},
        {"Smooth the rounded corners of the segments. Needs a corner radius. Does nothing with the Clear style.", "Suaviza os cantos arredondados dos segmentos. Precisa de um raio dos cantos. Não faz nada no estilo Transparente."},
        {"Smooth Segment Corners", "Suavizar cantos"},
        {"Segment Padding", "Espaço dos segmentos"},
        {"Add extra space on the left and the right of every taskbar segment in pixels.", "Adiciona espaço extra à esquerda e à direita de cada segmento da barra, em pixels."},
        {"Select the Animation you want TaskbarX to use to move the taskbar.", "Escolha a animação que o TaskbarX usa para mover a barra de tarefas."},
        {"Animation Style", "Estilo da animação"},
        {"Select the Animation you want TaskbarX to use to move the taskbar when your laptop is running on battery.", "Escolha a animação que o TaskbarX usa para mover a barra de tarefas quando o notebook está na bateria."},
        {"Animation Style OnBattery", "Animação na bateria"},
        {"Animation Speed", "Velocidade da animação"},
        {"Set the speed of the Animation in milliseconds.", "Define a velocidade da animação, em milissegundos."},
        {"ms", "ms"},
        {"Create a visualization of the current selected animation options.", "Mostra uma prévia das opções de animação escolhidas."},
        {"Preview", "Prévia"},
        {"Secondary Taskbar Offset", "Deslocamento secundária"},
        {"Set the offset position based on the center position for the secondary taskbar(s) in pixels. Use '-' for negative numbers.", "Define o deslocamento em relação ao centro para a(s) barra(s) secundária(s), em pixels. Use '-' para números negativos."},
        {"Primary Taskbar Offset", "Deslocamento principal"},
        {"Set the offset position based on the center position for the primary taskbar in pixels. Use '-' for negative numbers.", "Define o deslocamento em relação ao centro para a barra principal, em pixels. Use '-' para números negativos."},
        {"Center between Start, Search etc... and the tray on the right with the clock, volume etc... (Keep the distance equal between them)", "Centraliza entre o Iniciar, a Pesquisa etc... e a bandeja à direita com relógio, volume etc... (mantém a distância igual entre eles)"},
        {"Compensate Tray Clock etc...", "Compensar bandeja, relógio etc..."},
        {"Stop TaskbarX from centering the Taskbar.", "Impede o TaskbarX de centralizar a barra de tarefas."},
        {"Don't center Taskbar", "Não centralizar a barra"},
        {"Skip Resolution", "Ignorar resolução"},
        {"If your resolutions width becomes this value in pixels then TaskbarX will pause and put the icons back to the left. If it changes then it will start centering the icons again.", "Se a largura da resolução chegar a este valor, em pixels, o TaskbarX pausa e devolve os ícones para a esquerda. Quando ela mudar, volta a centralizar os ícones."},
        {"Revert the taskbar back to the left when the icons start overlapping with the Tray area.", "Volta a barra para a esquerda quando os ícones começam a encostar na bandeja."},
        {"Revert to zero beyond Tray", "Zerar ao passar da bandeja"},
        {"Taskschedule", "Tarefa agendada"},
        {"Delay", "Atraso"},
        {"Does TaskbarX not run on start-up? Well 6 seconds could be to early for TaskbarX to start. Try increasing this value in seconds.", "O TaskbarX não inicia com o Windows? Seis segundos podem ser cedo demais. Tente aumentar este valor, em segundos."},
        {"sec", "s"},
        {"Remove the TaskbarX start-up taskschedule.", "Remove a tarefa agendada de inicialização do TaskbarX."},
        {"Remove", "Remover"},
        {"Create the TaskbarX start-up taskschedule.", "Cria a tarefa agendada de inicialização do TaskbarX."},
        {"Create", "Criar"},
        {"📌 The taskschedule is responsible for making TaskbarX run at startup. And also stores your settings.", "📌 A tarefa agendada faz o TaskbarX iniciar com o Windows. Ela também guarda as suas configurações."},
        {"Shortcut link", "Atalho"},
        {"I want to create my own shortcut.. Generate the parameters.", "Quero criar meu próprio atalho... Gerar os parâmetros."},
        {"Generate", "Gerar"},
        {"⚠️ If you want to create your own start-up shortcut then make sure to Remove the Taskschedule above and don't use the Apply button. The Apply button creates the Taskschedule again.", "⚠️ Se você quer criar o seu próprio atalho de inicialização, remova a tarefa agendada acima e não use o botão Aplicar. O botão Aplicar cria a tarefa agendada de novo."},
        {"Only center the primary/default taskbar on your main monitor.", "Centraliza só a barra principal, no monitor principal."},
        {"Only Center Primary Taskbar", "Centralizar só a principal"},
        {"Only center the secondary taskbar(s) on your secondary monitor(s).", "Centraliza só a(s) barra(s) secundária(s), no(s) monitor(es) secundário(s)."},
        {"Only Center Secondary Taskbar", "Centralizar só a secundária"},
        {"Do you have custom toolbars like NetSpeedMonitor? Enable this to update the toolbars position when the size of the tray changes.", "Você tem barras de ferramentas próprias, como o NetSpeedMonitor? Ative para atualizar a posição delas quando o tamanho da bandeja mudar."},
        {"Update Taskbar Toolbars", "Atualizar barras de ferramentas"},
        {"Are you a gamer? Well MSAA may interfere with your game while playing. It can cause keyboard ghosting in some games. Enable this to Pause TaskbarX when you are running a game in fullscreen.", "Você joga? O MSAA pode interferir no jogo e causar falhas de teclado em alguns. Ative para pausar o TaskbarX quando houver um jogo em tela cheia."},
        {"Pause looper when fullscreen app is running", "Pausar em tela cheia"},
        {"Hide the Primary Start button.", "Esconde o botão Iniciar da barra principal."},
        {"Hide Primary Start button", "Esconder Iniciar principal"},
        {"Hide the Secondary Start button.", "Esconde o botão Iniciar da barra secundária."},
        {"Hide Secondary Start button", "Esconder Iniciar secundário"},
        {"Hide the Primary Tray area with the clock.", "Esconde a bandeja com o relógio da barra principal."},
        {"Hide Primary Tray area", "Esconder bandeja principal"},
        {"Show a trayicon to quickly restart and stop TaskbarX.", "Mostra um ícone na bandeja para reiniciar e parar o TaskbarX rapidamente."},
        {"Show Tray icon", "Mostrar ícone na bandeja"},
        {"Hide the Secondary Tray area with the clock.", "Esconde a bandeja com o relógio da barra secundária."},
        {"Hide Secondary Tray area", "Esconder bandeja secundária"},
        {"Refresh Rate", "Taxa de atualização"},
        {"TaskbarX uses a looper to detect changes in the taskbar. The delay is 400ms by default. Making it faster will make TaskbarX respond faster to a change but, will increase CPU Usage.", "O TaskbarX usa um laço para detectar mudanças na barra de tarefas. O intervalo padrão é 400 ms. Menos tempo faz o TaskbarX responder mais rápido, mas usa mais CPU."},
        {"Refresh Rate OnBattery", "Atualização na bateria"},
        {"Override the Refresh Rate when your laptop is running on battery.", "Substitui a taxa de atualização quando o notebook está na bateria."},
        {"Use Microsoft Active Accessibility to retrieve data from the taskbar.", "Usa o Microsoft Active Accessibility para ler os dados da barra de tarefas."},
        {"Use UI Automation to retrieve data from the taskbar.", "Usa o UI Automation para ler os dados da barra de tarefas."},
        {"How to add a custom start button?", "Como adicionar um botão Iniciar personalizado?"},
        {"1. Create a new shortcut on your desktop.", "1. Crie um novo atalho na área de trabalho."},
        {"2. Copy the string below for the location.", "2. Copie o texto abaixo para o local do atalho."},
        {"3. Give it a name.. Like Start", "3. Dê um nome a ele... como Iniciar"},
        {"4. Then hit Finish.", "4. Depois clique em Concluir."},
        {"5. Change the icon of the shortcut to any ico you like.", "5. Troque o ícone do atalho por qualquer .ico que você goste."},
        {"To do this. Right click on the icon and hit properties. Then hit the 'Change Icon...' button. After changing the icon hit the 'Apply' button followed by 'OK'.", "Para isso, clique com o botão direito no atalho e abra Propriedades. Clique em 'Alterar Ícone...'. Depois de trocar o ícone, clique em 'Aplicar' e em 'OK'."},
        {"6. Finally drag the shortcut to your taskbar to pin it and remove the shortcut from your desktop.", "6. Por fim, arraste o atalho para a barra de tarefas para fixá-lo e apague o atalho da área de trabalho."},
        {"This might be automated in a future update.", "Isto pode ser automatizado em uma atualização futura."},
        {"Version:", "Versão:"},
        {"Author:", "Autor:"},
        {"Website:", "Site:"},
        {"Bug Report:", "Relatar erro:"},
        {"References:", "Referências:"},
        {"Check if there is a new version available.", "Verifica se há uma nova versão."},
        {"Check", "Verificar"},
        {"No connection..", "Sem conexão.."},
        {"The only way to properly uninstall TaskbarX...", "O único jeito de desinstalar o TaskbarX direito..."},
        {"Uninstall TaskbarX :(", "Desinstalar o TaskbarX :("},
        {"Apply settings, start-up task and restart TaskbarX.", "Aplica as configurações e a tarefa de inicialização, e reinicia o TaskbarX."},
        {"Apply", "Aplicar"},
        {"Close the Configurator.", "Fecha o Configurador."},
        {"Close", "Fechar"},
        {"Stop the TaskbarX background service. And put the icons back to the left.", "Para o TaskbarX em segundo plano e devolve os ícones para a esquerda."},
        {"Stop TaskbarX", "Parar TaskbarX"},
        {"Reset all settings back to default. Click 'Apply' to confirm.", "Volta todas as configurações ao padrão. Clique em 'Aplicar' para confirmar."},
        {"Reload current applied settings.", "Recarrega as configurações aplicadas."},
        {"Restart the TaskbarX background service.", "Reinicia o TaskbarX em segundo plano."},
        {"Restart TaskbarX", "Reiniciar TaskbarX"},
        {"Show console output for debugging.", "Mostra a saída do console para depuração."},
        {"Show Console", "Mostrar console"},
        {"Language", "Idioma"},
        {"Auto", "Automático"},
        {"Warning!", "Atenção!"},
        {"Please DON'T run the Configurator as Administrator. This may cause the start-up task not to work properly!", "NÃO execute o Configurador como administrador. Isso pode fazer a tarefa de inicialização não funcionar direito!"},
        {"Ok", "Ok"},
        {"Taskscheduler", "Agendador de tarefas"},
        {"Taskschedule Removed!", "Tarefa agendada removida!"},
        {"Taskschedule Created!", "Tarefa agendada criada!"},
        {"Uninstall TaskbarX?", "Desinstalar o TaskbarX?"},
        {"Are you sure you want to uninstall TaskbarX?", "Tem certeza de que quer desinstalar o TaskbarX?"},
        {"Yes", "Sim"},
        {"No", "Não"},
        {"Good bye.", "Até logo."},
        {"Ready for uninstall.", "Pronto para desinstalar."},
        {"TaskbarX will be removed within a minute once you click Ok...", "O TaskbarX será removido em até um minuto depois que você clicar em Ok..."},
        {"Ready for removal.", "Pronto para remover."},
        {"The Taskschedule is successfully removed.", "A tarefa agendada foi removida."},
        {"You can now remove TaskbarX's files.", "Agora você pode apagar os arquivos do TaskbarX."},
        {"You are up to date.", "Você está com a versão mais recente."},
        {"This is a Pre-Release! Unstable.", "Esta é uma pré-versão! Instável."},
        {"Update {0} is available!", "A atualização {0} está disponível!"}
    }

#End Region

End Class
