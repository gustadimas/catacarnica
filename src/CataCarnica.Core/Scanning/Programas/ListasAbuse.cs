using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using CataCarnica.Core.Common;
using CataCarnica.Core.Scanning.Proprio;

namespace CataCarnica.Core.Scanning.Programas;

/// <summary>Quando cada lista foi baixada por último (listas.json). Propriedades com set: o JSON gerado não zera o que falta.</summary>
public sealed class EstadoListas
{
    public DateTimeOffset? MbCompleta { get; set; }

    public DateTimeOffset? MbRecente { get; set; }

    public DateTimeOffset? TfCompleta { get; set; }

    public DateTimeOffset? TfRecente { get; set; }

    public DateTimeOffset? Certificados { get; set; }

    public DateTimeOffset? UltimaTentativa { get; set; }

    public DateTimeOffset? UltimoSucesso { get; set; }

    public string? UltimoErro { get; set; }

    public bool ChaveRecusada { get; set; }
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
/// Baixa as listas do abuse.ch com a chave do usuário (uso pessoal, termos da abuse.ch): MalwareBazaar (hashes de vírus),
/// ThreatFox (servidores de vírus e hashes) e os certificados usados por vírus. Lista completa só quando precisa (limite diário
/// da fonte), novidades a cada atualização. Falha nunca apaga a lista anterior.
/// </summary>
public sealed class AtualizadorListas : IDisposable
{
    public const string FonteThreatFox = ColecaoBasesHashes.FonteThreatFox;
    public static readonly TimeSpan IntervaloAutomatico = TimeSpan.FromHours(24);
    private static readonly TimeSpan IdadeCompleta = TimeSpan.FromDays(7);
    private static readonly TimeSpan JanelaRecente = TimeSpan.FromHours(44); // as "recentes" cobrem 48 h

    private readonly string _pasta;
    private readonly ColecaoBasesHashes _bases;
    private readonly HttpClient _http;
    private readonly IRelogio _relogio;
    private readonly SemaphoreSlim _uma = new(1, 1);

    public AtualizadorListas(string pastaBases, ColecaoBasesHashes bases, HttpMessageHandler? handler = null, IRelogio? relogio = null)
    {
        _pasta = pastaBases;
        _bases = bases;
        _relogio = relogio ?? RelogioSistema.Instancia;
        _http = handler is null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
        _http.Timeout = TimeSpan.FromMinutes(20);
        _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("CataCarnica", "3"));
    }

    public ListaServidores Servidores { get; private set; } = ListaServidores.Vazia;

    public ListaCertificados Certificados { get; private set; } = ListaCertificados.Vazia;

    public EstadoListas Estado { get; private set; } = new();

    public bool Atualizando { get; private set; }

    private string ArquivoEstado => Path.Combine(_pasta, "listas.json");

    private string ArquivoServidores => Path.Combine(_pasta, "tf-servidores.txt");

    private string ArquivoCertificados => Path.Combine(_pasta, "mb-certificados.txt");

    public static Uri UrlMalwareBazaar(string chave, string arquivo) => new($"https://mb-api.abuse.ch/v2/files/exports/{Uri.EscapeDataString(chave)}/{arquivo}");

    public static Uri UrlThreatFox(string chave, string arquivo) => new($"https://threatfox-api.abuse.ch/v2/files/exports/{Uri.EscapeDataString(chave)}/{arquivo}");

    public static string Mascarar(string texto, string chave) => string.IsNullOrEmpty(chave) ? texto : texto.Replace(chave, "****", StringComparison.Ordinal);

    public async Task CarregarAsync(CancellationToken ct = default)
    {
        Directory.CreateDirectory(_pasta);
        Estado = await ArquivoAtomico.CarregarJsonAsync(ArquivoEstado, ProtecaoJsonContext.Default.EstadoListas, ct).ConfigureAwait(false) ?? new EstadoListas();
        Servidores = File.Exists(ArquivoServidores) ? LerServidores(await File.ReadAllLinesAsync(ArquivoServidores, ct).ConfigureAwait(false)) : ListaServidores.Vazia;
        Certificados = File.Exists(ArquivoCertificados) ? new ListaCertificados(await File.ReadAllLinesAsync(ArquivoCertificados, ct).ConfigureAwait(false)) : ListaCertificados.Vazia;
    }

    /// <summary>Precisa atualizar sozinho? (uma vez por dia, ou nunca atualizou).</summary>
    public bool Vencida(DateTimeOffset agora) => Estado.UltimaTentativa is not { } u || agora - u >= IntervaloAutomatico;

    public async Task<ResultadoAtualizacaoListas> AtualizarAsync(string chave, bool forcar, IProgress<string>? progresso, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(chave))
        {
            return new(false, "Sem a chave do abuse.ch.");
        }

        chave = chave.Trim();
        if (!await _uma.WaitAsync(0, ct).ConfigureAwait(false))
        {
            return new(false, "Já estou atualizando a lista.");
        }

