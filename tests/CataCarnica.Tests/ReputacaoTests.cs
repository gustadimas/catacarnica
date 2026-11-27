using System.Net;
using System.Net.Http.Headers;
using CataCarnica.Core.Reputation;

namespace CataCarnica.Tests;

internal sealed class HandlerSimulado : HttpMessageHandler
{
    private readonly Func<HttpRequestMessage, HttpResponseMessage> _resposta;

    public HandlerSimulado(Func<HttpRequestMessage, HttpResponseMessage> resposta) => _resposta = resposta;

    public List<HttpRequestMessage> Requisicoes { get; } = [];

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requisicoes.Add(request);
        return Task.FromResult(_resposta(request));
    }

    public static HttpResponseMessage Json(HttpStatusCode status, string corpo) =>
        new(status) { Content = new StringContent(corpo, System.Text.Encoding.UTF8, "application/json") };
}

public class ReputacaoTests
{
    private const string Hash = "275a021bbfb6489e54d471899f7db9d1663fc695ec2fe2a2c4538aabf651fd0f";
    private static readonly DateTimeOffset Agora = new(2026, 11, 26, 15, 0, 0, TimeSpan.Zero);

    private const string Json200Deteccoes = """
    {"data":{"id":"x","type":"file","attributes":{"last_analysis_date":1764160000,
     "last_analysis_stats":{"malicious":3,"suspicious":1,"undetected":60,"harmless":0,"timeout":1},
     "last_analysis_results":{"MotorA":{"category":"malicious","result":"Eicar-Test"},"MotorB":{"category":"undetected","result":null}}}}}
    """;

    [Fact]
    public async Task Requisicao_envia_so_hash_e_chave_para_origem_fixa()
    {
        var handler = new HandlerSimulado(_ => HandlerSimulado.Json(HttpStatusCode.OK, Json200Deteccoes));
        using var vt = new ClienteVirusTotal(() => "CHAVE-TESTE", handler, new RelogioFixo(Agora));
        var r = await vt.ConsultarAsync(Hash.ToUpperInvariant(), CancellationToken.None);
        var req = Assert.Single(handler.Requisicoes);
        Assert.Equal(HttpMethod.Get, req.Method);
        Assert.Equal("https://www.virustotal.com/api/v3/files/" + Hash, req.RequestUri!.ToString());
        Assert.Null(req.Content);
        Assert.Equal("CHAVE-TESTE", Assert.Single(req.Headers.GetValues("x-apikey")));
        Assert.DoesNotContain("CHAVE", req.RequestUri.ToString(), StringComparison.Ordinal);
        Assert.Equal(EstadoReputacao.Deteccoes, r.Estado);
        Assert.Equal(3, r.Maliciosos);
        Assert.Equal(65, r.TotalMotores);
        Assert.Contains("MotorA: Eicar-Test", r.MotoresSinalizando!);
    }

    [Fact]
    public async Task Sem_chave_ou_hash_invalido_nao_chama_rede()
    {
        var handler = new HandlerSimulado(_ => throw new InvalidOperationException("não deveria chamar"));
        using var semChave = new ClienteVirusTotal(() => null, handler);
        Assert.Equal(EstadoReputacao.SemChave, (await semChave.ConsultarAsync(Hash, CancellationToken.None)).Estado);
        using var comChave = new ClienteVirusTotal(() => "k", handler);
        Assert.Equal(EstadoReputacao.HashInvalido, (await comChave.ConsultarAsync("../../etc", CancellationToken.None)).Estado);
        Assert.Empty(handler.Requisicoes);
    }

    [Theory]
    [InlineData(404, """{"error":{"code":"NotFoundError","message":"x"}}""", EstadoReputacao.Desconhecido)]
    [InlineData(401, """{"error":{"code":"WrongCredentialsError","message":"x"}}""", EstadoReputacao.CredencialInvalida)]
    [InlineData(403, """{"error":{"code":"ForbiddenError","message":"x"}}""", EstadoReputacao.SemPermissao)]
    [InlineData(429, """{"error":{"code":"TooManyRequestsError","message":"x"}}""", EstadoReputacao.LimiteAtingido)]
    [InlineData(503, "", EstadoReputacao.Indisponivel)]
    [InlineData(302, "", EstadoReputacao.Indisponivel)]
    [InlineData(200, "{não é json", EstadoReputacao.RespostaInvalida)]
    [InlineData(200, """{"data":{}}""", EstadoReputacao.RespostaInvalida)]
    [InlineData(200, """{"data":{"attributes":{}}}""", EstadoReputacao.Desconhecido)]
    public void Mapeia_status_para_estado(int status, string corpo, EstadoReputacao esperado) =>
        Assert.Equal(esperado, ClienteVirusTotal.Interpretar(Hash, status, corpo, null, Agora).Estado);

    [Fact]
    public void Zero_motores_nunca_diz_seguro()
    {
        var r = ClienteVirusTotal.Interpretar(Hash, 200, """{"data":{"attributes":{"last_analysis_stats":{"malicious":0,"suspicious":0,"undetected":70,"harmless":2}}}}""", null, Agora);
        Assert.Equal(EstadoReputacao.ZeroSinalizando, r.Estado);
        Assert.Contains("não garante", r.Mensagem, StringComparison.Ordinal);
        Assert.StartsWith("Nenhum motor sinalizou", r.Mensagem, StringComparison.Ordinal);
    }

