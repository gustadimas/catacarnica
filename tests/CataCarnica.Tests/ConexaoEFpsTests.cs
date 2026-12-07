using CataCarnica.Core.Games;
using CataCarnica.Core.Otimizacao;
using CataCarnica.Core.Rede;
using CataCarnica.Core.Scanning.Programas;
using CataCarnica.Core.Simples;

namespace CataCarnica.Tests;

public sealed class ConexaoTests
{
    private static SeriePing S(params double?[] a) => new(a);

    private static SeriePing Boa(double ms, int n = 20) => new([.. Enumerable.Range(0, n).Select(i => (double?)(ms + (i % 2)))]);

    [Fact]
    public void Serie_calcula_media_oscilacao_e_perda()
    {
        var s = S(30, 34, null, 32, null);
        Assert.Equal(40, s.Perda);
        Assert.Equal(32, s.Media);
        Assert.Equal(3, s.Oscilacao); // |34-30| e |32-34| → (4+2)/2
        Assert.True(S(null, null).NadaVoltou);
    }

    [Fact]
    public void Cabo_bom()
    {
        var r = AvaliadorConexao.Avaliar(Boa(1), Boa(34), wifi: false, temRede: true);
        Assert.Equal(Tom.Bom, r.Tom);
        Assert.Equal("Até São Paulo 35 ms · oscilação 1 ms · sem perda · cabo", r.Linha);
        Assert.Equal(AvaliadorConexao.NotaRota, r.Nota);
    }

    [Fact]
    public void WiFi_sugere_cabo()
    {
        var sp = S(30, 52, 31, 49, 33, 50);
        var r = AvaliadorConexao.Avaliar(Boa(2), sp, wifi: true, temRede: true);
        Assert.Equal(Tom.Atencao, r.Tom);
        Assert.EndsWith("Wi-Fi", r.Linha, StringComparison.Ordinal);
        Assert.Contains("use cabo", r.Nota, StringComparison.Ordinal);
    }

    [Fact]
    public void Perda_no_roteador_e_na_casa()
    {
        var roteador = new SeriePing([.. Enumerable.Range(0, 20).Select(i => i < 2 ? null : (double?)2)]);
        var r = AvaliadorConexao.Avaliar(roteador, Boa(34), wifi: true, temRede: true);
        Assert.Equal(Tom.Ruim, r.Tom);
        Assert.Equal("Perda de 10% já no seu roteador · Wi-Fi", r.Linha);
        Assert.Contains("rede da sua casa", r.Nota, StringComparison.Ordinal);
    }

    [Fact]
    public void Perda_so_ate_Sao_Paulo_e_da_operadora()
    {
        var sp = new SeriePing([.. Enumerable.Range(0, 20).Select(i => i == 5 ? null : (double?)38)]);
        var r = AvaliadorConexao.Avaliar(Boa(1), sp, wifi: false, temRede: true);
        Assert.Equal(Tom.Ruim, r.Tom);
        Assert.Equal("Até São Paulo 38 ms · 5% de perda · cabo", r.Linha);
        Assert.Contains("operadora", r.Nota, StringComparison.Ordinal);
    }

    [Fact]
    public void Sao_Paulo_nao_respondeu_mostra_a_casa()
    {
        var r = AvaliadorConexao.Avaliar(Boa(2), S(null, null, null), wifi: false, temRede: true);
        Assert.Equal(Tom.Atencao, r.Tom);
        Assert.Equal("Não consegui medir até São Paulo agora · roteador 3 ms, sem perda", r.Linha);
    }

    [Fact]
    public void Sem_internet()
    {
        Assert.Equal("Sem internet agora", AvaliadorConexao.Avaliar(null, S((double?)null), wifi: false, temRede: false).Linha);
        Assert.Equal("Sem internet agora", AvaliadorConexao.Avaliar(S(null, null), S(null, null), wifi: false, temRede: true).Linha);
    }
}

