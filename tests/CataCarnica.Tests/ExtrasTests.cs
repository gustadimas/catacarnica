using CataCarnica.Core.Actions;
using CataCarnica.Core.Otimizacao;
using Xunit;

namespace CataCarnica.Tests;

internal sealed class PlanosComAlto : IPlanosEnergia
{
    public Guid? Ativo { get; set; } = OtimizadorJogos.PlanoEquilibrado;

    public bool TemAlto { get; set; } = true;

    public Task<(IReadOnlyList<PlanoEnergia> Planos, Guid? Ativo)> LerAsync(CancellationToken ct)
    {
        List<PlanoEnergia> l = [new(OtimizadorJogos.PlanoEquilibrado, "Equilibrado", Ativo == OtimizadorJogos.PlanoEquilibrado)];
        if (TemAlto)
        {
            l.Add(new(PartidaTemporaria.AltoDesempenho, "Alto desempenho", Ativo == PartidaTemporaria.AltoDesempenho));
        }

        return Task.FromResult<(IReadOnlyList<PlanoEnergia>, Guid?)>((l, Ativo));
    }

    public Task<bool> AtivarAsync(Guid plano, CancellationToken ct)
    {
        Ativo = plano;
        return Task.FromResult(true);
    }
}

internal sealed class AoVivoFalso : ISistemaAoVivo
{
    public List<string> Chamados { get; } = [];

    public void Atualizar(string itemId) => Chamados.Add(itemId);
}

public sealed class ExtrasTests : IDisposable
{
    private readonly string _pasta = Path.Combine(Path.GetTempPath(), "cc-extras-" + Guid.NewGuid().ToString("N"));
    private static readonly DateTimeOffset Hoje = new(2026, 12, 8, 15, 0, 0, TimeSpan.Zero);

    public void Dispose()
    {
        if (Directory.Exists(_pasta))
        {
            Directory.Delete(_pasta, true);
        }
    }

    private string Arquivo => Path.Combine(_pasta, "partida.json");

    // ── Taxa do mouse ──

    [Theory]
    [InlineData(1000, 1000)]
    [InlineData(500, 500)]
    [InlineData(125, 125)]
    public void TaxaMouse_reconhece_as_taxas_comuns(int hz, int esperado)
    {
        const long freq = 10_000_000;
        var passo = freq / hz;
        var marcas = new List<long>();
        long t = 0;
        for (var trecho = 0; trecho < 3; trecho++)
        {
            for (var i = 0; i < hz / 2; i++)
            {
                marcas.Add(t);
                t += passo;
            }

            t += freq; // pausa de 1 s entre trechos não conta
        }

        var r = TaxaMouse.Calcular(marcas, freq);
        Assert.Equal(esperado, r.Hz);
        Assert.Equal(hz <= 250, r.Baixo);
    }

    [Fact]
    public void TaxaMouse_sem_movimento_pede_para_mexer()
    {
        var r = TaxaMouse.Calcular([1, 2, 3], 10_000_000);
        Assert.Null(r.Hz);
        Assert.Contains("mexa o mouse", r.Frase, StringComparison.Ordinal);
    }

    // ── Modo partida temporário ──

    [Fact]
    public async Task Partida_liga_energia_e_segura_o_Windows_Update_e_volta_tudo()
    {
        var planos = new PlanosComAlto();
        var reg = new RegistroFalso();
        reg.Por(Colmeia.Maquina, PartidaTemporaria.ChaveWu, "PauseUpdatesExpiryTime", ValorRegistro.DeTexto("2026-01-01T00:00:00Z"));
        var p = new PartidaTemporaria(planos, reg, Arquivo, new RelogioFixo(Hoje));

        var feito = await p.ComecarAsync(new OpcoesPartida(true, true), TestContext.Current.CancellationToken);
        Assert.Equal(["energia no máximo", "Windows Update segurado"], feito);
        Assert.Equal(PartidaTemporaria.AltoDesempenho, planos.Ativo);
        Assert.Equal("2026-12-09T15:00:00Z", reg.Ler(Colmeia.Maquina, PartidaTemporaria.ChaveWu, "PauseUpdatesExpiryTime")!.Dados);
        Assert.True(p.TemPendente);

        var fim = await p.TerminarAsync(TestContext.Current.CancellationToken);
        Assert.Equal("A partida acabou e tudo voltou como estava.", fim);
        Assert.Equal(OtimizadorJogos.PlanoEquilibrado, planos.Ativo);
        Assert.Equal("2026-01-01T00:00:00Z", reg.Ler(Colmeia.Maquina, PartidaTemporaria.ChaveWu, "PauseUpdatesExpiryTime")!.Dados);
        Assert.Null(reg.Ler(Colmeia.Maquina, PartidaTemporaria.ChaveWu, "PauseUpdatesStartTime"));
        Assert.False(p.TemPendente);
    }

