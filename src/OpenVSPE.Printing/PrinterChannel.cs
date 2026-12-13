using System.Net;
using System.Net.Sockets;
using OpenVSPE.Core.Impressora;
using OpenVSPE.Core.Interfaces;
using OpenVSPE.Core.Logging;
using OpenVSPE.Core.Models;
using OpenVSPE.Core.Networking;

namespace OpenVSPE.Printing
{
    /// <summary>
    /// Canal que recebe dados via TCP e envia diretamente para uma impressora
    /// instalada no Windows em modo RAW (sem processamento pelo driver).
    /// Útil para impressoras USB que não possuem driver de porta COM virtual.
    /// </summary>
    public class PrinterChannel : IChannel
    {
        private readonly LogManager _log;
        private TcpListener? _tcpListener;
        private CancellationTokenSource? _cts;
        private readonly List<TcpClient> _clientesAtivos = new();
        private readonly object _lockClientes = new();
        private Task? _listenTask;
        private int _trabalhosEnviados;

        // Vigia da impressora e da fila (status, reimpressão e reinício do Spooler)
        private readonly Func<bool> _destravarSozinho;
        private readonly VigiaImpressora _vigiaImpressora = new();
        private readonly ImpressosGuardados _impressosGuardados = new();
        private Task? _monitorTask;
        private volatile bool _reiniciandoSpooler;

        public ChannelConfig Config { get; }
        public ChannelStatus Status { get; private set; } = ChannelStatus.Parado;
        public string? UltimoErro { get; private set; }
        public int ConexoesAtivas
        {
            get { lock (_lockClientes) return _clientesAtivos.Count; }
        }

        /// <summary>
        /// Problema atual da impressora, já confirmado, para a tela avisar. Nenhum quando está tudo bem
        /// ou enquanto o OpenVSPE ainda está tentando destravar sozinho.
        /// </summary>
        public ProblemaImpressora Problema { get; private set; } = ProblemaImpressora.Nenhum;

        /// <param name="destravarSozinho">Lida a cada verificação: se pode reimprimir e reiniciar o Spooler sozinho.</param>
        public PrinterChannel(ChannelConfig config, LogManager log, Func<bool>? destravarSozinho = null)
        {
            Config = config ?? throw new ArgumentNullException(nameof(config));
            _log = log ?? throw new ArgumentNullException(nameof(log));
            _destravarSozinho = destravarSozinho ?? (() => true);
        }

        public async Task StartAsync(CancellationToken cancellationToken)
        {
            if (string.IsNullOrEmpty(Config.NomeImpressora))
                throw new InvalidOperationException("Nome da impressora não configurado.");

            // Valida se a impressora existe (pula se for SCREEN para depuração)
            if (Config.NomeImpressora != "SCREEN" && !RawPrinterHelper.PrinterExists(Config.NomeImpressora))
            {
                throw new InvalidOperationException($"A impressora '{Config.NomeImpressora}' não foi encontrada no Windows.\nVerifique o nome exato no Painel de Controle -> Dispositivos e Impressoras.");
            }

            Status = ChannelStatus.Iniciando;
            UltimoErro = null;
            _trabalhosEnviados = 0;
            _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

            try
            {
                // Aceita 0.0.0.0/localhost e não quebra se o IP salvo não existir mais no PC
                var ip = IpEscuta.Resolver(Config.IpEscuta, out var avisoIp);
                if (avisoIp != null) _log.Aviso(avisoIp, Config.Nome);
                _tcpListener = new TcpListener(ip, Config.PortaTcp);
                _tcpListener.Start();

                Status = ChannelStatus.Ativo;
                _log.Info($"Canal iniciado: Impressora '{Config.NomeImpressora}' -> TCP {ip}:{Config.PortaTcp}", Config.Nome);

                _listenTask = Task.Run(() => AceitarConexoesAsync(_cts.Token), _cts.Token);
                if (Config.NomeImpressora != "SCREEN")
                    _monitorTask = Task.Run(() => MonitorarImpressoraAsync(_cts.Token), _cts.Token);
            }
            catch (Exception ex)
            {
                Status = ChannelStatus.Erro;
                UltimoErro = ex.Message;
                _log.Erro($"Falha ao iniciar canal: {ex.Message}", Config.Nome, ex);
                throw;
            }
        }

