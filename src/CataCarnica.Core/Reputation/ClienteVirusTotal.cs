using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using CataCarnica.Core.Common;
using CataCarnica.Core.Hashing;

namespace CataCarnica.Core.Reputation;

/// <summary>
/// Consulta de relatório existente: GET https://www.virustotal.com/api/v3/files/{sha256} com x-apikey.
/// Sem upload, sem reanálise, sem download. Envia só o SHA-256 e a chave; redirecionamentos são recusados.
/// </summary>
public sealed class ClienteVirusTotal : IProvedorReputacao, IDisposable
{
    public const string Host = "www.virustotal.com";
    private static readonly Uri Base = new("https://" + Host + "/");
    private readonly HttpClient _http;
    private readonly Func<string?> _chave;
    private readonly IRelogio _relogio;
    private readonly string _userAgent;

    public ClienteVirusTotal(Func<string?> chave, HttpMessageHandler? handler = null, IRelogio? relogio = null, string versaoApp = "0.1.0")
    {
        _chave = chave ?? throw new ArgumentNullException(nameof(chave));
        _relogio = relogio ?? RelogioSistema.Instancia;
        _userAgent = "CataCarnica/" + versaoApp;
        handler ??= new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            AutomaticDecompression = DecompressionMethods.All,
        };
        if (handler is HttpClientHandler hch)
        {
            hch.AllowAutoRedirect = false;
        }

