using CataCarnica.Core.Actions;
using CataCarnica.Core.Otimizacao;
using Xunit;

namespace CataCarnica.Tests;

internal sealed class RegistroFalso : IRegistroAjustes
{
    public Dictionary<string, ValorRegistro> Valores { get; } = new(StringComparer.OrdinalIgnoreCase);

    public bool NegarMaquina { get; set; }

    private static string K(Colmeia c, string chave, string nome) => OtimizadorJogos.AlvoRegistro(c, chave, nome);

    public ValorRegistro? Ler(Colmeia colmeia, string chave, string nome) => Valores.GetValueOrDefault(K(colmeia, chave, nome));

    public void Gravar(Colmeia colmeia, string chave, string nome, ValorRegistro valor)
    {
        if (NegarMaquina && colmeia == Colmeia.Maquina)
        {
            throw new UnauthorizedAccessException();
        }

        Valores[K(colmeia, chave, nome)] = valor;
    }

    public void Apagar(Colmeia colmeia, string chave, string nome) => Valores.Remove(K(colmeia, chave, nome));

    public void Por(Colmeia c, string chave, string nome, ValorRegistro v) => Valores[K(c, chave, nome)] = v;
}

internal sealed class MonitoresFalsos : IMonitores
{
    public List<MonitorInfo> Lista { get; } = [new(@"\\.\DISPLAY1", "AOC 24G2 Gaming Monitor (DisplayPort)", 1920, 1080, 60, 75, true)];

    public IReadOnlyList<MonitorInfo> Listar() => Lista.ToList();

    public bool DefinirHz(string dispositivo, int hz)
    {
        var i = Lista.FindIndex(m => m.Dispositivo == dispositivo);
        if (i < 0 || hz > Lista[i].HzMaximo)
        {
            return false;
        }

        Lista[i] = Lista[i] with { HzAtual = hz };
        return true;
    }
}

internal sealed class PlanosFalsos : IPlanosEnergia
{
    public Guid? Ativo { get; set; } = OtimizadorJogos.PlanoEquilibrado;

    public Task<(IReadOnlyList<PlanoEnergia> Planos, Guid? Ativo)> LerAsync(CancellationToken ct) =>
        Task.FromResult<(IReadOnlyList<PlanoEnergia>, Guid?)>((
            [new(OtimizadorJogos.PlanoEquilibrado, "Equilibrado", Ativo == OtimizadorJogos.PlanoEquilibrado),
             new(OtimizadorJogos.PlanoEconomia, "Economia de energia", Ativo == OtimizadorJogos.PlanoEconomia)], Ativo));

    public Task<bool> AtivarAsync(Guid plano, CancellationToken ct)
    {
        Ativo = plano;
        return Task.FromResult(true);
    }
}

internal sealed class NvidiaFalsa : IDriverNvidia
{
    /// <summary>Perfil do jogo (um só nos testes); conferimos o exe recebido.</summary>
    public Dictionary<uint, uint> Valores { get; } = [];

    public HashSet<string> Exes { get; } = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<uint, uint> Globais { get; } = [];

    public bool Disponivel { get; set; } = true;

    public uint? LerGlobal(uint id) => Globais.TryGetValue(id, out var v) ? v : null;

    public bool Admin { get; set; } = true;

    public uint? Ler(string exe, uint id)
    {
        Exes.Add(exe);
        return Valores.TryGetValue(id, out var v) ? v : null;
    }

    public void Gravar(string exe, uint id, uint valor)
    {
        Exes.Add(exe);
        if (!Admin)
        {
            throw new UnauthorizedAccessException();
        }

        Valores[id] = valor;
    }
}

internal sealed class ProgramasFalsos : IProgramas
{
    public List<string> Fechados { get; } = [];

    public Task<int> FecharAsync(IReadOnlyCollection<string> processos, CancellationToken ct)
    {
        Fechados.AddRange(processos);
        return Task.FromResult(processos.Count);
    }
}