    [Fact]
    public async Task Partida_nao_mexe_no_que_ja_estava_e_respeita_o_que_a_pessoa_mudou()
    {
        var planos = new PlanosComAlto { Ativo = PartidaTemporaria.AltoDesempenho };
        var reg = new RegistroFalso();
        reg.Por(Colmeia.Maquina, PartidaTemporaria.ChaveWu, "PauseUpdatesExpiryTime", ValorRegistro.DeTexto("2026-12-20T00:00:00Z"));
        var p = new PartidaTemporaria(planos, reg, Arquivo, new RelogioFixo(Hoje));
        var feito = await p.ComecarAsync(new OpcoesPartida(true, true), TestContext.Current.CancellationToken);
        Assert.Equal(["energia já estava no máximo", "o Windows Update já estava pausado"], feito);
        Assert.False(p.TemPendente);
        Assert.Null(await p.TerminarAsync(TestContext.Current.CancellationToken));

        var planos2 = new PlanosComAlto();
        var p2 = new PartidaTemporaria(planos2, new RegistroFalso(), Arquivo, new RelogioFixo(Hoje));
        await p2.ComecarAsync(new OpcoesPartida(true, false), TestContext.Current.CancellationToken);
        planos2.Ativo = OtimizadorJogos.PlanoEconomia; // a pessoa trocou durante o jogo
        Assert.Equal("A partida acabou. O que você mudou durante o jogo ficou como você deixou.", await p2.TerminarAsync(TestContext.Current.CancellationToken));
        Assert.Equal(OtimizadorJogos.PlanoEconomia, planos2.Ativo);
    }

    [Fact]
    public async Task Partida_pendente_volta_quando_o_app_abre_de_novo()
    {
        var planos = new PlanosComAlto();
        var reg = new RegistroFalso();
        await new PartidaTemporaria(planos, reg, Arquivo, new RelogioFixo(Hoje)).ComecarAsync(new OpcoesPartida(true, true), TestContext.Current.CancellationToken);

        // O app fechou no meio da partida; outra instância (na próxima abertura) acha o arquivo e devolve.
        var depois = new PartidaTemporaria(planos, reg, Arquivo, new RelogioFixo(Hoje.AddHours(2)));
        Assert.True(depois.TemPendente);
        Assert.Equal("A partida acabou e tudo voltou como estava.", await depois.TerminarAsync(TestContext.Current.CancellationToken));
        Assert.Equal(OtimizadorJogos.PlanoEquilibrado, planos.Ativo);
    }

    [Fact]
    public async Task Partida_sem_o_plano_Alto_desempenho_avisa_e_nao_muda()
    {
        var planos = new PlanosComAlto { TemAlto = false };
        var feito = await new PartidaTemporaria(planos, new RegistroFalso(), Arquivo).ComecarAsync(new OpcoesPartida(true, false), TestContext.Current.CancellationToken);
        Assert.Equal(["este PC não tem o plano Alto desempenho"], feito);
        Assert.Equal(OtimizadorJogos.PlanoEquilibrado, planos.Ativo);
    }

    // ── Itens novos do Otimizar PC ──

    private static FotoJogo FotoBase() => new([], [new(@"\\.\DISPLAY1", "Monitor", 1920, 1080, 75, 75, true)], 3200, 2, null, [], Hoje);

