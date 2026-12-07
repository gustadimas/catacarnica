using System.IO.Compression;
using CataCarnica.Core.Atualizacao;
using CataCarnica.Core.Common;
using CataCarnica.Core.Otimizacao;
using CataCarnica.Core.Scanning.Proprio;

namespace CataCarnica.Core.Scanning.Programas;

/// <summary>Quando a lista foi baixada por último (listas.json). Propriedades com set: o JSON gerado não zera o que falta.</summary>
public sealed class EstadoListas
{
    /// <summary>Data em que o GitHub montou a lista que está no PC.</summary>
    public DateTimeOffset? ListaGerada { get; set; }

    /// <summary>Quando a lista completa foi baixada (as novidades só completam por 30 dias).</summary>
    public DateTimeOffset? CompletaEm { get; set; }

    public DateTimeOffset? UltimaTentativa { get; set; }

    public DateTimeOffset? UltimoSucesso { get; set; }

    public string? UltimoErro { get; set; }

    public bool SemInternet { get; set; }

    public bool ChaveRecusada { get; set; }

    /// <summary>Driver Game Ready mais novo da NVIDIA, segundo o robô diário (null se ele não conseguiu).</summary>
    public string? NvidiaVersao { get; set; }

    public DateTime? NvidiaData { get; set; }

    public string? NvidiaUrl { get; set; }

    /// <summary>Servidores da Valve em São Paulo (CS2), para medir o ping.</summary>
    public List<string>? ServidoresSaoPaulo { get; set; }
}

public sealed record ResultadoAtualizacaoListas(bool Sucesso, string Mensagem, bool ChaveRecusada = false, bool SemInternet = false, bool NaoAchou = false);

/// <summary>Conteúdo de um CSV do ThreatFox: hashes de vírus e servidores (ip:porta) com a família.</summary>
public sealed record ListaThreatFox(IReadOnlyList<Hash256> Hashes, IReadOnlyDictionary<string, string> Servidores, int Linhas);

public static class LeitoresAbuse
{
    /// <summary>
    /// CSV do ThreatFox ("first_seen_utc","ioc_id","ioc_value","ioc_type",...,"malware_printable",...).
    /// O cabeçalho vem comentado com #; sem cabeçalho, usa as colunas documentadas.
    /// </summary>
    public static ListaThreatFox LerThreatFox(TextReader r)
    {
        int iValor = 2, iTipo = 3, iFamilia = 7;
        var hashes = new List<Hash256>();
        var servidores = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var linhas = 0;
        string? linha;
        while ((linha = r.ReadLine()) is not null)
        {
            var t = linha.Trim();
            if (t.Length == 0)
            {
                continue;
            }

            if (t[0] == '#')
            {
                if (t.Contains("ioc_value", StringComparison.OrdinalIgnoreCase))
                {
                    var cab = Campos(t.TrimStart('#'));
                    iValor = Indice(cab, "ioc_value", iValor);
                    iTipo = Indice(cab, "ioc_type", iTipo);
                    iFamilia = Indice(cab, "malware_printable", iFamilia);
                }

                continue;
            }

            var c = Campos(t);
            if (c.Count <= Math.Max(iValor, iTipo))
            {
                continue;
            }

            linhas++;
            var valor = c[iValor];
            var tipo = c[iTipo];
            var familia = iFamilia < c.Count ? c[iFamilia] : string.Empty;
            if (tipo.Equals("ip:port", StringComparison.OrdinalIgnoreCase) && valor.Contains(':', StringComparison.Ordinal))
            {
                servidores[ListaServidores.Normalizar(valor)] = familia;
            }
            else if (tipo.Equals("sha256_hash", StringComparison.OrdinalIgnoreCase) && Hash256.TentarHex(valor, out var h))
            {
                hashes.Add(h);
            }
        }

        return new(hashes, servidores, linhas);
    }

