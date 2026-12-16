using System.Net;
using System.Net.Sockets;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using OpenVSPE.Core;
using OpenVSPE.Core.Configuration;
using OpenVSPE.Core.Impressora;
using OpenVSPE.Core.Models;
using OpenVSPE.Core.Networking;
using OpenVSPE.UI.Localization;
using OpenVSPE.UI.Services;
using Path = System.IO.Path;
using MessageBox = System.Windows.MessageBox;

using System.Collections.ObjectModel;
using System.Text.Json;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace OpenVSPE.UI
{
    /// <summary>
    /// Janela principal do OpenVSPE - estilo VSPE com toolbar, lista e logs.
    /// Minimiza para o system tray (bandeja do sistema).
    /// </summary>
    public partial class MainWindow : Window
    {
        private readonly ConfigManager _configManager;
        private readonly AppConfig _config;
        private readonly DispatcherTimer _statusTimer;
        private System.Windows.Forms.NotifyIcon? _trayIcon;
        private readonly ObservableCollection<CanalItem> _canalItems = new();
        private bool _configuracoesAbertas;

        // Alerta de mudança de IP
        private readonly DetectorMudancaIp _detectorIp;
        private readonly DispatcherTimer _ipTimer;
        private AlertaIpWindow? _alertaIp;

        // Aviso de problema na impressora (offline, sem papel, erro, fila travada)
        private readonly AvisoImpressora _avisoImpressora = new();
        private AlertaImpressoraWindow? _alertaImpressora;

        public MainWindow()
        {
            InitializeComponent();
            _configManager = new ConfigManager();
            _config = _configManager.Carregar();

            // Título dinâmico — lê versão do assembly automaticamente
            var ver = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
            this.Title = $"OpenVSPE v{ver?.Major}.{ver?.Minor}.{ver?.Build}";

            AtualizarLista();
            lstCanais.ItemsSource = _canalItems;

            // Configura o system tray icon
            ConfigurarTrayIcon();

            // Recria o menu do tray quando o idioma muda (textos da lista e barra se atualizam sozinhos).
            Loc.IdiomaMudou += ReaplicarTextos;

            // Vigia o IP local: mostra no status bar e alerta em tela cheia se ele mudar.
            _detectorIp = new DetectorMudancaIp(_config.IpConhecido);
            _ipTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
            _ipTimer.Tick += (s, e) => VerificarIpLocal();
            _ipTimer.Start();
            System.Net.NetworkInformation.NetworkChange.NetworkAddressChanged +=
                (s, e) => Dispatcher.BeginInvoke(new Action(VerificarIpLocal));
            VerificarIpLocal();

            // Temporizador para atualizar o estado dos canais e vigiar o motor.
            _statusTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            _statusTimer.Tick += async (s, e) => await SincronizarTudoAsync();
            _statusTimer.Start();
            _ = SincronizarTudoAsync();

            // Outra cópia aberta pelo atalho pede para esta aparecer.
            EscutarPedidoParaMostrar();

            if (Environment.GetCommandLineArgs().Contains(Vigia.ArgumentoMostrarTela))
            {
                // Instalador e atalho da área de trabalho: abre visível, para o cliente ver o programa.
                Dispatcher.BeginInvoke(new Action(() => MostrarJanela(trazerParaFrente: true)),
                    DispatcherPriority.ApplicationIdle);
            }
            else
            {
                // Início junto com o Windows: fica só na bandeja.
                this.WindowState = WindowState.Minimized;
                this.ShowInTaskbar = false;
                this.Hide();
            }
        }

        private void EscutarPedidoParaMostrar()
        {
            EventWaitHandle evento;
            try
            {
                evento = new EventWaitHandle(false, EventResetMode.AutoReset, Vigia.EventoMostrarTela);
            }
            catch
            {
                return; // Sem o sinal, o atalho só mostra o aviso "já está em execução".
            }

            var escuta = new Thread(() =>
            {
                while (evento.WaitOne())
                    Dispatcher.BeginInvoke(new Action(() => MostrarJanela(trazerParaFrente: true)));
            })
            {
                IsBackground = true,
                Name = "OpenVSPE pedido para mostrar"
            };
            escuta.Start();
        }

        private bool _isSyncing;

        private async Task SincronizarTudoAsync()
        {
            // Verifica o motor mesmo quando uma consulta de estado ainda está em andamento.
            try
            {
                if (_config.ReabrirSozinho
                    && !Vigia.MotorAberto()
                    && Vigia.AbrirMotor(AppDomain.CurrentDomain.BaseDirectory))
                {
                    AdicionarLog(Loc.T("Log.EngineReopened"));
                }
            }
            catch (Exception ex)
            {
                AdicionarLog(Loc.F("Log.EngineCheckError", ex.Message));
            }

            if (_isSyncing) return;
            _isSyncing = true;
            try
            {
                await VerificarStatusServicoAsync();
                await AtualizarStatusCanaisAsync();
            }
            finally
            {
                _isSyncing = false;
            }
        }

        private void ConfigurarTrayIcon()
        {
            // Carrega o icone do recurso embutido
            System.Drawing.Icon? icon = null;
            var icoPath = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "app.ico");
            if (System.IO.File.Exists(icoPath))
            {
                icon = new System.Drawing.Icon(icoPath);
            }
            else
            {
                // Fallback: usa icone padrao da aplicacao
                icon = System.Drawing.SystemIcons.Application;
            }

            _trayIcon = new System.Windows.Forms.NotifyIcon
            {
                Icon = icon,
                Text = "OpenVSPE - Serial/TCP Bridge",
                Visible = true
            };

            // Menu de contexto do tray (recriado quando o idioma muda)
            _trayIcon.ContextMenuStrip = MontarMenuTray();

            // Duplo clique abre a janela
            _trayIcon.DoubleClick += (s, e) => MostrarJanela();
        }

        private System.Windows.Forms.ContextMenuStrip MontarMenuTray()
        {
            var menu = new System.Windows.Forms.ContextMenuStrip();
            menu.Items.Add(Loc.T("Tray.Open"), null, (s, e) => MostrarJanela());
            menu.Items.Add(Loc.T("Tray.Settings"), null, (s, e) =>
            {
                MostrarJanela();
                AbrirConfiguracoes();
            });
            menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
            menu.Items.Add(Loc.T("Tray.Exit"), null, (s, e) => FecharAplicacao());
            return menu;
        }

        private void ReaplicarTextos()
        {
            if (_trayIcon is not null)
            {
                _trayIcon.ContextMenuStrip?.Dispose();
                _trayIcon.ContextMenuStrip = MontarMenuTray();
            }
            // O texto da barra de status é reescrito pelo timer em até 3 segundos.
        }

        private void MostrarJanela(bool trazerParaFrente = false)
        {
            this.Show();
            this.WindowState = WindowState.Normal;
            this.ShowInTaskbar = true;

            if (trazerParaFrente)
            {
                // O Windows às vezes deixa a janela atrás de outra; "Topmost" por um instante a traz para frente.
                this.Topmost = true;
                this.Activate();
                this.Topmost = false;
            }

            this.Activate();
        }

        private void FecharAplicacao()
        {
            if (_config.ReabrirSozinho)
            {
                MessageBox.Show(
                    Loc.T("Msg.ClosedProtection"),
                    Loc.T("Msg.Warning"), MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            _trayIcon?.Dispose();
            _trayIcon = null;
            System.Windows.Application.Current.Shutdown();
        }

        private void AbrirConfiguracoes()
        {
            if (_configuracoesAbertas)
                return;

            _configuracoesAbertas = true;
            try
            {
                if (SenhaTecnico.TemSenha(_config.SenhaTecnico))
                {
                    var acesso = new SenhaDialog { Owner = this };
                    if (acesso.ShowDialog() != true)
                        return;

                    if (!SenhaTecnico.Conferir(acesso.Senha, _config.SenhaTecnico))
                    {
                        MessageBox.Show(this, Loc.T("Msg.WrongPassword"), Loc.T("Msg.Settings"),
                            MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }
                }

                var configuracoes = new ConfiguracoesDialog(_config, _configManager) { Owner = this };
                configuracoes.ShowDialog();
                if (configuracoes.CanaisImportados)
                {
                    AtualizarLista();
                    _ = NotificarServico("reload");
                }
            }
            finally
            {
                _configuracoesAbertas = false;
            }
        }

        // Minimizar para tray ao fechar a janela (X)
        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            e.Cancel = true; // Nao fecha, minimiza
            this.WindowState = WindowState.Minimized;
            this.ShowInTaskbar = false;
            this.Hide();
        }

        // Minimizar para tray ao minimizar
        protected override void OnStateChanged(EventArgs e)
        {
            base.OnStateChanged(e);
            if (WindowState == WindowState.Minimized)
            {
                this.ShowInTaskbar = false;
                this.Hide();
            }
        }

        private void AtualizarLista()
        {
            _canalItems.Clear();
            foreach (var c in _config.Canais)
            {
                _canalItems.Add(new CanalItem
                {
                    Id = c.Id,
                    Titulo = c.Nome,
                    Tipo = c.Tipo == ChannelType.Serial ? "TcpServer" : "PrinterRAW",
                    Status = Loc.T("Status.Loading"),
                    ColorStatus = System.Windows.Media.Brushes.Gray,
                    Conexoes = 0
                });
            }
        }

        private async Task AtualizarStatusCanaisAsync()
        {
            try
            {
                var json = await PipeClient.EnviarComandoAsync("status");
                if (string.IsNullOrEmpty(json) || json.StartsWith("ERR")) return;

                // Debug: para vermos o que o servico retorna
                // AdicionarLog($"Debug Status: {json}"); 

                var statuses = JsonSerializer.Deserialize<Dictionary<string, ChannelStatusInfo>>(json);
                if (statuses == null) return;

                AtualizarAvisoImpressora(statuses);

                foreach (var item in _canalItems)
                {
                    if (statuses.TryGetValue(item.Id, out var info))
                    {
                        item.Status = info.Status switch
                        {
                            ChannelStatus.Ativo => Loc.T("Status.Ready"),
                            ChannelStatus.Parado => Loc.T("Status.Paused"),
                            ChannelStatus.Erro => Loc.T("Status.Error"),
                            ChannelStatus.Iniciando => Loc.T("Status.Starting"),
                            ChannelStatus.Reconectando => Loc.T("Status.Reconnecting"),
                            _ => Loc.T("Status.Unknown")
                        };

                        item.ColorStatus = info.Status switch
                        {
                            ChannelStatus.Ativo => System.Windows.Media.Brushes.LimeGreen,
                            ChannelStatus.Parado => System.Windows.Media.Brushes.OrangeRed,
                            ChannelStatus.Erro => System.Windows.Media.Brushes.Orange,
                            ChannelStatus.Iniciando => System.Windows.Media.Brushes.Yellow,
                            ChannelStatus.Reconectando => System.Windows.Media.Brushes.Cyan,
                            _ => System.Windows.Media.Brushes.Gray
                        };

                        if (info.Status == ChannelStatus.Ativo && info.Impressora != ProblemaImpressora.Nenhum)
                        {
                            item.Status = ImpressoraTextos.Curto(info.Impressora);
                            item.ColorStatus = System.Windows.Media.Brushes.Orange;
                        }

                        item.Conexoes = info.Conexoes;
                    }
                    else
                    {
                        item.Status = Loc.T("Status.Paused");
                        item.ColorStatus = System.Windows.Media.Brushes.OrangeRed;
                    }
                }
            }
            catch { }
        }

        // ===== TOOLBAR =====

        private void btnNovo_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new ChannelDialog { Owner = this };
            if (dlg.ShowDialog() == true && dlg.Resultado != null)
            {
                _config.Canais.Add(dlg.Resultado);
                _configManager.Salvar(_config);
                AtualizarLista();
                AdicionarLog(Loc.F("Log.ChannelCreated", dlg.Resultado.Nome));
                NotificarServico("reload");
            }
        }

        private void btnEditar_Click(object sender, RoutedEventArgs e)
        {
            if (lstCanais.SelectedItem is not CanalItem item) return;

            var config = _config.Canais.FirstOrDefault(c => c.Id == item.Id);
            if (config == null) return;

            var dlg = new ChannelDialog(config) { Owner = this };
            if (dlg.ShowDialog() == true && dlg.Resultado != null)
            {
                dlg.Resultado.Id = config.Id;
                var idx = _config.Canais.FindIndex(c => c.Id == config.Id);
                if (idx >= 0) _config.Canais[idx] = dlg.Resultado;
                _configManager.Salvar(_config);
                AtualizarLista();
                AdicionarLog(Loc.F("Log.ChannelEdited", dlg.Resultado.Nome));
                NotificarServico("reload");
            }
        }

        private void btnRemover_Click(object sender, RoutedEventArgs e)
        {
            if (lstCanais.SelectedItem is not CanalItem item) return;

            var config = _config.Canais.FirstOrDefault(c => c.Id == item.Id);
            if (config == null) return;

            if (System.Windows.MessageBox.Show(Loc.F("Msg.ConfirmRemove", config.Nome), Loc.T("Msg.Confirm"),
                MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            {
                _config.Canais.Remove(config);
                _configManager.Salvar(_config);
                AtualizarLista();
                AdicionarLog(Loc.F("Log.ChannelRemoved", config.Nome));
                NotificarServico("reload");
            }
        }

        private void btnTestar_Click(object sender, RoutedEventArgs e)
        {
            if (lstCanais.SelectedItem is not CanalItem item) return;

            var config = _config.Canais.FirstOrDefault(c => c.Id == item.Id);
            if (config == null) return;

            if (config.Tipo != ChannelType.Printer)
            {
                System.Windows.MessageBox.Show(Loc.T("Msg.TestPrinterOnly"), Loc.T("Msg.Attention"), MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            if (string.IsNullOrEmpty(config.NomeImpressora))
            {
                System.Windows.MessageBox.Show(Loc.T("Msg.NoPrinterName"), Loc.T("Msg.Error"), MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            try
            {
                var text = Loc.F("Print.TestText", config.Nome, DateTime.Now.ToString("dd/MM/yyyy HH:mm:ss")) + "\x1B\x69";
                var data = System.Text.Encoding.ASCII.GetBytes(text); 

                if (config.NomeImpressora == "SCREEN")
                {
                    var tempPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"openvspe_teste_{Guid.NewGuid():N}.txt");
                    System.IO.File.WriteAllBytes(tempPath, data);
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = "notepad.exe",
                        Arguments = tempPath,
                        UseShellExecute = true
                    });
                    AdicionarLog(Loc.T("Log.TestNotepad"));
                }
                else
                {
                    bool sucesso = OpenVSPE.Printing.RawPrinterHelper.SendRawData(config.NomeImpressora, data, "Teste OpenVSPE");
                    if (sucesso)
                    {
                        AdicionarLog(Loc.F("Log.TestSentSuccess", config.NomeImpressora));
                        System.Windows.MessageBox.Show(Loc.F("Msg.TestSent", config.NomeImpressora), Loc.T("Msg.Success"), MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                }
            }
            catch (Exception ex)
            {
                AdicionarLog(Loc.F("Log.TestFailed", ex.Message));
                System.Windows.MessageBox.Show(Loc.F("Msg.TestFailed", ex.Message), Loc.T("Msg.Error"), MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async void btnReparar_Click(object sender, RoutedEventArgs e)
        {
            if (lstCanais.SelectedItem is not CanalItem item)
            {
                System.Windows.MessageBox.Show(Loc.T("Msg.SelectScaleChannel"), Loc.T("Msg.Attention"), MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var config = _config.Canais.FirstOrDefault(c => c.Id == item.Id);
            if (config == null || config.Tipo != ChannelType.Serial)
            {
                System.Windows.MessageBox.Show(Loc.T("Msg.RepairSerialOnly"), Loc.T("Msg.Attention"), MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            if (System.Windows.MessageBox.Show(Loc.F("Msg.RepairConfirm", config.PortaCom), Loc.T("Msg.Confirm"),
                MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;

            Cursor = System.Windows.Input.Cursors.Wait;
            try
            {
                string port = config.PortaCom;
                string baseDir = AppDomain.CurrentDomain.BaseDirectory;
                string batPath = System.IO.Path.Combine(baseDir, "reparar_balanca.bat");
                
                // Tenta encontrar em subpastas se necessario
                if (!System.IO.File.Exists(batPath))
                    batPath = System.IO.Path.Combine(baseDir, "ui", "reparar_balanca.bat");

                AdicionarLog(Loc.F("Log.ScriptPath", batPath));

                if (!System.IO.File.Exists(batPath))
                {
                    throw new Exception(Loc.F("Log.RepairScriptMissing", batPath));
                }

                // COMANDO NUCLEAR FINAL: Usa o 'start' do CMD que forca a abertura da janela
                var psi = new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "cmd.exe",
                    Arguments = $"/c start \"Reparo de Balanca\" /d \"{System.IO.Path.GetDirectoryName(batPath)}\" reparar_balanca.bat {port}",
                    UseShellExecute = true,
                    Verb = "runas"
                };

                AdicionarLog(Loc.F("Log.RepairLaunching", port));
                var proc = System.Diagnostics.Process.Start(psi);
                if (proc != null)
                {
                    await proc.WaitForExitAsync();
                    AdicionarLog(Loc.T("Log.RepairFinished"));
                    System.Windows.MessageBox.Show(Loc.T("Msg.RepairDone"), Loc.T("Msg.Info"), MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }
            catch (Exception ex)
            {
                AdicionarLog(Loc.F("Log.RepairError", ex.Message));
                System.Windows.MessageBox.Show(Loc.F("Msg.RepairFailed", ex.Message), Loc.T("Msg.Error"), MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                Cursor = System.Windows.Input.Cursors.Arrow;
            }
        }

        private void btnLogs_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var logPath = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "OpenVSPE", "logs");
                if (!System.IO.Directory.Exists(logPath)) System.IO.Directory.CreateDirectory(logPath);
                System.Diagnostics.Process.Start("explorer.exe", logPath);
            }
            catch (Exception ex)
            {
                System.Windows.MessageBox.Show(Loc.F("Msg.OpenLogsFailed", ex.Message), Loc.T("Msg.Error"), MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void btnSalvar_Click(object sender, RoutedEventArgs e)
        {
            _configManager.Salvar(_config);
            AdicionarLog(Loc.T("Log.ConfigSaved"));
        }

        private void btnConfiguracoes_Click(object sender, RoutedEventArgs e)
        {
            AbrirConfiguracoes();
        }

        private async void btnIniciarTodos_Click(object sender, RoutedEventArgs e)
        {
            AdicionarLog(Loc.T("Log.StartingAll"));
            await NotificarServico("start");
        }

        private async void btnPararTodos_Click(object sender, RoutedEventArgs e)
        {
            AdicionarLog(Loc.T("Log.StoppingAll"));
            await NotificarServico("stop");
        }

        private void lstCanais_DoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            btnEditar_Click(sender, e);
        }

        // ===== SERVICO =====

        private async Task VerificarStatusServicoAsync()
        {
            try
            {
                var disponivel = await PipeClient.ServicoDisponivelAsync();
                statusDot.Fill = disponivel ? System.Windows.Media.Brushes.LimeGreen : System.Windows.Media.Brushes.OrangeRed;
                txtStatus.Text = disponivel ? Loc.T("Main.Status.ServiceActive") : Loc.T("Main.Status.ServiceInactive");
            }
            catch
            {
                statusDot.Fill = System.Windows.Media.Brushes.Gray;
                txtStatus.Text = Loc.T("Main.Status.ServiceError");
            }
        }

        private async Task NotificarServico(string comando)
        {
            try
            {
                var resp = await PipeClient.EnviarComandoAsync(comando);
                AdicionarLog(Loc.F("Log.Service", resp));
            }
            catch (Exception ex)
            {
                AdicionarLog(Loc.F("Log.ServiceError", ex.Message));
            }
        }

        // ===== LOG =====

        private void AdicionarLog(string msg)
        {
            var ts = DateTime.Now.ToString("dd/MM/yyyy HH:mm:ss");
            txtLog.AppendText($"({ts}) {msg}\n");
            txtLog.ScrollToEnd();
        }

        // ===== ALERTA DE MUDANÇA DE IP =====

        private void VerificarIpLocal()
        {
            try
            {
                var ips = IpLocal.ListarIps();
                var principal = IpLocal.ObterIpPrincipal();
                txtIpLocal.Text = "IP: " + (principal ?? ips.FirstOrDefault() ?? "0.0.0.0");

                switch (_detectorIp.Verificar(ips, principal, DateTime.Now))
                {
                    case EstadoIpLocal.Registrado:
                        GravarIpConhecido(_detectorIp.IpConhecido!);
                        AdicionarLog(Loc.F("Log.IpRegistered", _detectorIp.IpConhecido));
                        break;

                    case EstadoIpLocal.Igual:
                        if (_alertaIp is not null)
                        {
                            // O IP antigo voltou: fecha o aviso sem trocar o IP conhecido.
                            var alerta = _alertaIp;
                            _alertaIp = null;
                            alerta.Close();
                            AdicionarLog(Loc.F("Log.IpBack", _detectorIp.IpConhecido));
                        }
                        break;

                    case EstadoIpLocal.Mudou:
                        TratarMudancaIp(_detectorIp.IpConhecido!, _detectorIp.IpNovo!);
                        break;
                }
            }
            catch (Exception ex)
            {
                AdicionarLog(Loc.F("Log.IpCheckError", ex.Message));
            }
        }

        private void TratarMudancaIp(string ipAnterior, string ipNovo)
        {
            if (!_config.AlertarMudancaIp)
            {
                // Alerta desligado pelo técnico: só acompanha o IP novo, sem incomodar.
                AceitarIpNovo(ipNovo, Loc.F("Log.IpChangedMuted", ipAnterior, ipNovo));
                return;
            }

            if (_alertaIp is not null)
            {
                _alertaIp.AtualizarIps(ipAnterior, ipNovo);
                return;
            }

            AdicionarLog(Loc.F("Log.IpChangedAlert", ipAnterior, ipNovo));
            var alerta = new AlertaIpWindow(ipAnterior, ipNovo);
            alerta.Closed += (s, e) =>
            {
                // Fechado pelo próprio OpenVSPE porque o IP antigo voltou: nada a aceitar.
                if (!ReferenceEquals(_alertaIp, alerta))
                    return;

                // Fechado por alguém (o técnico, ao atender): aceita o IP atual como o correto.
                _alertaIp = null;
                var ipAceito = _detectorIp.IpNovo ?? ipNovo;
                AceitarIpNovo(ipAceito, Loc.F("Log.IpAlertClosed", ipAceito));
            };
            _alertaIp = alerta;
            alerta.Show();
        }

        // ===== AVISO DE PROBLEMA NA IMPRESSORA =====

        private void AtualizarAvisoImpressora(Dictionary<string, ChannelStatusInfo> statuses)
        {
            var problemas = new Dictionary<string, ProblemaImpressora>();
            if (_config.AlertarImpressora)
            {
                foreach (var (id, info) in statuses)
                {
                    if (info.Status == ChannelStatus.Ativo)
                        problemas[id] = info.Impressora;
                }
            }

            var escolhido = _avisoImpressora.Escolher(problemas);
            if (escolhido is null)
            {
                if (_alertaImpressora is not null)
                {
                    // Problema resolvido (ou aviso desligado): fecha sem marcar como dispensado.
                    var alerta = _alertaImpressora;
                    _alertaImpressora = null;
                    alerta.Close();
                    AdicionarLog(Loc.T("Log.PrinterNormal"));
                }
                return;
            }

            var (canal, problema) = escolhido.Value;
            if (_alertaImpressora is not null && _alertaImpressora.Canal == canal && _alertaImpressora.Problema == problema)
                return;

            var nomeImpressora = _config.Canais.FirstOrDefault(c => c.Id == canal)?.NomeImpressora ?? string.Empty;
            AdicionarLog(Loc.F("Log.PrinterProblem", ImpressoraTextos.Titulo(problema), nomeImpressora));

            if (_alertaImpressora is null)
            {
                var novo = new AlertaImpressoraWindow();
                novo.Closed += (s, e) =>
                {
                    // Fechado pelo próprio OpenVSPE: nada a fazer.
                    if (!ReferenceEquals(_alertaImpressora, novo))
                        return;

                    // Fechado por alguém: não mostra de novo enquanto o problema for o mesmo.
                    _alertaImpressora = null;
                    _avisoImpressora.Dispensar(novo.Canal, novo.Problema);
                };
                _alertaImpressora = novo;
                novo.Mostrar(canal, problema, nomeImpressora);
                novo.Show();
            }
            else
            {
                _alertaImpressora.Mostrar(canal, problema, nomeImpressora);
            }
        }

        private void AceitarIpNovo(string ip, string mensagem)
        {
            _detectorIp.Aceitar(ip);
            GravarIpConhecido(ip);
            AdicionarLog(mensagem);
        }

        private void GravarIpConhecido(string ip)
        {
            _config.IpConhecido = ip;
            try
            {
                _configManager.Salvar(_config);
            }
            catch (Exception ex)
            {
                AdicionarLog(Loc.F("Log.IpWriteFailed", ex.Message));
            }
        }
    }

    public class CanalItem : INotifyPropertyChanged
    {
        public string Id { get; set; } = "";
        public string Titulo { get; set; } = "";
        public string Tipo { get; set; } = "";

        private string _status = "";
        public string Status
        {
            get => _status;
            set { _status = value; OnPropertyChanged(); }
        }

        private System.Windows.Media.Brush _colorStatus = System.Windows.Media.Brushes.Gray;
        public System.Windows.Media.Brush ColorStatus
        {
            get => _colorStatus;
            set { _colorStatus = value; OnPropertyChanged(); }
        }

        private int _conexoes;
        public int Conexoes
        {
            get => _conexoes;
            set { _conexoes = value; OnPropertyChanged(); }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string? name = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }
}
