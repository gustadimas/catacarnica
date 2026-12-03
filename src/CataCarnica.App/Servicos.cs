using System.Net.Http;
using CataCarnica.Core.Actions;
using CataCarnica.Core.Common;
using CataCarnica.Core.Diagnostics;
using CataCarnica.Core.Hardware;
using CataCarnica.Core.History;
using CataCarnica.Core.Reputation;
using CataCarnica.Core.Scanning;
using CataCarnica.Core.Scanning.Programas;
using CataCarnica.Core.Scanning.Proprio;
using CataCarnica.Core.Simples;
using CataCarnica.Core.Storage;
using CataCarnica.Windows.Armazenamento;
using CataCarnica.Windows.Hardware;
using CataCarnica.Windows.Seguranca.Programas;
using CataCarnica.Windows.Seguranca.Proprio;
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
        // Chave do VirusTotal: a que a pessoa colou (se colou) ou a embutida no build.
        _vt = new ClienteVirusTotal(() => Chave.Ler() is { Length: > 0 } k && Configuracoes.ReputacaoAtivada && Configuracoes.ConsentimentoReputacao ? k : Embutidos.VirusTotal,
            versaoApp: typeof(Servicos).Assembly.GetName().Version?.ToString(3) ?? "0.1.0");
        Reputacao = new ServicoReputacao(_vt, estado: reputacao);
        Hardware = new ColetorHardware();
        Eventos = new ColetorEventos();
        Enumerador = new EnumeradorNativo();
        Volumes = new VolumesGerenciados();
        Reciclagem = new ReciclagemShell(() => JanelaPrincipal);
        Limpeza = new ServicoLimpeza(Enumerador, Volumes, Reciclagem);
        PlanoEnergia = new ServicoPlanoEnergia(Executor, AbridorWindows.CaminhoPowercfg);
        Bases = new ColecaoBasesHashes(Path.Combine(caminhos.Raiz, "bases"));
        ProblemasBases = Bases.Recarregar();
        ChaveMalwareBazaar = new ArmazenamentoChaveDpapi(Path.Combine(caminhos.Raiz, "malwarebazaar.key.dpapi"), "CataCarnica.MalwareBazaar.v1");
        Quarentena = new Quarentena(Path.Combine(caminhos.Raiz, "quarentena"), new ProtetorDpapi());
        RegistroApp.Esconder(Embutidos.VirusTotal, Embutidos.LeituraVersoes, Chave.Ler());
        Versoes = new CataCarnica.Core.Atualizacao.RepositorioVersoes(Http, CataCarnica.Core.Atualizacao.ServicoAtualizacao.RepositorioPadrao, () => Embutidos.LeituraVersoes);
        Listas = new AtualizadorListas(Path.Combine(caminhos.Raiz, "bases"), Bases, Versoes);
        Ignorados = new ListaIgnorados(Path.Combine(caminhos.Raiz, "ignorados.json"));
        DiarioInicializacao = new DiarioInicializacao(Path.Combine(caminhos.Raiz, "inicializacao-desligada.json"));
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
        var s = new Servicos(caminhos, config, rep, demo);
        try
        {
            await s.Ignorados.CarregarAsync();
            await s.Listas.CarregarAsync();
        }
        catch (IOException)
        {
        }

        return s;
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

    public ClassificadorLimpeza Classificador => new(AmbienteLimpeza.DoSistema(), diasTemporario: Configuracoes.DiasTemporario);

    public PacoteRegras Regras { get; } = PacoteRegras.Embutido();

    public ColecaoBasesHashes Bases { get; }

    public IReadOnlyList<string> ProblemasBases { get; private set; }

    public IArmazenamentoChave ChaveMalwareBazaar { get; }

    public Quarentena Quarentena { get; }

    public static HttpClient Http { get; } = new() { Timeout = TimeSpan.FromMinutes(15) };

    /// <summary>Repositório privado de versões (atualizações do app e lista de vírus), com o acesso embutido.</summary>
    public CataCarnica.Core.Atualizacao.RepositorioVersoes Versoes { get; }

    /// <summary>Lista de vírus pronta (MalwareBazaar, ThreatFox, certificados) montada todo dia no GitHub.</summary>
    public AtualizadorListas Listas { get; }

    /// <summary>Há chave do VirusTotal (colada ou embutida)?</summary>
    public bool TemVirusTotal => Embutidos.VirusTotal is not null || (Chave.Existe && Configuracoes.ReputacaoAtivada && Configuracoes.ConsentimentoReputacao);

    public ListaIgnorados Ignorados { get; }

    public DiarioInicializacao DiarioInicializacao { get; }

    public string PastaInicializacaoGuardada => Path.Combine(Caminhos.Raiz, "inicializacao-desligada");

    private VerificacaoProgramas? _programas;

    /// <summary>Verificação dos programas abertos, instalados e da inicialização (usa o motor próprio atual).</summary>
    public VerificacaoProgramas Programas => _programas ??= new VerificacaoProgramas(MotorProprio, new VerificadorAuthenticode(),
        () => Listas.Servidores, () => Listas.Certificados, Ignorados.Contem,
        r => ExplicacaoVerificacao.Explicar(r, Regras.Regras.Where(x => x.Efeito == EfeitoRegra.Pontos).ToDictionary(x => x.Id, x => x.Familia)));

    public MotorProprio MotorProprio { get; private set; } = null!;

    public string? EstadoAmsi { get; private set; }

    /// <summary>Monitor de pastas (só enquanto o app está aberto); encerrado no Dispose.</summary>
    public MonitorPastas? Monitor { get; set; }

    /// <summary>Proteção em tempo real dos programas (novos processos e conexões); encerrada no Dispose.</summary>
    public VigiaTempoReal? Vigia { get; set; }

    /// <summary>Modo partida (só enquanto o app está aberto); encerrado no Dispose.</summary>
    public CataCarnica.Windows.Jogos.VigiaPartida? Partida { get; set; }

    public IMotorVarredura MotorAtivo => MotorProprio;

    private ScannerAmsi? _amsi;

    public static IReadOnlyList<string> PastasDeRisco =>
    [
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"),
        Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
        Path.GetTempPath(),
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
    ];

    public IReadOnlyList<string> RecarregarBases() => ProblemasBases = Bases.Recarregar();

    private void RecarregarMotorProprio()
    {
        if (Configuracoes.AmsiAtivo && _amsi is null)
        {
            _amsi = ScannerAmsi.Criar(out var motivo);
            EstadoAmsi = motivo;
        }
        else if (!Configuracoes.AmsiAtivo)
        {
            _amsi?.Dispose();
            _amsi = null;
            EstadoAmsi = "AMSI desligado.";
        }

        _programas = null;
        MotorProprio = new MotorProprio(Regras, Bases, new VerificadorAuthenticode(), _amsi,
            new OpcoesMotorProprio { AmsiAtivo = _amsi is not null, PastasDeRisco = PastasDeRisco, AbrirLeitura = LeituraProtegida.Abrir });
    }

    public void RecarregarMotor()
    {
        RecarregarMotorProprio();
    }

    public async Task SalvarConfiguracoesAsync(Configuracoes nova)
    {
        Configuracoes = nova;
        await Repositorio.SalvarConfiguracoesAsync(nova);
    }

    public Task RegistrarAsync(TipoRegistro tipo, string titulo, string resumo, string? estado, Dictionary<string, string>? dados = null)
    {
        RegistroApp.Info($"{titulo}: {resumo}{(estado is null ? string.Empty : " (" + estado + ")")}");
        return Repositorio.RegistrarAsync(new EntradaHistorico(Guid.NewGuid(), tipo, DateTimeOffset.Now, titulo, resumo, estado, dados), Configuracoes.RetencaoHistoricoDias);
    }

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

    public CataCarnica.Core.Scanning.Defender.EstadoDefender? UltimoDefender { get; set; }

    public InventarioHardware? UltimoInventario { get; set; }

    public LeituraEventos? UltimosEventos { get; set; }

    public void Dispose()
    {
        Monitor?.Dispose();
        Monitor = null;
        Vigia?.Dispose();
        Vigia = null;
        Partida?.Dispose();
        Partida = null;
        _amsi?.Dispose();
        Listas.Dispose();
        Bases.Dispose();
        Reputacao.Dispose();
        _vt.Dispose();
        Repositorio.Dispose();
    }
}