    /// <summary>CSV de certificados (CSCB): pega as colunas de impressão digital e número de série; sem cabeçalho, qualquer hex de 40 ou 64.</summary>
    public static IReadOnlyList<string> LerCertificados(TextReader r)
    {
        var saida = new List<string>();
        List<int>? colunas = null;
        string? linha;
        while ((linha = r.ReadLine()) is not null)
        {
            var t = linha.Trim();
            if (t.Length == 0)
            {
                continue;
            }

            var semComentario = t.TrimStart('#').Trim();
            if (colunas is null && (semComentario.Contains("thumbprint", StringComparison.OrdinalIgnoreCase) || semComentario.Contains("serial", StringComparison.OrdinalIgnoreCase)))
            {
                var cab = Campos(semComentario);
                colunas = [.. cab.Select((n, i) => (n, i)).Where(x => x.n.Contains("thumbprint", StringComparison.OrdinalIgnoreCase) && !x.n.Contains("algorithm", StringComparison.OrdinalIgnoreCase)
                                                                       || x.n.Contains("serial", StringComparison.OrdinalIgnoreCase)).Select(x => x.i)];
                continue;
            }

            if (t[0] == '#')
            {
                continue;
            }

            var c = Campos(t);
            if (colunas is { Count: > 0 })
            {
                saida.AddRange(colunas.Where(i => i < c.Count).Select(i => ListaCertificados.Normalizar(c[i])).Where(v => v.Length >= 8));
            }
            else
            {
                saida.AddRange(c.Select(ListaCertificados.Normalizar).Where(v => v.Length is 40 or 64));
            }
        }

        return saida;
    }

    private static int Indice(List<string> cab, string nome, int padrao)
    {
        var i = cab.FindIndex(c => c.Equals(nome, StringComparison.OrdinalIgnoreCase));
        return i < 0 ? padrao : i;
    }

    /// <summary>Campos de uma linha CSV com aspas (vírgula dentro de aspas não separa).</summary>
    public static List<string> Campos(string linha)
    {
        var campos = new List<string>();
        var atual = new System.Text.StringBuilder();
        var aspas = false;
        foreach (var ch in linha)
        {
            if (ch == '"')
            {
                aspas = !aspas;
            }
            else if (ch == ',' && !aspas)
            {
                campos.Add(atual.ToString().Trim());
                atual.Clear();
            }
            else
            {
                atual.Append(ch);
            }
        }

        campos.Add(atual.ToString().Trim());
        return campos;
    }

    /// <summary>Abre um arquivo baixado: se for ZIP, o maior .csv/.txt de dentro.</summary>
    public static TextReader Abrir(string caminho, out IDisposable? recurso)
    {
        var fs = new FileStream(caminho, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.SequentialScan);
        Span<byte> magia = stackalloc byte[4];
        var n = fs.ReadAtLeast(magia, 4, throwOnEndOfStream: false);
        fs.Position = 0;
        if (n == 4 && magia.SequenceEqual("PK\x03\x04"u8))
        {
            var zip = new ZipArchive(fs, ZipArchiveMode.Read);
            var e = zip.Entries.Where(x => x.Name.EndsWith(".csv", StringComparison.OrdinalIgnoreCase) || x.Name.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)).MaxBy(x => x.Length)
                    ?? throw new FormatoBaseException("O ZIP não tem arquivo .csv ou .txt.");
            recurso = zip;
            return new StreamReader(e.Open());
        }

        recurso = null;
        return new StreamReader(fs);
    }
}

/// <summary>
/// Baixa a lista de vírus pronta que o GitHub monta todo dia a partir do abuse.ch (MalwareBazaar, ThreatFox e certificados).
/// A chave do abuse.ch fica só no GitHub. Lista completa na primeira vez (e a cada 25 dias); nos outros dias, só as novidades.
/// Falha nunca apaga a lista anterior.
/// </summary>
public sealed class AtualizadorListas : IDisposable
{
    public const string FonteThreatFox = ColecaoBasesHashes.FonteThreatFox;
    public const string Tag = "listas";
    private static readonly TimeSpan IdadeCompleta = TimeSpan.FromDays(25);

