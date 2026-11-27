using System.Text.Json.Serialization;
using CataCarnica.Core.Actions;
using CataCarnica.Core.Common;
using CataCarnica.Core.Reputation;

namespace CataCarnica.Core.History;

public sealed record Configuracoes
{
    public string? PastaClamAv { get; init; }
    public bool ReputacaoAtivada { get; init; }
    public bool ConsentimentoReputacao { get; init; }
    public int RetencaoHistoricoDias { get; init; } = 90;
    public DateTimeOffset? UltimaTentativaFreshclam { get; init; }
    public bool PermitirRaizDeVolume { get; init; }
    public int DiasTemporario { get; init; } = 7;
    public string? CaminhoPresentMon { get; init; }
    public string Tema { get; init; } = "Sistema";

    /// <summary>"CataCarniça" (motor próprio, padrão) ou "ClamAV" (externo, se instalado).</summary>
    public string MotorPreferido { get; init; } = "CataCarniça";

    /// <summary>AMSI desligado por padrão: o provedor (ex.: Defender) pode enviar conteúdo à nuvem dele.</summary>
    public bool AmsiAtivo { get; init; }

    public DateTimeOffset? UltimoDownloadMalwareBazaar { get; init; }

    /// <summary>"Vigiar novos downloads" vem ligado (decisão do Dev, DESIGN.md 2026-11-27); só funciona com o app aberto.</summary>
    public bool VigiarDownloads { get; init; } = true;

    public DateTimeOffset? UltimaVerificacaoEm { get; init; }

    public int UltimaVerificacaoArquivos { get; init; }

    public int UltimaVerificacaoAchados { get; init; }
}

public enum TipoRegistro
{
    Varredura,
    Reputacao,
    Limpeza,
    Jogo,
    Acao,
    Diagnostico,
}

/// <summary>Entrada de histórico com campos mínimos. Detalhes completos ficam só neste PC.</summary>
public sealed record EntradaHistorico(
    Guid Id,
    TipoRegistro Tipo,
    DateTimeOffset Em,
    string Titulo,
    string Resumo,
    string? Estado,
    Dictionary<string, string>? Dados = null);

public sealed record ArquivoHistorico(List<EntradaHistorico> Entradas, List<RegistroAcao> Acoes);

[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true)]
[JsonSerializable(typeof(Configuracoes))]
[JsonSerializable(typeof(ArquivoHistorico))]
[JsonSerializable(typeof(EstadoPersistidoReputacao))]
internal sealed partial class CataJsonContext : JsonSerializerContext;

public sealed class RepositorioLocal : IDisposable
{
    private readonly CaminhosApp _caminhos;
    private readonly IRelogio _relogio;
    private readonly SemaphoreSlim _trava = new(1, 1);

    public RepositorioLocal(CaminhosApp caminhos, IRelogio? relogio = null)
    {
        _caminhos = caminhos ?? throw new ArgumentNullException(nameof(caminhos));
        _relogio = relogio ?? RelogioSistema.Instancia;
    }

    private string ArquivoHist => Path.Combine(_caminhos.Historico, "historico.json");

    public async Task<Configuracoes> CarregarConfiguracoesAsync(CancellationToken ct = default) =>
        await ArquivoAtomico.CarregarJsonAsync(_caminhos.Configuracoes, CataJsonContext.Default.Configuracoes, ct) ?? new Configuracoes();

    public Task SalvarConfiguracoesAsync(Configuracoes c, CancellationToken ct = default) =>
        ArquivoAtomico.SalvarJsonAsync(_caminhos.Configuracoes, c, CataJsonContext.Default.Configuracoes, ct);

    public async Task<EstadoPersistidoReputacao?> CarregarReputacaoAsync(CancellationToken ct = default) =>
        await ArquivoAtomico.CarregarJsonAsync(_caminhos.CacheReputacao, CataJsonContext.Default.EstadoPersistidoReputacao, ct);

    public Task SalvarReputacaoAsync(EstadoPersistidoReputacao e, CancellationToken ct = default) =>
        ArquivoAtomico.SalvarJsonAsync(_caminhos.CacheReputacao, e, CataJsonContext.Default.EstadoPersistidoReputacao, ct);

    public async Task<ArquivoHistorico> CarregarHistoricoAsync(int retencaoDias, CancellationToken ct = default)
    {
        var h = await ArquivoAtomico.CarregarJsonAsync(ArquivoHist, CataJsonContext.Default.ArquivoHistorico, ct) ?? new ArquivoHistorico([], []);
        var limite = _relogio.Agora.AddDays(-Math.Max(1, retencaoDias));
        h.Entradas.RemoveAll(e => e.Em < limite);
        h.Acoes.RemoveAll(a => a.Em < limite);
        return h;
    }

    public async Task RegistrarAsync(EntradaHistorico entrada, int retencaoDias, CancellationToken ct = default)
    {
        await _trava.WaitAsync(ct);
        try
        {
            var h = await CarregarHistoricoAsync(retencaoDias, ct);
            h.Entradas.Insert(0, entrada);
            if (h.Entradas.Count > 2000)
            {
                h.Entradas.RemoveRange(2000, h.Entradas.Count - 2000);
            }

            await ArquivoAtomico.SalvarJsonAsync(ArquivoHist, h, CataJsonContext.Default.ArquivoHistorico, ct);
        }
        finally
        {
            _trava.Release();
        }
    }

    public async Task RegistrarAcaoAsync(RegistroAcao acao, int retencaoDias, CancellationToken ct = default)
    {
        await _trava.WaitAsync(ct);
        try
        {
            var h = await CarregarHistoricoAsync(retencaoDias, ct);
            h.Acoes.Insert(0, acao);
            await ArquivoAtomico.SalvarJsonAsync(ArquivoHist, h, CataJsonContext.Default.ArquivoHistorico, ct);
        }
        finally
        {
            _trava.Release();
        }
    }

    public async Task LimparHistoricoAsync(CancellationToken ct = default)
    {
        await _trava.WaitAsync(ct);
        try
        {
            await ArquivoAtomico.SalvarJsonAsync(ArquivoHist, new ArquivoHistorico([], []), CataJsonContext.Default.ArquivoHistorico, ct);
            foreach (var f in new[] { ArquivoHist + ".bak", _caminhos.CacheReputacao, _caminhos.CacheReputacao + ".bak" })
            {
                if (File.Exists(f))
                {
                    File.Delete(f);
                }
            }
        }
        finally
        {
            _trava.Release();
        }
    }

    public void Dispose() => _trava.Dispose();
}
