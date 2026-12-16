using System.Diagnostics;
using System.IO;
using System.ServiceProcess;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using OpenVSPE.Setup.Localization;
using Microsoft.Win32;

namespace OpenVSPE.Setup
{
    public partial class MainWindow : Window
    {
        private string _targetDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "OpenVSPE");

        public MainWindow()
        {
            InitializeComponent();
            MostrarVersao();
            if (Directory.Exists(_targetDir))
            {
                lblStatus.Text = Loc.T("Inst.AlreadyInstalled");
                lblDica.Text = Loc.T("Inst.UpdateHint");
                txtIcone.Text = "\uE895"; // setas de atualizar
                btnInstall.Content = Loc.T("Inst.Update");
                btnUninstall.Visibility = Visibility.Visible;
            }
        }

        // O instalador se chama OpenVSPE_V2.0.16.exe: mostra essa versão no cabeçalho.
        private void MostrarVersao()
        {
            var nome = Path.GetFileNameWithoutExtension(Environment.ProcessPath ?? "");
            var achou = Regex.Match(nome, @"[vV](\d+\.\d+\.\d+)");
            if (!achou.Success) return;
            lblVersao.Text = Loc.T("Inst.VersionPrefix") + achou.Groups[1].Value;
            bordaVersao.Visibility = Visibility.Visible;
        }

        private void MostrarProgresso()
        {
            btnInstall.IsEnabled = btnCancel.IsEnabled = btnUninstall.IsEnabled = false;
            painelProgresso.Visibility = Visibility.Visible;
            lblDica.Visibility = Visibility.Collapsed;
            txtIcone.Text = "\uE896"; // download
        }

