namespace CataCarnica.Core.Storage;

public enum CategoriaLimpeza
{
    SemRecomendacao,
    CandidatoLimpeza,
    RevisarAntes,
    GerenciarNoApp,
    Protegido,
}

public sealed record Recomendacao(
    CategoriaLimpeza Categoria,
    string Regra,
    string Evidencia,
    string? Efeito = null,
    string? CustoRegeneracao = null,
    string? RotaOficial = null)
{
    public bool PermiteExclusao => Categoria is CategoriaLimpeza.CandidatoLimpeza or CategoriaLimpeza.RevisarAntes or CategoriaLimpeza.SemRecomendacao;

    public static string Rotulo(CategoriaLimpeza c) => c switch
    {
        CategoriaLimpeza.CandidatoLimpeza => "Candidato à limpeza",
        CategoriaLimpeza.RevisarAntes => "Revisar antes",
        CategoriaLimpeza.GerenciarNoApp => "Gerenciar no aplicativo de origem",
        CategoriaLimpeza.Protegido => "Protegido",
        _ => "Sem recomendação",
    };
}

/// <summary>Consulta à árvore de arquivos para evidências (substituível em teste).</summary>
public interface ISondaArquivos
{
    bool ExisteArquivo(string caminho);

    bool ExistePasta(string caminho);
}

public sealed class SondaArquivosSistema : ISondaArquivos
{
    public static readonly SondaArquivosSistema Instancia = new();

    public bool ExisteArquivo(string caminho) => File.Exists(caminho);

    public bool ExistePasta(string caminho) => Directory.Exists(caminho);
}

public sealed record AmbienteLimpeza(
    string? PastaWindows,
    IReadOnlyList<string> ProgramFiles,
    string? ProgramData,
    string? PerfilUsuario,
    string? Temp,
    string? LocalAppData,
    IReadOnlyList<string> PastasConhecidas)
{
    public static AmbienteLimpeza DoSistema()
    {
        static string? P(Environment.SpecialFolder f)
        {
            var s = Environment.GetFolderPath(f);
            return string.IsNullOrEmpty(s) ? null : s;
        }

        var pf = new[] { P(Environment.SpecialFolder.ProgramFiles), P(Environment.SpecialFolder.ProgramFilesX86) }
            .Where(x => x is not null).Select(x => x!).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var conhecidas = new[]
        {
            Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.MyPictures, Environment.SpecialFolder.MyMusic,
            Environment.SpecialFolder.MyVideos, Environment.SpecialFolder.Desktop,
        }.Select(P).Where(x => x is not null).Select(x => x!).ToList();
        if (P(Environment.SpecialFolder.UserProfile) is { } perfil)
        {
            conhecidas.Add(Path.Combine(perfil, "Downloads"));
        }

        return new AmbienteLimpeza(P(Environment.SpecialFolder.Windows), pf, P(Environment.SpecialFolder.CommonApplicationData),
            P(Environment.SpecialFolder.UserProfile), Path.GetTempPath(), P(Environment.SpecialFolder.LocalApplicationData), conhecidas);
    }
}

/// <summary>
/// Regras locais e explicáveis (docs/research/E §4.5). Idade, tamanho e extensão isolados só levam a "Revisar antes".
/// A recomendação nunca seleciona itens automaticamente.
/// </summary>
public sealed class ClassificadorLimpeza
{
    private static readonly string[] ExtensoesRevisar =
        [".iso", ".zip", ".7z", ".rar", ".msi", ".exe", ".img", ".vhd", ".vhdx", ".mp4", ".mkv", ".mov", ".avi", ".bak", ".tar", ".gz", ".dmp"];

    private static readonly string[] NomesSistema = ["pagefile.sys", "hiberfil.sys", "swapfile.sys", "DumpStack.log.tmp"];

    private readonly AmbienteLimpeza _amb;
    private readonly ISondaArquivos _sonda;
    private readonly int _diasTemp;

    public ClassificadorLimpeza(AmbienteLimpeza ambiente, ISondaArquivos? sonda = null, int diasTemporario = 7)
    {
        _amb = ambiente ?? throw new ArgumentNullException(nameof(ambiente));
        _sonda = sonda ?? SondaArquivosSistema.Instancia;
        _diasTemp = diasTemporario;
    }