    [Fact]
    public async Task Mouse_com_aceleracao_corrige_avisa_o_Windows_e_desfaz()
    {
        var reg = new RegistroFalso();
        reg.Por(Colmeia.Usuario, AjustesExtras.ChaveMouse, "MouseSpeed", ValorRegistro.DeTexto("1"));
        reg.Por(Colmeia.Usuario, AjustesExtras.ChaveMouse, "MouseThreshold1", ValorRegistro.DeTexto("6"));
        reg.Por(Colmeia.Usuario, AjustesExtras.ChaveMouse, "MouseThreshold2", ValorRegistro.DeTexto("10"));
        var vivo = new AoVivoFalso();
        var o = new OtimizadorJogos(reg, new MonitoresFalsos(), new PlanosFalsos(), aoVivo: vivo);
        var v = await o.VerificarAsync(FotoBase(), TestContext.Current.CancellationToken);
        Assert.Equal(GrupoItem.Corrigir, Assert.Single(v.Itens, i => i.Id == "mouse").Grupo);

        var diario = new DiarioOtimizacao([]);
        var r = await o.AplicarAsync(["mouse"], FotoBase(), diario, null, TestContext.Current.CancellationToken);
        Assert.Equal(ResultadoAplicar.Aplicado, Assert.Single(r).Resultado);
        Assert.Equal("0", reg.Ler(Colmeia.Usuario, AjustesExtras.ChaveMouse, "MouseSpeed")!.Dados);
        Assert.Equal(["mouse"], vivo.Chamados);

        await o.DesfazerTudoAsync(diario, TestContext.Current.CancellationToken);
        Assert.Equal("1", reg.Ler(Colmeia.Usuario, AjustesExtras.ChaveMouse, "MouseSpeed")!.Dados);
        Assert.Equal("6", reg.Ler(Colmeia.Usuario, AjustesExtras.ChaveMouse, "MouseThreshold1")!.Dados);
        Assert.Equal(["mouse", "mouse"], vivo.Chamados);
    }

    [Fact]
    public async Task Placa_de_rede_desliga_so_a_economia_que_existe_e_pede_jogo_fechado()
    {
        const string chave = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e972-e325-11ce-bfc1-08002be10318}\0001";
        var reg = new RegistroFalso();
        reg.Por(Colmeia.Maquina, chave, "*EEE", ValorRegistro.DeTexto("1"));
        reg.Por(Colmeia.Maquina, chave, "EnableGreenEthernet", ValorRegistro.DeTexto("0"));
        var vivo = new AoVivoFalso();
        var o = new OtimizadorJogos(reg, new MonitoresFalsos(), new PlanosFalsos(), aoVivo: vivo);
        var foto = FotoBase() with { PlacasRede = [new("Realtek PCIe GbE", chave, @"PCI\VEN_10EC")] };
        var item = Assert.Single((await o.VerificarAsync(foto, TestContext.Current.CancellationToken)).Itens, i => i.Id.StartsWith("rede:", StringComparison.Ordinal));
        Assert.Equal(GrupoItem.Corrigir, item.Grupo);
        Assert.True(item.SoSemJogo);

