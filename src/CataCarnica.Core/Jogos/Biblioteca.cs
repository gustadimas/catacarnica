using System.Text.Json;
using System.Text.RegularExpressions;

namespace CataCarnica.Core.Jogos;

public enum Loja
{
    Steam,
    Epic,
    Riot,
    EA,
    Ubisoft,
    BattleNet,
    GOG,
    Windows,
    Manual,
}

/// <summary>Um jogo achado no PC. <see cref="Exe"/> nulo = não deu para saber qual executável é o jogo.</summary>
public sealed record JogoInstalado(string Nome, Loja Loja, string? Exe, string? Pasta)
{
    /// <summary>Identidade do jogo (o mesmo jogo achado em duas fontes vira uma linha só).</summary>
    public string Chave => (Exe ?? "pasta:" + Pasta ?? Nome).ToLowerInvariant();

    public string? NomeExe => Exe is null ? null : CaminhoWin.Arquivo(Exe);

    /// <summary>Número do jogo na loja (Steam: appid), quando a loja diz. Usado para ler a última vez que foi jogado.</summary>
    public string? IdLoja { get; init; }

    public static string RotuloLoja(Loja l) => l switch
    {
        Loja.BattleNet => "Battle.net",
        Loja.EA => "EA app",
        Loja.Windows => "Windows",
        Loja.Manual => "adicionado por você",
        _ => l.ToString(),
    };
}

/// <summary>Caminhos do Windows tratados igual em qualquer sistema (os testes rodam no Linux).</summary>
public static class CaminhoWin
{
    public static string Arquivo(string caminho)
    {
        ArgumentNullException.ThrowIfNull(caminho);
        var t = caminho.TrimEnd('\\', '/');
        return t[(t.LastIndexOfAny(['\\', '/']) + 1)..];
    }

    /// <summary>A pasta de um caminho (tudo antes da última barra).</summary>
    public static string Pasta(string caminho)
    {
        ArgumentNullException.ThrowIfNull(caminho);
        var i = caminho.LastIndexOfAny(['\\', '/']);
        return i <= 0 ? caminho : caminho[..i];
    }

    public static string Juntar(string pasta, string relativo)
    {
        ArgumentNullException.ThrowIfNull(pasta);
        ArgumentNullException.ThrowIfNull(relativo);
        var sep = pasta.Contains('\\', StringComparison.Ordinal) || !pasta.Contains('/', StringComparison.Ordinal) ? '\\' : '/';
        return pasta.TrimEnd('\\', '/') + sep + relativo.Replace(sep == '\\' ? '/' : '\\', sep).TrimStart(sep);
    }
}

/// <summary>Leitores dos arquivos que as lojas deixam no PC (texto puro; nada é executado).</summary>
public static partial class LeitoresLojas
{
    [GeneratedRegex("\"(?<k>[^\"]+)\"\\s+\"(?<v>[^\"]*)\"", RegexOptions.CultureInvariant)]
    private static partial Regex RePar();

