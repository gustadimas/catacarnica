using CataCarnica.Core.Storage;

namespace CataCarnica.Tests;

internal sealed class EnumeradorFalso(Dictionary<string, List<EntradaDisco>> arvore) : IEnumeradorDisco
{
    public bool ForneceAlocadoEIdentidade => true;

    public IEnumerable<EntradaDisco> ListarFilhos(string pasta) =>
        arvore.TryGetValue(pasta, out var l) ? l : throw new UnauthorizedAccessException();

    public IdentidadeArquivo? LerIdentidade(string caminho) => null;
}

internal sealed class SondaFalsa(params string[] existentes) : ISondaArquivos
{
    private readonly HashSet<string> _e = new(existentes.Select(x => x.Replace('\\', '/')), StringComparer.OrdinalIgnoreCase);

    public bool ExisteArquivo(string caminho) => _e.Contains(caminho.Replace('\\', '/'));

    public bool ExistePasta(string caminho) => _e.Contains(caminho.Replace('\\', '/'));
}

internal sealed class VolumesFalsos(long livre) : IVolumes
{
    public long Livre { get; set; } = livre;

    public IReadOnlyList<VolumeInfo> Listar() => [Ler("/")!];

    public VolumeInfo? Ler(string raiz) => new(raiz, "Teste", "ext4", "Fixa", true, 100_000, Livre, Livre);
}

public class ArmazenamentoTests
{
    [Fact]
    public void Ranking_tamanhos_conhecidos_logico_e_alocado()
    {
        using var t = new PastaTemporaria();
        t.Arquivo("a/grande.bin", 300_000);
        t.Arquivo("a/b/medio.bin", 120_000);
        t.Arquivo("c/pequeno.bin", 5_000);
        t.Arquivo("c/vazio.bin", 0);
        var r = new AnalisadorDisco(new EnumeradorGerenciado()).Analisar([t.Caminho], null, CancellationToken.None);
        Assert.Equal(425_000, r.TotalLogico);
        Assert.Equal(4, r.Arquivos);
        Assert.False(r.AlocadoDisponivel);
        Assert.Null(r.TotalAlocado);
        Assert.Equal("grande.bin", Path.GetFileName(r.MaioresArquivos[0].Caminho));
        Assert.Equal("medio.bin", Path.GetFileName(r.MaioresArquivos[1].Caminho));
        var pastaA = r.MaioresPastas[0];
        Assert.Equal("a", Path.GetFileName(pastaA.Caminho));
        Assert.Equal(420_000, pastaA.TamanhoLogico);
        Assert.Equal(2, pastaA.Arquivos);
        Assert.True(r.EstimativaIncerta);
    }

    [Fact]
    public void Links_nao_seguidos_e_cancelamento()
    {
        using var t = new PastaTemporaria();
        using var fora = new PastaTemporaria();
        fora.Arquivo("enorme.bin", 500_000);
        t.Arquivo("x/1.bin", 10);
        var link = EnumeradorAlvosTests.TentarLink(Path.Combine(t.Caminho, "x", "atalho"), fora.Caminho);
        var r = new AnalisadorDisco(new EnumeradorGerenciado()).Analisar([t.Caminho], null, CancellationToken.None);
        Assert.Equal(10, r.TotalLogico);
        if (link)
        {
            Assert.Contains(r.Ignorados, i => i.Motivo.Contains("não seguido", StringComparison.Ordinal));
            Assert.True(r.CoberturaParcial);
        }

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var c = new AnalisadorDisco(new EnumeradorGerenciado()).Analisar([t.Caminho], null, cts.Token);
        Assert.True(c.Cancelada);
    }

