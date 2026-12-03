using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;

namespace CataCarnica.Core.Atualizacao;

/// <summary>Uma versão publicada: número, ZIP e o arquivo .sha256 que acompanha o ZIP.</summary>
public sealed record VersaoDisponivel(Version Versao, string Tag, Uri Zip, Uri Sha256, long Tamanho, string? Notas);

/// <summary>Lê a resposta de "releases/latest" da API do GitHub (só os campos usados).</summary>
public static class LeitorVersao
{
    /// <summary>"v0.1.14" ou "0.1.14" → 0.1.14 (três partes).</summary>
    public static Version? DaTag(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag))
        {
            return null;
        }

        var t = tag.Trim().TrimStart('v', 'V');
        return Version.TryParse(t, out var v) && v.Build >= 0 ? new Version(v.Major, v.Minor, v.Build) : null;
    }

    public static bool EhMaisNova(Version disponivel, Version atual)
    {
        ArgumentNullException.ThrowIfNull(disponivel);
        ArgumentNullException.ThrowIfNull(atual);
        return new Version(disponivel.Major, disponivel.Minor, Math.Max(0, disponivel.Build))
            > new Version(atual.Major, atual.Minor, Math.Max(0, atual.Build));
    }

    /// <summary>
    /// Só baixa de https://github.com/&lt;repositório de versões&gt;/releases/download/… ou, no repositório privado,
    /// de https://api.github.com/repos/&lt;repositório de versões&gt;/releases/assets/&lt;número&gt;.
    /// </summary>
    public static bool UrlConfiavel(Uri? u, string repositorio)
    {
        if (u is not { Scheme: "https" })
        {
            return false;
        }

        if (u.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase))
        {
            return u.AbsolutePath.StartsWith("/" + repositorio + "/releases/download/", StringComparison.OrdinalIgnoreCase);
        }

        var prefixo = "/repos/" + repositorio + "/releases/assets/";
        return u.Host.Equals("api.github.com", StringComparison.OrdinalIgnoreCase)
               && u.AbsolutePath.StartsWith(prefixo, StringComparison.OrdinalIgnoreCase)
               && u.AbsolutePath.Length > prefixo.Length && u.AbsolutePath[prefixo.Length..].All(char.IsAsciiDigit);
    }

    /// <summary>Endereço de download de um anexo: o da API (funciona em repositório privado) ou, sem ele, o público.</summary>
    public static Uri? UrlDoAnexo(JsonElement a, string repositorio)
    {
        foreach (var campo in new[] { "url", "browser_download_url" })
        {
            if (a.TryGetProperty(campo, out var v) && Uri.TryCreate(v.GetString(), UriKind.Absolute, out var u) && UrlConfiavel(u, repositorio))
            {
                return u;
            }
        }

        return null;
    }

    public static VersaoDisponivel? Ler(string json, string repositorio)
    {
        using var doc = JsonDocument.Parse(json);
        var raiz = doc.RootElement;
        if (raiz.TryGetProperty("draft", out var d) && d.ValueKind == JsonValueKind.True
            || raiz.TryGetProperty("prerelease", out var p) && p.ValueKind == JsonValueKind.True)
        {
            return null;
        }

        var tag = raiz.TryGetProperty("tag_name", out var t) ? t.GetString() : null;
        if (DaTag(tag) is not { } versao || !raiz.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        (Uri Url, long Tamanho)? zip = null;
        Uri? sha = null;
        foreach (var a in assets.EnumerateArray())
        {
            var nome = a.TryGetProperty("name", out var n) ? n.GetString() ?? string.Empty : string.Empty;
            var url = UrlDoAnexo(a, repositorio);
            if (url is null)
            {
                continue;
            }

            if (nome.EndsWith("-win-x64.zip", StringComparison.OrdinalIgnoreCase))
            {
                zip = (url!, a.TryGetProperty("size", out var s) && s.TryGetInt64(out var tam) ? tam : 0);
            }
            else if (nome.EndsWith("-win-x64.zip.sha256", StringComparison.OrdinalIgnoreCase))
            {
                sha = url;
            }
        }

        var notas = raiz.TryGetProperty("body", out var b) ? b.GetString() : null;
        return zip is { } z && sha is not null ? new VersaoDisponivel(versao, tag!, z.Url, sha, z.Tamanho, notas) : null;
    }

    /// <summary>Primeira palavra do .sha256 ("hash  arquivo.zip"), se for um SHA-256 hexadecimal.</summary>
    public static string? HashEsperado(string conteudo)
    {
        ArgumentNullException.ThrowIfNull(conteudo);
        var h = conteudo.Trim().Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.ToLowerInvariant();
        return h is { Length: 64 } && h.All(Uri.IsHexDigit) ? h : null;
    }
}

/// <summary>
/// Acesso ao repositório de versões (privado): lê versões e anexos pela API do GitHub com um acesso só de leitura
/// embutido no app. Também diz quando esse acesso vence (cabeçalho do GitHub).
/// </summary>
public sealed class RepositorioVersoes(HttpClient http, string repositorio, Func<string?> acesso)
{
    public string Repositorio { get; } = repositorio;

    /// <summary>Quando o acesso embutido vence (nulo = não vence ou ainda não se sabe).</summary>
    public DateTimeOffset? AcessoExpiraEm { get; private set; }