        public async Task StopAsync()
        {
            _log.Info("Parando canal de impressora...", Config.Nome);
            Status = ChannelStatus.Parado;

            _cts?.Cancel();

            lock (_lockClientes)
            {
                foreach (var client in _clientesAtivos)
                {
                    try { client.Close(); } catch { }
                }
                _clientesAtivos.Clear();
            }

            try { _tcpListener?.Stop(); } catch { }

            if (_listenTask != null)
            {
                try { await _listenTask; } catch { }
            }

            if (_monitorTask != null)
            {
                try { await _monitorTask; } catch { }
            }
            Problema = ProblemaImpressora.Nenhum;

            _log.Info($"Canal parado. Total de trabalhos enviados: {_trabalhosEnviados}", Config.Nome);
        }

        private async Task AceitarConexoesAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    var client = await _tcpListener!.AcceptTcpClientAsync(ct);
                    var endpoint = client.Client.RemoteEndPoint as IPEndPoint;
                    var ipCliente = endpoint?.Address.ToString() ?? "desconhecido";

                    // Verifica restrição de IP
                    if (Config.IpsPermitidos.Count > 0 && !Config.IpsPermitidos.Contains(ipCliente))
                    {
                        _log.Aviso($"Conexão rejeitada de IP não autorizado: {ipCliente}", Config.Nome);
                        client.Close();
                        continue;
                    }

                    _log.Info($"Nova conexão TCP de {ipCliente}:{endpoint?.Port}", Config.Nome);
                    lock (_lockClientes) _clientesAtivos.Add(client);

