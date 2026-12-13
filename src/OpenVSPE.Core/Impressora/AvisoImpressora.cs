namespace OpenVSPE.Core.Impressora
{
    /// <summary>
    /// Escolhe qual aviso de impressora mostrar na tela e lembra dos avisos que alguém já fechou.
    /// Um aviso fechado só volta se o problema daquele canal mudar ou sumir e aparecer de novo.
    /// </summary>
    public sealed class AvisoImpressora
    {
        private readonly Dictionary<string, ProblemaImpressora> _dispensados = new();

        /// <summary>
        /// Recebe o problema atual de cada canal de impressora e devolve o canal e o problema a mostrar,
        /// ou nulo se não há nada para mostrar.
        /// </summary>
        public (string Canal, ProblemaImpressora Problema)? Escolher(IReadOnlyDictionary<string, ProblemaImpressora> problemas)
        {
            foreach (var canal in _dispensados.Keys.ToList())
            {
                if (!problemas.TryGetValue(canal, out var atual) || atual != _dispensados[canal])
                    _dispensados.Remove(canal);
            }

            foreach (var (canal, problema) in problemas.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                if (problema != ProblemaImpressora.Nenhum && !_dispensados.ContainsKey(canal))
                    return (canal, problema);
            }

            return null;
        }

        /// <summary>Alguém fechou o aviso: não mostra de novo enquanto o problema continuar o mesmo.</summary>
        public void Dispensar(string canal, ProblemaImpressora problema)
        {
            if (problema != ProblemaImpressora.Nenhum)
                _dispensados[canal] = problema;
        }

        public static string Titulo(ProblemaImpressora problema) => problema switch
        {
            ProblemaImpressora.Offline => "A impressora está desligada ou desconectada.",
            ProblemaImpressora.SemPapel => "A impressora está sem papel.",
            ProblemaImpressora.Erro => "A impressora está com erro.",
            ProblemaImpressora.FilaTravada => "A impressão travou. Chame o suporte.",
            ProblemaImpressora.SpoolerParado => "A impressão do Windows parou. Chame o suporte.",
            ProblemaImpressora.Destravando => "Aguarde, estou tentando destravar a impressão.",
            ProblemaImpressora.ReconectarUsb => "A impressão travou.",
            _ => string.Empty
        };

        public static string Detalhe(ProblemaImpressora problema) => problema switch
        {
            ProblemaImpressora.Offline => "Confira se ela está ligada. Tire o cabo USB da impressora, espere 5 segundos e coloque de novo. Se continuar, chame o suporte.",
            ProblemaImpressora.SemPapel => "Troque a bobina. Se não voltar, tire o cabo USB da impressora, espere 5 segundos e coloque de novo. Se continuar, chame o suporte.",
            ProblemaImpressora.Erro => "Confira a tampa e o papel. Tire o cabo USB da impressora, espere 5 segundos e coloque de novo. Se continuar, chame o suporte.",
            ProblemaImpressora.FilaTravada => "Já tentei de tudo. Tire o cabo USB da impressora, espere 5 segundos e coloque de novo. Se não imprimir, chame o suporte.",
            ProblemaImpressora.SpoolerParado => "Tire o cabo USB da impressora, espere 5 segundos e coloque de novo. Se não imprimir, chame o suporte.",
            ProblemaImpressora.Destravando => "Não precisa fazer nada. Os impressos não serão perdidos.",
            ProblemaImpressora.ReconectarUsb => "Tire o cabo USB da impressora, espere 5 segundos e coloque de novo.",
            _ => string.Empty
        };

        /// <summary>Texto curto para a coluna de status da lista de canais.</summary>
        public static string Curto(ProblemaImpressora problema) => problema switch
        {
            ProblemaImpressora.Offline => "Offline",
            ProblemaImpressora.SemPapel => "Sem papel",
            ProblemaImpressora.Erro => "Erro impressora",
            ProblemaImpressora.FilaTravada => "Fila travada",
            ProblemaImpressora.SpoolerParado => "Spooler parado",
            ProblemaImpressora.Destravando => "Destravando",
            ProblemaImpressora.ReconectarUsb => "Reconectar USB",
            _ => "Ready"
        };
    }
}