        _http = new HttpClient(handler, disposeHandler: true) { BaseAddress = Base, Timeout = TimeSpan.FromSeconds(15) };
    }

    public string Nome => "VirusTotal";

    public string DescricaoPrivacidade =>
        "Envia ao VirusTotal (Google) somente o SHA-256 do item selecionado e a sua chave de API, além do IP e do agente HTTP da conexão. " +
        "Nome, caminho, conteúdo do arquivo e dados do PC não são enviados. O VirusTotal pode registrar que a sua conta consultou esse hash. " +
        "Uso pessoal e não comercial, limitado a 4 consultas por minuto e 500 por dia na API pública.";

    public async Task<ResultadoReputacao> ConsultarAsync(string sha256, CancellationToken ct)
    {
        var agora = _relogio.Agora;
        var hash = sha256?.Trim().ToLowerInvariant() ?? string.Empty;
        if (!CalculadoraSha256.EhSha256Hex(hash))
        {
            return new(Nome, hash, EstadoReputacao.HashInvalido, "A impressão digital (SHA-256) do arquivo veio errada, então nada foi enviado.", agora);
        }

        var chave = _chave();
        if (string.IsNullOrWhiteSpace(chave))
        {
            return new(Nome, hash, EstadoReputacao.SemChave, "Nenhuma chave do VirusTotal configurada. A consulta é opcional.", agora);
        }

        using var req = new HttpRequestMessage(HttpMethod.Get, new Uri(Base, "api/v3/files/" + hash));
        if (req.RequestUri is not { Scheme: "https", Host: Host })
        {
            return new(Nome, hash, EstadoReputacao.Indisponivel, "Endereço inesperado, então a consulta foi bloqueada.", agora);
        }

        req.Headers.Add("x-apikey", chave);
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        req.Headers.UserAgent.ParseAdd(_userAgent);

        HttpResponseMessage resp;
        try
        {
            resp = await _http.SendAsync(req, HttpCompletionOption.ResponseContentRead, ct);
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            return new(Nome, hash, EstadoReputacao.TempoEsgotado, "Sem resposta do VirusTotal em 15 s. Tente de novo.", agora);
        }
        catch (HttpRequestException ex)
        {
            return new(Nome, hash, EstadoReputacao.Indisponivel, "VirusTotal indisponível ou sem internet (" + ex.Message + ").", agora);
        }

        using (resp)
        {
            var corpo = await resp.Content.ReadAsStringAsync(ct);
            return Interpretar(hash, (int)resp.StatusCode, corpo, resp.Headers.RetryAfter, agora);
        }
    }

    /// <summary>Mapeamento de status → estado (docs/research/B §3.4). Público para teste.</summary>
    public static ResultadoReputacao Interpretar(string hash, int status, string? corpo, RetryConditionHeaderValue? retryAfter, DateTimeOffset agora)
    {
        const string nome = "VirusTotal";
        if (status is >= 300 and < 400)
        {
            return new(nome, hash, EstadoReputacao.Indisponivel, "Redirecionamento recusado por segurança.", agora);
        }

        string? codigoErro = null;
        JsonDocument? doc = null;
        try
        {
            if (!string.IsNullOrWhiteSpace(corpo))
            {
                doc = JsonDocument.Parse(corpo);
                if (doc.RootElement.ValueKind == JsonValueKind.Object
                    && doc.RootElement.TryGetProperty("error", out var err) && err.ValueKind == JsonValueKind.Object
                    && err.TryGetProperty("code", out var code) && code.ValueKind == JsonValueKind.String)
                {
                    codigoErro = code.GetString();
                }
            }
        }
        catch (JsonException)
        {
            if (status == 200)
            {
                return new(nome, hash, EstadoReputacao.RespostaInvalida, "O VirusTotal respondeu algo que não deu para entender.", agora);
            }
        }

        using (doc)
        {
            switch (status)
            {
                case 200:
                    return doc is null ? new(nome, hash, EstadoReputacao.RespostaInvalida, "Resposta vazia do provedor.", agora) : Ler200(doc.RootElement);
                case 404:
                    return new(nome, hash, EstadoReputacao.Desconhecido, "O VirusTotal não conhece este arquivo. Só a impressão digital dele foi enviada.", agora);
                case 401:
                    return new(nome, hash, EstadoReputacao.CredencialInvalida,
                        "O VirusTotal recusou a chave desta versão" + (codigoErro is null ? "." : $" ({codigoErro}).") + " Revise em Configurações.", agora);
                case 403:
                    return new(nome, hash, EstadoReputacao.SemPermissao, "Esta chave não pode fazer esta consulta (ForbiddenError).", agora);
                case 429:
                    var diaria = string.Equals(codigoErro, "QuotaExceededError", StringComparison.Ordinal);
                    var ate = PausaAte(retryAfter, agora, diaria);
                    return new(nome, hash, EstadoReputacao.LimiteAtingido,
                        "Limite do VirusTotal atingido. Nova tentativa permitida após " + Formatos.DataHora(ate) + ".", agora, PausarAte: ate);
                case 400:
                    return new(nome, hash, EstadoReputacao.RespostaInvalida, "O provedor recusou a requisição (" + (codigoErro ?? "400") + ").", agora);
                case >= 500:
                    return new(nome, hash, EstadoReputacao.Indisponivel, $"VirusTotal indisponível (HTTP {status}).", agora);
                default:
                    return new(nome, hash, EstadoReputacao.RespostaInvalida, $"Resposta inesperada (HTTP {status}).", agora);
            }
        }

        ResultadoReputacao Ler200(JsonElement raiz)
        {
            if (!raiz.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object
                || !data.TryGetProperty("attributes", out var attr) || attr.ValueKind != JsonValueKind.Object)
            {
                return new(nome, hash, EstadoReputacao.RespostaInvalida, "Resposta sem data.attributes.", agora);
            }

            if (!attr.TryGetProperty("last_analysis_stats", out var st) || st.ValueKind != JsonValueKind.Object)
            {
                return new(nome, hash, EstadoReputacao.Desconhecido, "O VirusTotal conhece o arquivo, mas não há análise disponível.", agora);
            }

            int Stat(string k) => st.TryGetProperty(k, out var v) && v.TryGetInt32(out var n) ? n : 0;
            var mal = Stat("malicious");
            var sus = Stat("suspicious");
            var und = Stat("undetected");
            var har = Stat("harmless");
            var outros = Stat("timeout") + Stat("confirmed-timeout") + Stat("type-unsupported") + Stat("failure");
            DateTimeOffset? data0 = attr.TryGetProperty("last_analysis_date", out var d) && d.TryGetInt64(out var epoch)
                ? DateTimeOffset.FromUnixTimeSeconds(epoch)
                : null;

            var motores = new List<string>();
            if (attr.TryGetProperty("last_analysis_results", out var res) && res.ValueKind == JsonValueKind.Object)
            {
                foreach (var p in res.EnumerateObject())
                {
                    if (motores.Count >= 15)
                    {
                        break;
                    }

                    if (p.Value.ValueKind == JsonValueKind.Object
                        && p.Value.TryGetProperty("category", out var cat)
                        && cat.GetString() is "malicious" or "suspicious")
                    {
                        var r = p.Value.TryGetProperty("result", out var rr) ? rr.GetString() : null;
                        motores.Add(r is null ? p.Name : $"{p.Name}: {r}");
                    }
                }
            }

            var total = mal + sus + und + har + outros;
            var quando = data0 is { } q ? " (análise de " + Formatos.DataHora(q) + ")" : " (data da análise não informada)";
            return mal + sus > 0
                ? new(nome, hash, EstadoReputacao.Deteccoes, $"{mal + sus} de {total} motores sinalizaram{quando}.", agora,
                    mal, sus, und, har, outros, data0, motores)
                : new(nome, hash, EstadoReputacao.ZeroSinalizando,
                    $"Nenhum motor sinalizou em {total} motores{quando}. Isso não garante que o arquivo é seguro.", agora,
                    mal, sus, und, har, outros, data0, motores);
        }
    }

    internal static DateTimeOffset PausaAte(RetryConditionHeaderValue? retryAfter, DateTimeOffset agora, bool diaria)
    {
        if (retryAfter?.Delta is { } delta)
        {
            return agora + Limitar(delta);
        }

        if (retryAfter?.Date is { } data)
        {
            return agora + Limitar(data - agora);
        }

        if (diaria)
        {
            var utc = agora.ToUniversalTime();
            return new DateTimeOffset(utc.Date.AddDays(1), TimeSpan.Zero);
        }

        return agora + TimeSpan.FromSeconds(60);

        static TimeSpan Limitar(TimeSpan t) =>
            t < TimeSpan.FromSeconds(1) ? TimeSpan.FromSeconds(1) : t > TimeSpan.FromHours(1) ? TimeSpan.FromHours(1) : t;
    }

    public void Dispose() => _http.Dispose();
}