    /// <summary>"latest" ou "tags/listas". Nulo se não existir.</summary>
    public async Task<string?> ReleaseAsync(string caminho, CancellationToken ct)
    {
        using var req = Pedido(new Uri($"https://api.github.com/repos/{Repositorio}/releases/{caminho}"), "application/vnd.github+json");
        using var r = await http.SendAsync(req, ct).ConfigureAwait(false);
        LerExpiracao(r);
        if (r.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        r.EnsureSuccessStatusCode();
        return await r.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
    }

    /// <summary>Baixa um anexo (endereço já conferido por <see cref="LeitorVersao.UrlConfiavel"/>) para um arquivo.</summary>
    public async Task BaixarAsync(Uri anexo, string destino, long tamanhoEsperado, IProgress<double>? progresso, CancellationToken ct)
    {
        if (!LeitorVersao.UrlConfiavel(anexo, Repositorio))
        {
            throw new InvalidDataException("Endereço de download fora do repositório de versões.");
        }

        using var req = Pedido(anexo, "application/octet-stream");
        using var r = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        r.EnsureSuccessStatusCode();
        var total = r.Content.Headers.ContentLength ?? tamanhoEsperado;
        await using var origem = await r.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using var f = new FileStream(destino, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true);
        var buffer = new byte[81920];
        long lidos = 0;
        int n;
        while ((n = await origem.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            await f.WriteAsync(buffer.AsMemory(0, n), ct).ConfigureAwait(false);
            lidos += n;
            if (total > 0)
            {
                progresso?.Report(Math.Min(1.0, (double)lidos / total));
            }
        }
    }

    public async Task<string> TextoAsync(Uri anexo, CancellationToken ct)
    {
        if (!LeitorVersao.UrlConfiavel(anexo, Repositorio))
        {
            throw new InvalidDataException("Endereço de download fora do repositório de versões.");
        }

        using var req = Pedido(anexo, "application/octet-stream");
        using var r = await http.SendAsync(req, ct).ConfigureAwait(false);
        r.EnsureSuccessStatusCode();
        return await r.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
    }

    private HttpRequestMessage Pedido(Uri u, string aceita)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, u);
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(aceita));
        req.Headers.UserAgent.Add(new ProductInfoHeaderValue("CataCarnica", "3"));
        // O token só vai para a API do GitHub; o redirecionamento para o armazenamento do GitHub não leva o cabeçalho.
        if (u.Host.Equals("api.github.com", StringComparison.OrdinalIgnoreCase) && acesso() is { Length: > 0 } t)
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", t);
        }

        return req;
    }

    private void LerExpiracao(HttpResponseMessage r)
    {
        if (r.Headers.TryGetValues("github-authentication-token-expiration", out var v)
            && DateTimeOffset.TryParse(v.FirstOrDefault()?.Replace(" UTC", "Z", StringComparison.Ordinal), System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AssumeUniversal, out var d))
        {
            AcessoExpiraEm = d;
        }
    }
}

/// <summary>
/// Procura e baixa versões novas do repositório de versões (só ZIPs; o código continua privado).
/// O ZIP só é usado se o SHA-256 bater com o .sha256 publicado junto.
/// </summary>
public sealed class ServicoAtualizacao
{
    public const string RepositorioPadrao = "gustadimas/catacarnica-releases";

    private readonly RepositorioVersoes _repo;

    public ServicoAtualizacao(HttpClient http, string repositorio = RepositorioPadrao, Func<string?>? acesso = null)
        : this(new RepositorioVersoes(http ?? throw new ArgumentNullException(nameof(http)), repositorio, acesso ?? (() => null)))
    {
    }

    public ServicoAtualizacao(RepositorioVersoes repo)
    {
        _repo = repo ?? throw new ArgumentNullException(nameof(repo));
    }

    public async Task<VersaoDisponivel?> ProcurarAsync(Version atual, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(atual);
        var json = await _repo.ReleaseAsync("latest", ct).ConfigureAwait(false);
        if (json is null)
        {
            return null;
        }

        var v = LeitorVersao.Ler(json, _repo.Repositorio);
        return v is not null && LeitorVersao.EhMaisNova(v.Versao, atual) ? v : null;
    }

    /// <summary>Baixa, confere o SHA-256 e extrai numa pasta nova dentro de <paramref name="pastaTrabalho"/>. Devolve a pasta extraída.</summary>
    public async Task<string> BaixarAsync(VersaoDisponivel v, string pastaTrabalho, IProgress<double>? progresso, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(v);
        Directory.CreateDirectory(pastaTrabalho);
        var esperado = LeitorVersao.HashEsperado(await _repo.TextoAsync(v.Sha256, ct).ConfigureAwait(false))
            ?? throw new InvalidDataException("O arquivo de conferência (.sha256) da versão nova está ilegível.");

        var zip = Path.Combine(pastaTrabalho, $"CataCarnica-{v.Versao.ToString(3)}.zip");
        await _repo.BaixarAsync(v.Zip, zip, v.Tamanho, progresso, ct).ConfigureAwait(false);

        string hash;
        await using (var f = File.OpenRead(zip))
        {
            hash = Convert.ToHexStringLower(await SHA256.HashDataAsync(f, ct).ConfigureAwait(false));
        }

        // Apaga só depois de fechar o arquivo (no Windows, apagar aberto falha).
        if (!string.Equals(hash, esperado, StringComparison.Ordinal))
        {
            File.Delete(zip);
            throw new InvalidDataException("O download não bateu com a conferência (SHA-256). Nada foi trocado; tente de novo.");
        }

        var pasta = Path.Combine(pastaTrabalho, "novo-" + v.Versao.ToString(3));
        if (Directory.Exists(pasta))
        {
            Directory.Delete(pasta, recursive: true);
        }

        ZipFile.ExtractToDirectory(zip, pasta);
        File.Delete(zip);
        if (!File.Exists(Path.Combine(pasta, "CataCarnica.exe")))
        {
            throw new InvalidDataException("A versão baixada não tem o CataCarnica.exe. Nada foi trocado.");
        }

        return pasta;
    }
}
