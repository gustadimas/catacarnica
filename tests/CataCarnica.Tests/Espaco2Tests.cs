using CataCarnica.Core.Storage;

namespace CataCarnica.Tests;

public sealed class Espaco2Tests
{
    private static readonly DateTime Agora = new(2026, 12, 7, 12, 0, 0, DateTimeKind.Utc);

    private static PastasConhecidas Pastas() => new(
        @"C:\Windows",
        [@"C:\Program Files", @"C:\Program Files (x86)", @"C:\Users\Dev\AppData\Local"],
        [@"C:\Users\Dev\Documents", @"C:\Users\Dev\Downloads", @"C:\Users\Dev\Videos"],
        [@"C:\Users\Dev\AppData\Local\Temp", @"C:\Windows\Temp"],
        [@"D:\SteamLibrary", @"C:\Riot Games"]);

    private static string Expandir(string p) => p
        .Replace("%WINDIR%", @"C:\Windows", StringComparison.Ordinal)
        .Replace("%TEMP%", @"C:\Users\Dev\AppData\Local\Temp", StringComparison.Ordinal)
        .Replace("%LOCALAPPDATA%", @"C:\Users\Dev\AppData\Local", StringComparison.Ordinal)
        .Replace("%PROGRAMDATA%", @"C:\ProgramData", StringComparison.Ordinal)
        .Replace("%PROGRAMFILES(X86)%", @"C:\Program Files (x86)", StringComparison.Ordinal)
        .Replace("%USERPROFILE%", @"C:\Users\Dev", StringComparison.Ordinal);

    private static ArquivoLido A(string caminho, long tamanho, int diasEscrita = 400, int? diasAcesso = null, ulong id = 0)
    {
        var i = caminho.LastIndexOf('\\');
        return new ArquivoLido(caminho[..i], caminho[(i + 1)..], tamanho, Agora.AddDays(-diasEscrita), Agora.AddDays(-(diasAcesso ?? diasEscrita)), id);
    }