public sealed class FpsPartidasTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 1, 20, 0, 0, TimeSpan.FromHours(-3));

    [Fact]
    public void Acumulador_media_e_low()
    {
        var a = new AcumuladorPartida();
        for (var i = 0; i < 9_900; i++)
        {
            a.Adicionar(5); // 200 FPS
        }

        for (var i = 0; i < 100; i++)
        {
            a.Adicionar(10); // 1% de quadros a 100 FPS
        }

        Assert.Equal(10_000, a.Quadros);
        Assert.Equal(1000.0 * 10_000 / ((9_900 * 5) + (100 * 10)), a.Fps!.Value, 6);
        Assert.Equal(100, a.Low1!.Value, 3);
        Assert.False(a.Vale); // 50 s
        for (var i = 0; i < 2_000; i++)
        {
            a.Adicionar(5);
        }

        Assert.True(a.Vale);
        a.Adicionar(double.NaN);
        a.Adicionar(-1);
        Assert.Equal(12_000, a.Quadros);
    }

    [Fact]
    public void Historico_guarda_vinte_por_jogo_e_limpa_falha()
    {
        var h = new HistoricoFps();
        h.Falhou("VALORANT");
        for (var i = 0; i < 25; i++)
        {
            h.Adicionar(new PartidaFps("VALORANT", T0.AddDays(i), 200 + i, 150, 600));
        }

        h.Adicionar(new PartidaFps("cs2", T0, 300, 200, 600));
        Assert.Equal(20, h.DoJogo("valorant").Count);
        Assert.Equal(205, h.DoJogo("VALORANT")[0].Fps);
        Assert.Empty(h.FalhouUltima);
    }

    private static PartidaFps P(int dia, double fps, double low) => new("VALORANT", T0.AddDays(dia), fps, low, 900);

    [Fact]
    public void Textos_dos_estados()
    {
        var corte = T0.AddDays(10);
        Assert.Equal("Jogue uma partida para medir o FPS.", ComparacaoFps.Texto([], corte, false));
        Assert.Equal("Não consegui ler o FPS da última partida.", ComparacaoFps.Texto([], corte, true));
        Assert.Equal("Antes: 312 FPS (1% low 188) · jogue depois de otimizar para comparar", ComparacaoFps.Texto([P(1, 312, 188)], corte, false));
        Assert.Equal("FPS 312 (1% low 188) · 1 partida", ComparacaoFps.Texto([P(1, 312, 188)], null, false));
        Assert.Equal("Depois de otimizar: 214 FPS (1% low 156) · 1 partida", ComparacaoFps.Texto([P(11, 214, 156)], corte, false));

        List<PartidaFps> subiu = [P(0, 150, 90), P(1, 196, 140), P(2, 198, 141), P(3, 200, 142), P(11, 212, 155), P(12, 214, 156), P(13, 216, 157)];
        Assert.Equal("FPS 198 → 214 (+8%) · 1% low 141 → 156 · média de 3 partidas", ComparacaoFps.Texto(subiu, corte, false));

        Assert.Equal("FPS 201 → 203 · 1% low 140 → 142 · ficou igual", ComparacaoFps.Texto([P(1, 201, 140), P(11, 203, 142)], corte, false));
        Assert.Equal("FPS 205 → 189 (−8%) · 1% low 150 → 131 · mapa e cena mudam o número", ComparacaoFps.Texto([P(1, 205, 150), P(11, 189, 131)], corte, false));
    }
}

public sealed class DriverEListaTests
{
    [Theory]
    [InlineData("32.0.15.6094", "560.94")]
    [InlineData("32.0.15.8180", "581.80")]
    [InlineData("32.0.16.2147", "621.47")]
    [InlineData("31.0.21", null)]
    [InlineData("abc", null)]
    [InlineData(null, null)]
    public void Versao_do_Windows_para_NVIDIA(string? windows, string? nvidia) => Assert.Equal(nvidia, VersaoNvidia.DoWindows(windows));

    [Theory]
    [InlineData("621.47", 62147)]
    [InlineData("1001.02", 100102)]
    [InlineData("621.4", null)]
    [InlineData("x.47", null)]
    public void Le_versao_nvidia(string texto, int? esperado) => Assert.Equal(esperado, VersaoNvidia.Ler(texto));

    [Fact]
    public void Manifesto_traz_driver_e_servidores()
    {
        var e = new EstadoListas();
        AtualizadorListas.LerExtras("""
            {"versao":1,"nvidia":{"versao":"621.47","data":"2026-12-01","url":"https://www.nvidia.com/en-us/drivers/details/288950/"},
             "saoPaulo":["155.133.227.35","::1","nao-ip","155.133.227.40"]}
            """, e);
        Assert.Equal("621.47", e.NvidiaVersao);
        Assert.Equal(new DateTime(2026, 12, 1), e.NvidiaData);
        Assert.Equal(["155.133.227.35", "155.133.227.40"], e.ServidoresSaoPaulo);
    }

    [Fact]
    public void Manifesto_com_link_estranho_e_ignorado()
    {
        var e = new EstadoListas();
        AtualizadorListas.LerExtras("""{"nvidia":{"versao":"621.47","url":"https://exemplo.invalid/driver"}}""", e);
        Assert.Null(e.NvidiaVersao);
        AtualizadorListas.LerExtras("""{"versao":1}""", e);
        Assert.Null(e.ServidoresSaoPaulo);
    }
}
