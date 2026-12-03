using System.Text.Json;

namespace CataCarnica.Core.Scanning.Programas;

/// <summary>Uma extensão instalada num navegador (Chrome, Edge, Brave, Opera, Vivaldi ou Firefox).</summary>
/// <param name="DaLoja">Atualiza pela loja oficial do navegador (Chrome Web Store, Edge Add-ons, Opera Add-ons, Firefox Add-ons).</param>
/// <param name="PorPolitica">Instalada à força por uma política do Windows (ExtensionInstallForcelist).</param>
/// <param name="TrocaBusca">Troca a busca, a página inicial ou as páginas abertas ao iniciar.</param>
/// <param name="TodosOsSites">Pode ler e mudar tudo em todos os sites.</param>
public sealed record ExtensaoNavegador(
    string Navegador,
    string Perfil,
    string Id,
    string Nome,
    string? Versao,
    bool DaLoja,
    bool PorPolitica,
    bool TrocaBusca,
    bool TodosOsSites,
    bool Desempacotada,
    string Pasta)
{
    /// <summary>Política que forçou a instalação (chave e valor no registro), para "Tirar a instalação forçada".</summary>
    public PoliticaExtensao? Politica { get; init; }
}

/// <param name="Chave">Ex.: HKLM\SOFTWARE\Policies\Google\Chrome\ExtensionInstallForcelist</param>
public sealed record PoliticaExtensao(string Chave, string Valor, string Dados);

public static class LeitorExtensoes
{
    private static readonly string[] Lojas =
    [
        "clients2.google.com/service/update2/crx", "edge.microsoft.com/extensionwebstorebase", "extension-updates.opera.com",
        "addons.opera.com", "update.googleapis.com",
    ];

    private static readonly string[] HostsTodos = ["<all_urls>", "*://*/*", "http://*/*", "https://*/*"];