    [Theory]
    [InlineData(@"C:\$Recycle.Bin\S-1-5-21", CategoriaDisco.Lixeira)]
    [InlineData(@"D:\$Recycle.Bin", CategoriaDisco.Lixeira)]
    [InlineData(@"C:\Windows\Temp\x", CategoriaDisco.Temporarios)]
    [InlineData(@"C:\Users\Dev\AppData\Local\Temp", CategoriaDisco.Temporarios)]
    [InlineData(@"D:\SteamLibrary\steamapps\common\Counter-Strike Global Offensive", CategoriaDisco.Jogos)]
    [InlineData(@"C:\Windows\System32", CategoriaDisco.Sistema)]
    [InlineData(@"C:\System Volume Information", CategoriaDisco.Sistema)]
    [InlineData(@"C:\", CategoriaDisco.Sistema)]
    [InlineData(@"C:\Users\Dev\Videos\Capturas", CategoriaDisco.SeusArquivos)]
    [InlineData(@"C:\Users\Dev\AppData\Local\Discord", CategoriaDisco.Programas)]
    [InlineData(@"C:\Program Files\Adobe", CategoriaDisco.Programas)]
    [InlineData(@"E:\Backups", CategoriaDisco.Outros)]
    [InlineData(@"C:\WindowsApps2", CategoriaDisco.Outros)]
    public void Categoria_de_cada_pasta(string pasta, CategoriaDisco esperado) =>
        Assert.Equal(esperado, new MapaCategorias(Pastas()).Categoria(pasta));

    [Fact]
    public void Dentro_nao_confunde_prefixo() 
    {
        Assert.True(MapaCategorias.Dentro(@"C:\Windows\Temp", @"C:\Windows"));
        Assert.True(MapaCategorias.Dentro(@"c:\windows", @"C:\Windows"));
        Assert.False(MapaCategorias.Dentro(@"C:\WindowsOld", @"C:\Windows"));
        Assert.True(MapaCategorias.Dentro(@"C:\Qualquer", @"C:\"));
        Assert.False(MapaCategorias.Dentro(@"C:\x", string.Empty));
    }

    [Fact]
    public void Padrao_com_asterisco_vale_para_qualquer_perfil()
    {
        var p = new PadraoPasta(@"C:\Users\Dev\AppData\Local\Google\Chrome\User Data\*\Cache\");
        Assert.True(p.Contem(@"C:\Users\Dev\AppData\Local\Google\Chrome\User Data\Default\Cache"));
        Assert.True(p.Contem(@"C:\Users\Dev\AppData\Local\Google\Chrome\User Data\Profile 2\Cache\Cache_Data"));
        Assert.False(p.Contem(@"C:\Users\Dev\AppData\Local\Google\Chrome\User Data\Default\Local Storage"));
        Assert.False(p.Contem(@"C:\Users\Dev\AppData\Local\Google\Chrome\User Data"));
        Assert.False(p.EhOArquivo(@"C:\Users\Dev\AppData\Local\Google\Chrome\User Data\Default\Cache"));
        Assert.True(new PadraoPasta(@"C:\Windows\MEMORY.DMP").EhOArquivo(@"c:\windows\memory.dmp"));
    }

    [Fact]
    public void Catalogo_tem_ids_unicos_e_marcados_conforme_o_combinado()
    {
        var t = CatalogoLimpeza.Todas;
        Assert.Equal(t.Count, t.Select(s => s.Id).Distinct().Count());
        Assert.All(t.Where(s => s.Id is "win-temp" or "user-temp" or "wu" or "do" or "erros" or "navegadores" or "lancadores" or "miniaturas"), s => Assert.True(s.Marcado));
        Assert.All(t.Where(s => s.Id is "shaders" or "prefetch" or "instaladores" or "lixeira"), s => Assert.False(s.Marcado));
        Assert.Contains("não deixa o PC mais rápido", t.Single(s => s.Id == "prefetch").Nota, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(DestinoLimpeza.Lixeira, t.Single(s => s.Id == "instaladores").Destino);
        Assert.All(t, s => Assert.False(string.IsNullOrWhiteSpace(s.OQueE + s.SeApagar + s.Fonte)));
    }

    [Fact]
    public void Soma_por_disco_e_categoria_em_todos_os_discos()
    {
        var a = new AgregadorEspaco(Pastas(), CatalogoLimpeza.Todas, Expandir, [@"D:\SteamLibrary\steamapps\common\CS2"], Agora);
        a.Adicionar(A(@"C:\Windows\System32\ntoskrnl.exe", 100));
        a.Adicionar(A(@"C:\pagefile.sys", 1000));
        a.Adicionar(A(@"C:\Users\Dev\Documents\tcc.docx", 50));
        a.Adicionar(A(@"D:\SteamLibrary\steamapps\common\CS2\game\pak01.vpk", 7000));
        a.Adicionar(A(@"d:\Fotos\1.jpg", 30));
        Assert.Equal(1100, a.PorDisco["C:"][(int)CategoriaDisco.Sistema]);
        Assert.Equal(50, a.PorDisco["C:"][(int)CategoriaDisco.SeusArquivos]);
        Assert.Equal(7000, a.PorDisco["D:"][(int)CategoriaDisco.Jogos]);
        Assert.Equal(30, a.PorDisco["D:"][(int)CategoriaDisco.Outros]);
        Assert.Equal(7000, a.TamanhoPastas[@"D:\SteamLibrary\steamapps\common\CS2"]);
        Assert.Equal(7000, a.PrimeirosNiveis[@"D:\SteamLibrary"]);
        Assert.Equal(7000, a.PrimeirosNiveis[@"D:\SteamLibrary\steamapps"]);
        Assert.Equal(5, a.Arquivos);
    }

    [Fact]
    public void Sugestoes_respeitam_idade_extensao_e_arquivo_exato()
    {
        var a = new AgregadorEspaco(Pastas(), CatalogoLimpeza.Todas, Expandir, [], Agora);
        a.Adicionar(A(@"C:\Users\Dev\AppData\Local\Temp\velho.tmp", 10, diasEscrita: 5));
        a.Adicionar(A(@"C:\Users\Dev\AppData\Local\Temp\sub\novo.tmp", 20, diasEscrita: 0)); // de hoje: fica
        a.Adicionar(A(@"C:\Windows\Prefetch\CS2.EXE-1234.pf", 3));
        a.Adicionar(A(@"C:\Windows\Prefetch\Layout.ini", 4)); // não é .pf
        a.Adicionar(A(@"C:\Windows\MEMORY.DMP", 800));
        a.Adicionar(A(@"C:\Users\Dev\AppData\Local\Google\Chrome\User Data\Default\Cache\Cache_Data\f_0001", 70));
        a.Adicionar(A(@"C:\Users\Dev\Downloads\setup.exe", 500, diasEscrita: 60));
        a.Adicionar(A(@"C:\Users\Dev\Downloads\recente.msi", 500, diasEscrita: 2)); // menos de 30 dias
        a.Adicionar(A(@"C:\Users\Dev\Downloads\Projeto\build.exe", 500, diasEscrita: 60)); // não está direto em Downloads
        a.Adicionar(A(@"C:\Users\Dev\Downloads\foto.jpg", 500, diasEscrita: 60)); // não é instalador

        long B(string id) => a.Sugestoes.Single(s => s.Sugestao.Id == id).Bytes;
        Assert.Equal(10, B("user-temp"));
        Assert.Equal(3, B("prefetch"));
        Assert.Equal(800, B("erros"));
        Assert.Equal(70, B("navegadores"));
        Assert.Equal(500, B("instaladores"));
        Assert.Equal([@"C:\Users\Dev\Downloads\setup.exe"], a.Sugestoes.Single(s => s.Sugestao.Id == "instaladores").Caminhos);
    }

    [Fact]
    public void Limpador_do_Windows_usa_o_maior_e_definir_zera()
    {
        var c = new ContagemSugestao(CatalogoLimpeza.Todas.Single(s => s.Id == "wu"), []);
        c.SomarLimpadorWindows(300);
        c.SomarLimpadorWindows(100);
        Assert.Equal(300, c.Bytes);
        c.Definir(0, 0);
        Assert.Equal(0, c.Bytes);
    }

    [Fact]
    public void Candidatos_so_nas_pastas_da_pessoa_e_outros_discos()
    {
        const long Mb = 1L << 20;
        var a = new AgregadorEspaco(Pastas(), [], Expandir, [], Agora);
        a.Adicionar(A(@"C:\Users\Dev\Videos\aula.mp4", 900 * Mb, diasEscrita: 400, id: 1));
        a.Adicionar(A(@"E:\Backup\aula.mp4", 900 * Mb, diasEscrita: 400, id: 2));
        a.Adicionar(A(@"C:\Windows\Installer\x.msi", 900 * Mb, id: 3)); // sistema
        a.Adicionar(A(@"D:\SteamLibrary\steamapps\common\X\a.pak", 900 * Mb, id: 4)); // jogo
        a.Adicionar(A(@"E:\Projetos\node_modules\pacote\a.bin", 900 * Mb, id: 5)); // node_modules
        a.Adicionar(A(@"E:\Projetos\.git\objects\pack.pack", 900 * Mb, id: 6)); // pasta com ponto
        a.Adicionar(A(@"C:\Users\Dev\Documents\recente.iso", 900 * Mb, diasEscrita: 400, diasAcesso: 10, id: 7)); // aberto há pouco
        a.Adicionar(A(@"C:\Users\Dev\Documents\pequeno.txt", 10, id: 8)); // pequeno demais

        var g = Assert.Single(a.GruposPorTamanho());
        Assert.Equal([1UL, 2UL, 7UL], g.Select(c => c.Id).Order());
        Assert.Equal([1UL, 2UL], a.Esquecidos.Select(e => e.Id).Order());
    }

    [Fact]
    public void Mesmo_arquivo_por_dois_caminhos_nao_e_repetido()
    {
        const long Mb = 1L << 20;
        var a = new AgregadorEspaco(Pastas(), [], Expandir, [], Agora);
        a.Adicionar(A(@"C:\Users\Dev\Documents\a.bin", 5 * Mb, id: 9));
        a.Adicionar(A(@"C:\Users\Dev\Documents\link.bin", 5 * Mb, id: 9)); // hard link
        Assert.Empty(a.GruposPorTamanho());
    }

    [Fact]
    public void Achador_confirma_com_hash_completo_e_ordena_pelo_que_sobra()
    {
        ArquivoCandidato C(string p, long t) => new(p, t, Agora, Agora, 0);
        var porTamanho = new List<List<ArquivoCandidato>>
        {
            new() { C(@"C:\a\1.bin", 10), C(@"C:\b\1.bin", 10), C(@"C:\c\1.bin", 10) },
            new() { C(@"C:\x\grande.iso", 1000), C(@"C:\y\grande.iso", 1000), C(@"C:\z\parecido.iso", 1000), C(@"C:\w\sumiu.iso", 1000) },
        };
        var parcial = new Dictionary<string, string?>
        {
            [@"C:\a\1.bin"] = "p1", [@"C:\b\1.bin"] = "p1", [@"C:\c\1.bin"] = "p1",
            [@"C:\x\grande.iso"] = "p2", [@"C:\y\grande.iso"] = "p2", [@"C:\z\parecido.iso"] = "p2", [@"C:\w\sumiu.iso"] = null,
        };
        var completo = new Dictionary<string, string?>
        {
            [@"C:\a\1.bin"] = "h1", [@"C:\b\1.bin"] = "h1", [@"C:\c\1.bin"] = "h1",
            [@"C:\x\grande.iso"] = "h2", [@"C:\y\grande.iso"] = "h2", [@"C:\z\parecido.iso"] = "h3",
        };
        var r = AchadorRepetidos.Achar(porTamanho, p => parcial[p], p => completo[p], CancellationToken.None);
        Assert.Equal(2, r.Count);
        Assert.Equal(1000, r[0].Sobra);
        Assert.Equal([@"C:\x\grande.iso", @"C:\y\grande.iso"], r[0].Copias.Select(c => c.Caminho));
        Assert.Equal(20, r[1].Sobra);
    }

    [Fact]
    public void Achador_para_quando_cancelado()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.Throws<OperationCanceledException>(() =>
            AchadorRepetidos.Achar([[new(@"C:\a", 1, Agora, Agora, 0), new(@"C:\b", 1, Agora, Agora, 0)]], _ => "x", _ => "x", cts.Token));
    }
}

public sealed class PastasMaioresTests
{
    [Fact]
    public void Sem_pasta_dentro_de_outra()
    {
        var a = new AgregadorEspaco(new PastasConhecidas(@"C:\Windows", [], [], [], []), [], p => p, [], DateTime.UtcNow);
        void F(string c, long t)
        {
            var i = c.LastIndexOf('\\');
            a.Adicionar(new ArquivoLido(c[..i], c[(i + 1)..], t, DateTime.UtcNow, DateTime.UtcNow, 0));
        }

        F(@"C:\Users\Dev\Videos\Capturas\a.mp4", 500);
        F(@"C:\Users\Dev\Downloads\b.zip", 300);
        F(@"E:\Filmes\c.mkv", 400); // direto no 1º nível
        F(@"C:\pagefile.sys", 900); // arquivo na raiz não é pasta
        var p = a.PastasMaiores(10);
        Assert.Equal([(@"C:\Users\Dev\Videos", 500L), (@"E:\Filmes", 400L), (@"C:\Users\Dev\Downloads", 300L)], p);
    }

    [Fact]
    public void Ajustar_ao_usado_completa_outros_e_nunca_passa_do_usado()
    {
        const long G = 1L << 30;
        // Jogos, Programas, SeusArquivos, Sistema, Temporarios, Lixeira, Outros
        var (c, ex) = AgregadorEspaco.AjustarAoUsado([10 * G, 0, 0, 0, 0, 0, 2 * G], 15 * G);
        Assert.Equal(0, ex);
        Assert.Equal(5 * G, c[(int)CategoriaDisco.Outros]);

        // Caso do disco F: de um amigo: Jogos 1,29 TiB + Outros 1,74 TiB com 1,57 TiB usados.
        const long T = 1L << 40;
        (c, ex) = AgregadorEspaco.AjustarAoUsado([(long)(1.29 * T), 0, 0, 0, 0, 0, (long)(1.74 * T)], (long)(1.57 * T));
        Assert.True(ex > 0);
        Assert.Equal((long)(1.29 * T), c[(int)CategoriaDisco.Jogos]);
        Assert.Equal((long)(1.57 * T) - (long)(1.29 * T), c[(int)CategoriaDisco.Outros]);
        Assert.Equal((long)(1.57 * T), c.Sum());

        // Só as categorias já passam do usado: Outros zera e o resto encolhe junto.
        (c, _) = AgregadorEspaco.AjustarAoUsado([8 * G, 4 * G, 0, 0, 0, 0, G], 6 * G);
        Assert.Equal(0, c[(int)CategoriaDisco.Outros]);
        Assert.Equal(4 * G, c[(int)CategoriaDisco.Jogos]);
        Assert.Equal(2 * G, c[(int)CategoriaDisco.Programas]);
    }
}