    public Recomendacao Classificar(string caminho, bool ehPasta, uint atributos, DateTime ultimaEscritaUtc, DateTime agoraUtc)
    {
        ArgumentNullException.ThrowIfNull(caminho);
        var nome = Path.GetFileName(caminho.TrimEnd('\\', '/'));
        var pai = Path.GetDirectoryName(caminho.TrimEnd('\\', '/'));

        if (AtributosArquivo.EhPlaceholderNuvem(atributos))
        {
            return new(CategoriaLimpeza.GerenciarNoApp, "Arquivo na nuvem", "Atributos de placeholder (sem conteúdo local completo)",
                "Excluir aqui apagaria também na nuvem.", RotaOficial: "Use \"Liberar espaço\" no OneDrive ou no aplicativo de sincronização.");
        }

        if (EhRaiz(caminho))
        {
            return Protegido("Raiz de volume", "O caminho é a raiz da unidade.");
        }

        if (NomesSistema.Contains(nome, StringComparer.OrdinalIgnoreCase) || Contem(caminho, "$Recycle.Bin") || Contem(caminho, "System Volume Information")
            || Contem(caminho, @"\Recovery") || ((atributos & AtributosArquivo.System) != 0 && (atributos & AtributosArquivo.Hidden) != 0))
        {
            return Protegido("Gerenciado pelo Windows", "Arquivo ou pasta de sistema (Lixeira, paginação, hibernação, restauração).",
                "ms-settings:storagesense");
        }

        if (string.Equals(nome, "Windows.old", StringComparison.OrdinalIgnoreCase) && pai is not null && EhRaiz(pai))
        {
            return new(CategoriaLimpeza.GerenciarNoApp, "Instalação anterior do Windows", "Pasta Windows.old na raiz do volume",
                "Remova por Configurações > Armazenamento > Recomendações de limpeza.", RotaOficial: "ms-settings:storagerecommendations");
        }

        if (SobAlguma(caminho, [_amb.PastaWindows, _amb.ProgramData, .. _amb.ProgramFiles]))
        {
            return Protegido("Pasta do sistema ou de programas", "Fica sob Windows, Arquivos de Programas ou ProgramData.",
                "Desinstale programas por Configurações > Aplicativos.");
        }

        if (Contem(caminho, @"\Saved Games") || Contem(caminho, @"\My Games"))
        {
            return Protegido("Saves de jogos", "Pasta de jogos salvos.");
        }

        if (_amb.PerfilUsuario is { } perfil && (Igual(caminho, perfil) || _amb.PastasConhecidas.Any(k => Igual(caminho, k))))
        {
            return Protegido("Pasta pessoal inteira", "Pasta conhecida do usuário (não é excluída como um todo).");
        }

        if (Contem(caminho, @"\steamapps") || Contem(caminho, @"\Epic Games") || Contem(caminho, @"\XboxGames")
            || Contem(caminho, @"\WindowsApps") || Contem(caminho, @"\GOG Galaxy\Games"))
        {
            return new(CategoriaLimpeza.GerenciarNoApp, "Jogo ou aplicativo gerenciado", "Pasta de launcher de jogos ou da Microsoft Store",
                "Desinstale ou mova pelo launcher para não corromper a instalação.", RotaOficial: "Abra o launcher do jogo.");
        }

        if (EhCacheNavegador(caminho))
        {
            return new(CategoriaLimpeza.GerenciarNoApp, "Cache de navegador", "Pasta de cache de perfil de navegador",
                "Limpe pelo próprio navegador (Configurações > Privacidade).", RotaOficial: "Configurações do navegador");
        }

        if (ehPasta && pai is not null)
        {
            if (string.Equals(nome, "Library", StringComparison.Ordinal) && EhProjetoUnity(pai))
            {
                return new(CategoriaLimpeza.RevisarAntes, "Cache Unity (Library)",
                    "Assets/ e ProjectSettings/ProjectVersion.txt encontrados ao lado",
                    "Cache regenerável do projeto Unity. Feche o Editor antes.",
                    "Reabrir o projeto reimporta todos os assets (pode levar muito tempo).");
            }

            if ((nome is "Temp" or "Logs" or "obj") && EhProjetoUnity(pai))
            {
                var bloqueado = string.Equals(nome, "Temp", StringComparison.Ordinal) && _sonda.ExisteArquivo(Path.Combine(caminho, "UnityLockfile"));
                return bloqueado
                    ? new(CategoriaLimpeza.RevisarAntes, "Temp do Unity com Editor aberto", "Temp/UnityLockfile presente", "Feche o Editor antes.")
                    : new(CategoriaLimpeza.CandidatoLimpeza, $"Pasta gerada do Unity ({nome})", "Projeto Unity identificado ao lado", "Recriada pelo Editor.");
            }

            if (string.Equals(nome, "node_modules", StringComparison.Ordinal) && _sonda.ExisteArquivo(Path.Combine(pai, "package.json")))
            {
                return new(CategoriaLimpeza.RevisarAntes, "Dependências Node.js", "package.json ao lado",
                    "Restaurável com npm/pnpm/yarn install.", "Download e instalação das dependências.");
            }

            if ((nome is "bin" or "obj") && TemProjetoDotNet(pai))
            {
                return new(CategoriaLimpeza.CandidatoLimpeza, $"Saída de build .NET ({nome})", "Arquivo de projeto .NET ao lado",
                    "Recriada no próximo build.", "Tempo de compilação.");
            }
        }

        if (_amb.Temp is { } temp && Sob(caminho, temp) && !Igual(caminho, temp))
        {
            var dias = (agoraUtc - ultimaEscritaUtc).TotalDays;
            return dias > _diasTemp
                ? new(CategoriaLimpeza.CandidatoLimpeza, "Temporário do usuário", $"Em %TEMP% e sem modificação há {(int)dias} dias",
                    "Arquivos temporários antigos normalmente não são mais usados.")
                : new(CategoriaLimpeza.RevisarAntes, "Temporário recente", $"Em %TEMP%, modificado há {(int)Math.Max(dias, 0)} dias",
                    "Pode estar em uso por um programa aberto.");
        }

        if (string.Equals(nome, "Library", StringComparison.Ordinal))
        {
            return new(CategoriaLimpeza.SemRecomendacao, "Pasta Library sem evidência de projeto", "Nome isolado não é evidência suficiente");
        }

        var ext = Path.GetExtension(nome);
        if (!ehPasta && ExtensoesRevisar.Contains(ext, StringComparer.OrdinalIgnoreCase))
        {
            return new(CategoriaLimpeza.RevisarAntes, "Arquivo pessoal grande", $"Extensão {ext.ToLowerInvariant()} (instalador, imagem, compactado, vídeo ou backup)",
                "Confirme se ainda precisa dele. Tamanho e extensão sozinhos não indicam lixo.");
        }

        return new(CategoriaLimpeza.SemRecomendacao, "Sem regra aplicável", "Nenhuma regra documentada identificou este item");
    }

