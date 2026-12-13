using OpenVSPE.Core.Impressora;
using A = OpenVSPE.Core.Impressora.AvaliadorImpressora;

namespace OpenVSPE.Tests;

public class AvaliadorImpressoraTests
{
    private static readonly DateTime Agora = new(2026, 12, 8, 12, 0, 0, DateTimeKind.Utc);

    private static FotoImpressora Foto(uint status = 0, uint atributos = 0, params TrabalhoNaFila[] trabalhos) =>
        new() { Status = status, Atributos = atributos, Trabalhos = trabalhos };

    [Fact]
    public void SemNada_Normal() =>
        Assert.Equal(ProblemaImpressora.Nenhum, A.Avaliar(Foto(), Agora));

    [Fact]
    public void SpoolerSemResponder() =>
        Assert.Equal(ProblemaImpressora.SpoolerParado, A.Avaliar(new FotoImpressora { SpoolerRespondendo = false }, Agora));

    [Theory]
    [InlineData(A.PrinterOffline, 0u)]
    [InlineData(A.PrinterNotAvailable, 0u)]
    [InlineData(0u, A.AtributoWorkOffline)]
    public void Offline(uint status, uint atributos) =>
        Assert.Equal(ProblemaImpressora.Offline, A.Avaliar(Foto(status, atributos), Agora));

    [Fact]
    public void TrabalhoOffline_ContaComoOffline() =>
        Assert.Equal(ProblemaImpressora.Offline, A.Avaliar(Foto(0, 0, new TrabalhoNaFila(1, A.JobOffline, Agora)), Agora));

    [Fact]
    public void SemPapel() =>
        Assert.Equal(ProblemaImpressora.SemPapel, A.Avaliar(Foto(A.PrinterPaperOut), Agora));

    [Fact]
    public void OfflineGanhaDeSemPapel() =>
        Assert.Equal(ProblemaImpressora.Offline, A.Avaliar(Foto(A.PrinterPaperOut | A.PrinterOffline), Agora));

    [Theory]
    [InlineData(A.PrinterError)]
    [InlineData(A.PrinterDoorOpen)]
    [InlineData(A.PrinterPaperJam)]
    [InlineData(A.PrinterPaused)]
    public void Erro(uint status) =>
        Assert.Equal(ProblemaImpressora.Erro, A.Avaliar(Foto(status), Agora));

    [Fact]
    public void TrabalhoRecente_NaoEhTravado() =>
        Assert.Equal(ProblemaImpressora.Nenhum, A.Avaliar(Foto(0, 0, new TrabalhoNaFila(1, 0, Agora.AddSeconds(-30))), Agora));

    [Fact]
    public void TrabalhoAntigo_FilaTravada() =>
        Assert.Equal(ProblemaImpressora.FilaTravada, A.Avaliar(Foto(0, 0, new TrabalhoNaFila(1, A.JobError, Agora.AddSeconds(-61))), Agora));

    [Theory]
    [InlineData(A.JobDeleting)]
    [InlineData(A.JobPrinted)]
    [InlineData(A.JobRetained)]
    public void TrabalhoApagadoOuJaImpresso_NaoContaComoTravado(uint status) =>
        Assert.Equal(ProblemaImpressora.Nenhum, A.Avaliar(Foto(0, 0, new TrabalhoNaFila(1, status, Agora.AddMinutes(-5))), Agora));
}

public class VigiaImpressoraTests
{
    private static readonly DateTime T0 = new(2026, 12, 8, 12, 0, 0, DateTimeKind.Utc);

    private static FotoImpressora Travada() =>
        new() { Trabalhos = new[] { new TrabalhoNaFila(7, 0, T0.AddMinutes(-2)) } };

    private static readonly FotoImpressora Normal = new();
    private static readonly FotoImpressora SemPapel = new() { Status = A.PrinterPaperOut };

    [Fact]
    public void ProblemaRapido_NaoAvisa()
    {
        var vigia = new VigiaImpressora();
        var d = vigia.Verificar(SemPapel, T0, true);
        Assert.Equal(ProblemaImpressora.Nenhum, d.Aviso);
        Assert.Equal(ProblemaImpressora.SemPapel, d.Detectado);

        d = vigia.Verificar(Normal, T0.AddSeconds(5), true);
        Assert.Equal(ProblemaImpressora.Nenhum, d.Aviso);
    }

