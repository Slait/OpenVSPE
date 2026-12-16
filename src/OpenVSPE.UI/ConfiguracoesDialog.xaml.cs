using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using OpenVSPE.Core;
using OpenVSPE.Core.Configuration;
using OpenVSPE.Core.Models;
using OpenVSPE.UI.Localization;
using MessageBox = System.Windows.MessageBox;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;
using SaveFileDialog = Microsoft.Win32.SaveFileDialog;
using ComboBoxItem = System.Windows.Controls.ComboBoxItem;

namespace OpenVSPE.UI
{
    public partial class ConfiguracoesDialog : Window
    {
        private string FiltroJson => Loc.T("Cfg.FileFilter");
        private readonly AppConfig _config;
        private readonly ConfigManager _configManager;
        private readonly string? _atalhoInicializar;
        private bool _reiniciandoMotor;

        public ConfiguracoesDialog(AppConfig config, ConfigManager configManager)
        {
            InitializeComponent();
            _config = config;
            _configManager = configManager;

            var pastaInicializar = Environment.GetFolderPath(
                Environment.SpecialFolder.Startup, Environment.SpecialFolderOption.DoNotVerify);
            if (!string.IsNullOrEmpty(pastaInicializar))
                _atalhoInicializar = Path.Combine(pastaInicializar, "OpenVSPE.lnk");

            chkAbrirComWindows.IsChecked = File.Exists(_atalhoInicializar);
            chkReabrirSozinho.IsChecked = _config.ReabrirSozinho;
            chkAlertarMudancaIp.IsChecked = _config.AlertarMudancaIp;
            chkAlertarImpressora.IsChecked = _config.AlertarImpressora;
            chkDestravarFila.IsChecked = _config.DestravarFilaSozinho;
            txtIpConhecido.Text = string.IsNullOrEmpty(_config.IpConhecido)
                ? Loc.T("Cfg.IpUnknownHint")
                : Loc.F("Cfg.IpKnown", _config.IpConhecido);
            chkRemoverSenha.IsEnabled = SenhaTecnico.TemSenha(_config.SenhaTecnico);

            CarregarIdiomas();
        }

        private void CarregarIdiomas()
        {
            cmbIdioma.Items.Clear();
            foreach (var idioma in Loc.Suportados)
                cmbIdioma.Items.Add(new ComboBoxItem { Content = idioma.DisplayName, Tag = idioma.Code });

            var salvo = cmbIdioma.Items.Cast<ComboBoxItem>()
                .FirstOrDefault(i => (i.Tag as string) == _config.Language);
            cmbIdioma.SelectedItem = salvo ?? cmbIdioma.Items[0];
        }

        private string IdiomaSelecionado =>
            (cmbIdioma.SelectedItem as ComboBoxItem)?.Tag as string ?? Loc.Padrao;

        public bool CanaisImportados { get; private set; }

        private void btnSalvar_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var senha = _config.SenhaTecnico;
                var novaSenha = txtNovaSenha.Password;
                if (chkRemoverSenha.IsChecked == true)
                    senha = null;
                else if (novaSenha.Length > 0)
                    senha = SenhaTecnico.Gerar(novaSenha);

                SalvarOpcoes(chkAbrirComWindows.IsChecked == true, chkReabrirSozinho.IsChecked == true,
                    chkAlertarMudancaIp.IsChecked == true, chkAlertarImpressora.IsChecked == true,
                    chkDestravarFila.IsChecked == true, senha, IdiomaSelecionado);

                // Aplica o idioma escolhido na hora: todo texto com DynamicResource se atualiza.
                Loc.Aplicar(_config.Language);

