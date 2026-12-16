namespace OpenVSPE.Core.Models
{
    /// <summary>
    /// Configuração raiz do aplicativo, contendo todos os canais.
    /// </summary>
    public class AppConfig
    {
        /// <summary>
        /// Lista de canais configurados.
        /// </summary>
        public List<ChannelConfig> Canais { get; set; } = new();

        /// <summary>
        /// Quando verdadeiro, o vigia reabre o OpenVSPE sozinho se ele for fechado. Padrão: ligado.
        /// </summary>
        public bool ReabrirSozinho { get; set; } = true;

        /// <summary>
        /// Senha do técnico, usada na tela de Configurações. Nulo quando não há senha definida.
        /// </summary>
        public string? SenhaTecnico { get; set; }

        /// <summary>
        /// Quando verdadeiro, mostra um alerta em tela cheia se o IP deste computador mudar. Padrão: ligado.
        /// </summary>
        public bool AlertarMudancaIp { get; set; } = true;

        /// <summary>
        /// Último IP aceito para este computador. Gravado sozinho na primeira vez que a tela abre
        /// e trocado só quando o técnico aceita um IP novo.
        /// </summary>
        public string? IpConhecido { get; set; }

        /// <summary>
        /// Quando verdadeiro, mostra um aviso se a impressora ficar offline, sem papel, com erro ou com a fila travada. Padrão: ligado.
        /// </summary>
        public bool AlertarImpressora { get; set; } = true;

        /// <summary>
        /// Quando verdadeiro, o motor destrava a fila sozinho: reimprime até 2 vezes e, se não resolver,
        /// reinicia o Spooler e reenvia o impresso. Padrão: ligado.
        /// </summary>
        public bool DestravarFilaSozinho { get; set; } = true;

        /// <summary>
        /// Idioma da interface: "ru" (padrão), "en" ou "pt".
        /// </summary>
        public string Language { get; set; } = "ru";
    }
}