    [Fact]
    public void SemPapel_AvisaSemMexerNoSpooler()
    {
        var vigia = new VigiaImpressora();
        vigia.Verificar(SemPapel, T0, true);
        var d = vigia.Verificar(SemPapel, T0.AddSeconds(15), true);
        Assert.Equal(ProblemaImpressora.SemPapel, d.Aviso);
        Assert.Equal(AcaoRecuperacao.Nenhuma, d.Acao);
    }

    private static readonly FotoImpressora Desconectada =
        new() { Status = A.PrinterOffline, Trabalhos = new[] { new TrabalhoNaFila(7, 0, T0.AddMinutes(-2)) } };

    /// <summary>Leva a fila travada até o pedido de reconectar a USB. Devolve o instante desse pedido.</summary>
    private static DateTime AteOPedidoDeUsb(VigiaImpressora vigia)
    {
        var t = T0;
        Assert.Equal(AcaoRecuperacao.Nenhuma, vigia.Verificar(Travada(), t, true).Acao);

        t = t.AddSeconds(15);
        var d = vigia.Verificar(Travada(), t, true);
        Assert.Equal(AcaoRecuperacao.Reimprimir, d.Acao);
        Assert.Equal(ProblemaImpressora.Destravando, d.Aviso);

        // Espera o intervalo antes de tentar de novo
        d = vigia.Verificar(Travada(), t.AddSeconds(10), true);
        Assert.Equal(AcaoRecuperacao.Nenhuma, d.Acao);
        Assert.Equal(ProblemaImpressora.Destravando, d.Aviso);

        t = t.AddSeconds(30);
        Assert.Equal(AcaoRecuperacao.Reimprimir, vigia.Verificar(Travada(), t, true).Acao);

        t = t.AddSeconds(30);
        d = vigia.Verificar(Travada(), t, true);
        Assert.Equal(AcaoRecuperacao.ReiniciarSpooler, d.Acao);
        Assert.Equal(ProblemaImpressora.Destravando, d.Aviso);

        t = t.AddSeconds(30);
        d = vigia.Verificar(Travada(), t, true);
        Assert.Equal(AcaoRecuperacao.Nenhuma, d.Acao);
        Assert.Equal(ProblemaImpressora.ReconectarUsb, d.Aviso);
        Assert.True(vigia.NaFaseUsb);
        return t;
    }

    [Fact]
    public void FilaTravada_Automatico_DepoisUsb_DepoisSuporte()
    {
        var vigia = new VigiaImpressora();
        var t = AteOPedidoDeUsb(vigia);

        // Ninguém mexeu no cabo: continua pedindo até dar o tempo.
        Assert.Equal(ProblemaImpressora.ReconectarUsb, vigia.Verificar(Travada(), t.AddSeconds(60), true).Aviso);

        t = t.AddMinutes(2);
        var d = vigia.Verificar(Travada(), t, true);
        Assert.Equal(AcaoRecuperacao.Reimprimir, d.Acao);
        Assert.Equal(ProblemaImpressora.Destravando, d.Aviso);

        t = t.AddSeconds(30);
        Assert.Equal(AcaoRecuperacao.ReiniciarSpooler, vigia.Verificar(Travada(), t, true).Acao);

        t = t.AddSeconds(30);
        d = vigia.Verificar(Travada(), t, true);
        Assert.Equal(AcaoRecuperacao.Nenhuma, d.Acao);
        Assert.Equal(ProblemaImpressora.FilaTravada, d.Aviso);
        Assert.True(vigia.Desistiu);
    }

    [Fact]
    public void Usb_DetectaReconexao_EsperaEReimprime()
    {
        var vigia = new VigiaImpressora();
        var t = AteOPedidoDeUsb(vigia);

        // Cabo tirado: a impressora aparece offline, mas o aviso continua sendo o da USB.
        var d = vigia.Verificar(Desconectada, t.AddSeconds(5), true);
        Assert.Equal(ProblemaImpressora.ReconectarUsb, d.Aviso);
        Assert.Equal(ProblemaImpressora.Offline, d.Detectado);

        // Cabo de volta: espera 10 s e manda reimprimir.
        d = vigia.Verificar(Travada(), t.AddSeconds(15), true);
        Assert.Equal(AcaoRecuperacao.Nenhuma, d.Acao);
        Assert.Equal(ProblemaImpressora.Destravando, d.Aviso);
        Assert.Equal(AcaoRecuperacao.Reimprimir, vigia.Verificar(Travada(), t.AddSeconds(25), true).Acao);

        // Imprimiu: fila vazia, tudo volta ao normal.
        d = vigia.Verificar(Normal, t.AddSeconds(30), true);
        Assert.Equal(ProblemaImpressora.Nenhum, d.Aviso);
        Assert.False(vigia.NaFaseUsb);
        Assert.False(vigia.Desistiu);
    }

