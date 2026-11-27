using CataCarnica.Core.Games;

namespace CataCarnica.Tests;

public class JogosTests
{
    private const double Tol = 1e-6;

    private const string Cab260 = "Application,ProcessID,SwapChainAddress,PresentRuntime,SyncInterval,PresentFlags,AllowsTearing,PresentMode,TimeInMs,MsBetweenSimulationStart,MsBetweenPresents,MsBetweenDisplayChange,MsInPresentAPI,MsRenderPresentLatency,MsUntilDisplayed,CPUStartTimeInMs,MsBetweenAppStart,MsCPUBusy,MsCPUWait,MsGPULatency,MsGPUTime,MsGPUBusy,MsGPUWait,MsAnimationError,AnimationTime,MsFlipDelay,MsAllInputToPhotonLatency,MsClickToPhotonLatency";
    private const string Cab192 = "Application,ProcessID,SwapChainAddress,Runtime,SyncInterval,PresentFlags,Dropped,TimeInSeconds,msInPresentAPI,msBetweenPresents,AllowsTearing,PresentMode,msUntilRenderComplete,msUntilDisplayed,msBetweenDisplayChange";
    private const string Cab230 = "Application,ProcessID,SwapChainAddress,PresentRuntime,SyncInterval,PresentFlags,AllowsTearing,PresentMode,CPUStartTime,FrameTime,CPUBusy,CPUWait,GPULatency,GPUTime,GPUBusy,GPUWait,DisplayLatency,DisplayedTime,AnimationError,AnimationTime,AllInputToPhotonLatency,ClickToPhotonLatency";
    private const string Cab200 = "Application,ProcessID,SwapChainAddress,Runtime,SyncInterval,PresentFlags,AllowsTearing,PresentMode,CPUStartTime,CPUBusy,CPUWait,GPULatency,GPUBusy,GPUWait,DisplayLatency,DisplayedTime,ClickToPhotonLatency";

    private static string Linha260(string swap, string present, string display) =>
        $"jogo.exe,1234,{swap},DXGI,1,0,0,Hardware: Independent Flip,0.0,NA,{present},{display},0.1,1.0,2.0,0.0,{present},5.0,1.0,0.5,6.0,6.5,0.1,NA,0.0,0.0,NA,NA";

    [Fact]
    public void T1_serie_de_10()
    {
        var m = CalculadoraMetricas.Calcular([16, 17, 16, 18, 16, 17, 16, 33, 16, 50])!;
        Assert.Equal(46.511628, m.FpsMedio, Tol);
        Assert.Equal(16.5, m.MedianaMs, Tol);
        Assert.Equal(50, m.P95Ms, Tol);
        Assert.Equal(50, m.P99Ms, Tol);
        Assert.Equal(20.0, m.P1Fps, Tol);
        Assert.Equal(20.0, m.Low1Fps, Tol);
        Assert.Equal(20.0, m.Low01Fps, Tol);
        Assert.Equal(50, m.MaximoMs);
        Assert.Contains(m.Avisos, a => a.Contains("1%", StringComparison.Ordinal));
    }

    [Fact]
    public void T2_degraus_10_e_40()
    {
        var s = Enumerable.Repeat(10.0, 990).Concat(Enumerable.Repeat(40.0, 10)).ToList();
        var m = CalculadoraMetricas.Calcular(s)!;
        Assert.Equal(97.087379, m.FpsMedio, Tol);
        Assert.Equal(29.9, m.P99Ms, Tol);
        Assert.Equal(33.444816, m.P1Fps, Tol);
        Assert.Equal(25.0, m.Low1Fps, Tol);
        Assert.Equal(25.0, m.Low01Fps, Tol);
    }

    [Fact]
    public void T3_empate_no_limiar()
    {
        var s = Enumerable.Repeat(10.0, 995).Concat(Enumerable.Repeat(40.0, 5)).ToList();
        var m = CalculadoraMetricas.Calcular(s)!;
        Assert.Equal(98.522167, m.FpsMedio, Tol);
        Assert.Equal(100.0, m.P1Fps, Tol);
        Assert.Equal(40.0, m.Low1Fps, Tol);
        Assert.Equal(25.0, m.Low01Fps, Tol);
    }

    [Fact]
    public void T4_coeficiente_de_variacao() =>
        Assert.Equal(0.021127, CalculadoraMetricas.CoeficienteVariacao([142, 145, 139])!.Value, 1e-6);

    [Theory]
    [InlineData(99, 1)]
    [InlineData(100, 1)]
    [InlineData(101, 2)]
    [InlineData(1000, 10)]
    [InlineData(1001, 11)]
    public void T7_k_inteiro(int n, int k) => Assert.Equal(k, CalculadoraMetricas.KLow(n, 100));

    [Fact]
    public void Amostra_insuficiente_nao_gera_metricas() => Assert.Null(CalculadoraMetricas.Calcular([16, 16, 16]));

    [Fact]
    public void T5_parser_260_com_NA()
    {
        var csv = string.Join('\n', Cab260, Linha260("0x0000000000000001", "16.6670", "16.6670"), Linha260("0x0000000000000001", "16.6660", "16.6660"), Linha260("0x0000000000000001", "33.3330", "NA"));
        var c = ImportadorPresentMon.Importar(new StringReader(csv), "teste.csv");
        Assert.Equal(EsquemaPresentMon.V2Unificado, c.Esquema);
        var f = Assert.Single(c.Fluxos);
        Assert.Equal(3, f.Apresentacao.ValoresMs.Count);
        Assert.Equal(2, f.Exibicao!.ValoresMs.Count);
        Assert.Equal(1, f.Exibicao.Descartados);
        Assert.Equal("MsBetweenPresents", f.Apresentacao.Nome);
        Assert.Equal(3, f.GpuBusy!.ValoresMs.Count);
    }

