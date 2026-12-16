using OpenVSPE.Core.Configuration;
using OpenVSPE.Core.Interfaces;
using OpenVSPE.Core.Localization;
using OpenVSPE.Core.Logging;
using OpenVSPE.Core.Models;
using OpenVSPE.Printing;
using OpenVSPE.Serial;

namespace OpenVSPE.Service
{
    /// <summary>
    /// Serviço principal que gerencia todos os canais (Serial e Printer).
    /// Carrega configurações, instancia e monitora cada canal.
    /// Falhas em um canal não afetam os demais.
    /// </summary>
    public class ChannelManagerService : BackgroundService
    {
        private readonly LogManager _log;
        private readonly ConfigManager _configManager;
        private readonly Dictionary<string, IChannel> _canais = new();
        private readonly object _lockCanais = new();
        private PipeServer? _pipeServer;

        public ChannelManagerService(LogManager log, ConfigManager configManager)
        {
            _log = log;
            _configManager = configManager;
        }

        /// <summary>
        /// Retorna lista de todos os canais configurados e seus status reais.
        /// </summary>
        public Dictionary<string, ChannelStatusInfo> ObterStatus()
        {
            var config = _configManager.Carregar();
            var resultado = new Dictionary<string, ChannelStatusInfo>();

            foreach (var c in config.Canais)
            {
                if (!c.Habilitado)
                {
                    resultado[c.Id] = new ChannelStatusInfo { Status = ChannelStatus.Parado, Erro = LogLoc.T("Srv.Desabilitado") };
                    continue;
                }

                lock (_lockCanais)
                {
                    if (_canais.TryGetValue(c.Id, out var canal))
                    {
                        resultado[c.Id] = new ChannelStatusInfo 
                        { 
                            Status = canal.Status, 
                            Erro = canal.UltimoErro, 
                            Conexoes = canal.ConexoesAtivas,
                            Impressora = canal is PrinterChannel impressora ? impressora.Problema : default
                        };
                    }
                    else
                    {
                        resultado[c.Id] = new ChannelStatusInfo { Status = ChannelStatus.Erro, Erro = LogLoc.T("Srv.FalhaIniciar") };
                    }
                }
            }
            return resultado;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            _log.Info(LogLoc.T("Srv.ServiceIniciando"));

            // Inicia o servidor de Named Pipe para comunicação com a UI
            _pipeServer = new PipeServer(this, _log, _configManager);
            _ = Task.Run(() => _pipeServer.StartAsync(stoppingToken), stoppingToken);

            // Carrega e inicia os canais
            await CarregarEIniciarCanaisAsync(stoppingToken);

            // Loop de monitoramento de saúde
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await Task.Delay(10000, stoppingToken); // Verifica a cada 10 segundos
                    await MonitorarSaudeAsync(stoppingToken);
                }
                catch (OperationCanceledException) { break; }
                catch (Exception ex)
                {
                    _log.Erro(LogLoc.F("Srv.LoopMonitorErro", ex.Message), ex: ex);
                }
            }