    [Fact]
    public void Usb_DesconectadaTempoDemais_MostraOffline()
    {
        var vigia = new VigiaImpressora();
        var t = AteOPedidoDeUsb(vigia);

        vigia.Verificar(Desconectada, t.AddSeconds(5), true);
        var d = vigia.Verificar(Desconectada, t.AddSeconds(5).AddMinutes(2), true);
        Assert.Equal(ProblemaImpressora.Offline, d.Aviso);
        Assert.True(vigia.Desistiu);
    }

    [Fact]
    public void SpoolerParado_ReiniciaPedeUsbEReiniciaDeNovo()
    {
        var vigia = new VigiaImpressora();
        var parado = new FotoImpressora { SpoolerRespondendo = false };
        vigia.Verificar(parado, T0, true);
        Assert.Equal(AcaoRecuperacao.ReiniciarSpooler, vigia.Verificar(parado, T0.AddSeconds(15), true).Acao);
        Assert.Equal(ProblemaImpressora.ReconectarUsb, vigia.Verificar(parado, T0.AddSeconds(45), true).Aviso);

        var d = vigia.Verificar(parado, T0.AddSeconds(165), true);
        Assert.Equal(AcaoRecuperacao.ReiniciarSpooler, d.Acao);
        Assert.Equal(ProblemaImpressora.Destravando, d.Aviso);

        d = vigia.Verificar(parado, T0.AddSeconds(195), true);
        Assert.Equal(ProblemaImpressora.SpoolerParado, d.Aviso);
        Assert.True(vigia.Desistiu);
    }

    [Fact]
    public void DepoisDoReinicio_ImpressoReenviadoNaFila_ContinuaAguarde()
    {
        var vigia = new VigiaImpressora { MaxReimpressoes = 0 };
        vigia.Verificar(Travada(), T0, true);
        Assert.Equal(AcaoRecuperacao.ReiniciarSpooler, vigia.Verificar(Travada(), T0.AddSeconds(15), true).Acao);

        // Fila limpa e impresso reenviado (novo, ainda não conta como travado): não fecha o aviso nem recomeça.
        var reenviado = new FotoImpressora { Trabalhos = new[] { new TrabalhoNaFila(8, 0, T0.AddSeconds(20)) } };
        var d = vigia.Verificar(reenviado, T0.AddSeconds(25), true);
        Assert.Equal(ProblemaImpressora.Nenhum, d.Detectado);
        Assert.Equal(ProblemaImpressora.Destravando, d.Aviso);

        // O reenviado também travou: já passou pelo reinício, vai para o pedido da USB.
        var travouDeNovo = new FotoImpressora { Trabalhos = new[] { new TrabalhoNaFila(8, 0, T0.AddSeconds(20)) } };
        d = vigia.Verificar(travouDeNovo, T0.AddSeconds(85), true);
        Assert.Equal(ProblemaImpressora.ReconectarUsb, d.Aviso);
    }

    [Fact]
    public void FilaVoltaAoNormal_ZeraReimpressoes()
    {
        var vigia = new VigiaImpressora();
        vigia.Verificar(Travada(), T0, true);
        Assert.Equal(AcaoRecuperacao.Reimprimir, vigia.Verificar(Travada(), T0.AddSeconds(15), true).Acao);

        vigia.Verificar(Normal, T0.AddSeconds(20), true);
        Assert.Equal(0, vigia.ReimpressoesFeitas);

        vigia.Verificar(Travada(), T0.AddSeconds(25), true);
        Assert.Equal(AcaoRecuperacao.Reimprimir, vigia.Verificar(Travada(), T0.AddSeconds(40), true).Acao);
    }