        var diario = new DiarioOtimizacao([]);
        await o.AplicarAsync([item.Id], foto, diario, null, TestContext.Current.CancellationToken);
        Assert.Equal("0", reg.Ler(Colmeia.Maquina, chave, "*EEE")!.Dados);
        Assert.Equal(24, reg.Ler(Colmeia.Maquina, chave, "PnPCapabilities")!.ComoDword);
        Assert.Equal(2, diario.Mudancas.Count); // EnableGreenEthernet já estava desligado: não mexe
        Assert.Equal(GrupoItem.Certo, Assert.Single((await o.VerificarAsync(foto, TestContext.Current.CancellationToken)).Itens, i => i.Id == item.Id).Grupo);
    }

    [Fact]
    public async Task Chipset_AMD_e_drivers_opcionais()
    {
        var o = new OtimizadorJogos(new RegistroFalso(), new MonitoresFalsos(), new PlanosFalsos());
        var semChipset = await o.VerificarAsync(FotoBase() with { ProcessadorAmd = true, DriversOpcionais = ["AMD - System - 1.0", "Realtek - Net - 10.1"] },
            TestContext.Current.CancellationToken);
        Assert.Equal(GrupoItem.VoceFaz, Assert.Single(semChipset.Itens, i => i.Id == "chipset").Grupo);
        var op = Assert.Single(semChipset.Itens, i => i.Id == "drivers-opcionais");
        Assert.StartsWith("2 drivers opcionais disponíveis", op.Frase, StringComparison.Ordinal);

        var novo = await o.VerificarAsync(FotoBase() with { ProcessadorAmd = true, ChipsetAmd = new("7.06.02.123", DateTime.Now.AddDays(-30)), DriversOpcionais = [] },
            TestContext.Current.CancellationToken);
        Assert.Equal(GrupoItem.Certo, Assert.Single(novo.Itens, i => i.Id == "chipset").Grupo);
        Assert.Equal(GrupoItem.Certo, Assert.Single(novo.Itens, i => i.Id == "drivers-opcionais").Grupo);

        var intel = await o.VerificarAsync(FotoBase() with { DriversOpcionaisFalhou = true }, TestContext.Current.CancellationToken);
        Assert.DoesNotContain(intel.Itens, i => i.Id == "chipset");
        Assert.Equal(GrupoItem.NaoDeuParaVer, Assert.Single(intel.Itens, i => i.Id == "drivers-opcionais").Grupo);
    }

    // ── Pronto para FACEIT, Gamers Club e Vanguard ──

    [Fact]
    public void Antitrapaca_no_Windows_10_sem_Secure_Boot()
    {
        var e = new EstadoSeguranca(19045, true, false, true, false, true, "ASUSTeK COMPUTER INC.", true);
        var r = RequisitosAntitrapaca.Avaliar(e, [PlataformaAntitrapaca.Vanguard, PlataformaAntitrapaca.Faceit, PlataformaAntitrapaca.GamersClub], Hoje);

        var faceit = Assert.Single(r, x => x.Plataforma == PlataformaAntitrapaca.Faceit);
        Assert.Equal("FACEIT: falta Windows 11 e Secure Boot", faceit.Resumo);
        Assert.False(faceit.Pronto);
        var sb = Assert.Single(faceit.Requisitos, x => x.Nome == "Secure Boot");
        Assert.Contains(sb.Passos, p => p.Contains("OS Type em Windows UEFI mode", StringComparison.Ordinal)); // caminho da ASUS

        var vg = Assert.Single(r, x => x.Plataforma == PlataformaAntitrapaca.Vanguard);
        Assert.Equal("Vanguard (Valorant): falta Secure Boot", vg.Resumo);
        Assert.Contains("passa a exigir", vg.Nota, StringComparison.Ordinal);

        var gc = Assert.Single(r, x => x.Plataforma == PlataformaAntitrapaca.GamersClub);
        Assert.Contains("não publica", gc.Nota, StringComparison.Ordinal);
    }

    [Fact]
    public void Antitrapaca_pronto_e_legacy_pede_GPT_antes()
    {
        var pronto = RequisitosAntitrapaca.Avaliar(new EstadoSeguranca(26100, true, true, true, true, true, "Micro-Star International Co., Ltd.", true),
            [PlataformaAntitrapaca.Faceit], Hoje);
        Assert.Equal("FACEIT: pronto", Assert.Single(pronto).Resumo);

        var legacy = RequisitosAntitrapaca.Avaliar(new EstadoSeguranca(26100, true, false, false, true, true, "Gigabyte Technology Co., Ltd.", true),
            [PlataformaAntitrapaca.Faceit], Hoje);
        var sb = Assert.Single(Assert.Single(legacy).Requisitos, x => x.Nome == "Secure Boot");
        Assert.Contains("MBR2GPT", string.Join(" ", sb.Passos), StringComparison.Ordinal);
        Assert.Contains(sb.Passos, p => p.Contains("CSM Support em Disabled", StringComparison.Ordinal)); // Gigabyte
    }

    [Fact]
    public void FACEIT_VBS_aparece_mas_nao_decide_o_pronto()
    {
        var r = Assert.Single(RequisitosAntitrapaca.Avaliar(new EstadoSeguranca(26100, true, true, true, false, false, null, false),
            [PlataformaAntitrapaca.Faceit], Hoje));
        Assert.True(r.Pronto);
        var vbs = Assert.Single(r.Requisitos, x => x.Nome == "VBS e IOMMU");
        Assert.False(vbs.Ok);
        Assert.Contains(vbs.Passos, p => p.Contains("VT-d", StringComparison.Ordinal));
    }

    [Fact]
    public void Rotas_novas_estao_na_lista_do_que_o_app_pode_abrir()
    {
        Assert.True(RotasWindows.EhPermitida(AjustesExtras.RotaOpcionais));
        Assert.True(RotasWindows.EhPermitida(AjustesExtras.UrlDriversAmd));
        Assert.True(RotasWindows.EhPermitida(RotasWindows.Notificacoes));
        Assert.True(RotasWindows.EhPermitida(RotasWindows.AssistenteFoco));
    }

    [Fact]
    public void Limpeza_de_programas_so_com_eles_fechados_e_so_cache()
    {
        var apps = CataCarnica.Core.Storage.CatalogoLimpeza.Todas.Where(s => s.SoFechado).ToList();
        Assert.Equal(["discord", "spotify", "teams", "slack"], apps.Select(s => s.Id));
        Assert.All(apps, s =>
        {
            Assert.True(s.SoSeTiver);
            Assert.NotEmpty(s.Processos);
            Assert.All(s.Pastas, p => Assert.True(p.EndsWith("Cache", StringComparison.Ordinal) || p.EndsWith(@"\Data", StringComparison.Ordinal), p));
        });
    }
}