    [Fact]
    public void Hard_links_contados_uma_vez_e_alocado_esparso()
    {
        var raiz = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "fx-falso"));
        Directory.CreateDirectory(raiz);
        try
        {
            var agora = DateTime.UtcNow;
            var arvore = new Dictionary<string, List<EntradaDisco>>
            {
                [raiz] =
                [
                    new(Path.Combine(raiz, "link1.bin"), false, 1_000_000, 1_003_520, 0x20, 0, agora, 7, "ID-1"),
                    new(Path.Combine(raiz, "link2.bin"), false, 1_000_000, 1_003_520, 0x20, 0, agora, 7, "ID-1"),
                    new(Path.Combine(raiz, "esparso.vhd"), false, 1L << 30, 65_536, AtributosArquivo.Sparse, 0, agora, 7, "ID-2"),
                    new(Path.Combine(raiz, "nuvem.docx"), false, 9_000_000, 0, AtributosArquivo.RecallOnDataAccess, 0, agora, 7, "ID-3"),
                    new(Path.Combine(raiz, "negada"), true, 0, 0, AtributosArquivo.Directory, 0, agora, 7, "ID-4"),
                ],
            };
            var r = new AnalisadorDisco(new EnumeradorFalso(arvore)).Analisar([raiz], null, CancellationToken.None);
            Assert.Equal(1, r.HardLinksDeduplicados);
            Assert.Equal(1_000_000 + (1L << 30), r.TotalLogico);
            Assert.Equal(1_003_520 + 65_536, r.TotalAlocado);
            Assert.Contains(r.Ignorados, i => i.Motivo.Contains("nuvem", StringComparison.Ordinal));
            Assert.Contains(r.Ignorados, i => i.Motivo == "Acesso negado");
            Assert.Equal("esparso.vhd", Path.GetFileName(r.MaioresArquivos[1].Caminho));
            Assert.True(r.EstimativaIncerta);
        }
        finally
        {
            Directory.Delete(raiz);
        }
    }

    private static ClassificadorLimpeza Classificador(string perfil, string temp, ISondaArquivos sonda) =>
        new(new AmbienteLimpeza(Path.GetFullPath(Path.Combine(perfil, "..", "Windows")), [Path.GetFullPath(Path.Combine(perfil, "..", "Program Files"))], Path.GetFullPath(Path.Combine(perfil, "..", "ProgramData")),
            perfil, temp, Path.Combine(perfil, "AppData", "Local"), [Path.Combine(perfil, "Documents")]), sonda);

    [Fact]
    public void Unity_Library_so_com_evidencia()
    {
        var proj = Path.Combine("/u", "proj");
        var sonda = new SondaFalsa(Path.Combine(proj, "Assets"), Path.Combine(proj, "ProjectSettings", "ProjectVersion.txt"));
        var c = Classificador("/home/dev", "/home/dev/tmp", sonda);
        var r = c.Classificar(Path.Combine(proj, "Library"), true, AtributosArquivo.Directory, DateTime.UtcNow, DateTime.UtcNow);
        Assert.Equal(CategoriaLimpeza.RevisarAntes, r.Categoria);
        Assert.Contains("reimporta", r.CustoRegeneracao!, StringComparison.Ordinal);
        var outra = c.Classificar(Path.Combine("/u", "outra", "Library"), true, AtributosArquivo.Directory, DateTime.UtcNow, DateTime.UtcNow);
        Assert.Equal(CategoriaLimpeza.SemRecomendacao, outra.Categoria);
        Assert.Equal(CategoriaLimpeza.CandidatoLimpeza, c.Classificar(Path.Combine(proj, "Logs"), true, AtributosArquivo.Directory, DateTime.UtcNow, DateTime.UtcNow).Categoria);
        Assert.False(c.Classificar(Path.Combine(proj, "Assets"), true, AtributosArquivo.Directory, DateTime.UtcNow, DateTime.UtcNow).Categoria == CategoriaLimpeza.CandidatoLimpeza);
    }

    [Fact]
    public void Regras_de_temporario_protegidos_e_revisar()
    {
        var c = Classificador("/home/dev", "/home/dev/tmp", new SondaFalsa());
        var agora = new DateTime(2026, 11, 26, 0, 0, 0, DateTimeKind.Utc);
        Assert.Equal(CategoriaLimpeza.CandidatoLimpeza, c.Classificar("/home/dev/tmp/x.log", false, 0, agora.AddDays(-30), agora).Categoria);
        Assert.Equal(CategoriaLimpeza.RevisarAntes, c.Classificar("/home/dev/tmp/x.log", false, 0, agora.AddDays(-1), agora).Categoria);
        Assert.Equal(CategoriaLimpeza.RevisarAntes, c.Classificar("/home/dev/Downloads/jogo.iso", false, 0, agora.AddDays(-400), agora).Categoria);
        Assert.Equal(CategoriaLimpeza.Protegido, c.Classificar("/home/dev/Saved Games/x", true, AtributosArquivo.Directory, agora, agora).Categoria);
        Assert.Equal(CategoriaLimpeza.Protegido, c.Classificar("/home/dev/Documents", true, AtributosArquivo.Directory, agora, agora).Categoria);
        Assert.Equal(CategoriaLimpeza.Protegido, c.Classificar(Path.GetFullPath("/home/Program Files/app/x.dll"), false, 0, agora, agora).Categoria);
        Assert.Equal(CategoriaLimpeza.Protegido, c.Classificar("/pagefile.sys", false, 0, agora, agora).Categoria);
        Assert.Equal(CategoriaLimpeza.GerenciarNoApp, c.Classificar("/d/SteamLibrary/steamapps/common/Jogo", true, AtributosArquivo.Directory, agora, agora).Categoria);
        Assert.Equal(CategoriaLimpeza.GerenciarNoApp, c.Classificar("/home/dev/OneDrive/a.docx", false, AtributosArquivo.RecallOnDataAccess, agora, agora).Categoria);
        Assert.Equal(CategoriaLimpeza.SemRecomendacao, c.Classificar("/home/dev/projeto/dados.csv", false, 0, agora, agora).Categoria);
    }

    [Fact]
    public void Previa_conta_pai_e_filho_uma_vez_e_bloqueia_protegidos()
    {
        var livre = new Recomendacao(CategoriaLimpeza.CandidatoLimpeza, "r", "e");
        var prot = new Recomendacao(CategoriaLimpeza.Protegido, "Sistema", "e");
        var app = new Recomendacao(CategoriaLimpeza.GerenciarNoApp, "Launcher", "e", RotaOficial: "Abra o launcher");
        var previa = PlanejadorExclusao.Planejar(ModoExclusao.Lixeira,
        [
            new AlvoExclusao("/x/pasta/filho.bin", false, 10, null, livre),
            new AlvoExclusao("/x/pasta", true, 100, null, livre),
            new AlvoExclusao("/x/sys", true, 5, null, prot),
            new AlvoExclusao("/x/steam", true, 5, null, app),
            new AlvoExclusao("/x/nuvem.bin", false, 5, new IdentidadeArquivo(null, null, 5, DateTime.UtcNow, AtributosArquivo.RecallOnOpen), livre),
        ]);
        Assert.Single(previa.Alvos);
        Assert.Equal(100, previa.BytesEstimados);
        Assert.Equal(4, previa.Bloqueados.Count);
        Assert.Contains(previa.Bloqueados, b => b.Motivo.Contains("contado uma vez", StringComparison.Ordinal));
        Assert.Contains(previa.Bloqueados, b => b.Motivo.Contains("Abra o launcher", StringComparison.Ordinal));
        Assert.Contains("Lixeira", previa.Consequencia, StringComparison.Ordinal);

        var semLixeira = PlanejadorExclusao.Planejar(ModoExclusao.Lixeira, [new AlvoExclusao("/x/a", false, 1, null, livre)], _ => (false, "volume de rede"));
        Assert.Empty(semLixeira.Alvos);
        Assert.Empty(PlanejadorExclusao.Planejar(ModoExclusao.Permanente, []).Alvos);
    }

    [Fact]
    public async Task Exclusao_permanente_revalida_e_preserva_alterados()
    {
        using var t = new PastaTemporaria();
        var a = t.Arquivo("lixo/a.tmp", 1000);
        var b = t.Arquivo("lixo/b.tmp", 2000);
        var c = t.Arquivo("lixo/sub/c.tmp", 3000);
        var enumr = new EnumeradorGerenciado();
        var livre = new Recomendacao(CategoriaLimpeza.CandidatoLimpeza, "r", "e");
        var idA = enumr.LerIdentidade(a);
        var idB = enumr.LerIdentidade(b);
        var previa = PlanejadorExclusao.Planejar(ModoExclusao.Permanente,
        [
            new AlvoExclusao(a, false, 1000, idA, livre),
            new AlvoExclusao(b, false, 2000, idB, livre),
            new AlvoExclusao(Path.Combine(t.Caminho, "lixo", "sub"), true, 3000, enumr.LerIdentidade(Path.Combine(t.Caminho, "lixo", "sub")), livre),
        ]);
        File.WriteAllBytes(b, new byte[2500]);
        var vols = new VolumesFalsos(5000);
        var svc = new ServicoLimpeza(enumr, vols, null);
        var rel = await svc.ExecutarAsync(previa, CancellationToken.None);
        Assert.False(File.Exists(a));
        Assert.True(File.Exists(b));
        Assert.False(Directory.Exists(Path.Combine(t.Caminho, "lixo", "sub")));
        Assert.False(File.Exists(c));
        Assert.Equal(ResultadoExclusaoItem.ExcluidoPermanentemente, rel.Itens.Single(i => i.Caminho == a).Resultado);
        Assert.Equal(ResultadoExclusaoItem.MudouDesdeAnalise, rel.Itens.Single(i => i.Caminho == b).Resultado);
        Assert.Equal(4000, rel.BytesExcluidos);
        Assert.Equal(0, rel.BytesParaLixeira);
    }

    [Fact]
    public async Task Exclusao_cancelada_preserva_e_link_nao_apaga_alvo()
    {
        using var t = new PastaTemporaria();
        using var fora = new PastaTemporaria();
        var precioso = fora.Arquivo("precioso.txt", 10);
        var pasta = t.Pasta("apagar");
        t.Arquivo("apagar/x.bin", 10);
        var temLink = EnumeradorAlvosTests.TentarLink(Path.Combine(pasta, "link"), fora.Caminho);
        var enumr = new EnumeradorGerenciado();
        var livre = new Recomendacao(CategoriaLimpeza.RevisarAntes, "r", "e");
        var previa = PlanejadorExclusao.Planejar(ModoExclusao.Permanente, [new AlvoExclusao(pasta, true, 10, enumr.LerIdentidade(pasta), livre)]);

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var cancelado = await new ServicoLimpeza(enumr, new VolumesFalsos(0), null).ExecutarAsync(previa, cts.Token);
        Assert.Equal(ResultadoExclusaoItem.Cancelado, Assert.Single(cancelado.Itens).Resultado);
        Assert.True(Directory.Exists(pasta));

        var rel = await new ServicoLimpeza(enumr, new VolumesFalsos(0), null).ExecutarAsync(previa, CancellationToken.None);
        Assert.True(File.Exists(precioso));
        if (temLink)
        {
            Assert.False(Directory.Exists(pasta));
        }

        Assert.Equal(ResultadoExclusaoItem.ExcluidoPermanentemente, Assert.Single(rel.Itens).Resultado);
    }

    [Fact]
    public void Somente_leitura_e_preservado()
    {
        using var t = new PastaTemporaria();
        var a = t.Arquivo("ro.bin", 10);
        File.SetAttributes(a, FileAttributes.ReadOnly);
        var r = ExclusaoPermanente.Excluir(new AlvoExclusao(a, false, 10, null, new Recomendacao(CategoriaLimpeza.RevisarAntes, "r", "e")), CancellationToken.None);
        Assert.Equal(ResultadoExclusaoItem.Ignorado, r.Resultado);
        Assert.True(File.Exists(a));
    }

    [Fact]
    public void Relatorio_separa_lixeira_de_espaco_medido()
    {
        var rel = new RelatorioExclusao(ModoExclusao.Lixeira,
            [new RegistroExclusao("a", ResultadoExclusaoItem.EnviadoParaLixeira, 500, null), new RegistroExclusao("b", ResultadoExclusaoItem.ExcluidoPermanentementeInesperado, 100, null)],
            new Dictionary<string, long?> { ["C:\\"] = 1000 }, new Dictionary<string, long?> { ["C:\\"] = 1100 }, DateTimeOffset.Now);
        Assert.Equal(500, rel.BytesParaLixeira);
        Assert.Equal(100, rel.SaldoMedido("C:\\"));
        Assert.True(rel.HouveExclusaoPermanenteInesperada);
    }
}