public sealed class OtimizacaoJogosTests
{
    private const string Exe = @"C:\Riot Games\VALORANT\live\ShooterGame\Binaries\Win64\VALORANT-Win64-Shipping.exe";
    private static readonly DateTimeOffset Agora = new(2026, 12, 1, 14, 20, 0, TimeSpan.FromHours(-3));

    private readonly RegistroFalso _reg = new();
    private readonly MonitoresFalsos _mon = new();
    private readonly PlanosFalsos _planos = new();

    public OtimizacaoJogosTests()
    {
        _reg.Por(Colmeia.Maquina, OtimizadorJogos.ChaveVersao, "CurrentBuildNumber", ValorRegistro.DeTexto("26100"));
    }

    private OtimizadorJogos Novo() => new(_reg, _mon, _planos, new RelogioFixo(Agora));

    private FotoJogo Foto(int saidasRtx = 1, int saidasIgpu = 0, int? ram = 3200, string? exe = Exe, DateTime? driver = null) => new(
        [
            new("NVIDIA GeForce RTX 4060 Ti", PlacaVideo.Nvidia, 8L << 30, saidasRtx, driver ?? new DateTime(2026, 10, 2), "32.0.15.8180"),
            new("AMD Radeon(TM) Graphics", PlacaVideo.Amd, 512L << 20, saidasIgpu, new DateTime(2025, 3, 1), "31.0.21"),
        ],
        _mon.Listar(), ram, 4, exe, [], Agora);

    private static ItemJogo Item(VerificacaoJogo v, string id) => v.Itens.Single(i => i.Id == id);

    [Fact]
    public async Task PcDoDev_MonitorEm60_Corrigivel_E_LimiteEhMonitor()
    {
        var v = await Novo().VerificarAsync(Foto(), TestContext.Current.CancellationToken);

        var mon = Item(v, @"monitor:\\.\DISPLAY1");
        Assert.Equal(GrupoItem.Corrigir, mon.Grupo);
        Assert.Contains("60 Hz", mon.Frase, StringComparison.Ordinal);
        Assert.Equal("Monitor em 60 Hz", v.Limite.Titulo);
        Assert.Equal(GrupoItem.Corrigir, Item(v, "janela").Grupo);
        Assert.Equal(GrupoItem.Certo, Item(v, "modo-jogo").Grupo);
        Assert.Equal(GrupoItem.Certo, Item(v, "cabo").Grupo);
        Assert.Equal(GrupoItem.Certo, Item(v, "ram").Grupo);
    }