        Atualizando = true;
        try
        {
            var agora = _relogio.Agora;
            Estado.UltimaTentativa = agora;
            var erros = new List<ResultadoAtualizacaoListas>();
            var feitos = new List<string>();

            // 1. MalwareBazaar
            var mbExiste = _bases.Estados(agora).Any(e => e.Fonte == ColecaoBasesHashes.FonteMalwareBazaar && e.Existe);
            var mbCompleta = !mbExiste || Estado.MbCompleta is not { } mc || agora - mc > IdadeCompleta || agora - (Estado.MbRecente ?? mc) > JanelaRecente;
            if (mbCompleta && Estado.MbCompleta is { } jaHoje && jaHoje.UtcDateTime.Date == agora.UtcDateTime.Date)
            {
                mbCompleta = false; // a fonte limita a lista completa por dia
            }

            if (mbCompleta || forcar || Estado.MbRecente is not { } mr || agora - mr > TimeSpan.FromHours(1))
            {
                progresso?.Report("Atualizando a lista de vírus…");
                var r = await BaixarAsync(UrlMalwareBazaar(chave, mbCompleta ? "full.csv.zip" : "recent.csv"), chave, ct).ConfigureAwait(false);
                if (mbCompleta && r.Erro is { NaoAchou: true })
                {
                    mbCompleta = false; // sem a lista completa, pelo menos as novidades
                    r = await BaixarAsync(UrlMalwareBazaar(chave, "recent.csv"), chave, ct).ConfigureAwait(false);
                }

                if (r.Arquivo is { } arq)
                {
                    try
                    {
                        var lista = LeitorListaHashes.LerArquivo(arq);
                        _bases.Importar(ColecaoBasesHashes.FonteMalwareBazaar, lista, r.Data ?? agora, agora, substituir: mbCompleta && mbExiste);
                        if (mbCompleta)
                        {
                            Estado.MbCompleta = agora;
                        }

                        Estado.MbRecente = agora;
                        feitos.Add("vírus");
                    }
                    catch (FormatoBaseException ex)
                    {
                        erros.Add(new(false, "A lista de vírus veio com problema: " + ex.Message));
                    }
                    finally
                    {
                        Apagar(arq);
                    }
                }
                else
                {
                    erros.Add(r.Erro!);
                }
            }

            ct.ThrowIfCancellationRequested();
            if (erros.Any(e => e.ChaveRecusada))
            {
                return Fechar(erros, feitos);
            }

            // 2. ThreatFox
            var tfCompleta = Estado.TfCompleta is not { } tc || agora - tc > IdadeCompleta || agora - (Estado.TfRecente ?? tc) > JanelaRecente || Servidores.Quantidade == 0;
            if (tfCompleta && Estado.TfCompleta is { } tfHoje && tfHoje.UtcDateTime.Date == agora.UtcDateTime.Date)
            {
                tfCompleta = false;
            }

            if (tfCompleta || forcar || Estado.TfRecente is not { } tr || agora - tr > TimeSpan.FromHours(1))
            {
                progresso?.Report("Atualizando os servidores de vírus…");
                var r = await BaixarAsync(UrlThreatFox(chave, tfCompleta ? "full.csv.zip" : "recent.csv"), chave, ct).ConfigureAwait(false);
                if (tfCompleta && r.Erro is { NaoAchou: true })
                {
                    tfCompleta = false;
                    r = await BaixarAsync(UrlThreatFox(chave, "recent.csv"), chave, ct).ConfigureAwait(false);
                }

                if (r.Arquivo is { } arq)
                {
                    try
                    {
                        ListaThreatFox tf;
                        using (var leitor = LeitoresAbuse.Abrir(arq, out var rec))
                        {
                            using (rec)
                            {
                                tf = LeitoresAbuse.LerThreatFox(leitor);
                            }
                        }

                        if (tf.Hashes.Count > 0)
                        {
                            _bases.Importar(FonteThreatFox, new ListaHashesLida(tf.Hashes, tf.Hashes.Count, 0, 0), r.Data ?? agora, agora, substituir: false);
                        }

                        var servidores = tfCompleta ? tf.Servidores : Servidores.Itens.Concat(tf.Servidores).GroupBy(k => k.Key, StringComparer.OrdinalIgnoreCase).Select(g => g.Last());
                        Servidores = new ListaServidores(servidores);
                        await File.WriteAllLinesAsync(ArquivoServidores, Servidores.Itens.Select(k => k.Key + "\t" + k.Value), ct).ConfigureAwait(false);
                        if (tfCompleta)
                        {
                            Estado.TfCompleta = agora;
                        }

                        Estado.TfRecente = agora;
                        feitos.Add("servidores");
                    }
                    catch (Exception ex) when (ex is FormatoBaseException or InvalidDataException or IOException)
                    {
                        erros.Add(new(false, "A lista de servidores veio com problema: " + ex.Message));
                    }
                    finally
                    {
                        Apagar(arq);
                    }
                }
                else
                {
                    erros.Add(r.Erro!);
                }
            }

            // 3. Certificados (pequena, uma vez por dia)
            if (forcar || Estado.Certificados is not { } cc || agora - cc > TimeSpan.FromHours(20))
            {
                progresso?.Report("Atualizando os certificados usados por vírus…");
                var r = await BaixarAsync(UrlMalwareBazaar(chave, "cscb.csv"), chave, ct).ConfigureAwait(false);
                if (r.Arquivo is { } arq)
                {
                    try
                    {
                        IReadOnlyList<string> certs;
                        using (var leitor = LeitoresAbuse.Abrir(arq, out var rec))
                        {
                            using (rec)
                            {
                                certs = LeitoresAbuse.LerCertificados(leitor);
                            }
                        }

                        if (certs.Count > 0)
                        {
                            Certificados = new ListaCertificados(certs);
                            await File.WriteAllLinesAsync(ArquivoCertificados, Certificados.Valores, ct).ConfigureAwait(false);
                            Estado.Certificados = agora;
                            feitos.Add("certificados");
                        }
                    }
                    catch (Exception ex) when (ex is FormatoBaseException or InvalidDataException or IOException)
                    {
                        erros.Add(new(false, "A lista de certificados veio com problema: " + ex.Message));
                    }
                    finally
                    {
                        Apagar(arq);
                    }
                }
                else
                {
                    erros.Add(r.Erro!);
                }
            }

            return Fechar(erros, feitos);
        }
        finally
        {
            await ArquivoAtomico.SalvarJsonAsync(ArquivoEstado, Estado, ProtecaoJsonContext.Default.EstadoListas, CancellationToken.None).ConfigureAwait(false);
            Atualizando = false;
            _uma.Release();
        }
    }

    private ResultadoAtualizacaoListas Fechar(List<ResultadoAtualizacaoListas> erros, List<string> feitos)
    {
        var recusada = erros.Any(e => e.ChaveRecusada);
        Estado.ChaveRecusada = recusada;
        if (erros.Count == 0)
        {
            Estado.UltimoErro = null;
            Estado.UltimoSucesso = _relogio.Agora;
            return new(true, feitos.Count == 0 ? "As listas já estavam em dia." : "Listas atualizadas.");
        }

        var principal = erros.FirstOrDefault(e => e.ChaveRecusada) ?? erros.FirstOrDefault(e => e.SemInternet) ?? erros[0];
        Estado.UltimoErro = principal.Mensagem;
        if (feitos.Count > 0)
        {
            Estado.UltimoSucesso = _relogio.Agora;
        }

        return principal;
    }

    private sealed record Baixado(string? Arquivo, DateTimeOffset? Data, ResultadoAtualizacaoListas? Erro);

    private async Task<Baixado> BaixarAsync(Uri url, string chave, CancellationToken ct)
    {
        var tmp = Path.Combine(_pasta, $"baixando-{Guid.NewGuid():N}.tmp");
        try
        {
            using var resp = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            switch (resp.StatusCode)
            {
                case HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden:
                    return new(null, null, new(false, "O abuse.ch recusou a chave.", ChaveRecusada: true));
                case HttpStatusCode.TooManyRequests:
                    return new(null, null, new(false, "O abuse.ch limitou os downloads de hoje. Tento de novo amanhã."));
                case HttpStatusCode.NotFound:
                    return new(null, null, new(false, "O abuse.ch não achou o arquivo da lista (o endereço pode ter mudado).", NaoAchou: true));
            }

            if (!resp.IsSuccessStatusCode)
            {
                return new(null, null, new(false, $"O abuse.ch respondeu {(int)resp.StatusCode}. Usando a lista anterior."));
            }

            var esperado = resp.Content.Headers.ContentLength;
            long gravados;
            await using (var origem = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
            await using (var destino = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16, FileOptions.Asynchronous))
            {
                await origem.CopyToAsync(destino, 1 << 16, ct).ConfigureAwait(false);
                gravados = destino.Length;
            }

            if (esperado is { } e && e != gravados)
            {
                Apagar(tmp);
                return new(null, null, new(false, "O download da lista veio pela metade. Usando a lista anterior."));
            }

            return new(tmp, resp.Content.Headers.LastModified, null);
        }
        catch (HttpRequestException ex)
        {
            Apagar(tmp);
            return new(null, null, new(false, "Sem internet: " + Mascarar(ex.Message, chave), SemInternet: true));
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            Apagar(tmp);
            return new(null, null, new(false, "O download da lista demorou demais.", SemInternet: true));
        }
        catch
        {
            Apagar(tmp);
            throw;
        }
    }

    private static ListaServidores LerServidores(IEnumerable<string> linhas) =>
        new(linhas.Select(l => l.Split('\t')).Where(p => p[0].Length > 0).Select(p => new KeyValuePair<string, string>(p[0], p.Length > 1 ? p[1] : string.Empty)));

    private static void Apagar(string caminho)
    {
        try
        {
            File.Delete(caminho);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    public void Dispose()
    {
        _http.Dispose();
        _uma.Dispose();
    }
}