    /// <summary>Pastas de biblioteca do Steam em libraryfolders.vdf ("path" "D:\\SteamLibrary").</summary>
    public static IReadOnlyList<string> BibliotecasSteam(string vdf)
    {
        ArgumentNullException.ThrowIfNull(vdf);
        return RePar().Matches(vdf)
            .Where(m => m.Groups["k"].Value.Equals("path", StringComparison.OrdinalIgnoreCase))
            .Select(m => m.Groups["v"].Value.Replace(@"\\", @"\", StringComparison.Ordinal))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>Nome e pasta do jogo num appmanifest_*.acf.</summary>
    public static (string Nome, string Pasta)? ManifestoSteam(string acf)
    {
        ArgumentNullException.ThrowIfNull(acf);
        string? nome = null, pasta = null;
        foreach (Match m in RePar().Matches(acf))
        {
            if (nome is null && m.Groups["k"].Value.Equals("name", StringComparison.OrdinalIgnoreCase))
            {
                nome = m.Groups["v"].Value;
            }
            else if (pasta is null && m.Groups["k"].Value.Equals("installdir", StringComparison.OrdinalIgnoreCase))
            {
                pasta = m.Groups["v"].Value;
            }
        }

        return nome is { Length: > 0 } && pasta is { Length: > 0 } ? (nome, pasta) : null;
    }

    /// <summary>
    /// Última vez que cada jogo foi aberto pelo Steam, do localconfig.vdf da conta ("apps" › "&lt;appid&gt;" › "LastPlayed",
    /// em segundos desde 1970). O Prefetch do Windows não serve para todos: fica vazio com o SysMain desligado e só pega
    /// o .exe exato (feedback de 09/12: "último uso desconhecido" nos jogos do Steam).
    /// </summary>
    public static Dictionary<string, DateTime> UltimasJogadasSteam(string localconfig)
    {
        ArgumentNullException.ThrowIfNull(localconfig);
        var r = new Dictionary<string, DateTime>(StringComparer.Ordinal);
        var pilha = new List<string>();
        string? chave = null;
        var i = 0;
        while (i < localconfig.Length)
        {
            var c = localconfig[i];
            if (c == '"')
            {
                var fim = i + 1;
                var sb = new System.Text.StringBuilder();
                while (fim < localconfig.Length && localconfig[fim] != '"')
                {
                    if (localconfig[fim] == '\\' && fim + 1 < localconfig.Length)
                    {
                        fim++;
                    }

                    sb.Append(localconfig[fim]);
                    fim++;
                }

                i = fim + 1;
                var texto = sb.ToString();
                if (chave is null)
                {
                    chave = texto;
                    continue;
                }

                // Par chave/valor: LastPlayed dentro de apps › <appid>.
                if (chave.Equals("LastPlayed", StringComparison.OrdinalIgnoreCase) && pilha.Count >= 2
                    && pilha[^2].Equals("apps", StringComparison.OrdinalIgnoreCase)
                    && long.TryParse(texto, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var seg) && seg > 0)
                {
                    var quando = DateTimeOffset.FromUnixTimeSeconds(seg).UtcDateTime;
                    if (!r.TryGetValue(pilha[^1], out var antes) || quando > antes)
                    {
                        r[pilha[^1]] = quando;
                    }
                }

                chave = null;
            }
            else if (c == '{')
            {
                pilha.Add(chave ?? string.Empty);
                chave = null;
                i++;
            }
            else if (c == '}')
            {
                if (pilha.Count > 0)
                {
                    pilha.RemoveAt(pilha.Count - 1);
                }

                chave = null;
                i++;
            }
            else
            {
                i++;
            }
        }

        return r;
    }

    /// <summary>Último uso de um jogo: o mais recente entre o Prefetch de qualquer .exe da pasta dele e o que a loja diz.</summary>
    public static DateTime? UltimoUso(IEnumerable<string> nomesExe, IReadOnlyDictionary<string, DateTime> prefetch, DateTime? daLoja)
    {
        ArgumentNullException.ThrowIfNull(nomesExe);
        ArgumentNullException.ThrowIfNull(prefetch);
        DateTime? r = daLoja;
        foreach (var n in nomesExe)
        {
            if (prefetch.TryGetValue(n.ToUpperInvariant(), out var d) && (r is null || d > r))
            {
                r = d;
            }
        }

        return r;
    }

    /// <summary>Manifesto .item da Epic (JSON): nome, pasta e executável relativo.</summary>
    public static (string Nome, string Pasta, string? Exe)? ManifestoEpic(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        try
        {
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            string? Texto(string p) => r.TryGetProperty(p, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            var nome = Texto("DisplayName");
            var pasta = Texto("InstallLocation");
            if (string.IsNullOrWhiteSpace(nome) || string.IsNullOrWhiteSpace(pasta))
            {
                return null;
            }

            if (r.TryGetProperty("AppCategories", out var cats) && cats.ValueKind == JsonValueKind.Array
                && !cats.EnumerateArray().Any(c => string.Equals(c.GetString(), "games", StringComparison.OrdinalIgnoreCase)))
            {
                return null;
            }

            return (nome, pasta, Texto("LaunchExecutable"));
        }
        catch (JsonException)
        {
            return null;
        }
    }

    [GeneratedRegex("product_install_full_path:\\s*\"?(?<p>[^\"\\r\\n]+)\"?", RegexOptions.CultureInvariant)]
    private static partial Regex ReRiot();

    /// <summary>Pasta de instalação em *.product_settings.yaml do Riot Client.</summary>
    public static string? PastaRiot(string yaml)
    {
        ArgumentNullException.ThrowIfNull(yaml);
        var m = ReRiot().Match(yaml);
        return m.Success ? m.Groups["p"].Value.Trim().Replace('/', '\\') : null;
    }

    /// <summary>Tira ",0" e aspas do DisplayIcon do registro de desinstalação.</summary>
    public static string? ExeDoIcone(string? displayIcon)
    {
        if (string.IsNullOrWhiteSpace(displayIcon))
        {
            return null;
        }

        var s = displayIcon.Trim().Trim('"');
        var virgula = s.LastIndexOf(',');
        if (virgula > 0 && s[(virgula + 1)..].Trim().All(c => char.IsDigit(c) || c == '-'))
        {
            s = s[..virgula].Trim().Trim('"');
        }

        return s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? s : null;
    }
}

/// <summary>Qual .exe de uma pasta é o jogo: primeiro a tabela de jogos conhecidos, depois uma escolha por nome e tamanho.</summary>
public static class EscolhaExe
{
    /// <summary>Executável real do jogo (não o lançador) para jogos comuns, relativo à pasta de instalação.</summary>
    private static readonly (string Pasta, string Exe)[] Conhecidos =
    [
        ("Counter-Strike Global Offensive", @"game\bin\win64\cs2.exe"),
        ("dota 2 beta", @"game\bin\win64\dota2.exe"),
        ("Apex Legends", "r5apex.exe"),
        ("PUBG", @"TslGame\Binaries\Win64\TslGame.exe"),
        ("Fortnite", @"FortniteGame\Binaries\Win64\FortniteClient-Win64-Shipping.exe"),
        ("rocketleague", @"Binaries\Win64\RocketLeague.exe"),
        ("VALORANT", @"live\ShooterGame\Binaries\Win64\VALORANT-Win64-Shipping.exe"),
        ("live", @"ShooterGame\Binaries\Win64\VALORANT-Win64-Shipping.exe"),
        ("League of Legends", @"Game\League of Legends.exe"),
        ("Overwatch", @"_retail_\Overwatch.exe"),
        ("Tom Clancy's Rainbow Six Siege", "RainbowSix.exe"),
        ("Grand Theft Auto V", "GTA5.exe"),
        ("Rust", "RustClient.exe"),
        ("Warframe", @"Warframe.x64.exe"),
    ];

    private static readonly string[] Ignorar =
    [
        "unins", "setup", "install", "crash", "report", "redist", "vcredist", "vc_redist", "dxsetup", "directx", "helper",
        "easyanticheat", "battleye", "beservice", "prereq", "dotnet", "cefprocess", "webhelper", "overlay", "updater", "update",
        "uploader", "diagnostic", "benchmark", "config", "settings", "editor", "server", "touchup", "cleanup", "quicksfv", "ue4prereq",
        "unitycrashhandler", "launcher", "bootstrap", "anticheat", "eac", "vgc",
    ];

    public static string? Conhecido(string pastaJogo)
    {
        ArgumentNullException.ThrowIfNull(pastaJogo);
        var nome = CaminhoWin.Arquivo(pastaJogo);
        return Conhecidos.Where(c => c.Pasta.Equals(nome, StringComparison.OrdinalIgnoreCase))
            .Select(c => CaminhoWin.Juntar(pastaJogo, c.Exe))
            .FirstOrDefault();
    }

    private static string SemExtensao(string caminho) => Path.GetFileNameWithoutExtension(CaminhoWin.Arquivo(caminho));

    private static string Normal(string s) => new([.. s.ToLowerInvariant().Where(char.IsLetterOrDigit)]);

    /// <summary>Escolhe entre os .exe achados (caminho, tamanho). Nulo se nenhum parece ser o jogo.</summary>
    public static string? Escolher(string nomeJogo, IEnumerable<(string Caminho, long Tamanho)> exes)
    {
        ArgumentNullException.ThrowIfNull(exes);
        var candidatos = exes
            .Where(e => !Ignorar.Any(i => SemExtensao(e.Caminho).Contains(i, StringComparison.OrdinalIgnoreCase)))
            .Where(e => e.Tamanho >= 512 * 1024)
            .ToList();
        if (candidatos.Count == 0)
        {
            return null;
        }

        var alvo = Normal(nomeJogo);
        var parecido = candidatos
            .Where(e => alvo.Length > 0 && Normal(SemExtensao(e.Caminho)) is { Length: > 1 } n && (alvo.Contains(n, StringComparison.Ordinal) || n.Contains(alvo, StringComparison.Ordinal)))
            .OrderByDescending(e => e.Tamanho)
            .FirstOrDefault();
        return parecido.Caminho ?? candidatos.OrderByDescending(e => e.Tamanho).First().Caminho;
    }
}

public static class MesclaJogos
{
    /// <summary>Junta as fontes: o mesmo .exe vira uma linha só, ficando a loja (melhor nome) em vez do "Windows".</summary>
    public static IReadOnlyList<JogoInstalado> Juntar(IEnumerable<JogoInstalado> jogos)
    {
        ArgumentNullException.ThrowIfNull(jogos);
        return jogos
            .GroupBy(j => j.Chave, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.OrderBy(j => j.Loja is Loja.Windows or Loja.Manual ? 1 : 0).First())
            .OrderBy(j => j.Nome, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }
}
