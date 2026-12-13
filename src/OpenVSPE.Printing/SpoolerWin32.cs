using System.Diagnostics;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using OpenVSPE.Core.Impressora;

namespace OpenVSPE.Printing
{
    /// <summary>
    /// Lê o estado da impressora e da fila no Spooler do Windows e faz os consertos automáticos.
    /// Nada aqui precisa de administrador, exceto o reinício direto do Spooler
    /// (que normalmente é feito pela tarefa agendada \OpenVSPE\ReiniciarSpooler, criada pelo instalador).
    /// </summary>
    public static class SpoolerWin32
    {
        public const string TarefaReiniciarSpooler = @"\OpenVSPE\ReiniciarSpooler";

        /// <summary>Arquivo que o script da tarefa grava ao terminar (com "ok" ou "erro").</summary>
        public static string ArquivoFimReinicio => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "OpenVSPE", "spooler-fim.txt");

        #region P/Invoke

        [StructLayout(LayoutKind.Sequential)]
        private struct PRINTER_INFO_2
        {
            public IntPtr pServerName, pPrinterName, pShareName, pPortName, pDriverName, pComment, pLocation,
                pDevMode, pSepFile, pPrintProcessor, pDatatype, pParameters, pSecurityDescriptor;
            public uint Attributes, Priority, DefaultPriority, StartTime, UntilTime, Status, cJobs, AveragePPM;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SYSTEMTIME
        {
            public ushort Year, Month, DayOfWeek, Day, Hour, Minute, Second, Milliseconds;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct JOB_INFO_1
        {
            public uint JobId;
            public IntPtr pPrinterName, pMachineName, pUserName, pDocument, pDatatype, pStatus;
            public uint Status, Priority, Position, TotalPages, PagesPrinted;
            public SYSTEMTIME Submitted;
        }

        [DllImport("winspool.drv", EntryPoint = "OpenPrinterW", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool OpenPrinter(string pPrinterName, out IntPtr phPrinter, IntPtr pDefault);

        [DllImport("winspool.drv", SetLastError = true)]
        private static extern bool ClosePrinter(IntPtr hPrinter);

        [DllImport("winspool.drv", EntryPoint = "GetPrinterW", SetLastError = true)]
        private static extern bool GetPrinter(IntPtr hPrinter, int level, IntPtr pPrinter, int cbBuf, out int pcbNeeded);

        [DllImport("winspool.drv", EntryPoint = "EnumJobsW", SetLastError = true)]
        private static extern bool EnumJobs(IntPtr hPrinter, int firstJob, int noJobs, int level, IntPtr pJob, int cbBuf,
            out int pcbNeeded, out int pcReturned);

        [DllImport("winspool.drv", EntryPoint = "SetJobW", SetLastError = true)]
        private static extern bool SetJob(IntPtr hPrinter, int jobId, int level, IntPtr pJob, int command);

        private const int JOB_CONTROL_RESTART = 4;
        private const int ERROR_INSUFFICIENT_BUFFER = 122;
        private const int ERROR_INVALID_PRINTER_NAME = 1801;

        #endregion

        /// <summary>
        /// Tira o retrato da impressora e da fila. Nunca lança exceção.
        /// </summary>
        public static FotoImpressora LerFoto(string nomeImpressora)
        {
            if (!SpoolerRodando())
                return new FotoImpressora { SpoolerRespondendo = false };

            if (!OpenPrinter(nomeImpressora, out var h, IntPtr.Zero))
            {
                var erro = Marshal.GetLastWin32Error();
                // Impressora apagada do Windows: mostra como desconectada. Outros erros: Spooler sem responder.
                return erro == ERROR_INVALID_PRINTER_NAME
                    ? new FotoImpressora { Status = AvaliadorImpressora.PrinterNotAvailable }
                    : new FotoImpressora { SpoolerRespondendo = false };
            }

            try
            {
                var info = LerInfo2(h);
                if (info is null)
                    return new FotoImpressora { SpoolerRespondendo = false };

                return new FotoImpressora
                {
                    Status = info.Value.Status,
                    Atributos = info.Value.Attributes,
                    Trabalhos = LerTrabalhos(h)
                };
            }
            finally
            {
                ClosePrinter(h);
            }
        }

        /// <summary>
        /// Pede ao Windows para imprimir de novo os trabalhos da fila (não apaga nada).
        /// Devolve quantos trabalhos aceitaram o pedido.
        /// </summary>
        public static int Reimprimir(string nomeImpressora, IEnumerable<int> idsTrabalhos)
        {
            if (!OpenPrinter(nomeImpressora, out var h, IntPtr.Zero))
                return 0;
            try
            {
                int ok = 0;
                foreach (var id in idsTrabalhos)
                {
                    if (SetJob(h, id, 0, IntPtr.Zero, JOB_CONTROL_RESTART))
                        ok++;
                }
                return ok;
            }
            finally
            {
                ClosePrinter(h);
            }
        }

        /// <summary>
        /// Reinicia o Spooler e limpa a fila. Primeiro pela tarefa agendada (funciona sem administrador);
        /// se ela não existir, tenta direto (só funciona se o motor estiver como administrador).
        /// </summary>
        public static bool ReiniciarSpooler(out string detalhe)
        {
            if (ReiniciarPelaTarefa(out detalhe))
                return true;

            var detalheTarefa = detalhe;
            if (ReiniciarDireto(out detalhe))
                return true;

            detalhe = $"{detalheTarefa} / {detalhe}";
            return false;
        }

        public static bool SpoolerRodando()
        {
            try
            {
                using var sc = new ServiceController("Spooler");
                return sc.Status == ServiceControllerStatus.Running;
            }
            catch
            {
                return false;
            }
        }

        private static bool ReiniciarPelaTarefa(out string detalhe)
        {
            var inicio = DateTime.UtcNow;
            try
            {
                var psi = new ProcessStartInfo("schtasks.exe", $"/run /tn \"{TarefaReiniciarSpooler}\"")
                {
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using var proc = Process.Start(psi);
                if (proc is null || !proc.WaitForExit(15000) || proc.ExitCode != 0)
                {
                    detalhe = "tarefa agendada não encontrada ou sem permissão (reinstale a versão 2.0.14 ou mais nova)";
                    return false;
                }
            }
            catch (Exception ex)
            {
                detalhe = $"falha ao chamar a tarefa agendada: {ex.Message}";
                return false;
            }

            // O script grava o arquivo de fim quando termina. Espera até 150 s (o modo forte pode levar quase 2 minutos).
            var limite = DateTime.UtcNow.AddSeconds(150);
            while (DateTime.UtcNow < limite)
            {
                Thread.Sleep(1000);
                try
                {
                    var arquivo = new FileInfo(ArquivoFimReinicio);
                    if (arquivo.Exists && arquivo.LastWriteTimeUtc >= inicio.AddSeconds(-1))
                    {
                        var conteudo = File.ReadAllText(arquivo.FullName).Trim();
                        var ok = conteudo.StartsWith("ok", StringComparison.OrdinalIgnoreCase) && SpoolerRodando();
                        detalhe = ok ? "pela tarefa agendada" : $"tarefa agendada terminou com erro: {conteudo}";
                        return ok;
                    }
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }

            detalhe = "a tarefa agendada não terminou em 150 s";
            return SpoolerRodando();
        }

        private static bool ReiniciarDireto(out string detalhe)
        {
            try
            {
                using var sc = new ServiceController("Spooler");
                if (sc.Status != ServiceControllerStatus.Stopped)
                {
                    try { sc.Stop(); } catch (InvalidOperationException) { }
                    try
                    {
                        sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(20));
                    }
                    catch (System.ServiceProcess.TimeoutException)
                    {
                        // Não parou: fecha o Spooler à força.
                        foreach (var p in Process.GetProcessesByName("spoolsv"))
                        {
                            try { p.Kill(); } catch { }
                            p.Dispose();
                        }
                        sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(15));
                    }
                }

                foreach (var p in Process.GetProcessesByName("PrintIsolationHost"))
                {
                    try { p.Kill(); } catch { }
                    p.Dispose();
                }

                var pastaFila = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "spool", "PRINTERS");
                try
                {
                    foreach (var arquivo in Directory.EnumerateFiles(pastaFila))
                    {
                        try { File.Delete(arquivo); } catch { }
                    }
                }
                catch { }

                sc.Start();
                sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(20));
                detalhe = "direto pelo motor";
                return true;
            }
            catch (Exception ex)
            {
                detalhe = $"reinício direto falhou: {ex.Message}";
                // Se parou o Spooler e não conseguiu religar, tenta religar de qualquer jeito.
                try
                {
                    using var sc = new ServiceController("Spooler");
                    if (sc.Status == ServiceControllerStatus.Stopped)
                        sc.Start();
                }
                catch { }
                return false;
            }
        }

        private static PRINTER_INFO_2? LerInfo2(IntPtr h)
        {
            GetPrinter(h, 2, IntPtr.Zero, 0, out int precisa);
            if (precisa <= 0)
                return null;

            var buffer = Marshal.AllocHGlobal(precisa);
            try
            {
                if (!GetPrinter(h, 2, buffer, precisa, out _))
                    return null;
                return Marshal.PtrToStructure<PRINTER_INFO_2>(buffer);
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        private static List<TrabalhoNaFila> LerTrabalhos(IntPtr h)
        {
            var lista = new List<TrabalhoNaFila>();
            if (EnumJobs(h, 0, 255, 1, IntPtr.Zero, 0, out int precisa, out _) || precisa <= 0)
                return lista; // fila vazia

            if (Marshal.GetLastWin32Error() != ERROR_INSUFFICIENT_BUFFER)
                return lista;

            var buffer = Marshal.AllocHGlobal(precisa);
            try
            {
                if (!EnumJobs(h, 0, 255, 1, buffer, precisa, out _, out int qtd))
                    return lista;

                var tamanho = Marshal.SizeOf<JOB_INFO_1>();
                for (int i = 0; i < qtd; i++)
                {
                    var job = Marshal.PtrToStructure<JOB_INFO_1>(buffer + i * tamanho);
                    lista.Add(new TrabalhoNaFila((int)job.JobId, job.Status, ParaUtc(job.Submitted)));
                }
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }

            return lista;
        }

        private static DateTime ParaUtc(SYSTEMTIME t)
        {
            try
            {
                // O Spooler devolve o horário de envio em UTC.
                return new DateTime(t.Year, t.Month, t.Day, t.Hour, t.Minute, t.Second, t.Milliseconds, DateTimeKind.Utc);
            }
            catch (ArgumentOutOfRangeException)
            {
                return DateTime.UtcNow;
            }
        }
    }
}