    private bool EhProjetoUnity(string pasta) =>
        _sonda.ExistePasta(Path.Combine(pasta, "Assets"))
        && _sonda.ExisteArquivo(Path.Combine(pasta, "ProjectSettings", "ProjectVersion.txt"));

    private static bool TemProjetoDotNet(string pasta)
    {
        try
        {
            return Directory.Exists(pasta) && Directory.EnumerateFiles(pasta, "*.*proj").Any(f =>
                f.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".fsproj", StringComparison.OrdinalIgnoreCase)
                || f.EndsWith(".vbproj", StringComparison.OrdinalIgnoreCase));
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool EhCacheNavegador(string c) =>
        (Contem(c, @"\Google\Chrome\User Data") || Contem(c, @"\Microsoft\Edge\User Data") || Contem(c, @"\BraveSoftware\Brave-Browser\User Data"))
            && (Contem(c, @"\Cache") || Contem(c, @"\Code Cache"))
        || (Contem(c, @"\Mozilla\Firefox\Profiles") && Contem(c, @"\cache2"));

    private static Recomendacao Protegido(string regra, string evidencia, string? rota = null) =>
        new(CategoriaLimpeza.Protegido, regra, evidencia, "Exclusão indisponível neste aplicativo.", RotaOficial: rota);

    private static bool EhRaiz(string caminho)
    {
        var raiz = Path.GetPathRoot(caminho);
        return raiz is not null && string.Equals(caminho.TrimEnd('\\', '/'), raiz.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
    }

    private static string N(string c) => c.Replace('/', '\\').TrimEnd('\\');

    private static bool Contem(string caminho, string trecho) =>
        (N(caminho) + "\\").Contains(trecho.Replace('/', '\\') + (trecho.EndsWith('\\') ? string.Empty : "\\"), StringComparison.OrdinalIgnoreCase)
        || N(caminho).EndsWith(trecho.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    internal static bool Igual(string a, string b) => string.Equals(N(a), N(b), StringComparison.OrdinalIgnoreCase);

    internal static bool Sob(string caminho, string raiz) =>
        (N(caminho) + "\\").StartsWith(N(raiz) + "\\", StringComparison.OrdinalIgnoreCase);

    private static bool SobAlguma(string caminho, IEnumerable<string?> raizes) => raizes.Any(r => r is not null && Sob(caminho, r));
}
