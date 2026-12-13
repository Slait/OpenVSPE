namespace OpenVSPE.Core.Impressora
{
    /// <summary>
    /// Decide quando avisar e o que fazer sozinho com a impressora.
    /// <list type="bullet">
    /// <item>Um problema só conta depois de ficar seguido por <see cref="TempoConfirmacao"/> (evita aviso falso).</item>
    /// <item>Offline, sem papel e erro: só avisa. Reiniciar o Spooler não resolve e apagaria os impressos.</item>
    /// <item>Fila travada, nesta ordem:
    /// <list type="number">
    /// <item>Aviso "Aguarde": manda reimprimir (até <see cref="MaxReimpressoes"/> vezes, sem apagar nada) e depois
    /// reinicia o Spooler com força (limpa a fila) e o canal reenvia o impresso guardado.</item>
    /// <item>Se continuar travada: pede para tirar e colocar o cabo USB. Quando a impressora some e volta
    /// (ou depois de <see cref="TempoEsperaUsb"/>), manda reimprimir e, se precisar, reinicia o Spooler mais uma vez.</item>
    /// <item>Só então mostra o aviso do suporte.</item>
    /// </list></item>
    /// <item>Spooler parado: reinicia o Spooler; se não voltar, pede para reconectar a USB e reinicia mais uma vez.</item>
    /// <item>No máximo <see cref="MaxReiniciosPorHora"/> reinícios do Spooler por hora.</item>
    /// </list>
    /// </summary>
    public sealed class VigiaImpressora
    {
        private enum Fase { Ocioso, Automatico, Usb, Desistiu }

        private readonly Queue<DateTime> _reinicios = new();
        private ProblemaImpressora _problema = ProblemaImpressora.Nenhum;
        private DateTime _desde;
        private Fase _fase = Fase.Ocioso;
        private DateTime? _ultimaAcao;
        private int _reimpressoes;
        private int _reiniciosNesteTravamento;

        // Fase USB
        private DateTime _inicioUsb;
        private DateTime? _desconectouEm;
        private DateTime? _reconectouEm;
        private int _passoUsb;

        public TimeSpan TempoConfirmacao { get; init; } = TimeSpan.FromSeconds(15);
        public TimeSpan IntervaloEntreAcoes { get; init; } = TimeSpan.FromSeconds(30);
        public TimeSpan TempoFilaTravada { get; init; } = AvaliadorImpressora.TempoFilaTravadaPadrao;
        public int MaxReimpressoes { get; init; } = 2;
        public int MaxReiniciosPorHora { get; init; } = 3;

        /// <summary>Reinícios do Spooler antes de pedir para reconectar a USB.</summary>
        public int ReiniciosAntesDaUsb { get; init; } = 1;

        /// <summary>Quanto tempo espera alguém tirar e colocar o cabo USB antes de seguir sozinho.</summary>
        public TimeSpan TempoEsperaUsb { get; init; } = TimeSpan.FromMinutes(2);

        /// <summary>Depois que a impressora volta, espera isso antes de mandar imprimir de novo.</summary>
        public TimeSpan EsperaAposReconectar { get; init; } = TimeSpan.FromSeconds(10);

        /// <summary>Se a fila ficar sem problema por esse tempo, considera resolvido mesmo com impresso novo na fila.</summary>
        public TimeSpan TempoParaEsquecer { get; init; } = TimeSpan.FromMinutes(3);

        /// <summary>Reimpressões já pedidas para o travamento atual (antes da USB).</summary>
        public int ReimpressoesFeitas => _reimpressoes;

        /// <summary>Reinícios do Spooler feitos na última hora (contados na última verificação).</summary>
        public int ReiniciosNaUltimaHora => _reinicios.Count;

        /// <summary>Verdadeiro quando tudo foi tentado e o problema continua.</summary>
        public bool Desistiu => _fase == Fase.Desistiu;

        /// <summary>Verdadeiro enquanto espera alguém reconectar o cabo USB (ou logo depois).</summary>
        public bool NaFaseUsb => _fase == Fase.Usb;

        public DecisaoImpressora Verificar(FotoImpressora foto, DateTime agoraUtc, bool recuperarSozinho)
        {
            var problema = AvaliadorImpressora.Avaliar(foto, agoraUtc, TempoFilaTravada);

            while (_reinicios.Count > 0 && agoraUtc - _reinicios.Peek() >= TimeSpan.FromHours(1))
                _reinicios.Dequeue();

            if (problema != _problema)
            {
                _problema = problema;
                _desde = agoraUtc;
            }

            if (!recuperarSozinho && _fase != Fase.Ocioso)
                Esquecer();

            if (problema == ProblemaImpressora.Nenhum)
            {
                // Resolvido: fila vazia (imprimiu) ou ficou bem por bastante tempo. Depois de desistir, qualquer melhora recomeça do zero.
                if (_fase is Fase.Ocioso or Fase.Desistiu || !AvaliadorImpressora.TemTrabalhoPendente(foto) || agoraUtc - _desde >= TempoParaEsquecer)
                {
                    Esquecer();
                    return new(ProblemaImpressora.Nenhum, AcaoRecuperacao.Nenhuma, problema);
                }

                // Ainda no meio da recuperação (ex.: impresso reenviado esperando na fila): mantém o aviso da fase.
                return new(AvisoDaFase(), AcaoRecuperacao.Nenhuma, problema);
            }

            var temConserto = problema is ProblemaImpressora.FilaTravada or ProblemaImpressora.SpoolerParado;

            if (_fase == Fase.Ocioso)
            {
                if (agoraUtc - _desde < TempoConfirmacao)
                    return new(ProblemaImpressora.Nenhum, AcaoRecuperacao.Nenhuma, problema);

                if (!temConserto || !recuperarSozinho)
                    return new(problema, AcaoRecuperacao.Nenhuma, problema);

                _fase = Fase.Automatico;
            }

            return _fase switch
            {
                Fase.Automatico => PassoAutomatico(problema, temConserto, agoraUtc),
                Fase.Usb => PassoUsb(problema, agoraUtc),
                _ => new(problema, AcaoRecuperacao.Nenhuma, problema)
            };
        }

        private DecisaoImpressora PassoAutomatico(ProblemaImpressora problema, bool temConserto, DateTime agora)
        {
            // Durante a recuperação apareceu outro problema (sem papel, offline...): mostra ele.
            if (!temConserto)
                return new(agora - _desde < TempoConfirmacao ? ProblemaImpressora.Destravando : problema, AcaoRecuperacao.Nenhuma, problema);

            // Dá tempo para a última tentativa fazer efeito.
            if (EsperandoAcao(agora))
                return new(ProblemaImpressora.Destravando, AcaoRecuperacao.Nenhuma, problema);

            if (problema == ProblemaImpressora.FilaTravada && _reimpressoes < MaxReimpressoes)
            {
                _reimpressoes++;
                _ultimaAcao = agora;
                return new(ProblemaImpressora.Destravando, AcaoRecuperacao.Reimprimir, problema);
            }

            var podeReiniciar = _reiniciosNesteTravamento < ReiniciosAntesDaUsb;
            if (podeReiniciar && _reinicios.Count < MaxReiniciosPorHora)
            {
                _reiniciosNesteTravamento++;
                _reinicios.Enqueue(agora);
                _ultimaAcao = agora;
                return new(ProblemaImpressora.Destravando, AcaoRecuperacao.ReiniciarSpooler, problema);
            }

            // Automático não resolveu: pede para tirar e colocar o cabo USB (fila travada ou Spooler parado).
            _fase = Fase.Usb;
            _inicioUsb = agora;
            _desconectouEm = null;
            _reconectouEm = null;
            _passoUsb = 0;
            _ultimaAcao = null;
            return new(ProblemaImpressora.ReconectarUsb, AcaoRecuperacao.Nenhuma, problema);
        }

        private DecisaoImpressora PassoUsb(ProblemaImpressora problema, DateTime agora)
        {
            if (problema == ProblemaImpressora.Offline)
            {
                // Cabo tirado (ou impressora desligada). Espera voltar.
                _desconectouEm ??= agora;
                _reconectouEm = null;
                if (agora - _desconectouEm.Value < TempoEsperaUsb)
                    return new(ProblemaImpressora.ReconectarUsb, AcaoRecuperacao.Nenhuma, problema);

                // Ficou desconectada tempo demais: mostra o aviso normal de impressora desconectada.
                _fase = Fase.Desistiu;
                return new(problema, AcaoRecuperacao.Nenhuma, problema);
            }

            if (problema is ProblemaImpressora.SemPapel or ProblemaImpressora.Erro)
                return new(problema, AcaoRecuperacao.Nenhuma, problema);

            if (_passoUsb == 0)
            {
                // Spooler parado: nada para reimprimir, vai direto para o reinício.
                if (problema == ProblemaImpressora.SpoolerParado && (_desconectouEm is not null || agora - _inicioUsb >= TempoEsperaUsb))
                    _passoUsb = 1;
            }

            if (_passoUsb == 0)
            {
                if (_desconectouEm is not null)
                {
                    // A impressora sumiu e voltou: espera ela se acomodar.
                    _reconectouEm ??= agora;
                    if (agora - _reconectouEm.Value < EsperaAposReconectar)
                        return new(ProblemaImpressora.Destravando, AcaoRecuperacao.Nenhuma, problema);
                }
                else if (agora - _inicioUsb < TempoEsperaUsb)
                {
                    return new(ProblemaImpressora.ReconectarUsb, AcaoRecuperacao.Nenhuma, problema);
                }

                _passoUsb = 1;
                _ultimaAcao = agora;
                return new(ProblemaImpressora.Destravando, AcaoRecuperacao.Reimprimir, problema);
            }

            if (EsperandoAcao(agora))
                return new(ProblemaImpressora.Destravando, AcaoRecuperacao.Nenhuma, problema);

            if (_passoUsb == 1 && _reinicios.Count < MaxReiniciosPorHora)
            {
                _passoUsb = 2;
                _reinicios.Enqueue(agora);
                _ultimaAcao = agora;
                return new(ProblemaImpressora.Destravando, AcaoRecuperacao.ReiniciarSpooler, problema);
            }

            _fase = Fase.Desistiu;
            return new(problema, AcaoRecuperacao.Nenhuma, problema);
        }

        private bool EsperandoAcao(DateTime agora) =>
            _ultimaAcao is not null && agora - _ultimaAcao.Value < IntervaloEntreAcoes;

        private ProblemaImpressora AvisoDaFase() => _fase switch
        {
            Fase.Usb when _passoUsb == 0 && _desconectouEm is null => ProblemaImpressora.ReconectarUsb,
            _ => ProblemaImpressora.Destravando
        };

        private void Esquecer()
        {
            _fase = Fase.Ocioso;
            _reimpressoes = 0;
            _reiniciosNesteTravamento = 0;
            _ultimaAcao = null;
            _desconectouEm = null;
            _reconectouEm = null;
            _passoUsb = 0;
        }
    }
}
