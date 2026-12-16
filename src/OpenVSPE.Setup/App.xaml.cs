using System.IO;
using System.Text.Json;
using System.Windows;
using OpenVSPE.Setup.Localization;

namespace OpenVSPE.Setup
{
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            // Aplica o idioma antes de criar a janela: o salvo em channels.json
            // (se o programa já estiver instalado) ou o padrão (russo).
            Loc.Aplicar(LerIdiomaSalvo());
            base.OnStartup(e);
        }

        /// <summary>
        /// Lê o idioma salvo nas configurações do programa (%ProgramData%\OpenVSPE\channels.json).
        /// Devolve null se ainda não há configuração (primeira instalação) — nesse caso vale o padrão.
        /// </summary>
        private static string? LerIdiomaSalvo()
        {
            try
            {
                var caminho = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                    "OpenVSPE", "channels.json");
                if (!File.Exists(caminho))
                    return null;

                using var doc = JsonDocument.Parse(File.ReadAllText(caminho));
                if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                    doc.RootElement.TryGetProperty("language", out var lang) &&
                    lang.ValueKind == JsonValueKind.String)
                {
                    return lang.GetString();
                }
            }
            catch
            {
                // Configuração ilegível: usa o padrão (russo).
            }
            return null;
        }
    }
}