            // Para todos os canais
            await PararTodosCanaisAsync();
            _log.Info(LogLoc.T("Srv.ServiceFinalizado"));
        }

        /// <summary>
        /// Carrega configurações e inicia todos os canais habilitados.
        /// </summary>
        public async Task CarregarEIniciarCanaisAsync(CancellationToken ct)
        {
            var config = _configManager.Carregar();

            // Logs no idioma salvo nas configurações (mudança vale após salvar na UI).
            LogLoc.Aplicar(config.Language);

            // Valida conflitos
            var erros = ConfigManager.ValidarConflitos(config);
            foreach (var erro in erros)
            {
                _log.Erro(erro);
            }

            foreach (var canalConfig in config.Canais.Where(c => c.Habilitado))
            {
                await IniciarCanalAsync(canalConfig, ct);
            }

            _log.Info(LogLoc.F("Srv.CanaisCarregados", _canais.Count));
        }

        private async Task IniciarCanalAsync(ChannelConfig config, CancellationToken ct)
        {
            // Tenta iniciar algumas vezes se falhar (transiente no startup do Windows)
            int tentativas = 0;
            const int maxTentativas = 3;

            while (tentativas < maxTentativas)
            {
                tentativas++;
                try
                {
                    IChannel? canal;
                    lock (_lockCanais)
                    {
                        if (!_canais.TryGetValue(config.Id, out canal))
                        {
                            canal = config.Tipo switch
                            {
                                ChannelType.Serial => new NativeWin32SerialChannel(config, _log),
                                ChannelType.Printer => new PrinterChannel(config, _log,
                                    () => _configManager.Carregar().DestravarFilaSozinho),
                                _ => throw new NotSupportedException(LogLoc.F("Srv.TipoNaoSuportado", config.Tipo))
                            };
                            _canais[config.Id] = canal;
                        }
                    }

                    await canal.StartAsync(ct);
                    return; // Sucesso
                }
                catch (Exception ex)
                {
                    if (tentativas >= maxTentativas)
                    {
                        _log.Erro(LogLoc.F("Srv.FalhaPersistente", config.Nome, maxTentativas, ex.Message), config.Nome, ex);
                        // Status ficará como Erro no objeto canal, o que é detectado pela UI/Monitor
                    }
                    else
                    {
                        _log.Aviso(LogLoc.F("Srv.TentativaFalhou", tentativas, config.Nome, ex.Message), config.Nome);
                        await Task.Delay(5000, ct);
                    }
                }
            }
        }

        /// <summary>
        /// Reinicia um canal específico pelo ID.
        /// </summary>
        public async Task ReiniciarCanalAsync(string channelId, CancellationToken ct)
        {
            IChannel? canalExistente;
            lock (_lockCanais)
            {
                _canais.TryGetValue(channelId, out canalExistente);
            }

            if (canalExistente != null)
            {
                _log.Info(LogLoc.F("Srv.ReiniciandoCanal", canalExistente.Config.Nome));
                await canalExistente.StopAsync();
                lock (_lockCanais) _canais.Remove(channelId);
            }

            var config = _configManager.Carregar();
            var canalConfig = config.Canais.FirstOrDefault(c => c.Id == channelId);
            if (canalConfig != null)
            {
                await IniciarCanalAsync(canalConfig, ct);
            }
        }

        /// <summary>
        /// Recarrega todas as configurações e reinicia todos os canais.
        /// </summary>
        public async Task RecarregarAsync(CancellationToken ct)
        {
            _log.Info(LogLoc.T("Srv.Recarregando"));
            await PararTudoAsync();
            await CarregarEIniciarCanaisAsync(ct);
        }

        public async Task PararTudoAsync()
        {
            _log.Info(LogLoc.T("Srv.ParandoTodos"));
            await PararTodosCanaisAsync();
        }

        private async Task PararTodosCanaisAsync()
        {
            List<IChannel> canaisParaParar;
            lock (_lockCanais)
            {
                canaisParaParar = _canais.Values.ToList();
                _canais.Clear();
            }

            foreach (var canal in canaisParaParar)
            {
                try
                {
                    await canal.StopAsync();
                }
                catch (Exception ex)
                {
                    _log.Erro(LogLoc.F("Srv.PararCanalErro", canal.Config.Nome, ex.Message), canal.Config.Nome, ex);
                }
            }
        }

        private async Task MonitorarSaudeAsync(CancellationToken ct)
        {
            var config = _configManager.Carregar();
            var canaisHabilitados = config.Canais.Where(c => c.Habilitado).ToList();

            foreach (var canalConfig in canaisHabilitados)
            {
                IChannel? canalAtivo;
                lock (_lockCanais)
                {
                    _canais.TryGetValue(canalConfig.Id, out canalAtivo);
                }

                // Se o canal deveria estar rodando mas não está, ou está em erro
                if (canalAtivo == null || canalAtivo.Status == ChannelStatus.Erro)
                {
                    _log.Aviso(LogLoc.F("Srv.CanalErroInativo", canalConfig.Nome), canalConfig.Nome);
                    
                    if (canalAtivo != null)
                    {
                        await canalAtivo.StopAsync();
                        lock (_lockCanais) _canais.Remove(canalConfig.Id);
                    }

                    await IniciarCanalAsync(canalConfig, ct);
                }
            }
        }
    }
}
