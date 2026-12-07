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

}
