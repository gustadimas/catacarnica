using CataCarnica.Core.Games;

namespace CataCarnica.Tests;

public class JogoAoVivoTests
{
    private const long Freq = 10_000_000; // 100 ns por tick
    private const double Tol = 1e-6;

    private static long Q(double ms) => (long)Math.Round(ms * Freq / 1000.0);

    private static EventoPresent Ini(double ms, uint tid = 7, ulong sc = 0xABC, uint pid = 100, uint flags = 0, RuntimePresent rt = RuntimePresent.Dxgi) =>
        new(true, rt, pid, tid, sc, flags, 1, Q(ms));

    private static EventoPresent Fim(double ms, uint tid = 7, uint pid = 100, RuntimePresent rt = RuntimePresent.Dxgi) =>
        new(false, rt, pid, tid, 0, 0, 0, Q(ms));

    [Fact]
    public void Rastreador_mede_intervalo_entre_presents_da_mesma_swap_chain()
    {
        var r = new RastreadorPresent(Freq, Q(1000));
        Assert.Null(r.Processar(Ini(1010)));
        Assert.Null(r.Processar(Fim(1011))); // primeiro quadro: sem intervalo
        Assert.Null(r.Processar(Ini(1026.5)));
        var q = r.Processar(Fim(1028));
        Assert.NotNull(q);
        Assert.Equal(16.5, q.MsEntrePresents, Tol);
        Assert.Equal(1.5, q.MsNaApiPresent, Tol);
        Assert.Equal(26.5, q.TempoMs, Tol);
        Assert.Equal(15.5, q.MsCpuOcupada, Tol);   // fim do anterior → início deste
        Assert.Equal(17.0, q.MsEntreInicioApp, Tol); // ocupada + espera
        Assert.Equal(q.MsCpuOcupada + q.MsCpuEspera, q.MsEntreInicioApp, Tol);
        Assert.Equal(0xABCul, q.SwapChain);
    }

    [Fact]
    public void Rastreador_nao_mistura_swap_chains_nem_threads()
    {
        var r = new RastreadorPresent(Freq, 0);
        r.Processar(Ini(0, tid: 1, sc: 1));
        r.Processar(Ini(1, tid: 2, sc: 2));
        r.Processar(Fim(2, tid: 1));
        r.Processar(Fim(3, tid: 2));
        r.Processar(Ini(10, tid: 1, sc: 1));
        r.Processar(Ini(20, tid: 2, sc: 2));
        var a = r.Processar(Fim(11, tid: 1));
        var b = r.Processar(Fim(21, tid: 2));
        Assert.Equal(10, a!.MsEntrePresents, Tol);
        Assert.Equal(19, b!.MsEntrePresents, Tol);
    }

    [Fact]
    public void Rastreador_ignora_present_test_e_stop_orfao()
    {
        var r = new RastreadorPresent(Freq, 0);
        Assert.Null(r.Processar(Fim(1)));
        Assert.Equal(1, r.StopsOrfaos);
        r.Processar(Ini(2, flags: EventoPresent.DxgiPresentTest));
        Assert.Null(r.Processar(Fim(3)));
        Assert.Equal(2, r.StopsOrfaos);
    }

    [Fact]
    public void Flags_D3D9_traduzidas()
    {
        Assert.Equal(EventoPresent.DxgiDoNotSequence | EventoPresent.DxgiDoNotWait, EventoPresent.FlagsD3D9ParaDxgi(0x4 | 0x1));
        Assert.Equal(EventoPresent.DxgiRestart, EventoPresent.FlagsD3D9ParaDxgi(0x8));
        Assert.Equal(0, EventoPresent.SyncD3D9(0x100));
        Assert.Equal(-1, EventoPresent.SyncD3D9(0));
    }

