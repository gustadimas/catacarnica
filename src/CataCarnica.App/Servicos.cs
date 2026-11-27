using CataCarnica.Core.Actions;
using CataCarnica.Core.Common;
using CataCarnica.Core.Diagnostics;
using CataCarnica.Core.Hardware;
using CataCarnica.Core.History;
using CataCarnica.Core.Reputation;
using CataCarnica.Core.Scanning;
using CataCarnica.Core.Scanning.ClamAv;
using CataCarnica.Core.Storage;
using CataCarnica.Windows.Armazenamento;
using CataCarnica.Windows.Hardware;
using CataCarnica.Windows.Sistema;

namespace CataCarnica.App;

/// <summary>
/// Raiz de composição: serviços tipados usados pela UI. Ações de máquina usam comandos fixos; nada de comandos livres.
/// Nenhum serviço residente, telemetria ou item de inicialização é criado.
/// </summary>
public sealed class Servicos : IDisposable
{
    private readonly ClienteVirusTotal _vt;

    private Servicos(CaminhosApp caminhos, Configuracoes config, EstadoPersistidoReputacao? reputacao, bool demo)
    {
        Caminhos = caminhos;
        Configuracoes = config;
        Demo = demo;
        Repositorio = new RepositorioLocal(caminhos);
        Executor = new ExecutorProcesso();
        Chave = new ArmazenamentoChaveDpapi(caminhos.ChaveVirusTotal);
        _vt = new ClienteVirusTotal(() => Configuracoes.ReputacaoAtivada && Configuracoes.ConsentimentoReputacao ? Chave.Ler() : null,
            versaoApp: typeof(Servicos).Assembly.GetName().Version?.ToString(3) ?? "0.1.0");
        Reputacao = new ServicoReputacao(_vt, estado: reputacao);
        Hardware = new ColetorHardware();
        Eventos = new ColetorEventos();
        Enumerador = new EnumeradorNativo();
        Volumes = new VolumesGerenciados();
        Reciclagem = new ReciclagemShell(() => JanelaPrincipal);
        Limpeza = new ServicoLimpeza(Enumerador, Volumes, Reciclagem);
        PlanoEnergia = new ServicoPlanoEnergia(Executor, AbridorWindows.CaminhoPowercfg);
        RecarregarMotor();
    }

    public static async Task<Servicos> CriarAsync(bool demo)
    {
        var caminhos = CaminhosApp.Padrao();
        caminhos.GarantirPastas();
        caminhos.LimparTemporarios();
        using var repo = new RepositorioLocal(caminhos);
        var config = await repo.CarregarConfiguracoesAsync();
        var rep = await repo.CarregarReputacaoAsync();
        return new Servicos(caminhos, config, rep, demo);
    }

    public bool Demo { get; }

    public nint JanelaPrincipal { get; set; }

    public CaminhosApp Caminhos { get; }

    public Configuracoes Configuracoes { get; private set; }

    public RepositorioLocal Repositorio { get; }

    public IExecutorProcesso Executor { get; }

    public IArmazenamentoChave Chave { get; }

    public IProvedorReputacao ProvedorReputacao => _vt;

    public ServicoReputacao Reputacao { get; }

    public IColetorHardware Hardware { get; }

    public IColetorEventos Eventos { get; }

    public IEnumeradorDisco Enumerador { get; }

    public IVolumes Volumes { get; }

    public IReciclagem Reciclagem { get; }

    public ServicoLimpeza Limpeza { get; }

    public ServicoPlanoEnergia PlanoEnergia { get; }

    public InstalacaoClamAv? ClamAv { get; private set; }

    public MotorClamAv MotorClamAv { get; private set; } = null!;

    public ClassificadorLimpeza Classificador => new(AmbienteLimpeza.DoSistema(), diasTemporario: Configuracoes.DiasTemporario);

    public void RecarregarMotor()
    {
        ClamAv = InstalacaoClamAv.Localizar(AbridorWindows.CandidatasClamAv(Configuracoes.PastaClamAv));
        MotorClamAv = new MotorClamAv(ClamAv, new OpcoesClamAv(Caminhos.ClamAvBase, Caminhos.Temporarios) { CaminhoCurto = AbridorWindows.CaminhoCurto }, Executor);
    }

    public async Task SalvarConfiguracoesAsync(Configuracoes nova)
    {
        Configuracoes = nova;
        await Repositorio.SalvarConfiguracoesAsync(nova);
    }

    public Task RegistrarAsync(TipoRegistro tipo, string titulo, string resumo, string? estado, Dictionary<string, string>? dados = null) =>
        Repositorio.RegistrarAsync(new EntradaHistorico(Guid.NewGuid(), tipo, DateTimeOffset.Now, titulo, resumo, estado, dados), Configuracoes.RetencaoHistoricoDias);

    public async Task SalvarEstadoAsync()
    {
        try
        {
            await Repositorio.SalvarReputacaoAsync(Reputacao.Exportar());
        }
        catch (IOException)
        {
        }
    }

    // Últimos resultados para a Visão geral (somente quando existem).
    public ResumoVarredura? UltimaVarredura { get; set; }

    public string? UltimaComparacaoJogo { get; set; }

    public CataCarnica.Core.Scanning.Defender.EstadoDefender? UltimoDefender { get; set; }

    public InventarioHardware? UltimoInventario { get; set; }

    public LeituraEventos? UltimosEventos { get; set; }

    public void Dispose()
    {
        Reputacao.Dispose();
        _vt.Dispose();
        Repositorio.Dispose();
    }
}
