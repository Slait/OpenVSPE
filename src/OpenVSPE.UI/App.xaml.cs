using System.IO;
using System.Threading;
using System.Windows;
using OpenVSPE.Core;
using OpenVSPE.Core.Configuration;
using OpenVSPE.UI.Localization;

namespace OpenVSPE.UI;

/// <summary>
/// Controla a inicialização da tela do OpenVSPE.
/// </summary>
public partial class App : System.Windows.Application
{
    private static Mutex? _mutex;

    protected override void OnStartup(StartupEventArgs e)
    {
        // Aplica o idioma salvo (padrão: russo) antes de qualquer janela ou MessageBox.
        Loc.Aplicar(LerIdiomaSalvo());

        bool peloVigiaAgendado = e.Args.Contains(Vigia.ArgumentoVigiaAgendado);
        _mutex = new Mutex(true, Vigia.MutexTela, out bool createdNew);

        if (!createdNew)
        {
            // Já está aberto e pediram a tela (atalho da área de trabalho): traz a janela aberta para a frente.
            if (e.Args.Contains(Vigia.ArgumentoMostrarTela) && PedirParaMostrarTelaAberta())
            {
                System.Windows.Application.Current.Shutdown();
                return;
            }

            // Já está aberto: o vigia agendado e o vigia do motor saem sem avisar nada.
            if (!e.Args.Contains(Vigia.ArgumentoReaberturaTela) && !peloVigiaAgendado)
                System.Windows.MessageBox.Show(Loc.T("App.AlreadyRunning"), Loc.T("Msg.Warning"), MessageBoxButton.OK, MessageBoxImage.Information);

            System.Windows.Application.Current.Shutdown();
            return;
        }

        // O vigia agendado (tarefa \OpenVSPE\Vigia) só reabre se o técnico deixou
        // "Abrir junto com o Windows" e "Reabrir sozinho se fechar" ligados.
        if (peloVigiaAgendado && !VigiaAgendadoPodeAbrir())
        {
            _mutex.ReleaseMutex();
            _mutex.Dispose();
            _mutex = null;
            System.Windows.Application.Current.Shutdown();
            return;
        }

        // Inicia o motor na sessão do usuário para evitar bloqueios de driver USB na sessão 0.
        try
        {
            if (!Vigia.MotorAberto())
                Vigia.AbrirMotor(AppDomain.CurrentDomain.BaseDirectory);
        }
        catch { }

        base.OnStartup(e);
    }

    // Lê o idioma salvo em channels.json. Falha na leitura cai no padrão (russo).
    private static string? LerIdiomaSalvo()
    {
        try
        {
            return new ConfigManager().Carregar().Language;
        }
        catch
        {
            return null;
        }
    }

    // Avisa a tela já aberta para aparecer. Falha (ex.: a aberta roda como administrador) cai no aviso antigo.
    private static bool PedirParaMostrarTelaAberta()
    {
        try
        {
            using var evento = EventWaitHandle.OpenExisting(Vigia.EventoMostrarTela);
            return evento.Set();
        }
        catch (Exception ex) when (ex is WaitHandleCannotBeOpenedException or UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }

    private static bool VigiaAgendadoPodeAbrir()
    {
        try
        {
            if (!new ConfigManager().Carregar().ReabrirSozinho)
                return false;

            var pastaInicializar = Environment.GetFolderPath(
                Environment.SpecialFolder.Startup, Environment.SpecialFolderOption.DoNotVerify);
            return string.IsNullOrEmpty(pastaInicializar)
                || File.Exists(Path.Combine(pastaInicializar, "OpenVSPE.lnk"));
        }
        catch
        {
            return true;
        }
    }
}