    [Fact]
    public void LimiteDeReiniciosLiberaDepoisDeUmaHora()
    {
        var vigia = new VigiaImpressora { MaxReimpressoes = 0, MaxReiniciosPorHora = 1 };
        var parado = new FotoImpressora { SpoolerRespondendo = false };
        vigia.Verificar(parado, T0, true);
        Assert.Equal(AcaoRecuperacao.ReiniciarSpooler, vigia.Verificar(parado, T0.AddSeconds(15), true).Acao);
        // Não voltou: pede a USB; depois dos 2 minutos já não pode reiniciar (limite da hora) e mostra o suporte.
        Assert.Equal(ProblemaImpressora.ReconectarUsb, vigia.Verificar(parado, T0.AddSeconds(60), true).Aviso);
        Assert.Equal(ProblemaImpressora.SpoolerParado, vigia.Verificar(parado, T0.AddSeconds(180), true).Aviso);
        Assert.True(vigia.Desistiu);

        // Volta ao normal e trava de novo mais de 1 hora depois: pode reiniciar outra vez.
        vigia.Verificar(Normal, T0.AddMinutes(61), true);
        vigia.Verificar(parado, T0.AddMinutes(62), true);
        Assert.Equal(AcaoRecuperacao.ReiniciarSpooler, vigia.Verificar(parado, T0.AddMinutes(62).AddSeconds(15), true).Acao);
    }

    [Fact]
    public void DestravarDesligado_SoAvisa()
    {
        var vigia = new VigiaImpressora();
        vigia.Verificar(Travada(), T0, false);
        var d = vigia.Verificar(Travada(), T0.AddSeconds(15), false);
        Assert.Equal(AcaoRecuperacao.Nenhuma, d.Acao);
        Assert.Equal(ProblemaImpressora.FilaTravada, d.Aviso);
    }
}

public class ImpressosGuardadosTests
{
    private static readonly DateTime T0 = new(2026, 12, 8, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void ReenviaUmaVezSo_EmOrdem()
    {
        var g = new ImpressosGuardados();
        g.Guardar(2, new byte[] { 2 }, T0.AddSeconds(1));
        g.Guardar(1, new byte[] { 1 }, T0);
        g.Guardar(3, new byte[] { 3 }, T0, jaReenviado: true);

        var r = g.RetirarParaReenviar(new[] { 1, 2, 3, 99 }, T0.AddSeconds(5));
        Assert.Equal(new[] { (byte)1, (byte)2 }, r.Select(d => d[0]));
        Assert.Equal(0, g.Quantidade);
    }

    [Fact]
    public void DescartaAntigos()
    {
        var g = new ImpressosGuardados { TempoGuardado = TimeSpan.FromMinutes(10) };
        g.Guardar(1, new byte[] { 1 }, T0);
        Assert.Empty(g.RetirarParaReenviar(new[] { 1 }, T0.AddMinutes(11)));
    }

    [Fact]
    public void RespeitaMaximo()
    {
        var g = new ImpressosGuardados { MaxItens = 2 };
        g.Guardar(1, new byte[] { 1 }, T0);
        g.Guardar(2, new byte[] { 2 }, T0.AddSeconds(1));
        g.Guardar(3, new byte[] { 3 }, T0.AddSeconds(2));
        Assert.Equal(2, g.Quantidade);
        Assert.Empty(g.RetirarParaReenviar(new[] { 1 }, T0.AddSeconds(3)));
    }
}

public class AvisoImpressoraTests
{
    [Fact]
    public void Dispensado_SoVoltaSeProblemaMudar()
    {
        var aviso = new AvisoImpressora();
        var problemas = new Dictionary<string, ProblemaImpressora> { ["a"] = ProblemaImpressora.SemPapel };

        Assert.Equal<(string, ProblemaImpressora)?>(("a", ProblemaImpressora.SemPapel), aviso.Escolher(problemas));
        aviso.Dispensar("a", ProblemaImpressora.SemPapel);
        Assert.Null(aviso.Escolher(problemas));

        problemas["a"] = ProblemaImpressora.Offline;
        Assert.Equal<(string, ProblemaImpressora)?>(("a", ProblemaImpressora.Offline), aviso.Escolher(problemas));
    }

    [Fact]
    public void Dispensado_VoltaSeProblemaSumirEAparecer()
    {
        var aviso = new AvisoImpressora();
        aviso.Dispensar("a", ProblemaImpressora.SemPapel);
        Assert.Null(aviso.Escolher(new Dictionary<string, ProblemaImpressora> { ["a"] = ProblemaImpressora.Nenhum }));
        Assert.NotNull(aviso.Escolher(new Dictionary<string, ProblemaImpressora> { ["a"] = ProblemaImpressora.SemPapel }));
    }

    [Fact]
    public void TodoProblemaTemTexto()
    {
        foreach (var p in Enum.GetValues<ProblemaImpressora>().Where(p => p != ProblemaImpressora.Nenhum))
        {
            Assert.False(string.IsNullOrWhiteSpace(AvisoImpressora.Titulo(p)));
            Assert.False(string.IsNullOrWhiteSpace(AvisoImpressora.Detalhe(p)));
        }
    }
}
