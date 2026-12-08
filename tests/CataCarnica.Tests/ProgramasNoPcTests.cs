using CataCarnica.Core.Common;
using CataCarnica.Core.Diagnostics;
using CataCarnica.Core.Scanning;
using CataCarnica.Core.Scanning.Programas;
using CataCarnica.Core.Scanning.Proprio;

namespace CataCarnica.Tests;

/// <summary>Pedido de 03/12: extensões do navegador, "Programas no PC", travamentos no Início e o registro do app. Dados inventados.</summary>
public class ProgramasNoPcTests
{
    private static readonly AmbientePastas Pastas = new(
        @"C:\Windows", @"C:\Users\Dev", @"C:\Users\Dev\AppData\Local\Temp", @"C:\Users\Dev\AppData\Roaming", @"C:\Users\Dev\AppData\Local",
        @"C:\Users\Dev\Downloads", @"C:\ProgramData", @"C:\Users\Public", @"C:\Program Files", @"C:\Program Files (x86)");

    private static AnalisadorProgramas Analisador() => new(Pastas, ListaServidores.Vazia, ListaCertificados.Vazia, _ => false);

    private static AnaliseExe Exe(string caminho, EstadoAssinatura sig, string? quem = null, EstadoItem estado = EstadoItem.SemDeteccaoLocal) =>
        new(caminho, Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(caminho))), estado, null, estado == EstadoItem.DeteccaoLocal ? "MalwareBazaar" : null, sig, quem, []);

    // ---------------- Extensões ----------------
    [Fact]
    public void Extensao_chromium_le_nome_traduzido_loja_e_todos_os_sites()
    {
        const string manifesto = """
            { "name": "__MSG_appName__", "version": "1.2", "update_url": "https://clients2.google.com/service/update2/crx",
              "host_permissions": ["<all_urls>"], "chrome_settings_overrides": { "search_provider": { "name": "X" } } }
            """;
        var e = LeitorExtensoes.Chromium("Chrome", "Perfil 1", new string('a', 32), manifesto, @"C:\x", k => k == "appName" ? "Cupons Grátis" : null)!;
        Assert.Equal("Cupons Grátis", e.Nome);
        Assert.True(e.DaLoja);
        Assert.True(e.TodosOsSites);
        Assert.True(e.TrocaBusca);
        Assert.Equal("Leitor", LeitorExtensoes.Mensagem("""{ "appName": { "message": "Leitor" } }""", "APPNAME"));
        Assert.Null(LeitorExtensoes.Chromium("Chrome", "p", "id", "{ não é json", @"C:\x", _ => null));
    }

    [Fact]
    public void Extensao_forcada_por_politica_ou_fora_da_loja_com_acesso_total_aparece()
    {
        var limpa = new ExtensaoNavegador("Chrome", "Perfil principal", "a", "uBlock Origin", "1", true, false, false, true, false, @"C:\a");
        var forcada = limpa with { Id = "b", Nome = "Easy PDF Converter Search", DaLoja = false, PorPolitica = true, TrocaBusca = true, TodosOsSites = false };
        var fora = limpa with { Id = "c", Nome = "Cupons Grátis Brasil", DaLoja = false };
        var dev = limpa with { Id = "d", Nome = "Minha extensão", DaLoja = false, Desempacotada = true };
        var achados = AnalisadorExtensoes.Avaliar([limpa, forcada, fora, dev], _ => false);
        Assert.Equal(2, achados.Count);
        var f = Assert.Single(achados, a => a.Nome.StartsWith("Easy", StringComparison.Ordinal));
        Assert.Equal(GravidadeAchado.Indesejado, f.Gravidade);
        Assert.Contains("regra do Windows", f.Frase, StringComparison.Ordinal);
        Assert.Equal(TipoAlvo.Extensao, f.Tipo);
        Assert.Equal(GravidadeAchado.Suspeito, Assert.Single(achados, a => a.Nome.StartsWith("Cupons", StringComparison.Ordinal)).Gravidade);
        Assert.Empty(AnalisadorExtensoes.Avaliar([forcada], c => c == AnalisadorExtensoes.ChaveExtensao(forcada)));
    }

    [Fact]
    public void Extensoes_do_firefox_ignoram_as_do_proprio_firefox()
    {
        const string json = """
            { "addons": [
              { "id": "a@b", "type": "extension", "location": "app-profile", "version": "2", "defaultLocale": { "name": "Tradutor" },
                "sourceURI": "https://addons.mozilla.org/x.xpi", "userPermissions": { "origins": ["<all_urls>"] } },
              { "id": "pictureinpicture@mozilla.org", "type": "extension", "location": "app-builtin", "defaultLocale": { "name": "PiP" } },
              { "id": "tema@x", "type": "theme", "location": "app-profile" } ] }
            """;
        var e = Assert.Single(LeitorExtensoes.Firefox("default", json, @"C:\ff"));
        Assert.Equal("Tradutor", e.Nome);
        Assert.True(e.DaLoja);
        Assert.True(e.TodosOsSites);
    }

    // ---------------- Programas no PC ----------------
    [Fact]
    public void Abertos_recebem_selo_e_juntam_processos_do_mesmo_exe()
    {
        const string chrome = @"C:\Program Files\Google\Chrome\Application\chrome.exe";
        const string svchost = @"C:\Windows\System32\svchost.exe";
        const string stoat = @"C:\Program Files\Stoat\stoat-desktop.exe";
        const string helper = @"C:\Users\Dev\AppData\Local\Temp\WindowsUpdateHelper.exe";
        var processos = new List<ProcessoAberto>
        {
            new(1, "chrome", chrome, true, 2, []) { Memoria = 1_000 },
            new(2, "chrome", chrome, false, 2, []) { Memoria = 1_000 },
            new(3, "svchost", svchost, false, 0, []),
            new(4, "stoat-desktop", stoat, true, 0, []),
            new(5, "WindowsUpdateHelper", helper, false, 38, []),
        };
        var analises = new Dictionary<string, AnaliseExe>
        {
            [chrome] = Exe(chrome, EstadoAssinatura.Valida, "Google LLC"),
            [svchost] = Exe(svchost, EstadoAssinatura.CatalogoWindows),
            [stoat] = Exe(stoat, EstadoAssinatura.SemAssinatura),
            [helper] = Exe(helper, EstadoAssinatura.SemAssinatura),
        };
        var info = new Dictionary<string, InfoArquivo>
        {
            [chrome] = new("Google Chrome", "Google LLC", "Google Chrome"),
            [stoat] = new("Stoat", null, null),
        };
        var linhas = InventarioProgramas.Abertos(processos, Analisador(), c => analises.GetValueOrDefault(c), c => info.GetValueOrDefault(c), Pastas, _ => false);

        Assert.Equal(4, linhas.Count);
        Assert.Equal(SeloPrograma.Suspeito, linhas[0].Selo); // o que preocupa vem primeiro
        Assert.Contains("38%", linhas[0].Frase, StringComparison.Ordinal);
        var c = Assert.Single(linhas, l => l.Caminho == chrome);
        Assert.Equal((SeloPrograma.Confiavel, 2, 2_000L, "Google Chrome"), (c.Selo, c.Quantidade, c.Memoria, c.Nome));
        Assert.Equal("Navegador de internet · Google LLC · assinado.", c.Frase);
        Assert.Equal(SeloPrograma.DoWindows, Assert.Single(linhas, l => l.Caminho == svchost).Selo);
        var d = Assert.Single(linhas, l => l.Caminho == stoat);
        Assert.Equal(SeloPrograma.Desconhecido, d.Selo);
        Assert.Contains("\"Stoat\"", d.Frase, StringComparison.Ordinal);
        Assert.Contains("sem assinatura", d.Frase, StringComparison.Ordinal);

        // Ignorado pelo usuário: deixa de pedir atenção.
        var ign = InventarioProgramas.Abertos(processos, Analisador(), x => analises.GetValueOrDefault(x), x => info.GetValueOrDefault(x), Pastas, k => k == d.Chave);
        Assert.Equal(SeloPrograma.Confiavel, Assert.Single(ign, l => l.Caminho == stoat).Selo);
    }

    [Fact]
    public void Inicializacao_avisa_que_antitrapaca_impede_o_jogo_e_virus_da_lista()
    {
        const string vgc = @"C:\Program Files\Riot Vanguard\vgc.exe";
        const string upd = @"C:\Users\Dev\AppData\Roaming\SysHelper\upd.exe";
        var itens = new List<ItemInicializacao>
        {
            new("servico|vgc", TipoInicializacao.Servico, "vgc", $"\"{vgc}\"", vgc, "vgc", null, true),
            new("tarefa|SysHelperUpdate", TipoInicializacao.Tarefa, "SysHelperUpdate", upd, upd, @"\SysHelperUpdate"),
        };
        var analises = new Dictionary<string, AnaliseExe>
        {
            [vgc] = Exe(vgc, EstadoAssinatura.Valida, "Riot Games, Inc."),
            [upd] = Exe(upd, EstadoAssinatura.SemAssinatura, null, EstadoItem.DeteccaoLocal),
        };
        var linhas = InventarioProgramas.Inicializacao(itens, Analisador(), c => analises.GetValueOrDefault(c), _ => null, Pastas, _ => false);
        Assert.Equal(SeloPrograma.Virus, linhas[0].Selo);
        Assert.Equal("Tarefa agendada \"SysHelperUpdate\"", linhas[0].Nome);
        var v = linhas[1];
        Assert.Equal(SeloPrograma.Confiavel, v.Selo);
        Assert.Equal("o VALORANT", v.AntiTrapacaDe);
        Assert.Contains("Tirar impede o VALORANT de abrir", v.Frase, StringComparison.Ordinal);
        Assert.Equal("Serviço do Windows", v.Onde);
    }

    [Fact]
    public void VirusTotal_muda_o_selo_do_desconhecido()
    {
        var l = new LinhaPrograma("k", "x", SeloPrograma.Desconhecido, "Sem descrição · sem empresa · sem assinatura.", "Downloads", []);
        Assert.Equal(SeloPrograma.Virus, InventarioProgramas.ComVirusTotal(l, 9, 72).Selo);
        Assert.Equal(SeloPrograma.Suspeito, InventarioProgramas.ComVirusTotal(l, 2, 72).Selo);
        var limpo = InventarioProgramas.ComVirusTotal(l, 0, 72);
        Assert.Equal(SeloPrograma.Desconhecido, limpo.Selo);
        Assert.EndsWith("nenhum de 72 antivírus acusa.", limpo.Frase, StringComparison.Ordinal);
        Assert.Contains("nunca viu", InventarioProgramas.NuncaVisto(l).Frase, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("vgc.exe", "o VALORANT")]
    [InlineData(@"C:\Program Files\EasyAntiCheat\EasyAntiCheat.exe", "jogos com Easy Anti-Cheat")]
    [InlineData("BEService", "jogos com BattlEye")]
    [InlineData("FACEITService", "as partidas do FACEIT")]
    [InlineData("steam.exe", null)]
    public void Antitrapacas_conhecidos(string nome, string? jogo) => Assert.Equal(jogo, InventarioProgramas.AntiTrapaca(nome));

    // ---------------- Antitrapaças: o app não mexe ----------------
    [Theory]
    [InlineData(@"C:\Program Files\Riot Vanguard\vgc.exe", "Riot Games, Inc.", "Riot Vanguard")]
    [InlineData(@"C:\Program Files\FACEIT AC\faceitservice.exe", "FACEIT LIMITED", "FACEIT")]
    [InlineData(@"C:\Program Files (x86)\Gamers Club Anti-Cheat\GCAC.exe", "Gamers Club Ltda", "Gamers Club")]
    [InlineData(@"C:\Program Files (x86)\EasyAntiCheat\EasyAntiCheat.exe", "Epic Games Inc.", "Easy Anti-Cheat")]
    [InlineData(@"C:\Program Files (x86)\Common Files\BattlEye\BEService.exe", "BattlEye Innovations e.K.", "BattlEye")]
    public void Antitrapaca_assinado_pela_empresa_e_reconhecido(string caminho, string quem, string nome) =>
        Assert.Equal(nome, Antitrapacas.De(caminho, true, quem)?.Nome);

    [Fact]
    public void Mesmo_nome_sem_a_assinatura_certa_continua_sendo_verificado()
    {
        Assert.Null(Antitrapacas.De(@"C:\Users\Dev\AppData\Roaming\vgc.exe", true, "Empresa Qualquer Ltda"));
        Assert.Null(Antitrapacas.De(@"C:\Program Files\Riot Vanguard\vgc.exe", false, null));
        Assert.Null(Antitrapacas.De(@"C:\Program Files\Steam\steam.exe", true, "Valve Corp."));
    }

    [Theory]
    [InlineData("vgc", true)]
    [InlineData("FACEIT.exe", true)]
    [InlineData("GCAC", true)]
    [InlineData("steamwebhelper", true)]
    [InlineData("RiotClientServices", true)]
    [InlineData("EpicGamesLauncher", true)]
    [InlineData("chrome", false)]
    [InlineData("obs64", false)]
    public void Modo_partida_nunca_fecha_antitrapaca_nem_quem_abre_os_jogos(string processo, bool nunca) =>
        Assert.Equal(nunca, Antitrapacas.NuncaFechar(processo));

    [Fact]
    public void Antitrapaca_nao_vira_achado_e_fica_protegido_na_tela()
    {
        const string vgc = @"C:\Program Files\Riot Vanguard\vgc.exe";
        const string gc = @"C:\Users\Dev\AppData\Local\Programs\gamers-club-anti-cheat\GCAC.exe";
        var analises = new Dictionary<string, AnaliseExe>
        {
            [vgc] = Exe(vgc, EstadoAssinatura.Valida, "Riot Games, Inc.", EstadoItem.DeteccaoLocal), // mesmo se uma lista acusar
            [gc] = Exe(gc, EstadoAssinatura.Valida, "Gamers Club Ltda"),
        };
        var processos = new List<ProcessoAberto> { new(1, "vgc", vgc, false, 0, []), new(2, "GCAC", gc, false, 40, []) };
        Assert.Empty(Analisador().Processos(processos, c => analises.GetValueOrDefault(c)));
        var itens = new List<ItemInicializacao> { new("servico|vgc", TipoInicializacao.Servico, "vgc", vgc, vgc, "vgc", null, true) };
        Assert.Empty(Analisador().Inicializacao(itens, c => analises.GetValueOrDefault(c)));

        var linhas = InventarioProgramas.Abertos(processos, Analisador(), c => analises.GetValueOrDefault(c), _ => null, Pastas, _ => false);
        Assert.All(linhas, l => Assert.True(l.Protegido));
        Assert.All(linhas, l => Assert.Equal(SeloPrograma.Confiavel, l.Selo));
        Assert.Contains("Antitrapaça (Gamers Club)", Assert.Single(linhas, l => l.Caminho == gc).Frase, StringComparison.Ordinal);
        Assert.True(InventarioProgramas.Inicializacao(itens, Analisador(), c => analises.GetValueOrDefault(c), _ => null, Pastas, _ => false)[0].Protegido);
    }

    // ---------------- Travamentos (Início) ----------------
    [Fact]
    public void Uma_tela_azul_com_varios_eventos_conta_uma_vez()
    {
        var t0 = new DateTimeOffset(2026, 11, 30, 21, 0, 0, TimeSpan.Zero);
        var eventos = new List<EventoSistema>
        {
            new("System", "Microsoft-Windows-Kernel-Power", 41, t0, null, null),
            new("System", "Microsoft-Windows-WER-SystemErrorReporting", 1001, t0.AddMinutes(2), null, null),
            new("System", "EventLog", 6008, t0.AddMinutes(1), null, null),
            new("Application", "Application Error", 1000, t0.AddHours(5), null, "discord.exe"), // app que fechou: não conta
            new("System", "Display", 4101, t0.AddDays(1), null, null),
        };
        var t = AgrupadorEventos.Travamentos(eventos);
        Assert.Equal(2, t.Count);
        Assert.Equal("Tela azul", AgrupadorEventos.Grupo(t[0]));
    }

    // ---------------- Registro do app ----------------
    [Fact]
    public void Registro_troca_o_nome_de_usuario_e_guarda_erros_com_a_pilha()
    {
        var pasta = Path.Combine(Path.GetTempPath(), "cc-registro-" + Guid.NewGuid().ToString("N"));
        try
        {
            RegistroApp.Iniciar(pasta, @"C:\Users\Fulano", "Fulano");
            Assert.Equal(@"%USERPROFILE%\Downloads\a.exe", RegistroApp.Sanitizar(@"C:\Users\Fulano\Downloads\a.exe"));
            Assert.Equal(@"D:\Users\%USERNAME%\x", RegistroApp.Sanitizar(@"D:\Users\Fulano\x"));
            RegistroApp.Info(@"Abriu C:\Users\Fulano\Desktop");
            RegistroApp.Esconder("chave-secreta-123");
            RegistroApp.Info("erro com chave-secreta-123 e ghp_abcdefghijklmnopqrstuvwxyz0123456789");
            try
            {
                throw new InvalidOperationException("falhou em C:\\Users\\Fulano\\x");
            }
            catch (InvalidOperationException ex)
            {
                RegistroApp.Erro("Lista de vírus", ex);
            }

            var linhas = RegistroApp.Ler();
            Assert.Contains(linhas, l => l.Contains(@"%USERPROFILE%\Desktop", StringComparison.Ordinal));
            Assert.DoesNotContain(linhas, l => l.Contains("Fulano", StringComparison.Ordinal));
            Assert.DoesNotContain(linhas, l => l.Contains("chave-secreta", StringComparison.Ordinal) || l.Contains("ghp_", StringComparison.Ordinal));
            Assert.Contains(linhas, l => l.Contains("[segredo] e [segredo]", StringComparison.Ordinal));
            Assert.Equal(1, RegistroFiltro.ContarErros(linhas));
            var erros = RegistroFiltro.SoErros(linhas);
            Assert.True(erros.Count >= 2); // a linha do erro e a pilha
            Assert.Contains("InvalidOperationException", erros[0], StringComparison.Ordinal);
        }
        finally
        {
            RegistroApp.Iniciar(Path.Combine(pasta, "fim"));
            Directory.Delete(pasta, true);
        }
    }
}
