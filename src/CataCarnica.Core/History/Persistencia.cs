using System.Text.Json.Serialization;
using CataCarnica.Core.Actions;
using CataCarnica.Core.Common;
using CataCarnica.Core.Reputation;

namespace CataCarnica.Core.History;

/// <summary>
/// Propriedades com valor padrão usam set (não init): o gerador do System.Text.Json zera campos init que faltam no arquivo,
/// e configurações antigas perdiam o padrão (ex.: "Vigiar novos downloads" e "Modo partida" vinham desligados).
/// </summary>
public sealed record Configuracoes
{
    public bool ReputacaoAtivada { get; init; }
    public bool ConsentimentoReputacao { get; init; }
    public int RetencaoHistoricoDias { get; set; } = 90;

    public string Tema { get; set; } = "Sistema";

    public DateTimeOffset? UltimoDownloadMalwareBazaar { get; init; }

    /// <summary>"Vigiar novos downloads" vem ligado (decisão do Dev, DESIGN.md 2026-11-27); só funciona com o app aberto.</summary>
    public bool VigiarDownloads { get; set; } = true;

    /// <summary>
    /// Vírus conhecido (download novo ou programa que abriu) é posto de lado sozinho e, se estiver aberto, fechado antes.
    /// Dá para devolver em "Arquivos postos de lado" (pedido do Dev, 09/12). Suspeitos continuam só avisando.
    /// </summary>
    public bool PorDeLadoSozinho { get; set; } = true;

    public DateTimeOffset? UltimaVerificacaoEm { get; init; }

    public int UltimaVerificacaoArquivos { get; init; }

    public int UltimaVerificacaoAchados { get; init; }

    /// <summary>A última verificação foi a semanal, que roda sozinha (pedido do Dev, 03/12).</summary>
    public bool UltimaVerificacaoAutomatica { get; init; }

    /// <summary>Verifica sozinho a cada 7 dias, quando o PC fica parado e sem jogo em tela cheia.</summary>
    public bool VerificarTodaSemana { get; set; } = true;

    /// <summary>Dia do último balão "lista de vírus desatualizada" (um por dia).</summary>
    public DateTimeOffset? AvisouListaVelhaEm { get; set; }

    /// <summary>Modo partida: com o app aberto, fecha programas pesados quando o Valorant abre (pedido do Dev: automatizar).</summary>
    public bool ModoPartida { get; set; } = true;

    /// <summary>Modo partida: fecha os programas pesados quando o jogo abre.</summary>
    public bool PartidaFecharPesados { get; set; } = true;

    /// <summary>Modo partida: plano de energia Alto desempenho só enquanto o jogo está aberto.</summary>
    public bool PartidaEnergia { get; set; } = true;

    /// <summary>Modo partida: segura o Windows Update só enquanto o jogo está aberto (no máximo 1 dia).</summary>
    public bool PartidaWindowsUpdate { get; set; } = true;

    /// <summary>Jogos achados que a pessoa desmarcou (chave = caminho do .exe em minúsculas). Achados vêm marcados.</summary>
    public List<string> JogosDesmarcados { get; set; } = [];

    /// <summary>Executáveis adicionados à mão em "Adicionar jogo…".</summary>
    public List<string> JogosAdicionados { get; set; } = [];

    /// <summary>Abre escondido perto do relógio quando o Windows liga (decisão do Dev, 02/12).</summary>
    public bool IniciarComWindows { get; set; } = true;

    /// <summary>Correções de arquivo já aplicadas (1 = 02/12: religa os padrões perdidos pelo erro de init).</summary>
    public int Migracao { get; set; }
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
    private readonly SemaphoreSlim _travaConfig = new(1, 1);

    public RepositorioLocal(CaminhosApp caminhos, IRelogio? relogio = null)
    {
        _caminhos = caminhos ?? throw new ArgumentNullException(nameof(caminhos));
        _relogio = relogio ?? RelogioSistema.Instancia;
    }

    private string ArquivoHist => Path.Combine(_caminhos.Historico, "historico.json");

    public async Task<Configuracoes> CarregarConfiguracoesAsync(CancellationToken ct = default)
    {
        var c = await ArquivoAtomico.CarregarJsonAsync(_caminhos.Configuracoes, CataJsonContext.Default.Configuracoes, ct) ?? new Configuracoes();
        if (c.Migracao < 1)
        {
            // Os padrões escolhidos pelo Dev nunca chegaram a valer em arquivos antigos: liga uma vez.
            c = c with { VigiarDownloads = true, ModoPartida = true, Migracao = 1 };
        }

        return c;
    }

    /// <summary>
    /// Uma gravação por vez: duas gravações juntas disputavam o .tmp e o File.Replace falhava com
    /// "Unable to find the specified file" (erro de 02/12 ao abrir a 0.1.16).
    /// </summary>
    public async Task SalvarConfiguracoesAsync(Configuracoes c, CancellationToken ct = default)
    {
        await _travaConfig.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await ArquivoAtomico.SalvarJsonAsync(_caminhos.Configuracoes, c, CataJsonContext.Default.Configuracoes, ct).ConfigureAwait(false);
        }
        finally
        {
            _travaConfig.Release();
        }
    }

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

    public void Dispose()
    {
        _trava.Dispose();
        _travaConfig.Dispose();
    }
}