    /// <summary>Lê o manifest.json de uma extensão Chromium. <paramref name="mensagem"/> resolve nomes "__MSG_x__".</summary>
    public static ExtensaoNavegador? Chromium(string navegador, string perfil, string id, string manifesto, string pasta, Func<string, string?> mensagem)
    {
        try
        {
            using var doc = JsonDocument.Parse(manifesto, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            var r = doc.RootElement;
            var nome = Texto(r, "name") ?? id;
            if (nome.StartsWith("__MSG_", StringComparison.Ordinal) && nome.EndsWith("__", StringComparison.Ordinal))
            {
                nome = mensagem(nome[6..^2]) ?? Texto(r, "short_name") ?? id;
            }

            var atualiza = Texto(r, "update_url") ?? string.Empty;
            var daLoja = Lojas.Any(l => atualiza.Contains(l, StringComparison.OrdinalIgnoreCase));
            var trocaBusca = r.TryGetProperty("chrome_settings_overrides", out var o)
                             && (o.TryGetProperty("search_provider", out _) || o.TryGetProperty("homepage", out _) || o.TryGetProperty("startup_pages", out _));
            var todos = Lista(r, "permissions").Concat(Lista(r, "host_permissions")).Concat(ScriptsEmTudo(r)).Any(p => HostsTodos.Contains(p, StringComparer.OrdinalIgnoreCase));
            return new ExtensaoNavegador(navegador, perfil, id, nome.Trim(), Texto(r, "version"), daLoja, false, trocaBusca, todos, string.IsNullOrEmpty(atualiza), pasta);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Lê o extensions.json de um perfil do Firefox (só as instaladas pelo usuário, não as do próprio Firefox).</summary>
    public static IReadOnlyList<ExtensaoNavegador> Firefox(string perfil, string extensionsJson, string pasta)
    {
        var saida = new List<ExtensaoNavegador>();
        try
        {
            using var doc = JsonDocument.Parse(extensionsJson);
            if (!doc.RootElement.TryGetProperty("addons", out var addons) || addons.ValueKind != JsonValueKind.Array)
            {
                return saida;
            }

            foreach (var a in addons.EnumerateArray())
            {
                var local = Texto(a, "location") ?? string.Empty;
                var tipo = Texto(a, "type") ?? "extension";
                if (!string.Equals(tipo, "extension", StringComparison.Ordinal) || local.StartsWith("app-builtin", StringComparison.Ordinal) || local.StartsWith("app-system", StringComparison.Ordinal))
                {
                    continue;
                }

                var nome = a.TryGetProperty("defaultLocale", out var dl) ? Texto(dl, "name") : null;
                var fonte = Texto(a, "sourceURI") ?? string.Empty;
                var daLoja = fonte.Contains("addons.mozilla.org", StringComparison.OrdinalIgnoreCase) || fonte.Contains("addons.cdn.mozilla.net", StringComparison.OrdinalIgnoreCase)
                             || (a.TryGetProperty("signedState", out var s) && s.ValueKind == JsonValueKind.Number && s.GetInt32() >= 2);
                var perms = a.TryGetProperty("userPermissions", out var up) ? Lista(up, "origins") : [];
                saida.Add(new ExtensaoNavegador("Firefox", perfil, Texto(a, "id") ?? "?", nome ?? Texto(a, "id") ?? "?", Texto(a, "version"), daLoja, false, false,
                    perms.Any(p => HostsTodos.Contains(p, StringComparer.OrdinalIgnoreCase)), false, pasta));
            }
        }
        catch (JsonException)
        {
        }

        return saida;
    }

    /// <summary>Mensagem localizada de _locales/xx/messages.json.</summary>
    public static string? Mensagem(string messagesJson, string chave)
    {
        try
        {
            using var doc = JsonDocument.Parse(messagesJson, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            foreach (var p in doc.RootElement.EnumerateObject())
            {
                if (string.Equals(p.Name, chave, StringComparison.OrdinalIgnoreCase) && p.Value.TryGetProperty("message", out var m))
                {
                    return m.GetString();
                }
            }
        }
        catch (JsonException)
        {
        }

        return null;
    }

    private static string? Texto(JsonElement e, string nome) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(nome, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static IEnumerable<string> Lista(JsonElement e, string nome) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(nome, out var v) && v.ValueKind == JsonValueKind.Array
            ? v.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!)
            : [];

    private static IEnumerable<string> ScriptsEmTudo(JsonElement r)
    {
        if (!r.TryGetProperty("content_scripts", out var cs) || cs.ValueKind != JsonValueKind.Array)
        {
            yield break;
        }

        foreach (var s in cs.EnumerateArray())
        {
            foreach (var m in Lista(s, "matches"))
            {
                yield return m;
            }
        }
    }
}

/// <summary>Decide quais extensões merecem aviso (extensões indesejadas são o jeito mais comum de "o PC ficar estranho").</summary>
public static class AnalisadorExtensoes
{
    private static readonly string[] NomesIsca =
    [
        "coupon", "cupom", "cupons", "desconto", "deal", "shopping", "search", "busca", "pesquisa", "pdf", "convert", "vpn grátis", "free vpn",
        "weather", "clima", "maps", "mapas", "tab", "new tab", "nova guia", "video download", "baixar vídeo", "speed", "ad block plus plus",
    ];

    private static readonly (string Padrao, string Frase)[] Indesejadas =
    [
        ("easy pdf", "Extensão de \"conversor de PDF\" conhecida por trocar a busca e mostrar anúncios."),
        ("fromdoctopdf", "Extensão de \"conversor de PDF\" conhecida por trocar a busca e mostrar anúncios."),
        ("searchmanager", "Extensão que troca a busca do navegador."),
        ("search manager", "Extensão que troca a busca do navegador."),
        ("wave browser", "Extensão do Wave Browser, que costuma vir escondido em instaladores."),
        ("onelaunch", "Extensão do OneLaunch, que costuma vir escondido em instaladores."),
        ("mindspark", "Extensão de barra/busca conhecida por anúncios."),
        ("safe search", "Extensão que troca a busca do navegador."),
        ("safer browsing", "Extensão que troca a busca do navegador."),
    ];

    public static string ChaveExtensao(ExtensaoNavegador e) => $"ext|{e.Navegador}|{e.Id}".ToLowerInvariant();

    public static IReadOnlyList<AchadoPrograma> Avaliar(IEnumerable<ExtensaoNavegador> extensoes, Func<string, bool> ignorado)
    {
        var saida = new List<AchadoPrograma>();
        foreach (var e in extensoes)
        {
            var chave = ChaveExtensao(e);
            if (ignorado(chave))
            {
                continue;
            }

            var motivos = new List<(GravidadeAchado G, string F)>();
            if (Indesejadas.FirstOrDefault(i => e.Nome.Contains(i.Padrao, StringComparison.OrdinalIgnoreCase)) is { Frase: { } f })
            {
                motivos.Add((GravidadeAchado.Indesejado, f));
            }

            if (e.PorPolitica)
            {
                motivos.Add((GravidadeAchado.Indesejado, "Instalada à força por uma política do Windows (truque comum de programas de anúncios)."));
            }

            if (e.TrocaBusca)
            {
                motivos.Add((GravidadeAchado.Indesejado, "Troca a busca ou a página inicial do navegador."));
            }

            var isca = NomesIsca.Any(n => e.Nome.Contains(n, StringComparison.OrdinalIgnoreCase));
            if (!e.DaLoja && !e.Desempacotada && e.TodosOsSites)
            {
                motivos.Add((GravidadeAchado.Suspeito, "Lê e muda tudo em todos os sites e não veio da loja oficial."));
            }
            else if (e.TodosOsSites && isca && !e.DaLoja)
            {
                motivos.Add((GravidadeAchado.Suspeito, "Lê e muda tudo em todos os sites e tem nome de \"grátis/cupom/busca\"."));
            }

            if (motivos.Count == 0)
            {
                continue;
            }

            var g = motivos.Min(m => m.G);
            saida.Add(new AchadoPrograma(TipoAlvo.Extensao, chave, e.Nome, $"{e.Navegador} · {e.Perfil}", g,
                string.Join(" ", motivos.Select(m => m.F).Distinct(StringComparer.Ordinal)), e.Pasta, null,
                [$"Navegador: {e.Navegador} ({e.Perfil})", $"Identificador: {e.Id}", $"Versão: {e.Versao ?? "?"}", "Pasta: " + e.Pasta,
                 $"Da loja oficial: {(e.DaLoja ? "sim" : "não")}", $"Instalada por política: {(e.PorPolitica ? "sim" : "não")}"])
            { Extensao = e });
        }

        return saida;
    }
}
