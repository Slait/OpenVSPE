using OpenVSPE.Core.Impressora;

namespace OpenVSPE.UI.Localization
{
    /// <summary>
    /// Mapeia os problemas de impressora (enum do Core) para as chaves de tradução da interface.
    /// Os textos em AvisoImpressora (Core) ficam em português para os logs do serviço;
    /// a tela usa sempre estas chaves localizadas.
    /// </summary>
    public static class ImpressoraTextos
    {
        public static string Titulo(ProblemaImpressora problema) => Loc.T(ChaveTitulo(problema));
        public static string Detalhe(ProblemaImpressora problema) => Loc.T(ChaveDetalhe(problema));
        public static string Curto(ProblemaImpressora problema) => Loc.T(ChaveCurto(problema));

        private static string ChaveTitulo(ProblemaImpressora problema) => problema switch
        {
            ProblemaImpressora.Offline => "PrTit.Offline",
            ProblemaImpressora.SemPapel => "PrTit.SemPapel",
            ProblemaImpressora.Erro => "PrTit.Erro",
            ProblemaImpressora.FilaTravada => "PrTit.FilaTravada",
            ProblemaImpressora.SpoolerParado => "PrTit.SpoolerParado",
            ProblemaImpressora.Destravando => "PrTit.Destravando",
            ProblemaImpressora.ReconectarUsb => "PrTit.ReconectarUsb",
            _ => string.Empty
        };

        private static string ChaveDetalhe(ProblemaImpressora problema) => problema switch
        {
            ProblemaImpressora.Offline => "PrDet.Offline",
            ProblemaImpressora.SemPapel => "PrDet.SemPapel",
            ProblemaImpressora.Erro => "PrDet.Erro",
            ProblemaImpressora.FilaTravada => "PrDet.FilaTravada",
            ProblemaImpressora.SpoolerParado => "PrDet.SpoolerParado",
            ProblemaImpressora.Destravando => "PrDet.Destravando",
            ProblemaImpressora.ReconectarUsb => "PrDet.ReconectarUsb",
            _ => string.Empty
        };

        private static string ChaveCurto(ProblemaImpressora problema) => problema switch
        {
            ProblemaImpressora.Offline => "PrStatus.Offline",
            ProblemaImpressora.SemPapel => "PrStatus.NoPaper",
            ProblemaImpressora.Erro => "PrStatus.PrinterError",
            ProblemaImpressora.FilaTravada => "PrStatus.QueueJammed",
            ProblemaImpressora.SpoolerParado => "PrStatus.SpoolerStopped",
            ProblemaImpressora.Destravando => "PrStatus.Unjamming",
            ProblemaImpressora.ReconectarUsb => "PrStatus.ReconnectUsb",
            _ => "Status.Ready"
        };
    }
}