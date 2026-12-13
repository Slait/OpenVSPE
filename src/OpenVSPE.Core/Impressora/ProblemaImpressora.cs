namespace OpenVSPE.Core.Impressora
{
    /// <summary>
    /// Problema da impressora que o OpenVSPE mostra para quem está no totem.
    /// </summary>
    public enum ProblemaImpressora
    {
        Nenhum = 0,

        /// <summary>Impressora desligada, desconectada ou marcada como offline no Windows.</summary>
        Offline = 1,

        /// <summary>Sem papel ou problema no papel.</summary>
        SemPapel = 2,

        /// <summary>Tampa aberta, papel enroscado, fila pausada ou outro erro avisado pelo driver.</summary>
        Erro = 3,

        /// <summary>Tem impresso parado na fila há tempo demais, com a impressora sem erro.</summary>
        FilaTravada = 4,

        /// <summary>O serviço de impressão do Windows (Spooler) parou ou não responde.</summary>
        SpoolerParado = 5,

        /// <summary>Aviso, não problema: o OpenVSPE está tentando destravar sozinho. Pede para aguardar.</summary>
        Destravando = 6,

        /// <summary>Aviso, não problema: destravar sozinho não resolveu. Pede para tirar e colocar o cabo USB.</summary>
        ReconectarUsb = 7
    }

    /// <summary>
    /// O que o OpenVSPE faz sozinho para destravar a impressão.
    /// </summary>
    public enum AcaoRecuperacao
    {
        Nenhuma = 0,

        /// <summary>Manda o Windows imprimir de novo os trabalhos parados na fila (sem apagar nada).</summary>
        Reimprimir = 1,

        /// <summary>Reinicia o Spooler, o que limpa a fila, e depois reenvia os impressos guardados.</summary>
        ReiniciarSpooler = 2
    }

    /// <summary>
    /// Resultado de uma verificação da impressora.
    /// </summary>
    public readonly record struct DecisaoImpressora(ProblemaImpressora Aviso, AcaoRecuperacao Acao, ProblemaImpressora Detectado);
}