    private readonly string _pasta;
    private readonly ColecaoBasesHashes _bases;
    private readonly RepositorioVersoes _repo;
    private readonly IRelogio _relogio;
    private readonly SemaphoreSlim _uma = new(1, 1);

    public AtualizadorListas(string pastaBases, ColecaoBasesHashes bases, RepositorioVersoes repo, IRelogio? relogio = null)
    {
        _pasta = pastaBases;
        _bases = bases;
        _repo = repo;
        _relogio = relogio ?? RelogioSistema.Instancia;
    }

    public ListaServidores Servidores { get; private set; } = ListaServidores.Vazia;

    public ListaCertificados Certificados { get; private set; } = ListaCertificados.Vazia;

    public EstadoListas Estado { get; private set; } = new();

    public bool Atualizando { get; private set; }

    public DateTimeOffset? AcessoExpiraEm => _repo.AcessoExpiraEm;

    private string ArquivoEstado => Path.Combine(_pasta, "listas.json");

    private string ArquivoServidores => Path.Combine(_pasta, "tf-servidores.txt");

    private string ArquivoCertificados => Path.Combine(_pasta, "mb-certificados.txt");

    public async Task CarregarAsync(CancellationToken ct = default)
    {
        Directory.CreateDirectory(_pasta);
        Estado = await ArquivoAtomico.CarregarJsonAsync(ArquivoEstado, ProtecaoJsonContext.Default.EstadoListas, ct).ConfigureAwait(false) ?? new EstadoListas();
        Servidores = File.Exists(ArquivoServidores) ? LerServidores(await File.ReadAllLinesAsync(ArquivoServidores, ct).ConfigureAwait(false)) : ListaServidores.Vazia;
        Certificados = File.Exists(ArquivoCertificados) ? new ListaCertificados(await File.ReadAllLinesAsync(ArquivoCertificados, ct).ConfigureAwait(false)) : ListaCertificados.Vazia;
    }

    /// <summary>Hora de procurar lista nova? (a do GitHub muda uma vez por dia; depois de erro, tenta de hora em hora).</summary>
    public bool Vencida(DateTimeOffset agora) =>
        (Estado.UltimoSucesso is not { } s || agora - s >= TimeSpan.FromHours(12))
        && (Estado.UltimaTentativa is not { } t || agora - t >= TimeSpan.FromMinutes(55) || Estado.UltimoErro is null);

    private bool TemBase(DateTimeOffset agora) =>
        _bases.Estados(agora).Any(e => e.Fonte == ColecaoBasesHashes.FonteMalwareBazaar && e.Existe);

    public async Task<ResultadoAtualizacaoListas> AtualizarAsync(bool forcar, IProgress<string>? progresso, CancellationToken ct)
    {
        if (!await _uma.WaitAsync(0, ct).ConfigureAwait(false))
        {
            return new(false, "Já estou atualizando a lista.");
        }

        Atualizando = true;
        var agora = _relogio.Agora;
        Estado.UltimaTentativa = agora;
        ResultadoAtualizacaoListas r;
        try
        {
            r = await AtualizarInternoAsync(forcar, agora, progresso, ct).ConfigureAwait(false);
        }
        catch (HttpRequestException ex) when (ex.StatusCode is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden or System.Net.HttpStatusCode.NotFound)
        {
            r = new(false, "O GitHub recusou o acesso do app à lista. Uma versão nova do app resolve.");
        }
        catch (HttpRequestException)
        {
            r = new(false, "Sem internet.", SemInternet: true);
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            r = new(false, "O download da lista demorou demais.", SemInternet: true);
        }
        catch (Exception ex) when (ex is FormatoBaseException or InvalidDataException or IOException or System.Text.Json.JsonException)
        {
            r = new(false, "A lista veio com problema: " + ex.Message);
        }
        finally
        {
            Atualizando = false;
            _uma.Release();
        }

        Estado.SemInternet = r.SemInternet;
        Estado.UltimoErro = r.Sucesso ? null : r.Mensagem;
        if (r.Sucesso)
        {
            Estado.UltimoSucesso = agora;
        }

        await ArquivoAtomico.SalvarJsonAsync(ArquivoEstado, Estado, ProtecaoJsonContext.Default.EstadoListas, CancellationToken.None).ConfigureAwait(false);
        return r;
    }