                    // Processa o trabalho de impressão em background
                    _ = Task.Run(() => ProcessarTrabalhoAsync(client, ct), ct);
                }
                catch (OperationCanceledException) { break; }
                catch (ObjectDisposedException) { break; }
                catch (Exception ex)
                {
                    if (!ct.IsCancellationRequested)
                    {
                        _log.Erro($"Erro ao aceitar conexão: {ex.Message}", Config.Nome, ex);
                        await Task.Delay(1000, ct);
                    }
                }
            }
        }

        private async Task ProcessarTrabalhoAsync(TcpClient client, CancellationToken ct)
        {
            var endpoint = client.Client.RemoteEndPoint as IPEndPoint;
            var clienteInfo = $"{endpoint?.Address}:{endpoint?.Port}";

            try
            {
                using var networkStream = client.GetStream();
                using var msPrint = new MemoryStream(); // Dados reais de impressão
                var buffer = new byte[8192];
                bool apenasStatus = false;

                // Lê todos os dados até o cliente fechar a conexão ou timeout de inatividade
                var ctsRead = CancellationTokenSource.CreateLinkedTokenSource(ct);
                ctsRead.CancelAfter(5000); // 5 segundos de espera máxima por novos dados

                while (client.Connected && !ct.IsCancellationRequested)
                {
                    try
                    {
                        var bytesRead = await networkStream.ReadAsync(buffer, 0, buffer.Length, ctsRead.Token);
                        if (bytesRead == 0) break; // Cliente fechou a conexão graciosamente

                        // Sempre loga bytes completos de pacotes curtos para diagnóstico
                        var hexRecebido = bytesRead <= 5
                            ? string.Join(" ", buffer.Take(bytesRead).Select(b => $"0x{b:X2}"))
                            : $"0x{buffer[0]:X2}... ({bytesRead} bytes)";

                        // === FAKE ACK: Intercepta comandos de status do PDV ===
                        // O PDV envia consultas de status e ESPERA resposta antes de imprimir
                        // Se não receber resposta, reporta "Com Erro" e fica em loop

                        bool ehConsultaStatus = false;

                        // 1) DLE EOT (0x10 0x04 n) — Status em tempo real da impressora
                        if (bytesRead <= 5 && buffer[0] == 0x10 && bytesRead >= 2 && buffer[1] == 0x04)
                        {
                            ehConsultaStatus = true;
                            // 0x16 = "online, sem erro, papel presente" para Bematech ESC/POS
                            byte[] resp = { 0x16 };
                            try
                            {
                                await networkStream.WriteAsync(resp, 0, resp.Length, ct);
                                await networkStream.FlushAsync(ct);
                                _log.Info($"DLE EOT [{hexRecebido}] → ACK 0x16 (online)", Config.Nome);
                            }
                            catch { }
                        }
                        // 2) GS r n (0x1D 0x72 n) — Consulta sensor de papel
                        else if (bytesRead <= 5 && buffer[0] == 0x1D && bytesRead >= 2 && buffer[1] == 0x72)
                        {
                            ehConsultaStatus = true;
                            // 0x00 = Papel presente, sem fim de papel (mais padrão que 0x12)
                            byte[] resp = { 0x00 };
                            try
                            {
                                await networkStream.WriteAsync(resp, 0, resp.Length, ct);
                                await networkStream.FlushAsync(ct);
                                _log.Info($"GS r (sensor papel) [{hexRecebido}] → ACK 0x00 (papel OK)", Config.Nome);
                            }
                            catch { }
                        }
                        // 3) ESC v (0x1B 0x76) — Consulta status básico (padrão Bematech/Epson)
                        else if (bytesRead <= 5 && buffer[0] == 0x1B && bytesRead >= 2 && buffer[1] == 0x76)
                        {
                            ehConsultaStatus = true;
                            // 0x00 = Impressora pronta/online
                            byte[] resp = { 0x00 };
                            try
                            {
                                await networkStream.WriteAsync(resp, 0, resp.Length, ct);
                                await networkStream.FlushAsync(ct);
                                _log.Info($"ESC v (status) [{hexRecebido}] → ACK 0x00 (pronto)", Config.Nome);
                            }
                            catch { }
                        }
                        // 4) ENQ (0x05) — Status de hardware (muito usado por drivers Bematech antigos)
                        else if (bytesRead == 1 && buffer[0] == 0x05)
                        {
                            ehConsultaStatus = true;
                            // 0x00 = OK / Pronto
                            byte[] resp = { 0x00 };
                            try
                            {
                                await networkStream.WriteAsync(resp, 0, resp.Length, ct);
                                await networkStream.FlushAsync(ct);
                                _log.Info($"ENQ (status hardware) [{hexRecebido}] → ACK 0x00", Config.Nome);
                            }
                            catch { }
                        }
                        // 5) GS 0xF8 n (0x1D 0xF8 n) — Consulta Status Exclusiva BEMATECH (BemaESC)
                        // Identificado nos logs do cliente: [0x1D 0xF8 0x31]
                        else if (bytesRead <= 5 && buffer[0] == 0x1D && bytesRead >= 2 && (byte)buffer[1] == 0xF8)
                        {
                            ehConsultaStatus = true;
                            // Resposta padrão Bematech para status OK (Online/Papel OK)
                            // Geralmente 0x00 ou o próprio byte de status ESC/POS
                            byte[] resp = { 0x00 }; 
                            try
                            {
                                await networkStream.WriteAsync(resp, 0, resp.Length, ct);
                                await networkStream.FlushAsync(ct);
                                _log.Info($"BemaESC Status [{hexRecebido}] → ACK 0x00", Config.Nome);
                            }
                            catch { }
                        }
                        // 6) GS a n (0x1D 0x61 n) — Configura ASB (Automatic Status Back)
                        else if (bytesRead <= 5 && buffer[0] == 0x1D && bytesRead >= 2 && buffer[1] == 0x61)
                        {
                            ehConsultaStatus = true; // Sem resposta necessária, apenas ignora para não travar
                            _log.Info($"GS a (ASB config) [{hexRecebido}] → ignorado (sem resposta)", Config.Nome);
                        }
                        // 6) DLE genérico (0x10) — Se cair aqui é DLE mas não EOT
                        else if (bytesRead <= 5 && buffer[0] == 0x10)
                        {
                            ehConsultaStatus = true;
                            byte[] resp = { 0x16 }; // Bematech online
                            try
                            {
                                await networkStream.WriteAsync(resp, 0, resp.Length, ct);
                                await networkStream.FlushAsync(ct);
                                _log.Info($"DLE genérico [{hexRecebido}] → ACK 0x16", Config.Nome);
                            }
                            catch { }
                        }

                        if (ehConsultaStatus)
                        {
                            apenasStatus = true; // não acumula no payload de impressão
                        }
                        else
                        {
                            // Dados reais de impressão (ou corte GS V, etc.) — acumula normalmente
                            apenasStatus = false;
                            msPrint.Write(buffer, 0, bytesRead);
                            if (bytesRead <= 5)
                                _log.Info($"Dados curtos [{hexRecebido}] acumulados para impressão", Config.Nome);
                        }

                        // Recebeu dados, reseta o timeout para aguardar rapidamente o restante (se houver)
                        // 300ms é tempo de sobra pra rede local. Promove "impressão instantânea"
                        ctsRead.CancelAfter(300);
                    }
                    catch (OperationCanceledException)
                    {
                        // Timeout alcançado (cliente parou de enviar ou conexão cortada abruptamente)
                        break;
                    }
                    catch (IOException)
                    {
                        break; // Desconexão subjacente
                    }
                }

                var dados = msPrint.ToArray();
                if (dados.Length > 0)
                {
                    _log.Info($"Recebido trabalho de impressão: {dados.Length} bytes de {clienteInfo} (início: 0x{dados[0]:X2})", Config.Nome);

                    // Removido PurgeQueue automático para não cancelar impressões anteriores (ex: Bematech 4200)

                    // Envia para a impressora com tentativa de retry
                    var sucesso = false;
                    for (int tentativa = 1; tentativa <= 3; tentativa++)
                    {
                        try
                        {
                            if (Config.NomeImpressora == "SCREEN")
                            {
                                var tempPath = Path.Combine(Path.GetTempPath(), $"openvspe_print_{Guid.NewGuid():N}.txt");
                                File.WriteAllBytes(tempPath, dados);
                                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                                {
                                    FileName = "notepad.exe",
                                    Arguments = tempPath,
                                    UseShellExecute = true
                                });
                                sucesso = true;
                            }
                            else
                            {
                                await EsperarSpoolerAsync(ct);
                                var idTrabalho = RawPrinterHelper.EnviarRaw(Config.NomeImpressora!, dados);
                                // Guarda uma cópia por alguns minutos para reenviar se a fila precisar ser limpa.
                                _impressosGuardados.Guardar(idTrabalho, dados, DateTime.UtcNow);
                                sucesso = true;
                            }

                            if (sucesso)
                            {
                                _trabalhosEnviados++;
                                _log.Info($"Trabalho enviado com sucesso (total: {_trabalhosEnviados})", Config.Nome);
                                break;
                            }
                        }
                        catch (Exception ex)
                        {
                            _log.Erro($"Tentativa {tentativa}/3 falhou: {ex.Message}", Config.Nome);
                            if (tentativa < 3)
                                await Task.Delay(1000 * tentativa, ct);
                        }
                    }

                    if (!sucesso)
                    {
                        _log.Erro($"Falha ao enviar trabalho após 3 tentativas", Config.Nome);
                    }
                }
                else
                {
                    if (apenasStatus)
                        _log.Info($"Conexão de {clienteInfo} era apenas checagem de status (sem dados para imprimir)", Config.Nome);
                    else
                        _log.Aviso($"Conexão de {clienteInfo} não enviou dados", Config.Nome);
                }
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                _log.Erro($"Erro ao processar trabalho de {clienteInfo}: {ex.Message}", Config.Nome, ex);
            }
            finally
            {
                lock (_lockClientes) _clientesAtivos.Remove(client);
                try { client.Close(); } catch { }
                _log.Info($"Conexão encerrada: {clienteInfo}", Config.Nome);
            }
        }

        // ===== VIGIA DA IMPRESSORA =====

        private async Task MonitorarImpressoraAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(5), ct);
                    VerificarImpressora();
                }
                catch (OperationCanceledException) { break; }
                catch (Exception ex)
                {
                    _log.Erro($"Erro ao verificar a impressora: {ex.Message}", Config.Nome, ex);
                }
            }
        }

        private void VerificarImpressora()
        {
            var nome = Config.NomeImpressora!;
            var foto = SpoolerWin32.LerFoto(nome);
            var agora = DateTime.UtcNow;
            var decisao = _vigiaImpressora.Verificar(foto, agora, _destravarSozinho());

            if (decisao.Aviso != Problema)
            {
                if (decisao.Aviso == ProblemaImpressora.Nenhum)
                    _log.Info($"Impressora '{nome}' voltou ao normal.", Config.Nome);
                else if (_vigiaImpressora.Desistiu)
                    _log.Erro($"Impressora '{nome}': {Descrever(decisao.Aviso)}. Não foi possível destravar sozinho " +
                              $"({_vigiaImpressora.ReiniciosNaUltimaHora} reinício(s) do Spooler na última hora). Aviso mostrado na tela.", Config.Nome);
                else if (decisao.Aviso == ProblemaImpressora.ReconectarUsb)
                    _log.Aviso($"Impressora '{nome}': destravar sozinho não resolveu. Pedindo na tela para tirar e colocar o cabo USB.", Config.Nome);
                else if (decisao.Aviso == ProblemaImpressora.Destravando)
                    _log.Aviso($"Impressora '{nome}': {Descrever(decisao.Detectado)}. Tentando destravar sozinho (aviso \"Aguarde\" na tela).", Config.Nome);
                else
                    _log.Aviso($"Impressora '{nome}': {Descrever(decisao.Aviso)}. Aviso mostrado na tela.", Config.Nome);
                Problema = decisao.Aviso;
            }

            var ids = foto.Trabalhos.Select(t => t.Id).ToList();
            switch (decisao.Acao)
            {
                case AcaoRecuperacao.Reimprimir:
                    var aceitos = SpoolerWin32.Reimprimir(nome, ids);
                    if (_vigiaImpressora.NaFaseUsb)
                        _log.Aviso($"Fila travada em '{nome}' ({ids.Count} trabalho(s)). Mandando reimprimir depois do pedido " +
                                   $"de reconectar a USB ({aceitos} aceito(s)).", Config.Nome);
                    else
                        _log.Aviso($"Fila travada em '{nome}' ({ids.Count} trabalho(s)). Mandando reimprimir, tentativa " +
                                   $"{_vigiaImpressora.ReimpressoesFeitas}/{_vigiaImpressora.MaxReimpressoes} ({aceitos} aceito(s)).", Config.Nome);
                    break;

                case AcaoRecuperacao.ReiniciarSpooler:
                    ReiniciarSpoolerEReenviar(nome, decisao.Detectado, ids);
                    break;
            }
        }

        private void ReiniciarSpoolerEReenviar(string nome, ProblemaImpressora motivo, List<int> idsNaFila)
        {
            _log.Aviso($"{Descrever(motivo)} em '{nome}'. Reiniciando o Spooler do Windows " +
                       $"(reinício {_vigiaImpressora.ReiniciosNaUltimaHora}/{_vigiaImpressora.MaxReiniciosPorHora} na última hora)...", Config.Nome);

            bool ok;
            string detalhe;
            _reiniciandoSpooler = true;
            try
            {
                ok = SpoolerWin32.ReiniciarSpooler(out detalhe);
            }
            finally
            {
                _reiniciandoSpooler = false;
            }

            if (!ok)
            {
                _log.Erro($"Não foi possível reiniciar o Spooler: {detalhe}", Config.Nome);
                return;
            }

            _log.Info($"Spooler reiniciado ({detalhe}). A fila foi limpa.", Config.Nome);

            // A fila foi apagada: reenvia uma vez os impressos que estavam nela, para não perder o cupom.
            var reenviar = _impressosGuardados.RetirarParaReenviar(idsNaFila, DateTime.UtcNow);
            int reenviados = 0;
            foreach (var dados in reenviar)
            {
                try
                {
                    var id = RawPrinterHelper.EnviarRaw(nome, dados, "OpenVSPE RAW Print (reenvio)");
                    _impressosGuardados.Guardar(id, dados, DateTime.UtcNow, jaReenviado: true);
                    reenviados++;
                }
                catch (Exception ex)
                {
                    _log.Erro($"Falha ao reenviar impresso após reiniciar o Spooler: {ex.Message}", Config.Nome);
                }
            }

            var perdidos = idsNaFila.Count - reenviados;
            if (reenviados > 0 || perdidos > 0)
                _log.Aviso($"Reenviado(s) {reenviados} impresso(s) que estavam na fila." +
                           (perdidos > 0 ? $" {perdidos} trabalho(s) não puderam ser reenviados (já reenviados antes ou de outro programa)." : ""), Config.Nome);
        }

        /// <summary>Segura um impresso novo enquanto o Spooler está sendo reiniciado (até 2 minutos).</summary>
        private async Task EsperarSpoolerAsync(CancellationToken ct)
        {
            var limite = DateTime.UtcNow.AddMinutes(2);
            while (_reiniciandoSpooler && DateTime.UtcNow < limite)
                await Task.Delay(500, ct);
        }

        public static string Descrever(ProblemaImpressora problema) => problema switch
        {
            ProblemaImpressora.Offline => "Impressora desligada ou desconectada",
            ProblemaImpressora.SemPapel => "Impressora sem papel",
            ProblemaImpressora.Erro => "Impressora com erro",
            ProblemaImpressora.FilaTravada => "Fila de impressão travada",
            ProblemaImpressora.SpoolerParado => "Spooler do Windows parado",
            ProblemaImpressora.Destravando => "Tentando destravar a impressão",
            ProblemaImpressora.ReconectarUsb => "Pedido para reconectar o cabo USB",
            _ => "Impressora normal"
        };

        public async ValueTask DisposeAsync()
        {
            await StopAsync();
        }
    }
}