    [Fact]
    public void Metricas_ao_vivo_usam_a_mesma_regra_do_pos_processamento()
    {
        var m = new MetricasAoVivo();
        var t = 0.0;
        var serie = new List<double>();
        for (var i = 0; i < 600; i++)
        {
            var ms = i % 100 == 99 ? 50.0 : 10.0;
            t += ms;
            m.Adicionar(t, ms);
            serie.Add(ms);
        }

        var f = m.Foto(t);
        Assert.Equal(50.0, f.FrametimeAtualMs);
        var janela10 = m.Serie(t, 10_000);
        Assert.Equal(f.Quadros10s, janela10.Length);
        var pos = CalculadoraMetricas.Calcular(janela10)!;
        Assert.Equal(pos.Low1Fps, f.Low1Pct10s, Tol);

        // último segundo: intervalos com t ≥ agora − 1000
        var ultimos = new List<double>();
        var tt = t;
        for (var i = serie.Count - 1; i >= 0 && tt >= t - 1000; i--)
        {
            ultimos.Add(serie[i]);
            tt -= serie[i];
        }

        Assert.Equal(1000.0 * ultimos.Count / ultimos.Sum(), f.FpsUltimoSegundo, Tol);
    }

    [Fact]
    public void Metricas_ao_vivo_descartam_invalidos_e_respeitam_capacidade()
    {
        var m = new MetricasAoVivo(4);
        m.Adicionar(1, 0);
        m.Adicionar(2, double.NaN);
        m.Adicionar(3, -5);
        Assert.Equal(0, m.Quantidade);
        for (var i = 1; i <= 6; i++)
        {
            m.Adicionar(i * 10, 10);
        }

        Assert.Equal(4, m.Quantidade);
        Assert.Equal(4, m.Serie(60, 1e9).Length);
        Assert.Equal(FotoAoVivo.Vazia.Quadros10s, new MetricasAoVivo().Foto(0).Quadros10s);
    }

    [Fact]
    public void Apresentadores_listam_so_quem_apresentou_recentemente()
    {
        var a = new ApresentadoresAtivos();
        for (var i = 1; i <= 400; i++)
        {
            a.Registrar(new QuadroAoVivo(1, 1, RuntimePresent.Dxgi, 0, 0, i * 16.0, 16.0, 0, 0, 0, 0, 0), "jogo.exe");
        }

        a.Registrar(new QuadroAoVivo(2, 1, RuntimePresent.D3D9, 0, 0, 100, 33, 0, 0, 0, 0, 0), "velho.exe");
        var l = a.Listar(6400);
        var item = Assert.Single(l);
        Assert.Equal("jogo.exe", item.Aplicacao);
        Assert.Equal(62.5, item.FpsAproximado, Tol);
    }

    [Fact]
    public void Csv_gravado_ao_vivo_e_lido_pelo_importador_presentmon()
    {
        var sw = new StringWriter();
        using (var g = new GravadorCsvPresentMon(sw))
        {
            var r = new RastreadorPresent(Freq, 0);
            var t = 0.0;
            for (var i = 0; i < 200; i++)
            {
                r.Processar(Ini(t, sc: 0x1F00));
                var q = r.Processar(Fim(t + 1));
                if (q is not null)
                {
                    g.Escrever(q, "meu,jogo.exe");
                }

                t += i % 2 == 0 ? 10 : 20;
            }

            Assert.Equal(199, g.Linhas);
        }

        var cap = ImportadorPresentMon.Importar(new StringReader(sw.ToString()), "ao-vivo.csv");
        Assert.Equal(EsquemaPresentMon.V2Unificado, cap.Esquema);
        var fluxo = Assert.Single(cap.Fluxos);
        Assert.Equal("meu_jogo.exe", fluxo.Grupo.Aplicacao);
        Assert.Equal("0x1F00", fluxo.Grupo.SwapChain);
        Assert.Equal(199, fluxo.Apresentacao.ValoresMs.Count);
        Assert.Null(fluxo.Exibicao?.ValoresMs.Count > 0 ? fluxo.Exibicao : null);
        var m = CalculadoraMetricas.Calcular(fluxo.Apresentacao.ValoresMs)!;
        Assert.InRange(m.FpsMedio, 66.0, 67.0);
    }
}