        private void MostrarErro()
        {
            btnInstall.IsEnabled = btnCancel.IsEnabled = btnUninstall.IsEnabled = true;
            txtIcone.Text = "\uE783"; // erro
            txtIcone.Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x70, 0x70));
            bordaIcone.Background = new SolidColorBrush(Color.FromArgb(0x22, 0xFF, 0x70, 0x70));
        }

        // Ao terminar, só o "Concluir" faz sentido na tela.
        private void MostrarSoConcluir()
        {
            txtIcone.Text = "\uE73E"; // check
            txtIcone.Foreground = new SolidColorBrush(Color.FromRgb(0x4C, 0xD9, 0x7B));
            bordaIcone.Background = new SolidColorBrush(Color.FromArgb(0x22, 0x4C, 0xD9, 0x7B));

            btnCancel.Visibility = btnUninstall.Visibility = Visibility.Collapsed;
            btnInstall.Content = Loc.T("Inst.Finish");
            btnInstall.IsEnabled = true;
            btnInstall.Click -= btnInstall_Click;
            btnInstall.Click += (s, ev) => Close();
        }

        private async void btnUninstall_Click(object sender, RoutedEventArgs e)
        {
            if (MessageBox.Show(Loc.T("Inst.RemoveConfirm"), Loc.T("Inst.Uninstall"),
                    MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;

            bool apagarCanais = MessageBox.Show(Loc.T("Inst.DeleteDataConfirm"), Loc.T("Inst.Uninstall"),
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;

            try
            {
                lblStatus.Text = Loc.T("Inst.Removing");
                MostrarProgresso();

                await Task.Run(() => PerformUninstall(apagarCanais));

                lblStatus.Text = Loc.T("Inst.Removed");
                lblSubStatus.Text = apagarCanais ? Loc.T("Inst.RemovedWithLogs") : Loc.T("Inst.RemovedKept");
                MostrarSoConcluir();
            }
            catch (Exception ex)
            {
                lblStatus.Text = Loc.T("Inst.UninstallFailed");
                MostrarErro();
                MessageBox.Show(Loc.F("Inst.UninstallError", ex.Message), Loc.T("Inst.ErrorTitle"), MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void PerformUninstall(bool apagarCanais)
        {
            // Tira o vigia agendado antes de fechar, senão ele reabre o programa no meio da remoção.
            UpdateUI(Loc.T("Inst.StepRemoveTasks"), 5);
            RemoverTarefasAgendadas();

            UpdateUI(Loc.T("Inst.StepCloseApp"), 10);
            StopExistingProcesses();

            UpdateUI(Loc.T("Inst.StepRemoveService"), 30);
            RemoverServicoAntigo();

            UpdateUI(Loc.T("Inst.StepRemoveShortcuts"), 50);
            string desktop = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
            string startup = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
            foreach (var atalho in new[] { Path.Combine(desktop, "OpenVSPE.lnk"), Path.Combine(desktop, "Reabrir OpenVSPE.lnk"), Path.Combine(startup, "OpenVSPE.lnk") })
                File.Delete(atalho);
            ExecuteCommand("netsh", "advfirewall firewall delete rule name=\"OpenVSPE TCP\"");

            UpdateUI(Loc.T("Inst.StepDeleteFiles"), 70);
            if (Directory.Exists(_targetDir))
                Directory.Delete(_targetDir, true);

            string dados = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "OpenVSPE");
            if (apagarCanais && Directory.Exists(dados))
                Directory.Delete(dados, true);

            UpdateUI(Loc.T("Inst.StepDone"), 100);
        }

        private async void btnInstall_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                bool atualizando = btnUninstall.Visibility == Visibility.Visible;
                lblStatus.Text = atualizando ? Loc.T("Inst.StepUpdating") : Loc.T("Inst.StepInstalling");
                MostrarProgresso();

                await Task.Run(() => PerformInstallation());

                lblStatus.Text = atualizando ? Loc.T("Inst.UpdateDone") : Loc.T("Inst.InstallDone");
                lblSubStatus.Text = Loc.T("Inst.RunningHint");
                lblSubStatus.TextWrapping = TextWrapping.Wrap;
                lblSubStatus.TextTrimming = TextTrimming.None;
                lblPercentual.Visibility = Visibility.Collapsed;
                MostrarSoConcluir();
            }
            catch (Exception ex)
            {
                lblStatus.Text = Loc.T("Inst.InstallFailed");
                MostrarErro();
                MessageBox.Show(Loc.F("Inst.InstallError", ex.Message), Loc.T("Inst.ErrorTitle"), MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void PerformInstallation()
        {
            UpdateUI(Loc.T("Inst.StepCheckPrereqs"), 5);
            CheckAndInstallDotNet8();

            UpdateUI(Loc.T("Inst.StepStopProcesses"), 10);
            // Tira o vigia agendado antes de fechar, senão ele reabre o programa enquanto os arquivos são trocados.
            RemoverTarefasAgendadas();
            StopExistingProcesses();

            UpdateUI(Loc.T("Inst.StepCleanDirs"), 20);
            if (Directory.Exists(_targetDir))
            {
                // Limpa UI e Service para garantir que não fiquem EXEs antigos (ex: OpenVSPE.UI.exe vs OpenVSPE_V1.1.7.exe)
                if (Directory.Exists(Path.Combine(_targetDir, "ui"))) 
                    Directory.Delete(Path.Combine(_targetDir, "ui"), true);
                if (Directory.Exists(Path.Combine(_targetDir, "service"))) 
                    Directory.Delete(Path.Combine(_targetDir, "service"), true);
            }

            Directory.CreateDirectory(_targetDir);
            Directory.CreateDirectory(Path.Combine(_targetDir, "ui"));
            Directory.CreateDirectory(Path.Combine(_targetDir, "service"));
            Directory.CreateDirectory(Path.Combine(_targetDir, "config"));
            Directory.CreateDirectory(Path.Combine(_targetDir, "logs"));

            UpdateUI(Loc.T("Inst.StepCopyFiles"), 40);
            string sourceDir = Path.GetDirectoryName(Process.GetCurrentProcess().MainModule?.FileName) ?? "";
            
            // Lógica inteligente: verifica se está dentro da pasta DEPLOY ou se ela está ao lado
            string uiSource = Path.Combine(sourceDir, "ui");
            string serviceSource = Path.Combine(sourceDir, "service");

            if (!Directory.Exists(uiSource) || !Directory.Exists(serviceSource))
            {
                // Se não achou na pasta atual, tenta a subpasta DEPLOY (estilo anterior)
                string deployDir = Path.Combine(sourceDir, "DEPLOY");
                uiSource = Path.Combine(deployDir, "ui");
                serviceSource = Path.Combine(deployDir, "service");
            }

            if (!Directory.Exists(uiSource) || !Directory.Exists(serviceSource))
            {
                 throw new DirectoryNotFoundException(Loc.T("Inst.MissingFiles"));
            }

            CopyFiles(uiSource, Path.Combine(_targetDir, "ui"));
            CopyFiles(serviceSource, Path.Combine(_targetDir, "service"));

            UpdateUI(Loc.T("Inst.StepRegisterService"), 70);
            RemoverServicoAntigo();

            UpdateUI(Loc.T("Inst.StepFirewall"), 85);
            ConfigureFirewall();

            UpdateUI(Loc.T("Inst.StepShortcuts"), 92);
            CreateShortcut();

            UpdateUI(Loc.T("Inst.StepWatcherTasks"), 95);
            ConfigurarTarefasAgendadas();

            UpdateUI(Loc.T("Inst.StepLaunch"), 98);
            LaunchApp();

            UpdateUI(Loc.T("Inst.StepDone"), 100);
        }

        private void LaunchApp()
        {
            try
            {
                // Tenta encontrar o executável com versão primeiro (OpenVSPE_V1.1.7.exe etc)
                string uiDir = Path.Combine(_targetDir, "ui");
                var files = Directory.GetFiles(uiDir, "OpenVSPE*.exe").ToList();
                
                // Priorização: qualquer coisa que contenha "_" ou "v" ou "V" e terminando em .exe
                string uiExe = files.Where(f => f.Contains("_v", StringComparison.OrdinalIgnoreCase) || f.Contains("_V", StringComparison.OrdinalIgnoreCase))
                                    .OrderByDescending(f => f)
                                    .FirstOrDefault();

                if (string.IsNullOrEmpty(uiExe))
                    uiExe = files.OrderByDescending(f => f).FirstOrDefault();

                if (string.IsNullOrEmpty(uiExe)) 
                    uiExe = Path.Combine(uiDir, "OpenVSPE.UI.exe");

                if (File.Exists(uiExe))
                {
                    // "--mostrar": abre a janela na tela, não só na bandeja, para o cliente ver o programa.
                    Process.Start(new ProcessStartInfo(uiExe)
                    {
                        UseShellExecute = true,
                        WorkingDirectory = uiDir,
                        Arguments = "--mostrar"
                    });
                }
            }
            catch { }
        }

        private void UpdateUI(string status, double progress)
        {
            Dispatcher.Invoke(() =>
            {
                lblSubStatus.Text = status;
                pbProgress.Value = progress;
                lblPercentual.Text = $"{progress:0}%";
            });
        }

        private void StopExistingProcesses()
        {
            int currentPid = Environment.ProcessId;
            for (int rodada = 0; rodada < 2; rodada++)
            {
                if (rodada > 0)
                {
                    // O vigia pode religar a tela durante a primeira rodada de encerramento.
                    Thread.Sleep(1000);
                }

                foreach (var processo in Process.GetProcesses())
                {
                    using (processo)
                    {
                        try
                        {
                            if (processo.Id != currentPid
                                && processo.ProcessName.StartsWith("OpenVSPE", StringComparison.OrdinalIgnoreCase))
                            {
                                processo.Kill();
                            }
                        }
                        catch { }
                    }
                }
            }

            // Para o serviço se existir
            try
            {
                using var sc = new ServiceController("OpenVSPE");
                if (sc.Status != ServiceControllerStatus.Stopped)
                {
                    sc.Stop();
                    // sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(10));
                }
            }
            catch { }
        }

        private void CopyFiles(string source, string target)
        {
            if (!Directory.Exists(source)) return;
            foreach (string file in Directory.GetFiles(source, "*.*", SearchOption.AllDirectories))
            {
                string relPath = Path.GetRelativePath(source, file);
                string destPath = Path.Combine(target, relPath);
                string? destDir = Path.GetDirectoryName(destPath);
                if (destDir != null) Directory.CreateDirectory(destDir);
                File.Copy(file, destPath, true);
            }
        }

        private void RemoverServicoAntigo()
        {
            // Remove o serviço antigo (Session 0) pois agora o motor roda no User Session (Session 1) para evitar bug do CH340
            ExecuteCommand("sc.exe", "stop OpenVSPE");
            Thread.Sleep(1000);
            ExecuteCommand("sc.exe", "delete OpenVSPE");
            Thread.Sleep(1000);
        }

        // Cria \OpenVSPE\Vigia (reabre o OpenVSPE se cair) e \OpenVSPE\ReiniciarSpooler (destrava a fila).
        // Uma falha aqui não impede a instalação: o resto do OpenVSPE funciona sem as tarefas.
        private void ConfigurarTarefasAgendadas()
        {
            string script = Path.Combine(_targetDir, "service", "tarefas-openvspe.ps1");
            if (!File.Exists(script)) return;
            ExecuteCommand("powershell.exe", $"-NoProfile -ExecutionPolicy Bypass -File \"{script}\" -PastaInstalacao \"{_targetDir}\"");
        }

        private void RemoverTarefasAgendadas()
        {
            ExecuteCommand("schtasks.exe", "/delete /tn \"\\OpenVSPE\\Vigia\" /f");
            ExecuteCommand("schtasks.exe", "/delete /tn \"\\OpenVSPE\\ReiniciarSpooler\" /f");
        }

        private void ConfigureFirewall()
        {
            ExecuteCommand("netsh", "advfirewall firewall delete rule name=\"OpenVSPE TCP\"");
            ExecuteCommand("netsh", "advfirewall firewall add rule name=\"OpenVSPE TCP\" dir=in action=allow protocol=TCP localport=8899,9100-9200");
        }

        private void CreateShortcut()
        {
            string desktop = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
            string startup = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
            
            string uiDir = Path.Combine(_targetDir, "ui");
            var files = Directory.GetFiles(uiDir, "OpenVSPE*.exe").ToList();

            string targetPath = files.Where(f => f.Contains("_v", StringComparison.OrdinalIgnoreCase) || f.Contains("_V", StringComparison.OrdinalIgnoreCase))
                                     .OrderByDescending(f => f)
                                     .FirstOrDefault();

            if (string.IsNullOrEmpty(targetPath))
                targetPath = files.OrderByDescending(f => f).FirstOrDefault();

            if (string.IsNullOrEmpty(targetPath))
                targetPath = Path.Combine(uiDir, "OpenVSPE.UI.exe");

            string iconPath = Path.Combine(_targetDir, @"ui\app.ico");
            string workDir = Path.GetDirectoryName(targetPath) ?? _targetDir;

            // 1. Atalho no Desktop
            string desktopShortcut = Path.Combine(desktop, "OpenVSPE.lnk");
            // "--mostrar": quem clica no atalho quer ver a janela. O atalho de inicialização (abaixo) não usa, fica na bandeja.
            string psDesktop = $"$s=(New-Object -ComObject WScript.Shell).CreateShortcut('{desktopShortcut}'); $s.TargetPath='{targetPath}'; $s.Arguments='--mostrar'; $s.WorkingDirectory='{workDir}'; $s.IconLocation='{iconPath},0'; $s.Save()";
            ExecuteCommand("powershell.exe", $"-NoProfile -ExecutionPolicy Bypass -Command \"{psDesktop}\"");

            // 2. Atalho na Inicialização (Startup do Windows)
            string startupShortcut = Path.Combine(startup, "OpenVSPE.lnk");
            string psStartup = $"$s=(New-Object -ComObject WScript.Shell).CreateShortcut('{startupShortcut}'); $s.TargetPath='{targetPath}'; $s.WorkingDirectory='{workDir}'; $s.IconLocation='{iconPath},0'; $s.Save()";
            ExecuteCommand("powershell.exe", $"-NoProfile -ExecutionPolicy Bypass -Command \"{psStartup}\"");

            // 3. Apaga o atalho "Reabrir OpenVSPE" das versões 2.0.8 e 2.0.9: o vigia já reabre o programa sozinho
            try { File.Delete(Path.Combine(desktop, "Reabrir OpenVSPE.lnk")); } catch { }
        }

        private void ExecuteCommand(string fileName, string args)
        {
            var psi = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = args,
                CreateNoWindow = true,
                UseShellExecute = false,
                WindowStyle = ProcessWindowStyle.Hidden
            };
            using var proc = Process.Start(psi);
            proc?.WaitForExit(30000);
        }

        private void CheckAndInstallDotNet8()
        {
            if (IsDotNet8Installed()) return;

            UpdateUI(Loc.T("Inst.StepDownloadDotNet"), 5);
            string url = "https://aka.ms/dotnet/8.0/windowsdesktop-runtime-win-x64.exe";
            string tempFile = Path.Combine(Path.GetTempPath(), "dotnet8_runtime_setup.exe");

            try
            {
                using (var client = new System.Net.WebClient())
                {
                    client.DownloadFile(url, tempFile);
                }

                UpdateUI(Loc.T("Inst.InstallDotNet"), 7);
                var psi = new ProcessStartInfo(tempFile, "/quiet /norestart")
                {
                    UseShellExecute = true,
                    Verb = "runas"
                };
                var process = Process.Start(psi);
                process?.WaitForExit();
            }
            catch (Exception ex)
            {
                throw new Exception(Loc.T("Inst.DotNetFail"), ex);
            }
            finally
            {
                if (File.Exists(tempFile)) try { File.Delete(tempFile); } catch { }
            }
        }

        private bool IsDotNet8Installed()
        {
            try
            {
                var psi = new ProcessStartInfo("dotnet", "--list-runtimes")
                {
                    RedirectStandardOutput = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                using var process = Process.Start(psi);
                string output = process?.StandardOutput.ReadToEnd() ?? "";
                process?.WaitForExit();
                return output.Contains("Microsoft.WindowsDesktop.App 8.0");
            }
            catch
            {
                // Se der erro, assume que não tem e tenta instalar
                return false;
            }
        }

        private void btnCancel_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
