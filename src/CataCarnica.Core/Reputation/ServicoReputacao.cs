using System.Collections.Concurrent;
using CataCarnica.Core.Common;

namespace CataCarnica.Core.Reputation;

public sealed record EntradaCache(string Provedor, string Sha256, ResultadoReputacao Resultado, DateTimeOffset ExpiraEm);

public sealed record OrcamentoDiario(string Provedor, DateOnly DataUtc, int Usadas, int Limite);

public sealed record EstadoPersistidoReputacao(List<EntradaCache> Cache, List<OrcamentoDiario> Orcamentos);

/// <summary>
/// Orquestra consultas: cache com expiração, coalescência de pedidos iguais, cadência mínima
/// (1 a cada 15 s), teto diário persistido e pausa após 429. Nunca bloqueia nem exclui nada.
/// </summary>
public sealed class ServicoReputacao : IDisposable
{
    private readonly IProvedorReputacao _provedor;
    private readonly IRelogio _relogio;
    private readonly TimeSpan _intervalo;
    private readonly int _limiteDiario;
    private readonly Func<TimeSpan, CancellationToken, Task> _esperar;
    private readonly ConcurrentDictionary<string, Lazy<Task<ResultadoReputacao>>> _emVoo = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _porta = new(1, 1);
    private readonly Dictionary<string, EntradaCache> _cache = new(StringComparer.Ordinal);
    private OrcamentoDiario _orcamento;
    private DateTimeOffset? _ultimaEnvio;
    private DateTimeOffset? _pausadoAte;
    private bool _credencialInvalida;

    public ServicoReputacao(
        IProvedorReputacao provedor,
        IRelogio? relogio = null,
        TimeSpan? intervaloMinimo = null,
        int limiteDiario = 500,
        Func<TimeSpan, CancellationToken, Task>? esperar = null,
        EstadoPersistidoReputacao? estado = null)
    {
        _provedor = provedor ?? throw new ArgumentNullException(nameof(provedor));
        _relogio = relogio ?? RelogioSistema.Instancia;
        _intervalo = intervaloMinimo ?? TimeSpan.FromSeconds(15);
        _limiteDiario = limiteDiario;
        _esperar = esperar ?? ((t, ct) => Task.Delay(t, ct));
        var hoje = DateOnly.FromDateTime(_relogio.Agora.UtcDateTime);
        _orcamento = estado?.Orcamentos.FirstOrDefault(o => o.Provedor == provedor.Nome && o.DataUtc == hoje)
            ?? new OrcamentoDiario(provedor.Nome, hoje, 0, limiteDiario);
        foreach (var e in estado?.Cache ?? [])
        {
            if (e.Provedor == provedor.Nome && e.ExpiraEm > _relogio.Agora)
            {
                _cache[e.Sha256] = e;
            }
        }
    }

    public string Provedor => _provedor.Nome;

    public int UsadasHoje => AtualizarDia().Usadas;

    public int LimiteDiario => _limiteDiario;

    public DateTimeOffset? PausadoAte => _pausadoAte;

    public EstadoPersistidoReputacao Exportar() =>
        new([.. _cache.Values.Where(e => e.ExpiraEm > _relogio.Agora)], [AtualizarDia()]);

    public void LimparCache() => _cache.Clear();

    /// <summary>Chamado quando o usuário troca a chave.</summary>
    public void RedefinirCredencial() => _credencialInvalida = false;

    public Task<ResultadoReputacao> ConsultarAsync(string sha256, CancellationToken ct)
    {
        var hash = sha256?.Trim().ToLowerInvariant() ?? string.Empty;
        if (_cache.TryGetValue(hash, out var e) && e.ExpiraEm > _relogio.Agora)
        {
            return Task.FromResult(e.Resultado with { DoCache = true });
        }

        var lazy = _emVoo.GetOrAdd(hash, h => new Lazy<Task<ResultadoReputacao>>(() => ConsultarRedeAsync(h, ct)));
        return AguardarERemover(hash, lazy);
    }

    private async Task<ResultadoReputacao> AguardarERemover(string hash, Lazy<Task<ResultadoReputacao>> lazy)
    {
        try
        {
            return await lazy.Value;
        }
        finally
        {
            _emVoo.TryRemove(new KeyValuePair<string, Lazy<Task<ResultadoReputacao>>>(hash, lazy));
        }
    }

    private async Task<ResultadoReputacao> ConsultarRedeAsync(string hash, CancellationToken ct)
    {
        await _porta.WaitAsync(ct);
        try
        {
            var agora = _relogio.Agora;
            if (_credencialInvalida)
            {
                return new(_provedor.Nome, hash, EstadoReputacao.CredencialInvalida,
                    "A chave foi recusada antes. Revise a chave em Configurações para retomar as consultas.", agora);
            }

            if (_pausadoAte is { } p && p > agora)
            {
                return new(_provedor.Nome, hash, EstadoReputacao.LimiteAtingido,
                    "Limite atingido. Nova tentativa permitida após " + Formatos.DataHora(p) + ".", agora, PausarAte: p);
            }

            var orc = AtualizarDia();
            if (orc.Usadas >= orc.Limite)
            {
                var amanha = new DateTimeOffset(agora.UtcDateTime.Date.AddDays(1), TimeSpan.Zero);
                return new(_provedor.Nome, hash, EstadoReputacao.LimiteAtingido,
                    $"Você usou as {orc.Limite} consultas de hoje. O limite volta às 00:00 UTC.", agora, PausarAte: amanha);
            }

            if (_ultimaEnvio is { } u && agora - u < _intervalo)
            {
                await _esperar(_intervalo - (agora - u), ct);
            }

            // Conta antes de enviar: o servidor pode contar mesmo se a rede falhar.
            _orcamento = orc with { Usadas = orc.Usadas + 1 };
            _ultimaEnvio = _relogio.Agora;
            var r = await _provedor.ConsultarAsync(hash, ct);
            if (r.Estado == EstadoReputacao.CredencialInvalida)
            {
                _credencialInvalida = true;
            }

            if (r.Estado == EstadoReputacao.LimiteAtingido && r.PausarAte is { } ate)
            {
                _pausadoAte = ate;
            }

            if (r.PodeIrParaCache)
            {
                _cache[hash] = new EntradaCache(_provedor.Nome, hash, r, r.ConsultadoEm + r.ValidadeCache);
            }

            return r;
        }
        finally
        {
            _porta.Release();
        }
    }

    private OrcamentoDiario AtualizarDia()
    {
        var hoje = DateOnly.FromDateTime(_relogio.Agora.UtcDateTime);
        if (_orcamento.DataUtc != hoje)
        {
            _orcamento = new OrcamentoDiario(_provedor.Nome, hoje, 0, _limiteDiario);
        }

        return _orcamento;
    }

    public void Dispose() => _porta.Dispose();
}