    private async Task<ResultadoAtualizacaoListas> AtualizarInternoAsync(bool forcar, DateTimeOffset agora, IProgress<string>? progresso, CancellationToken ct)
    {
        var json = await _repo.ReleaseAsync("tags/" + Tag, ct).ConfigureAwait(false);
        if (json is null)
        {
            return new(false, "A lista de vírus ainda não foi publicada.");
        }

        var anexos = new Dictionary<string, (Uri Url, long Tamanho)>(StringComparer.OrdinalIgnoreCase);
        using (var doc = System.Text.Json.JsonDocument.Parse(json))
        {
            if (doc.RootElement.TryGetProperty("assets", out var a) && a.ValueKind == System.Text.Json.JsonValueKind.Array)
            {
                foreach (var x in a.EnumerateArray())
                {
                    if (x.TryGetProperty("name", out var n) && n.GetString() is { } nome && LeitorVersao.UrlDoAnexo(x, _repo.Repositorio) is { } u)
                    {
                        anexos[nome] = (u, x.TryGetProperty("size", out var t) && t.TryGetInt64(out var tam) ? tam : 0);
                    }
                }
            }
        }

        if (!anexos.TryGetValue("manifesto.json", out var man))
        {
            return new(false, "A lista de vírus publicada está incompleta.");
        }

        var textoManifesto = await _repo.TextoAsync(man.Url, ct).ConfigureAwait(false);
        var (gerado, mbPublicados) = LerManifesto(textoManifesto);
        LerExtras(textoManifesto, Estado);
        var mbLocal = _bases.Estados(agora).FirstOrDefault(e => e.Fonte == ColecaoBasesHashes.FonteMalwareBazaar)?.Quantidade ?? 0;
        // Completa: na primeira vez, a cada 25 dias, ou quando a lista do GitHub cresceu muito (ex.: ganhou a lista completa do abuse.ch).
        var completa = !TemBase(agora) || Estado.CompletaEm is not { } c || agora - c > IdadeCompleta || mbPublicados > (mbLocal * 1.1) + 1000;
        if (!forcar && !completa && gerado is not null && Estado.ListaGerada == gerado)
        {
            return new(true, "A lista já estava em dia.");
        }

        var arquivo = completa ? "listas.zip" : "novidades.zip";
        if (!anexos.TryGetValue(arquivo, out var pacote))
        {
            return new(false, "A lista de vírus publicada está incompleta.");
        }

        progresso?.Report(completa ? "Baixando a lista de vírus completa…" : "Baixando as novidades da lista de vírus…");
        var tmp = Path.Combine(_pasta, $"baixando-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmp);
        try
        {
            var zip = Path.Combine(tmp, arquivo);
            await _repo.BaixarAsync(pacote.Url, zip, pacote.Tamanho, null, ct).ConfigureAwait(false);
            ZipSeguro.Extrair(zip, tmp, ArquivosDoPacote, LimitePacote);
            progresso?.Report("Instalando a lista de vírus…");
            if (completa)
            {
                _bases.Substituir(ColecaoBasesHashes.FonteMalwareBazaar, Path.Combine(tmp, "mb-sha256.ccb"));
                _bases.Substituir(FonteThreatFox, Path.Combine(tmp, "tf-sha256.ccb"));
                Estado.CompletaEm = agora;
            }
            else
            {
                Mesclar(ColecaoBasesHashes.FonteMalwareBazaar, Path.Combine(tmp, "mb-novos.txt"), gerado ?? agora, agora);
                Mesclar(FonteThreatFox, Path.Combine(tmp, "tf-novos.txt"), gerado ?? agora, agora);
            }

            var serv = Path.Combine(tmp, "tf-servidores.txt");
            if (File.Exists(serv))
            {
                Servidores = LerServidores(await File.ReadAllLinesAsync(serv, ct).ConfigureAwait(false));
                File.Copy(serv, ArquivoServidores, overwrite: true);
            }

            var certs = Path.Combine(tmp, "mb-certificados.txt");
            if (File.Exists(certs))
            {
                Certificados = new ListaCertificados(await File.ReadAllLinesAsync(certs, ct).ConfigureAwait(false));
                File.Copy(certs, ArquivoCertificados, overwrite: true);
            }

            Estado.ListaGerada = gerado;
            return new(true, "Lista atualizada.");
        }
        finally
        {
            try
            {
                Directory.Delete(tmp, recursive: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    /// <summary>O que o pacote de listas pode trazer; o resto é ignorado.</summary>
    private static readonly string[] ArquivosDoPacote =
    [
        "mb-sha256.ccb", "tf-sha256.ccb", "mb-novos.txt", "tf-novos.txt", "tf-servidores.txt", "mb-certificados.txt", "datas.txt", "manifesto.json",
    ];

    private const long LimitePacote = 2L * 1024 * 1024 * 1024;

    private void Mesclar(string fonte, string arquivo, DateTimeOffset dataFonte, DateTimeOffset agora)
    {
        if (!File.Exists(arquivo))
        {
            return;
        }

        var lista = LeitorListaHashes.LerArquivo(arquivo);
        if (lista.LinhasValidas > 0)
        {
            _bases.Importar(fonte, lista, dataFonte, agora, substituir: false);
        }
    }

    private static (DateTimeOffset? Gerado, long Mb) LerManifesto(string manifesto)
    {
        using var doc = System.Text.Json.JsonDocument.Parse(manifesto);
        var r = doc.RootElement;
        return (r.TryGetProperty("gerado", out var g) && g.TryGetDateTimeOffset(out var d) ? d : null,
                r.TryGetProperty("mb", out var m) && m.TryGetInt64(out var n) ? n : 0);
    }

    /// <summary>O que o robô diário põe a mais no manifesto (driver NVIDIA e servidores de São Paulo). Campo ruim é ignorado.</summary>
    public static void LerExtras(string manifesto, EstadoListas estado)
    {
        ArgumentNullException.ThrowIfNull(estado);
        using var doc = System.Text.Json.JsonDocument.Parse(manifesto);
        var r = doc.RootElement;
        if (r.TryGetProperty("nvidia", out var n) && n.ValueKind == System.Text.Json.JsonValueKind.Object
            && n.TryGetProperty("versao", out var v) && v.GetString() is { } versao && VersaoNvidia.Ler(versao) is not null
            && n.TryGetProperty("url", out var u) && u.GetString() is { } url && url.StartsWith("https://www.nvidia.com/", StringComparison.Ordinal))
        {
            estado.NvidiaVersao = versao;
            estado.NvidiaUrl = url;
            estado.NvidiaData = n.TryGetProperty("data", out var d) && DateTime.TryParseExact(d.GetString(), "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out var data) ? data : null;
        }

        if (r.TryGetProperty("saoPaulo", out var sp) && sp.ValueKind == System.Text.Json.JsonValueKind.Array)
        {
            var ips = sp.EnumerateArray().Select(x => x.GetString()).Where(x => x is not null && System.Net.IPAddress.TryParse(x, out var ip)
                && ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork).Select(x => x!).Take(8).ToList();
            if (ips.Count > 0)
            {
                estado.ServidoresSaoPaulo = ips;
            }
        }
    }

    private static ListaServidores LerServidores(IEnumerable<string> linhas) =>
        new(linhas.Select(l => l.Split('\t')).Where(p => p[0].Length > 0).Select(p => new KeyValuePair<string, string>(p[0], p.Length > 1 ? p[1] : string.Empty)));

    public void Dispose() => _uma.Dispose();
}
