namespace OpenVSPE.Core.Impressora
{
    /// <summary>
    /// Traduz os bits de status do Windows para um problema simples.
    /// Obs.: "sem papel" e "tampa aberta" só aparecem se o driver da impressora avisar o Windows.
    /// Drivers genéricos (ex.: Generic / Text Only) não avisam; nesse caso o problema aparece como fila travada.
    /// </summary>
    public static class AvaliadorImpressora
    {
        // PRINTER_STATUS_* (winspool.h)
        public const uint PrinterPaused = 0x00000001;
        public const uint PrinterError = 0x00000002;
        public const uint PrinterPaperJam = 0x00000008;
        public const uint PrinterPaperOut = 0x00000010;
        public const uint PrinterPaperProblem = 0x00000040;
        public const uint PrinterOffline = 0x00000080;
        public const uint PrinterNotAvailable = 0x00001000;
        public const uint PrinterUserIntervention = 0x00100000;
        public const uint PrinterDoorOpen = 0x00400000;

        // PRINTER_ATTRIBUTE_WORK_OFFLINE: "Usar impressora offline" marcado
        public const uint AtributoWorkOffline = 0x00000400;

        // JOB_STATUS_* (winspool.h)
        public const uint JobPaused = 0x00000001;
        public const uint JobError = 0x00000002;
        public const uint JobDeleting = 0x00000004;
        public const uint JobOffline = 0x00000020;
        public const uint JobPaperOut = 0x00000040;
        public const uint JobPrinted = 0x00000080;
        public const uint JobDeleted = 0x00000100;
        public const uint JobBlockedDevq = 0x00000200;
        public const uint JobUserIntervention = 0x00000400;
        public const uint JobComplete = 0x00001000;
        public const uint JobRetained = 0x00002000;

        /// <summary>Tempo padrão que um trabalho pode ficar na fila antes de ser considerado travado.</summary>
        public static readonly TimeSpan TempoFilaTravadaPadrao = TimeSpan.FromSeconds(60);

        /// <summary>Verdadeiro se há trabalho na fila esperando para imprimir (não conta os já impressos ou sendo apagados).</summary>
        public static bool TemTrabalhoPendente(FotoImpressora foto) =>
            foto.Trabalhos.Any(t => !Ignorar(t));

        private static bool Ignorar(TrabalhoNaFila t) =>
            (t.Status & (JobDeleting | JobDeleted | JobPaused | JobPrinted | JobComplete | JobRetained)) != 0;

        public static ProblemaImpressora Avaliar(FotoImpressora foto, DateTime agoraUtc, TimeSpan? tempoFilaTravada = null)
        {
            if (!foto.SpoolerRespondendo)
                return ProblemaImpressora.SpoolerParado;

            var status = foto.Status;
            uint statusTrabalhos = 0;
            foreach (var t in foto.Trabalhos)
                statusTrabalhos |= t.Status;

            if ((status & (PrinterOffline | PrinterNotAvailable)) != 0
                || (foto.Atributos & AtributoWorkOffline) != 0
                || (statusTrabalhos & JobOffline) != 0)
                return ProblemaImpressora.Offline;

            if ((status & (PrinterPaperOut | PrinterPaperProblem)) != 0
                || (statusTrabalhos & JobPaperOut) != 0)
                return ProblemaImpressora.SemPapel;

            if ((status & (PrinterError | PrinterPaperJam | PrinterDoorOpen | PrinterUserIntervention | PrinterPaused)) != 0
                || (statusTrabalhos & JobUserIntervention) != 0)
                return ProblemaImpressora.Erro;

            var limite = tempoFilaTravada ?? TempoFilaTravadaPadrao;
            foreach (var t in foto.Trabalhos)
            {
                // Trabalho já impresso (guardado na fila), sendo apagado ou pausado de propósito não conta como travado.
                if (Ignorar(t))
                    continue;

                if (agoraUtc - t.EnviadoUtc >= limite)
                    return ProblemaImpressora.FilaTravada;
            }

            return ProblemaImpressora.Nenhum;
        }
    }
}