                DialogResult = true;
            }
            catch (Exception ex)
            {
                MostrarErro(Loc.F("Cfg.SaveFailed", ex.Message));
            }
        }

        private void SalvarOpcoes(bool abrirComWindows, bool reabrirSozinho, bool alertarMudancaIp,
            bool alertarImpressora, bool destravarFila, string? senha, string idioma)
        {
            var caminhoAtalho = _atalhoInicializar
                ?? throw new IOException(Loc.T("Cfg.StartupFolderMissing"));
            var atalhoAnterior = File.Exists(caminhoAtalho) ? File.ReadAllBytes(caminhoAtalho) : null;
            var reabrirAnterior = _config.ReabrirSozinho;
            var alertarIpAnterior = _config.AlertarMudancaIp;
            var alertarImpressoraAnterior = _config.AlertarImpressora;
            var destravarFilaAnterior = _config.DestravarFilaSozinho;
            var senhaAnterior = _config.SenhaTecnico;
            var idiomaAnterior = _config.Language;

            try
            {
                AtualizarAtalho(caminhoAtalho, abrirComWindows);
                _config.ReabrirSozinho = reabrirSozinho;
                _config.AlertarMudancaIp = alertarMudancaIp;
                _config.AlertarImpressora = alertarImpressora;
                _config.DestravarFilaSozinho = destravarFila;
                _config.SenhaTecnico = senha;
                _config.Language = idioma;
                _configManager.Salvar(_config);
            }
            catch (Exception ex)
            {
                _config.ReabrirSozinho = reabrirAnterior;
                _config.AlertarMudancaIp = alertarIpAnterior;
                _config.AlertarImpressora = alertarImpressoraAnterior;
                _config.DestravarFilaSozinho = destravarFilaAnterior;
                _config.SenhaTecnico = senhaAnterior;
                _config.Language = idiomaAnterior;
                try
                {
                    if (atalhoAnterior is null)
                        File.Delete(caminhoAtalho);
                    else
                        File.WriteAllBytes(caminhoAtalho, atalhoAnterior);
                }
                catch (Exception erroAtalho)
                {
                    throw new IOException(
                        Loc.F("Cfg.ShortcutRestoreFailed", ex.Message, erroAtalho.Message), ex);
                }

                throw;
            }
        }

        private static void AtualizarAtalho(string caminhoAtalho, bool abrirComWindows)
        {
            if (!abrirComWindows)
            {
                if (File.Exists(caminhoAtalho))
                    File.Delete(caminhoAtalho);
                return;
            }

            var executavel = Environment.ProcessPath
                ?? throw new IOException(Loc.T("Cfg.ExeMissing"));
            var pastaExecutavel = Path.GetDirectoryName(executavel)!;
            Directory.CreateDirectory(Path.GetDirectoryName(caminhoAtalho)!);

            var tipoShell = Type.GetTypeFromProgID("WScript.Shell")
                ?? throw new InvalidOperationException(Loc.T("Cfg.WshMissing"));
            var shell = Activator.CreateInstance(tipoShell)
                ?? throw new InvalidOperationException(Loc.T("Cfg.WshOpenFailed"));
            dynamic? atalho = null;
            try
            {
                atalho = ((dynamic)shell).CreateShortcut(caminhoAtalho);
                atalho!.TargetPath = executavel;
                atalho.WorkingDirectory = pastaExecutavel;
                atalho.IconLocation = Path.Combine(pastaExecutavel, "app.ico") + ",0";
                atalho.Save();
            }
            finally
            {
                if (atalho is not null)
                    Marshal.ReleaseComObject((object)atalho);
                Marshal.ReleaseComObject(shell);
            }
        }

        private async void btnReiniciarMotor_Click(object sender, RoutedEventArgs e)
        {
            _reiniciandoMotor = true;
            conteudo.IsEnabled = false;
            btnReiniciarMotor.Content = Loc.T("CfgDlg.Restarting");
            try
            {
                await EncerrarMotoresAsync();

                if (!_config.ReabrirSozinho
                    && !Vigia.MotorAberto()
                    && !Vigia.AbrirMotor(AppDomain.CurrentDomain.BaseDirectory))
                {
                    throw new InvalidOperationException(Loc.T("Cfg.EngineOpenFailed"));
                }

                using var prazo = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                while (!Vigia.MotorAberto())
                    await Task.Delay(100, prazo.Token);

                MessageBox.Show(this, Loc.T("Cfg.EngineRestarted"), Title, MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (OperationCanceledException)
            {
                MostrarErro(Loc.T("Cfg.EngineTimeout"));
            }
            catch (Exception ex)
            {
                MostrarErro(Loc.F("Cfg.EngineRestartFailed", ex.Message));
            }
            finally
            {
                _reiniciandoMotor = false;
                btnReiniciarMotor.Content = Loc.T("CfgDlg.RestartEngine");
                conteudo.IsEnabled = true;
            }
        }

        private static async Task EncerrarMotoresAsync()
        {
            var motores = Process.GetProcessesByName(Vigia.ProcessoMotor);
            try
            {
                foreach (var motor in motores)
                {
                    try
                    {
                        motor.Kill();
                    }
                    catch (Exception) when (motor.HasExited)
                    {
                        // O motor já encerrou.
                    }
                }

                using var prazo = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                await Task.WhenAll(motores.Select(motor => motor.WaitForExitAsync(prazo.Token)));
            }
            finally
            {
                foreach (var motor in motores)
                    motor.Dispose();
            }
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            base.OnClosing(e);
            if (_reiniciandoMotor)
                e.Cancel = true;
        }

        private void btnExportarCanais_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var data = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                var arquivo = new SaveFileDialog
                {
                    Filter = FiltroJson,
                    DefaultExt = ".json",
                    FileName = $"OpenVSPE-canais-{Environment.MachineName}-{data}.json"
                };
                if (arquivo.ShowDialog(this) == true)
                    File.WriteAllText(arquivo.FileName, ConfigManager.ExportarCanais(_config));
            }
            catch (Exception ex)
            {
                MostrarErro(Loc.F("Cfg.ExportFailed", ex.Message));
            }
        }

        private void btnImportarCanais_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var arquivo = new OpenFileDialog { Filter = FiltroJson };
                if (arquivo.ShowDialog(this) != true)
                    return;

                var canais = ConfigManager.LerCanaisExportados(File.ReadAllText(arquivo.FileName));
                var canaisAnteriores = _config.Canais;
                var resposta = MessageBox.Show(this,
                    Loc.F("Cfg.ImportConfirm", canaisAnteriores.Count, canais.Count),
                    Loc.T("Cfg.ImportTitle"), MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
                if (resposta != MessageBoxResult.Yes)
                    return;

                _config.Canais = canais;
                try
                {
                    _configManager.Salvar(_config);
                }
                catch
                {
                    _config.Canais = canaisAnteriores;
                    throw;
                }

                CanaisImportados = true;
            }
            catch (InvalidDataException ex)
            {
                MostrarErro(ex.Message);
            }
            catch (Exception ex)
            {
                MostrarErro(Loc.F("Cfg.ImportFailed", ex.Message));
            }
        }

        private void MostrarErro(string mensagem)
        {
            MessageBox.Show(this, mensagem, Title, MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