    [Fact]
    public void T6_deteccao_de_esquemas()
    {
        Assert.Equal(EsquemaPresentMon.V1, ImportadorPresentMon.DetectarEsquema(Cab192.Split(',')));
        Assert.Equal(EsquemaPresentMon.V2Puro, ImportadorPresentMon.DetectarEsquema(Cab230.Split(',')));
        Assert.Equal(EsquemaPresentMon.V2Unificado, ImportadorPresentMon.DetectarEsquema(Cab260.Split(',')));
        Assert.Equal(EsquemaPresentMon.V200, ImportadorPresentMon.DetectarEsquema(Cab200.Split(',')));
        Assert.Equal(EsquemaPresentMon.NaoSuportado, ImportadorPresentMon.DetectarEsquema(["a", "b"]));
        Assert.Throws<FormatoCapturaException>(() => ImportadorPresentMon.Importar(new StringReader("Application;ProcessID;MsBetweenPresents\n"), "x"));
        Assert.Throws<FormatoCapturaException>(() => ImportadorPresentMon.Importar(new StringReader(""), "x"));
    }

    [Fact]
    public void T6_duas_swap_chains_nao_se_misturam()
    {
        var csv = string.Join('\n', Cab260, Linha260("0x1", "10", "10"), Linha260("0x2", "20", "20"), Linha260("0x1", "10", "10"));
        var c = ImportadorPresentMon.Importar(new StringReader(csv), "x");
        Assert.Equal(2, c.Fluxos.Count);
        Assert.Contains(c.Avisos, a => a.Contains("fluxos", StringComparison.Ordinal));
        Assert.All(c.Fluxos, f => Assert.Single(f.Apresentacao.ValoresMs.Distinct()));
    }

    [Fact]
    public void V1_com_dropped_descarta_exibicao_e_bom()
    {
        var csv = "﻿" + Cab192 + "\n" +
                  "jogo.exe,10,0x1,DXGI,1,0,0,0.1,0.1,16.6,0,Hardware: Legacy Flip,1,2,16.6\n" +
                  "jogo.exe,10,0x1,DXGI,1,0,1,0.2,0.1,16.7,0,Hardware: Legacy Flip,1,0,0\n";
        var c = ImportadorPresentMon.Importar(new StringReader(csv), "x");
        Assert.Equal(EsquemaPresentMon.V1, c.Esquema);
        var f = Assert.Single(c.Fluxos);
        Assert.Equal(2, f.Apresentacao.ValoresMs.Count);
        Assert.Single(f.Exibicao!.ValoresMs);
    }

    [Fact]
    public void Comparacao_descritiva_e_ruido()
    {
        MetricasQuadros M(double fps) => CalculadoraMetricas.Calcular(Enumerable.Repeat(1000.0 / fps, 1200).ToList())!;
        var a = new[] { M(142), M(145), M(139) };
        var bRuido = new[] { M(143), M(146), M(140) };
        var bForte = new[] { M(170), M(171), M(169) };
        var r1 = ComparadorAB.Comparar(a, bRuido, "MsBetweenPresents", "MsBetweenPresents");
        Assert.True(r1.Descritiva);
        Assert.Equal(RotuloMudanca.DentroDoRuido, r1.Linhas[0].Rotulo);
        var r2 = ComparadorAB.Comparar(a, bForte, "MsBetweenPresents", "MsBetweenPresents");
        Assert.Equal(RotuloMudanca.ForaDoRuido, r2.Linhas[0].Rotulo);
        var solta = ComparadorAB.Comparar([M(100)], [M(110)], "MsBetweenPresents", "MsBetweenPresents",
            new CondicoesTeste(Jogo: "X", Resolucao: "1080p"), new CondicoesTeste(Jogo: "X", Resolucao: "1440p"),
            new Dictionary<string, int> { ["Hardware: Independent Flip"] = 10 }, new Dictionary<string, int> { ["Composed: Flip"] = 10 });
        Assert.Equal(RotuloMudanca.SemEstimativaDeRuido, solta.Linhas[0].Rotulo);
        Assert.Contains(solta.Avisos, x => x.Contains("resolução", StringComparison.Ordinal));
        Assert.Contains(solta.Avisos, x => x.Contains("Modo de apresentação", StringComparison.Ordinal));
        Assert.Throws<ArgumentException>(() => ComparadorAB.Comparar(a, a, "MsBetweenPresents", "MsBetweenDisplayChange"));
    }

    [Fact]
    public void Decimacao_preserva_picos()
    {
        var s = Enumerable.Repeat(10.0, 200_000).ToArray();
        s[12_345] = 250;
        s[150_000] = 99;
        var p = DecimadorMinMax.Decimar(s, 800);
        Assert.True(p.Count <= 1600);
        Assert.Contains(p, x => x.Y == 250);
        Assert.Contains(p, x => x.Y == 99);
        Assert.Equal(5, DecimadorMinMax.Decimar([1, 2, 3, 4, 5], 800).Count);
    }
}