    [Fact]
    public async Task Monitor75_NoMaximo_LimiteExplicaOs75Hz()
    {
        _mon.Lista[0] = _mon.Lista[0] with { HzAtual = 75 };
        var v = await Novo().VerificarAsync(Foto(), TestContext.Current.CancellationToken);

        Assert.Equal(GrupoItem.Certo, Item(v, @"monitor:\\.\DISPLAY1").Grupo);
        Assert.Equal("Monitor de 75 Hz", v.Limite.Titulo);
        Assert.Contains("75 quadros", v.Limite.Frase, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CaboNaPlacaMae_ViraVoceFaz_E_Limite()
    {
        var v = await Novo().VerificarAsync(Foto(saidasRtx: 0, saidasIgpu: 1), TestContext.Current.CancellationToken);

        Assert.Equal(GrupoItem.VoceFaz, Item(v, "cabo").Grupo);
        Assert.Equal("Cabo do monitor na placa-mãe", v.Limite.Titulo);
    }

    [Theory]
    [InlineData(2133, GrupoItem.VoceFaz)]
    [InlineData(1066, GrupoItem.VoceFaz)]
    [InlineData(1600, GrupoItem.Certo)]
    [InlineData(2933, GrupoItem.Certo)]
    [InlineData(null, GrupoItem.NaoDeuParaVer)]
    public async Task Ram(int? mt, GrupoItem esperado)
    {
        var v = await Novo().VerificarAsync(Foto(ram: mt), TestContext.Current.CancellationToken);
        Assert.Equal(esperado, Item(v, "ram").Grupo);
    }

    [Theory]
    [InlineData(2400, 3200, GrupoItem.VoceFaz, "ela aguenta 3200")]
    [InlineData(3200, 3200, GrupoItem.Certo, "3200 MT/s.")]
    [InlineData(2666, 2666, GrupoItem.VoceFaz, "provavelmente")]
    [InlineData(1333, 3200, GrupoItem.VoceFaz, "Está em 2666 MT/s, mas ela aguenta 3200")]
    public async Task Ram_ComVelocidadeDoPente(int configurada, int nominal, GrupoItem esperado, string trecho)
    {
        var v = await Novo().VerificarAsync(Foto(ram: configurada) with { RamMtNominal = nominal }, TestContext.Current.CancellationToken);
        var i = Item(v, "ram");
        Assert.Equal(esperado, i.Grupo);
        Assert.Contains(trecho, i.Frase, StringComparison.Ordinal);
        if (esperado == GrupoItem.VoceFaz)
        {
            Assert.Contains(i.Passos!, p => p.Contains("FACEIT", StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task Driver_NvidiaComVersaoDaLista()
    {
        var novo = new DriverPublicado("621.47", new DateTime(2026, 12, 1), "https://www.nvidia.com/en-us/drivers/details/288950/");
        var v = await Novo().VerificarAsync(Foto() with { NvidiaMaisNovo = novo }, TestContext.Current.CancellationToken);
        var i = Item(v, "driver");
        Assert.Equal(GrupoItem.VoceFaz, i.Grupo);
        Assert.Equal("Driver novo da NVIDIA: 621.47, de 01/12/2026 (você tem 581.80).", i.Frase);
        Assert.Equal(novo.Url, i.Rota);

        var emDia = await Novo().VerificarAsync(Foto() with { NvidiaMaisNovo = novo with { Versao = "581.80" } }, TestContext.Current.CancellationToken);
        Assert.Equal(GrupoItem.Certo, Item(emDia, "driver").Grupo);
        Assert.Equal("581.80, o mais novo.", Item(emDia, "driver").Frase);
    }

    [Fact]
    public async Task Driver_SemListaUsaAData()
    {
        var v = await Novo().VerificarAsync(Foto(driver: new DateTime(2025, 1, 1)), TestContext.Current.CancellationToken);
        Assert.Equal(GrupoItem.VoceFaz, Item(v, "driver").Grupo);
        Assert.Contains("01/01/2025", Item(v, "driver").Frase, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NoWindows10_SemItemDeJanela_NoPcNemNoJogo()
    {
        _reg.Por(Colmeia.Maquina, OtimizadorJogos.ChaveVersao, "CurrentBuildNumber", ValorRegistro.DeTexto("19045"));
        var o = Novo();
        var v = await o.VerificarAsync(Foto(), TestContext.Current.CancellationToken);
        Assert.DoesNotContain(v.Itens, i => i.Id == "janela");
        Assert.DoesNotContain(o.VerificarJogo(Valorant, Foto()).Itens, i => i.Id.EndsWith("|janela", StringComparison.Ordinal));
    }

    private static readonly CataCarnica.Core.Jogos.JogoInstalado Valorant = new("VALORANT", CataCarnica.Core.Jogos.Loja.Riot, Exe, null);

    [Fact]
    public void Jogo_SemExe_NaoTemAjustes()
    {
        var j = new CataCarnica.Core.Jogos.JogoInstalado("Hollow Knight: Silksong", CataCarnica.Core.Jogos.Loja.Steam, null, @"D:\SteamLibrary\steamapps\common\Hollow Knight Silksong");
        Assert.Empty(Novo().VerificarJogo(j, Foto()).Itens);
    }

    [Fact]
    public async Task Aplicar_Mescla_PreferenciasDoWindows_SemPerderOutras()
    {
        _reg.Por(Colmeia.Usuario, OtimizadorJogos.ChaveGpuPrefs, OtimizadorJogos.NomeGlobalDx, ValorRegistro.DeTexto("VRROptimizeEnable=0;"));
        var o = Novo();
        var diario = new DiarioOtimizacao([]);
        var ct = TestContext.Current.CancellationToken;
        var r = await o.AplicarAsync(["janela"], Foto(), diario, null, ct);
        Assert.All(r, x => Assert.Equal(ResultadoAplicar.Aplicado, x.Resultado));
        Assert.Equal("VRROptimizeEnable=0;SwapEffectUpgradeEnable=1;",
            _reg.Ler(Colmeia.Usuario, OtimizadorJogos.ChaveGpuPrefs, OtimizadorJogos.NomeGlobalDx)!.Dados);

        // Por jogo: com a otimização global ligada, o jogo só precisa da placa de vídeo.
        var vj = o.VerificarJogo(Valorant, Foto());
        Assert.Equal(GrupoItem.Certo, vj.Itens.Single(i => i.Id.EndsWith("|janela", StringComparison.Ordinal)).Grupo);
        var gpu = vj.Itens.Single(i => i.Id.EndsWith("|gpu", StringComparison.Ordinal));
        Assert.Equal(GrupoItem.Corrigir, gpu.Grupo);
        var rj = await o.AplicarNoJogoAsync(Valorant, [gpu.Id], Foto(), diario, null, ct);
        Assert.Equal(ResultadoAplicar.Aplicado, rj.Single().Resultado);
        Assert.Equal("GpuPreference=2;", _reg.Ler(Colmeia.Usuario, OtimizadorJogos.ChaveGpuPrefs, Exe)!.Dados);
        Assert.Equal(2, diario.Mudancas.Count);

        // Desfazer só o jogo não mexe no ajuste do PC.
        await o.DesfazerAsync(diario, m => IdJogo.DoJogo(m.ItemId, Exe), ct);
        Assert.Null(_reg.Ler(Colmeia.Usuario, OtimizadorJogos.ChaveGpuPrefs, Exe));
        Assert.Single(diario.Mudancas);
    }

    [Fact]
    public async Task AplicarTudo_DepoisDesfazerTudo_VoltaExatamenteAoQueEra()
    {
        _reg.Por(Colmeia.Usuario, OtimizadorJogos.ChaveGameBar, "AutoGameModeEnabled", ValorRegistro.DeDword(0));
        _reg.Por(Colmeia.Usuario, OtimizadorJogos.ChaveGameDvr, "HistoricalCaptureEnabled", ValorRegistro.DeDword(1));
        _reg.Por(Colmeia.Usuario, OtimizadorJogos.ChaveGpuPrefs, OtimizadorJogos.NomeGlobalDx, ValorRegistro.DeTexto("VRROptimizeEnable=0;"));
        _planos.Ativo = OtimizadorJogos.PlanoEconomia;
        var antes = new Dictionary<string, ValorRegistro>(_reg.Valores);
        var o = Novo();
        var ct = TestContext.Current.CancellationToken;

        var v = await o.VerificarAsync(Foto(), ct);
        var ids = v.Grupo(GrupoItem.Corrigir).Select(i => i.Id).ToList();
        Assert.Equal(6, ids.Count); // inclui o aviso das teclas de aderência (padrão do Windows: ligado)
        var diario = new DiarioOtimizacao([]);
        var r = await o.AplicarAsync(ids, Foto(), diario, null, ct);
        Assert.All(r, x => Assert.Equal(ResultadoAplicar.Aplicado, x.Resultado));
        Assert.True((await o.VerificarAsync(Foto(), ct)).TudoCerto);
        Assert.Equal(75, _mon.Lista[0].HzAtual);

        var d = await o.DesfazerTudoAsync(diario, ct);

        Assert.All(d, x => Assert.Equal(ResultadoDesfazer.Voltou, x.Resultado));
        Assert.Empty(diario.Mudancas);
        Assert.Equal(antes.OrderBy(k => k.Key), _reg.Valores.OrderBy(k => k.Key));
        Assert.Equal(60, _mon.Lista[0].HzAtual);
        Assert.Equal(OtimizadorJogos.PlanoEconomia, _planos.Ativo);
    }

    [Fact]
    public async Task MudouDesdeAVerificacao_NaoMexe()
    {
        var o = Novo();
        var ct = TestContext.Current.CancellationToken;
        var v = await o.VerificarAsync(Foto(), ct);
        Assert.Equal(GrupoItem.Corrigir, Item(v, "janela").Grupo);
        _reg.Por(Colmeia.Usuario, OtimizadorJogos.ChaveGpuPrefs, OtimizadorJogos.NomeGlobalDx, ValorRegistro.DeTexto("SwapEffectUpgradeEnable=1;"));

        var diario = new DiarioOtimizacao([]);
        var r = await o.AplicarAsync(["janela"], Foto(), diario, null, ct);

        Assert.Equal(ResultadoAplicar.MudouDesdeVerificacao, r.Single().Resultado);
        Assert.Empty(diario.Mudancas);
    }

    [Fact]
    public async Task Desfazer_NaoPisaNoQueAPessoaMudouDepois()
    {
        _reg.Por(Colmeia.Usuario, OtimizadorJogos.ChaveGameBar, "AutoGameModeEnabled", ValorRegistro.DeDword(0));
        var o = Novo();
        var ct = TestContext.Current.CancellationToken;
        var diario = new DiarioOtimizacao([]);
        await o.AplicarAsync(["modo-jogo"], Foto(), diario, null, ct);
        _reg.Por(Colmeia.Usuario, OtimizadorJogos.ChaveGameBar, "AutoGameModeEnabled", ValorRegistro.DeDword(7));

        var d = await o.DesfazerTudoAsync(diario, ct);

        Assert.Equal(ResultadoDesfazer.MudouDepois, d.Single().Resultado);
        Assert.Equal(7, _reg.Ler(Colmeia.Usuario, OtimizadorJogos.ChaveGameBar, "AutoGameModeEnabled")!.ComoDword);
    }

    [Fact]
    public async Task Hags_SemAdmin_PedeAdmin_E_NaoEntraNoDiario()
    {
        _reg.Por(Colmeia.Maquina, OtimizadorJogos.ChaveHags, "HwSchMode", ValorRegistro.DeDword(1));
        _reg.NegarMaquina = true;
        var diario = new DiarioOtimizacao([]);
        var r = await Novo().AplicarAsync(["hags"], Foto(), diario, null, TestContext.Current.CancellationToken);

        Assert.Equal(ResultadoAplicar.PrecisaAdmin, r.Single().Resultado);
        Assert.Empty(diario.Mudancas);
    }

    [Fact]
    public async Task Diario_SobreviveAoFecharOApp()
    {
        using var pasta = new PastaTemporaria();
        var caminho = Path.Combine(pasta.Caminho, "otimizacao-jogos.json");
        var ct = TestContext.Current.CancellationToken;
        var diario = new DiarioOtimizacao([new("modo-jogo", TipoMudanca.Registro, "U|a|b", null, "D:1", Agora)]);

        await OtimizadorJogos.SalvarDiarioAsync(caminho, diario, ct);
        var lido = await OtimizadorJogos.CarregarDiarioAsync(caminho, ct);

        Assert.Equal(diario.Mudancas, lido.Mudancas);
        Assert.Empty((await OtimizadorJogos.CarregarDiarioAsync(Path.Combine(pasta.Caminho, "nao-existe.json"), ct)).Mudancas);
    }

    [Fact]
    public async Task Nvidia_EnergiaEVsyncForcado_AplicaEDesfaz_TexturaVemDesmarcada()
    {
        var nv = new NvidiaFalsa();
        nv.Globais[AjustesNvidia.EnergiaId] = AjustesNvidia.EnergiaPadrao;
        nv.Globais[AjustesNvidia.VsyncId] = AjustesNvidia.VsyncForcado;
        var o = new OtimizadorJogos(_reg, _mon, _planos, new RelogioFixo(Agora), nv);
        var ct = TestContext.Current.CancellationToken;

        var v = o.VerificarJogo(Valorant, Foto());
        ItemJogo Nv(string t) => v.Itens.Single(i => i.Id == IdJogo.Montar(Exe, t));
        Assert.Equal(GrupoItem.Corrigir, Nv("nv-energia").Grupo);
        Assert.True(Nv("nv-energia").MarcadoPorPadrao);
        Assert.Equal(GrupoItem.Corrigir, Nv("nv-vsync").Grupo);
        Assert.Equal(GrupoItem.Certo, Nv("nv-limite").Grupo);
        Assert.Equal(GrupoItem.Corrigir, Nv("nv-latencia").Grupo);
        Assert.False(Nv("nv-textura").MarcadoPorPadrao);
        Assert.Contains("VALORANT-Win64-Shipping.exe", nv.Exes);

        var diario = new DiarioOtimizacao([]);
        var ids = new[] { "nv-energia", "nv-vsync", "nv-textura" }.Select(t => IdJogo.Montar(Exe, t)).ToList();
        var r = await o.AplicarNoJogoAsync(Valorant, ids, Foto(), diario, null, ct);
        Assert.All(r, x => Assert.Equal(ResultadoAplicar.Aplicado, x.Resultado));
        Assert.Equal(AjustesNvidia.EnergiaMaximo, nv.Valores[AjustesNvidia.EnergiaId]);
        Assert.Equal(AjustesNvidia.VsyncDoJogo, nv.Valores[AjustesNvidia.VsyncId]);

        Assert.Equal(AjustesNvidia.VsyncForcado, nv.Globais[AjustesNvidia.VsyncId]);

        var d = await o.DesfazerTudoAsync(diario, ct);
        Assert.All(d, x => Assert.Equal(ResultadoDesfazer.Voltou, x.Resultado));
        Assert.Equal(AjustesNvidia.EnergiaPadrao, nv.Valores[AjustesNvidia.EnergiaId]);
        Assert.Equal(AjustesNvidia.VsyncForcado, nv.Valores[AjustesNvidia.VsyncId]);
        Assert.Equal(AjustesNvidia.TexturaQualidade, nv.Valores[AjustesNvidia.TexturaId]);
    }

    [Fact]
    public async Task Nvidia_SemAdmin_PedeAdmin_E_SemPlacaNvidia_NemAparece()
    {
        var nv = new NvidiaFalsa { Admin = false };
        var o = new OtimizadorJogos(_reg, _mon, _planos, new RelogioFixo(Agora), nv);
        var ct = TestContext.Current.CancellationToken;
        var r = await o.AplicarNoJogoAsync(Valorant, [IdJogo.Montar(Exe, "nv-energia")], Foto(), new DiarioOtimizacao([]), null, ct);
        Assert.Equal(ResultadoAplicar.PrecisaAdmin, r.Single().Resultado);

        var semNvidia = Foto() with { Placas = [new("AMD Radeon RX 7800 XT", PlacaVideo.Amd, 16L << 30, 1, null, null)] };
        Assert.DoesNotContain(o.VerificarJogo(Valorant, semNvidia).Itens, i => i.Id.Contains("|nv-", StringComparison.Ordinal));
        await Task.CompletedTask;
    }

    [Fact]
    public async Task ModoEficiencia_ViraVoceFaz_EfeitosVisuais_SaoGanhoPequeno()
    {
        _reg.Por(Colmeia.Maquina, OtimizadorJogos.ChaveModoEnergia, "ActiveOverlayAcPowerScheme", ValorRegistro.DeTexto(OtimizadorJogos.ModoEficiencia));
        var v = await Novo().VerificarAsync(Foto(), TestContext.Current.CancellationToken);
        Assert.Equal(GrupoItem.VoceFaz, Item(v, "modo-energia").Grupo);
        Assert.True(Item(v, "visual").GanhoPequeno);
    }

    [Fact]
    public async Task IntegridadeDeMemoria_NaoApareceNemDesliga_MasODesfazerAntigoReliga()
    {
        // FACEIT, Gamers Club e Vanguard podem exigir: o app não mexe mais (03/12).
        _reg.Por(Colmeia.Maquina, OtimizadorJogos.ChaveHvci, "Enabled", ValorRegistro.DeDword(1));
        var o = Novo();
        var ct = TestContext.Current.CancellationToken;
        var v = await o.VerificarAsync(Foto(), ct);
        Assert.DoesNotContain(v.Itens, i => i.Id == "hvci");
        await o.AplicarAsync(["hvci"], Foto(), new DiarioOtimizacao([]), null, ct);
        Assert.Equal(1, _reg.Ler(Colmeia.Maquina, OtimizadorJogos.ChaveHvci, "Enabled")!.ComoDword);

        // Diário de uma versão antiga que desligou: o "Desfazer tudo" ainda religa.
        _reg.Por(Colmeia.Maquina, OtimizadorJogos.ChaveHvci, "Enabled", ValorRegistro.DeDword(0));
        var antigo = new DiarioOtimizacao([new MudancaFeita("hvci", TipoMudanca.Registro, OtimizadorJogos.AlvoRegistro(Colmeia.Maquina, OtimizadorJogos.ChaveHvci, "Enabled"),
            ValorRegistro.DeDword(1).Serializar(), ValorRegistro.DeDword(0).Serializar(), DateTimeOffset.Now)]);
        await o.DesfazerTudoAsync(antigo, ct);
        Assert.Equal(1, _reg.Ler(Colmeia.Maquina, OtimizadorJogos.ChaveHvci, "Enabled")!.ComoDword);
    }

    [Fact]
    public async Task ProgramasPesados_FechaPeloApp_SemEntrarNoDiario()
    {
        var progs = new ProgramasFalsos();
        var o = new OtimizadorJogos(_reg, _mon, _planos, new RelogioFixo(Agora), programas: progs);
        var foto = Foto() with { Pesados = [new("Google Chrome", 2_600_000_000, "chrome"), new("Discord", 1_700_000_000, "Discord")] };
        var ct = TestContext.Current.CancellationToken;

        var item = Item(await o.VerificarAsync(foto, ct), "pesados");
        Assert.Equal(GrupoItem.Corrigir, item.Grupo);
        Assert.True(item.SemDesfazer);
        var diario = new DiarioOtimizacao([]);
        var r = await o.AplicarAsync(["pesados"], foto, diario, null, ct);

        Assert.Equal(ResultadoAplicar.Aplicado, r.Single().Resultado);
        Assert.Equal(["chrome", "Discord"], progs.Fechados);
        Assert.Empty(diario.Mudancas);
    }

    [Fact]
    public async Task ConfiguracaoAntiga_SemModoPartida_VemLigado()
    {
        using var pasta = new PastaTemporaria();
        var caminhos = new CataCarnica.Core.Common.CaminhosApp(pasta.Caminho);
        caminhos.GarantirPastas();
        await File.WriteAllTextAsync(caminhos.Configuracoes, "{\"Tema\": \"Sistema\", \"AmsiAtivo\": false}", TestContext.Current.CancellationToken);
        using var repo = new CataCarnica.Core.History.RepositorioLocal(caminhos, new RelogioFixo(Agora));
        Assert.True((await repo.CarregarConfiguracoesAsync(TestContext.Current.CancellationToken)).ModoPartida);
    }

    [Fact]
    public void PreferenciasDx_LeEEscreve()
    {
        var m = PreferenciasDx.Ler(" GpuPreference=2; SwapEffectUpgradeEnable=1 ;lixo;");
        Assert.Equal("2", m["GpuPreference"]);
        Assert.Equal("1", m["SwapEffectUpgradeEnable"]);
        Assert.Equal(2, m.Count);
        Assert.Equal("GpuPreference=2;SwapEffectUpgradeEnable=1;", PreferenciasDx.Escrever(m));
    }
}