    [Fact]
    public void Retry_after_e_quota_diaria()
    {
        var r = ClienteVirusTotal.Interpretar(Hash, 429, """{"error":{"code":"TooManyRequestsError"}}""", new RetryConditionHeaderValue(TimeSpan.FromSeconds(30)), Agora);
        Assert.Equal(Agora.AddSeconds(30), r.PausarAte);
        var semHeader = ClienteVirusTotal.Interpretar(Hash, 429, """{"error":{"code":"TooManyRequestsError"}}""", null, Agora);
        Assert.Equal(Agora.AddSeconds(60), semHeader.PausarAte);
        var diaria = ClienteVirusTotal.Interpretar(Hash, 429, """{"error":{"code":"QuotaExceededError"}}""", null, Agora);
        Assert.Equal(new DateTimeOffset(2026, 11, 27, 0, 0, 0, TimeSpan.Zero), diaria.PausarAte);
    }

    [Fact]
    public async Task Falha_de_rede_vira_indisponivel()
    {
        var handler = new HandlerSimulado(_ => throw new HttpRequestException("sem rede"));
        using var vt = new ClienteVirusTotal(() => "k", handler);
        Assert.Equal(EstadoReputacao.Indisponivel, (await vt.ConsultarAsync(Hash, CancellationToken.None)).Estado);
    }

    private sealed class ProvedorContador(Func<string, ResultadoReputacao> f) : IProvedorReputacao
    {
        public int Chamadas;
        public string Nome => "Teste";
        public string DescricaoPrivacidade => "";

        public async Task<ResultadoReputacao> ConsultarAsync(string sha256, CancellationToken ct)
        {
            Interlocked.Increment(ref Chamadas);
            await Task.Delay(20, ct);
            return f(sha256);
        }
    }

    [Fact]
    public async Task Cache_coalescencia_e_orcamento()
    {
        var relogio = new RelogioFixo(Agora);
        var prov = new ProvedorContador(h => new ResultadoReputacao("Teste", h, EstadoReputacao.Desconhecido, "x", relogio.Agora));
        var esperas = new List<TimeSpan>();
        using var svc = new ServicoReputacao(prov, relogio, TimeSpan.FromSeconds(15), limiteDiario: 2, esperar: (t, _) => { esperas.Add(t); return Task.CompletedTask; });

        var t1 = svc.ConsultarAsync(Hash, CancellationToken.None);
        var t2 = svc.ConsultarAsync(Hash, CancellationToken.None);
        await Task.WhenAll(t1, t2);
        Assert.Equal(1, prov.Chamadas);
        var doCache = await svc.ConsultarAsync(Hash, CancellationToken.None);
        Assert.True(doCache.DoCache);
        Assert.Equal(1, prov.Chamadas);

        relogio.Agora = Agora.AddHours(7);
        await svc.ConsultarAsync(Hash, CancellationToken.None);
        Assert.Equal(2, prov.Chamadas);
        var esgotado = await svc.ConsultarAsync(new string('a', 64), CancellationToken.None);
        Assert.Equal(EstadoReputacao.LimiteAtingido, esgotado.Estado);
        Assert.Equal(2, prov.Chamadas);
        Assert.Equal(2, svc.UsadasHoje);

        relogio.Agora = Agora.AddDays(1);
        Assert.Equal(0, svc.UsadasHoje);
    }

    [Fact]
    public async Task Cadencia_minima_entre_envios()
    {
        var relogio = new RelogioFixo(Agora);
        var prov = new ProvedorContador(h => new ResultadoReputacao("Teste", h, EstadoReputacao.Indisponivel, "x", relogio.Agora));
        var esperas = new List<TimeSpan>();
        using var svc = new ServicoReputacao(prov, relogio, TimeSpan.FromSeconds(15), esperar: (t, _) => { esperas.Add(t); return Task.CompletedTask; });
        await svc.ConsultarAsync(Hash, CancellationToken.None);
        relogio.Agora = Agora.AddSeconds(5);
        await svc.ConsultarAsync(Hash, CancellationToken.None);
        Assert.Equal(TimeSpan.FromSeconds(10), Assert.Single(esperas));
        Assert.Equal(2, prov.Chamadas);
    }

    [Fact]
    public async Task Credencial_invalida_e_429_pausam_a_fila()
    {
        var relogio = new RelogioFixo(Agora);
        var estado = EstadoReputacao.CredencialInvalida;
        var prov = new ProvedorContador(h => new ResultadoReputacao("Teste", h, estado, "x", relogio.Agora, PausarAte: estado == EstadoReputacao.LimiteAtingido ? relogio.Agora.AddMinutes(1) : null));
        using var svc = new ServicoReputacao(prov, relogio, TimeSpan.Zero, esperar: (_, _) => Task.CompletedTask);
        await svc.ConsultarAsync(Hash, CancellationToken.None);
        await svc.ConsultarAsync(Hash, CancellationToken.None);
        Assert.Equal(1, prov.Chamadas);
        svc.RedefinirCredencial();
        estado = EstadoReputacao.LimiteAtingido;
        await svc.ConsultarAsync(Hash, CancellationToken.None);
        var pausado = await svc.ConsultarAsync(Hash, CancellationToken.None);
        Assert.Equal(2, prov.Chamadas);
        Assert.Equal(EstadoReputacao.LimiteAtingido, pausado.Estado);
    }
}
