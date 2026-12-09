using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Threading;
using CataCarnica.Core.Actions;
using CataCarnica.Core.Common;
using CataCarnica.Core.History;
using CataCarnica.Core.Scanning;
using CataCarnica.Core.Scanning.Programas;
using CataCarnica.Core.Scanning.Proprio;
using CataCarnica.Core.Simples;
using CataCarnica.Windows.Seguranca.Programas;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;

namespace CataCarnica.App.ViewModels;

public enum FaseProtecao
{
    Pronta,
    Verificando,
    Resultado,
    Parada,
    PostosDeLado,
    Ignorados,
}

/// <summary>
/// Uma coisa que precisa de atenção: arquivo, programa aberto, programa instalado ou item que abre com o Windows.
/// Em palavras simples; detalhes técnicos só sob clique (DESIGN.md 02/12, estados.md §2b).
/// </summary>
public sealed partial class AchadoProtecaoVM : ObservableObject
{
    public AchadoProtecaoVM(ResultadoItem r, string explicacao, GravidadeAchado? gravidade = null)
    {
        Resultado = r;
        Tipo = TipoAlvo.Arquivo;
        EhTeste = ExplicacaoVerificacao.EhTesteEicar(r);
        Gravidade = gravidade ?? (r.Estado == EstadoItem.DeteccaoLocal || EhTeste ? GravidadeAchado.Virus : GravidadeAchado.Suspeito);
        Nome = Path.GetFileName(r.Caminho);
        Caminho = r.Caminho;
        Onde = AmbientePastas.DoSistema().Onde(r.Caminho);
        Frase = explicacao;
        Chave = AnalisadorProgramas.ChaveArquivo(r.Sha256, r.Caminho);
        Detalhes = "Caminho: " + r.Caminho + Environment.NewLine + string.Join(Environment.NewLine, (r.PorMotor ?? []).Select(a => "• " + a))
                   + Environment.NewLine + "SHA-256: " + r.Sha256;
    }

    public AchadoProtecaoVM(AchadoPrograma a)
    {
        Programa = a;
        Tipo = a.Tipo;
        Gravidade = a.Gravidade;
        Nome = a.Nome;
        Caminho = a.Caminho;
        Onde = a.Onde;
        Frase = a.Frase;
        Chave = a.Chave;
        Detalhes = string.Join(Environment.NewLine, a.Detalhes);
    }

    public ResultadoItem? Resultado { get; }

    public AchadoPrograma? Programa { get; }

    public TipoAlvo Tipo { get; }

    public GravidadeAchado Gravidade { get; }

    public string Nome { get; }

    public string? Caminho { get; }

    public string Onde { get; }

    public string Frase { get; }

    public string Chave { get; }

    public string Detalhes { get; }

    public string? Sha256 => Resultado?.Sha256 ?? Programa?.Sha256;

    public bool EhVirus => Gravidade == GravidadeAchado.Virus;

    public bool EhIndesejado => Gravidade == GravidadeAchado.Indesejado;

    public bool EhSuspeito => Gravidade == GravidadeAchado.Suspeito;

    /// <summary>Arquivo de teste EICAR: vírus conhecido para o antivírus, mas inofensivo.</summary>
    public bool EhTeste { get; }

    public string Etiqueta => Gravidade switch
    {
        GravidadeAchado.Virus => EhTeste ? "Vírus conhecido (arquivo de teste)" : "Vírus conhecido",
        GravidadeAchado.Indesejado => "Programa indesejado",
        _ => "Parece suspeito",
    };

    public bool AbertoAgora => Tipo == TipoAlvo.ProgramaAberto;

    public bool EhArquivo => Tipo == TipoAlvo.Arquivo;

    /// <summary>Programa aberto que é vírus: "Fechar e pôr de lado" numa ação só.</summary>
    public bool PodeFecharEPorDeLado => Tipo == TipoAlvo.ProgramaAberto && EhVirus;

    public bool PodeFechar => Tipo == TipoAlvo.ProgramaAberto && !EhVirus;

    public bool PodePorDeLado => Tipo == TipoAlvo.Arquivo;

    public bool PodeDesinstalar => Tipo == TipoAlvo.Instalado && !string.IsNullOrWhiteSpace(Programa?.Instalado?.Desinstalar);

    public bool PodeTirarInicializacao => Tipo == TipoAlvo.Inicializacao;

    public bool PodeTirarPolitica => Tipo == TipoAlvo.Extensao && Programa?.Extensao?.Politica is not null;

    public bool PodeAbrirExtensoes => Tipo == TipoAlvo.Extensao;

    public string TextoIgnorar => EhVirus ? "Ignorar…" : "Ignorar";

    public string TextoPrincipal => PodeFecharEPorDeLado ? "Fechar e pôr de lado" : "Pôr de lado";

    public bool TemPrincipal => PodePorDeLado || PodeFecharEPorDeLado;

    /// <summary>A ação principal deste item é o único botão principal da tela.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PrincipalComum))]
    public partial bool Destaque { get; set; }

    public bool PrincipalComum => TemPrincipal && !Destaque;

    [ObservableProperty]
    public partial bool PorqueAberto { get; set; }

    [ObservableProperty]
    public partial bool DetalhesAbertos { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Livre))]
    public partial bool Ocupado { get; set; }

    public bool Livre => !Ocupado;

    /// <summary>Mensagem na própria linha (em uso, já fechou, não deixou mudar...).</summary>
    [ObservableProperty]
    public partial string? Aviso { get; set; }

    [ObservableProperty]
    public partial bool AvisoErro { get; set; }
}

/// <summary>Um grupo do resultado (Vírus conhecidos, Programas abertos suspeitos...), com até 10 visíveis.</summary>
public sealed partial class GrupoProtecaoVM(string titulo) : ObservableObject
{
    public const int Limite = 10;

    private readonly List<AchadoProtecaoVM> _todos = [];

    public ObservableCollection<AchadoProtecaoVM> Visiveis { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TemItens), nameof(PodeMostrarTodos), nameof(TextoMostrarTodos), nameof(Titulo), nameof(TextoMais))]
    public partial int Quantidade { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PodeMostrarTodos), nameof(TextoMais))]
    public partial bool MostrandoTodos { get; set; }

    public string Titulo => $"{titulo} ({Quantidade})";

    public bool TemItens => Quantidade > 0;

    public bool PodeMostrarTodos => !MostrandoTodos && Quantidade > Limite;

    public string TextoMostrarTodos => $"Mostrar todos ({Quantidade})";

    public string TextoMais => $"e mais {Quantidade - Limite}";

    public IReadOnlyList<AchadoProtecaoVM> Todos => _todos;

    public void Definir(IEnumerable<AchadoProtecaoVM> itens)
    {
        _todos.Clear();
        _todos.AddRange(itens);
        Visiveis.Clear();
        foreach (var a in MostrandoTodos ? _todos : _todos.Take(Limite))
        {
            Visiveis.Add(a);
        }

        Quantidade = _todos.Count;
    }

    [RelayCommand]
    private void MostrarTodos()
    {
        MostrandoTodos = true;
        Definir([.. _todos]);
    }
}

/// <summary>Um passo da verificação: ✓ feito, ⟳ agora, ○ depois.</summary>
public sealed partial class PassoProtecaoVM(string texto) : ObservableObject
{
    [ObservableProperty]
    public partial string Texto { get; set; } = texto;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Marca), nameof(Feito), nameof(Agora), nameof(Depois))]
    public partial int Estado { get; set; } // 0 depois, 1 agora, 2 feito

    public string Marca => Estado switch { 2 => "✓", 1 => "⟳", _ => "○" };

    public bool Feito => Estado == 2;

    public bool Agora => Estado == 1;

    public bool Depois => Estado == 0;
}

public sealed partial class ItemPostoDeLadoVM(ItemQuarentena i) : ObservableObject
{
    public ItemQuarentena Item { get; } = i;

    public string Nome => Item.Nome;

    public string Detalhe =>
        $"Posto de lado em {Item.Em.ToLocalTime():dd/MM, HH}h{Item.Em.ToLocalTime():mm} · era de {Path.GetFileName(Path.GetDirectoryName(Item.CaminhoOriginal))}";
}

public sealed class ItemIgnoradoVM(ItemIgnorado i)
{
    public ItemIgnorado Item { get; } = i;

    public string Nome => Item.Nome;

    public string Detalhe
    {
        get
        {
            var tipo = Item.Tipo switch
            {
                TipoAlvo.Arquivo => "Arquivo",
                TipoAlvo.ProgramaAberto => "Programa aberto",
                TipoAlvo.Instalado => "Instalado",
                TipoAlvo.Extensao => "Extensão do navegador",
                _ => "Abre com o Windows",
            };
            var em = Item.Em.ToLocalTime();
            var quando = em.Date == DateTime.Today ? $"hoje, {em:HH}h{em:mm}" : $"em {em:dd/MM}, {em:HH}h{em:mm}";
            return $"{tipo} · ignorado {quando} · {Item.Onde}";
        }
    }
}

/// <summary>
/// Proteção: uma verificação olha arquivos (Downloads e Área de Trabalho), programas abertos, instalados e o que abre com o Windows.
/// O resultado vem em grupos, cada item com suas ações (pôr de lado, fechar, desinstalar, tirar da inicialização, ignorar).
/// Nada muda sem o clique do Dev. Listas de vírus do abuse.ch atualizam sozinhas com a chave dele.
/// </summary>
public sealed partial class ProtecaoVM : PaginaVM
{
    private readonly MainViewModel _main;
    private readonly DispatcherTimer _relogioDemora;
    private readonly DispatcherTimer _relogioListas;
    private readonly DispatcherTimer _relogioSemanal;
    private CancellationTokenSource? _cts;
    private List<string> _restantes = [];
    private bool _carregando;

    public ProtecaoVM(Servicos s, MainViewModel main)
        : base(s, "Proteção", "\uEA18")
    {
        _main = main;
        _relogioDemora = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        _relogioDemora.Tick += (_, _) =>
        {
            _relogioDemora.Stop();
            Demorando = Fase == FaseProtecao.Verificando;
        };
        _relogioListas = new DispatcherTimer { Interval = TimeSpan.FromHours(1) };
        _relogioListas.Tick += async (_, _) => await AtualizarListasAsync(false);
        _relogioSemanal = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        _relogioSemanal.Tick += async (_, _) => await TickSemanalAsync();
        _carregando = true;
        TempoReal = s.Configuracoes.VigiarDownloads;
        PorDeLadoSozinho = s.Configuracoes.PorDeLadoSozinho;
        IniciarComWindows = s.Configuracoes.IniciarComWindows;
        VerificarTodaSemana = s.Configuracoes.VerificarTodaSemana;
        _carregando = false;
        Passos = [new("Arquivos"), new("Programas abertos"), new("Instalados e o que abre com o Windows"), new("Confirmar no VirusTotal o que pareceu suspeito")];
        AtualizarTextoLista();
    }

    public static string PastasPadrao => "Downloads e Área de Trabalho";

    /// <summary>Argumento usado ao reabrir como administrador para já começar a verificação do PC inteiro.</summary>
    public const string ArgumentoVerificarPc = "--verificar-pc";

    /// <summary>Argumento usado ao reabrir como administrador para ver os programas abertos que faltaram.</summary>
    public const string ArgumentoVerificarAgora = "--verificar-agora";

    public bool Administrador { get; } = CataCarnica.Windows.Sistema.AbridorWindows.EhAdministrador();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EmPronta), nameof(EmVerificando), nameof(EmResultado), nameof(EmParada), nameof(EmPostosDeLado), nameof(EmIgnorados),
        nameof(MostrarVigia), nameof(EmPaginaPrincipal), nameof(MostrarSemLista))]
    public partial FaseProtecao Fase { get; set; } = FaseProtecao.Pronta;

    public bool EmPronta => Fase == FaseProtecao.Pronta;
    public bool EmVerificando => Fase == FaseProtecao.Verificando;
    public bool EmResultado => Fase == FaseProtecao.Resultado;
    public bool EmParada => Fase == FaseProtecao.Parada;
    public bool EmPostosDeLado => Fase == FaseProtecao.PostosDeLado;
    public bool EmIgnorados => Fase == FaseProtecao.Ignorados;
    public bool EmPaginaPrincipal => Fase is not (FaseProtecao.PostosDeLado or FaseProtecao.Ignorados);
    public bool MostrarVigia => Fase is FaseProtecao.Pronta;

    // ---------- Verificando ----------
    public ObservableCollection<PassoProtecaoVM> Passos { get; }

    [ObservableProperty]
    public partial bool ComPassos { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProgressoTexto), nameof(Percentual))]
    public partial int Feitos { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProgressoTexto), nameof(Percentual))]
    public partial int Total { get; set; }

    [ObservableProperty]
    public partial string? ArquivoAtual { get; set; }

    [ObservableProperty]
    public partial bool Demorando { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Percentual))]
    public partial double PercentualProgramas { get; set; }

    public string ProgressoTexto => Total == 0 ? "Procurando arquivos…" : $"{ExplicacaoVerificacao.Numero(Feitos)} de {ExplicacaoVerificacao.Numero(Total)} arquivos";

    /// <summary>Arquivos são metade da barra quando os programas também entram; no PC inteiro, a barra anda por partes.</summary>
    public double Percentual
    {
        get
        {
            var arquivos = _etapasTotal <= 1
                ? (Total == 0 ? 0 : 100.0 * Feitos / Total)
                : 100.0 * (Math.Max(0, _etapaAtual - 1) + (Total == 0 ? 0 : (double)Feitos / Total)) / _etapasTotal;
            return ComPassos ? (_arquivosFeitos ? 50 + PercentualProgramas / 2 : arquivos / 2) : arquivos;
        }
    }

    // ---------- Resultado ----------
    private readonly List<AchadoProtecaoVM> _achados = [];

    public GrupoProtecaoVM GrupoVirus { get; } = new("Vírus conhecidos");

    public GrupoProtecaoVM GrupoAbertos { get; } = new("Programas abertos suspeitos");

    public GrupoProtecaoVM GrupoInstalados { get; } = new("Instalados e inicialização");

    public GrupoProtecaoVM GrupoArquivos { get; } = new("Arquivos suspeitos");

    public GrupoProtecaoVM GrupoExtensoes { get; } = new("Extensões do navegador");

    public ObservableCollection<string> NaoLidos { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TemAchados))]
    public partial int QuantidadeAchados { get; set; }

    public bool TemAchados => QuantidadeAchados > 0;

    [ObservableProperty]
    public partial string? ResumoTitulo { get; set; }

    [ObservableProperty]
    public partial string? ResumoTexto { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TemSemNada))]
    public partial string? SemNadaTexto { get; set; }

    public bool TemSemNada => SemNadaTexto is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TemNaoLidos))]
    public partial string? NaoLidosTexto { get; set; }

    public bool TemNaoLidos => NaoLidosTexto is not null;

    [ObservableProperty]
    public partial bool NaoLidosAbertos { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TemProgramasNaoVistos))]
    public partial string? ProgramasNaoVistosTexto { get; set; }

    public bool TemProgramasNaoVistos => ProgramasNaoVistosTexto is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TemAvisoVirusTotal))]
    public partial string? AvisoVirusTotal { get; set; }

    public bool TemAvisoVirusTotal => AvisoVirusTotal is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TemIgnoradosNaConta))]
    public partial string? IgnoradosNaContaTexto { get; set; }

    public bool TemIgnoradosNaConta => IgnoradosNaContaTexto is not null;

    [ObservableProperty]
    public partial string? ParadaTexto { get; set; }

    // ---------- Desfazer ----------
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TemDesfazer), nameof(PodeDesfazer))]
    public partial string? DesfazerTexto { get; set; }

    public bool TemDesfazer => DesfazerTexto is not null;

    public bool PodeDesfazer => _desfazer is not null;

    private Func<Task<string?>>? _desfazer;

    // ---------- Lista de vírus, tempo real ----------
    [ObservableProperty]
    public partial string? ListaTexto { get; set; }

    [ObservableProperty]
    public partial bool ListaAtencao { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TemListaAcao))]
    public partial string? ListaAcaoTexto { get; set; }

    public bool TemListaAcao => ListaAcaoTexto is not null;

    public bool TemListaHashes => S.Bases.Estados(DateTimeOffset.Now).Any(e => e.Existe && e.Fonte != ColecaoBasesHashes.FonteUsuario);

    /// <summary>Verificou sem lista: avisa acima do resultado.</summary>
    public bool MostrarSemLista => EmResultado && !TemListaHashes;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TemAcesso))]
    public partial string? AcessoTexto { get; set; }

    public bool TemAcesso => AcessoTexto is not null;

    /// <summary>Proteção em tempo real (downloads, programas que abrem, conexões). Guardada em VigiarDownloads.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TempoRealTexto), nameof(SemTempoReal))]
    public partial bool TempoReal { get; set; }

    public string TempoRealTexto => TempoReal
        ? "Ligada. Confere cada download, cada programa que abre e com quem ele se conecta, e avisa perto do relógio."
        : "Desligada. Só verifica quando você mandar.";

    public bool SemTempoReal => !TempoReal;

    async partial void OnTempoRealChanged(bool value)
    {
        if (_carregando)
        {
            return;
        }

        await S.SalvarConfiguracoesAsync(S.Configuracoes with { VigiarDownloads = value });
        AplicarVigia();
        _main.AtualizarBandeja();
    }

    /// <summary>Vírus conhecido sai do lugar sem esperar clique (pedido do Dev, 09/12). Guardado em PorDeLadoSozinho.</summary>
    [ObservableProperty]
    public partial bool PorDeLadoSozinho { get; set; }

    async partial void OnPorDeLadoSozinhoChanged(bool value)
    {
        if (_carregando)
        {
            return;
        }

        RegistroApp.Info($"Proteção: pôr de lado sozinho {(value ? "ligado" : "desligado")}");
        await S.SalvarConfiguracoesAsync(S.Configuracoes with { PorDeLadoSozinho = value });
    }

    [ObservableProperty]
    public partial bool IniciarComWindows { get; set; }

    async partial void OnIniciarComWindowsChanged(bool value)
    {
        if (_carregando)
        {
            return;
        }

        await S.SalvarConfiguracoesAsync(S.Configuracoes with { IniciarComWindows = value });
        if (!S.Demo && Environment.ProcessPath is { } exe)
        {
            CataCarnica.Windows.Sistema.InicioComWindows.Aplicar(value, exe);
        }
    }

    [RelayCommand]
    private void LigarTempoReal() => TempoReal = true;

    [RelayCommand]
    private void AbrirProgramasNoPc() => _main.IrPara(_main.ProgramasNoPc);

    [ObservableProperty]
    public partial string? UltimaVerificacaoTexto { get; set; }

    public ObservableCollection<ItemPostoDeLadoVM> PostosDeLado { get; } = [];

    public bool SemPostosDeLado => PostosDeLado.Count == 0;

    [ObservableProperty]
    public partial string TextoPostosDeLado { get; set; } = "Arquivos postos de lado";

    public ObservableCollection<ItemIgnoradoVM> Ignorados { get; } = [];

    public bool SemIgnorados => Ignorados.Count == 0;

    [ObservableProperty]
    public partial string TextoIgnorados { get; set; } = "Ignorados";

    public override Task AoEntrarAsync()
    {
        AtualizarUltima();
        AtualizarPostosDeLado();
        AtualizarIgnorados();
        AtualizarTextoLista();
        AvisarAcesso();
        return Task.CompletedTask;
    }

    private void AtualizarUltima()
    {
        var c = S.Configuracoes;
        UltimaVerificacaoTexto = c.UltimaVerificacaoEm is { } em
            ? $"Última verificação: {em.ToLocalTime():dd/MM, HH}h{em.ToLocalTime():mm} · " + (c.UltimaVerificacaoAutomatica ? "automática · " : string.Empty)
              + (c.UltimaVerificacaoAchados == 0 ? "nada encontrado" : $"{c.UltimaVerificacaoAchados} precisavam de atenção")
            : null;
    }

    private void AtualizarPostosDeLado()
    {
        PostosDeLado.Clear();
        foreach (var i in S.Quarentena.Listar())
        {
            PostosDeLado.Add(new ItemPostoDeLadoVM(i));
        }

        TextoPostosDeLado = $"Arquivos postos de lado ({PostosDeLado.Count})";
        OnPropertyChanged(nameof(SemPostosDeLado));
    }

    private void AtualizarIgnorados()
    {
        Ignorados.Clear();
        foreach (var i in S.Ignorados.Itens)
        {
            Ignorados.Add(new ItemIgnoradoVM(i));
        }

        TextoIgnorados = $"Ignorados ({Ignorados.Count})";
        OnPropertyChanged(nameof(SemIgnorados));
    }

    // ---------- Lista de vírus pronta (GitHub) ----------
    /// <summary>Na abertura do app e a cada hora: procura a lista do dia (montada no GitHub, sem chave nenhuma no app).</summary>
    public void IniciarListas()
    {
        if (S.Demo)
        {
            return;
        }

        _relogioListas.Start();
        _ = AtualizarListasAsync(false);
    }

    private async Task AtualizarListasAsync(bool forcar)
    {
        if (S.Demo || S.Listas.Atualizando || (!forcar && !S.Listas.Vencida(DateTimeOffset.Now)))
        {
            AtualizarTextoLista();
            return;
        }

        ListaTexto = "Atualizando a lista de vírus…";
        ListaAtencao = false;
        ListaAcaoTexto = null;
        var prog = new Progress<string>(t => ListaTexto = t);
        RegistroApp.Info($"Lista de vírus: atualizando{(forcar ? " (pedido do usuário)" : string.Empty)}");
        try
        {
            var r = await Task.Run(() => S.Listas.AtualizarAsync(forcar, prog, CancellationToken.None));
            var est = S.Listas.Estado;
            if (est.UltimoErro is { } erro)
            {
                RegistroApp.Aviso($"Lista de vírus: {erro}");
            }
            else
            {
                RegistroApp.Info($"Lista de vírus: {(r.Sucesso ? "ok" : "sem mudança")} · {r.Mensagem} · gerada em {est.ListaGerada?.ToLocalTime():dd/MM HH:mm}");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            S.Listas.Estado.UltimoErro = "Não deu para salvar a lista: " + ex.Message;
            RegistroApp.Erro("Lista de vírus: não deu para salvar", ex);
        }

        AtualizarTextoLista();
        AvisarAcesso();
        OnPropertyChanged(nameof(TemListaHashes));
        OnPropertyChanged(nameof(MostrarSemLista));
        await AvisarListaVelhaAsync();
    }

    public const int DiasListaVelha = 3;

    /// <summary>A lista do PC foi montada há mais de 3 dias (o GitHub parou ou o PC está sem internet).</summary>
    public bool ListaVelha => S.Listas.Estado.ListaGerada is { } g && DateTimeOffset.Now - g > TimeSpan.FromDays(DiasListaVelha);

    /// <summary>Um balão por dia enquanto a lista estiver velha.</summary>
    private async Task AvisarListaVelhaAsync()
    {
        if (!ListaVelha || S.Configuracoes.AvisouListaVelhaEm is { } a && a.ToLocalTime().Date == DateTime.Today)
        {
            return;
        }

        var g = S.Listas.Estado.ListaGerada!.Value.ToLocalTime();
        RegistroApp.Aviso($"Lista de vírus desatualizada (é de {g:dd/MM})");
        _main.Alertar("Lista de vírus desatualizada", $"A lista é de {g:dd/MM}. Clique para tentar atualizar.", () =>
        {
            _main.IrPara(this);
            _ = AtualizarListasAsync(true);
        });
        await S.SalvarConfiguracoesAsync(S.Configuracoes with { AvisouListaVelhaEm = DateTimeOffset.Now });
    }

    private void AtualizarTextoLista()
    {
        var est = S.Listas.Estado;
        if (S.Listas.Atualizando)
        {
            return;
        }

        if (!TemListaHashes)
        {
            ListaTexto = est.UltimoErro is null && est.UltimaTentativa is null
                ? "Baixando a lista de vírus…"
                : "Ainda não baixei a lista de vírus. Por enquanto só dá para julgar pelo comportamento dos arquivos.";
            ListaAtencao = est.UltimaTentativa is not null;
            ListaAcaoTexto = est.UltimaTentativa is not null ? "Tentar de novo" : null;
            return;
        }

        var data = Quando(est.ListaGerada ?? est.UltimoSucesso);
        if (ListaVelha)
        {
            ListaTexto = $"A lista de vírus é de {est.ListaGerada!.Value.ToLocalTime():dd/MM} (desatualizada)." + (est.SemInternet ? " Sem internet agora." : string.Empty);
            ListaAtencao = true;
            ListaAcaoTexto = "Tentar de novo";
            return;
        }

        if (est.UltimoErro is { } erro)
        {
            ListaTexto = est.SemInternet ? $"Lista de vírus de {data} (sem internet agora)" : $"Lista de vírus de {data}. Não deu para atualizar: {erro.TrimEnd('.')}.";
            ListaAtencao = !est.SemInternet;
            ListaAcaoTexto = "Tentar de novo";
            return;
        }

        var virus = S.Bases.Estados(DateTimeOffset.Now).Where(e => e.Existe).Sum(e => e.Quantidade);
        var servidores = S.Listas.Servidores.Quantidade;
        ListaTexto = $"Lista de vírus de {data} · {ExplicacaoVerificacao.Numero(virus)} vírus"
                     + (servidores > 0 ? $" · {ExplicacaoVerificacao.Numero(servidores)} servidores de vírus" : string.Empty);
        ListaAtencao = false;
        ListaAcaoTexto = null;
    }

    private static string Quando(DateTimeOffset? d)
    {
        if (d is not { } q)
        {
            return "data desconhecida";
        }

        var l = q.ToLocalTime();
        return l.Date == DateTime.Today ? $"hoje, {l:HH}h{l:mm}" : l.Date == DateTime.Today.AddDays(-1) ? $"ontem, {l:HH}h{l:mm}" : $"{l:dd/MM}";
    }

    /// <summary>30 dias antes de vencer o acesso do GitHub embutido no app, avisa.</summary>
    public void AvisarAcesso()
    {
        var vence = S.Versoes.AcessoExpiraEm;
        var dias = vence is { } v ? (int)Math.Ceiling((v - DateTimeOffset.Now).TotalDays) : int.MaxValue;
        AcessoTexto = dias > 30 ? null
            : dias <= 0 ? "O acesso às atualizações e à lista de vírus venceu. Baixe a versão nova pelo GitHub."
            : $"O acesso às atualizações e à lista de vírus vence em {dias} {(dias == 1 ? "dia" : "dias")}. Uma versão nova renova.";
    }

    [RelayCommand]
    private Task ListaAcao() => AtualizarListasAsync(true);

    // ---------- Verificação semanal (pedido do Dev, 03/12) ----------
    /// <summary>A verificação em andamento (ou parada) foi a semanal, que começou sozinha.</summary>
    public bool Automatica { get; private set; }

    private bool _pausadaPorJogo;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SemanalTexto))]
    public partial bool VerificarTodaSemana { get; set; }

    /// <summary>"Mostrar a extensão dos arquivos" no Explorer (lido do Windows; a caixa é o próprio desfazer).</summary>
    public bool MostrarExtensoes
    {
        get
        {
            try
            {
                return !S.Demo && CataCarnica.Windows.Sistema.ExtensoesArquivo.Mostrando();
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
            {
                return false;
            }
        }

        set
        {
            if (S.Demo || value == MostrarExtensoes)
            {
                return;
            }

            try
            {
                CataCarnica.Windows.Sistema.ExtensoesArquivo.Definir(value);
                _ = S.RegistrarAsync(TipoRegistro.Acao, "Extensão dos arquivos", value ? "O Explorer passou a mostrar a extensão dos arquivos." : "O Explorer voltou a esconder a extensão dos arquivos.", "Concluída");
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
            {
                Informar("O Windows não deixou mudar esta opção: " + ex.Message, MessageBoxImage.Warning);
            }

            OnPropertyChanged();
        }
    }

    public string SemanalTexto => VerificarTodaSemana
        ? $"Quando o PC fica parado. Só avisa se achar algo. Próxima: {ProximaSemanal(S.Configuracoes.UltimaVerificacaoEm, DateTimeOffset.Now)}."
        : "Desligada. Só verifica quando você mandar.";

    /// <summary>"hoje, quando o PC ficar parado", "amanhã" ou o dia da semana (domingo...).</summary>
    public static string ProximaSemanal(DateTimeOffset? ultima, DateTimeOffset agora)
    {
        if (ultima is not { } u || u.AddDays(7) <= agora)
        {
            return "hoje, quando o PC ficar parado";
        }

        var d = u.AddDays(7).ToLocalTime().Date;
        return d == agora.ToLocalTime().Date.AddDays(1) ? "amanhã" : d.ToString("dddd", Formatos.PtBr);
    }

    async partial void OnVerificarTodaSemanaChanged(bool value)
    {
        if (_carregando)
        {
            return;
        }

        RegistroApp.Info($"Verificação semanal {(value ? "ligada" : "desligada")} pelo usuário");
        await S.SalvarConfiguracoesAsync(S.Configuracoes with { VerificarTodaSemana = value });
    }

    public void IniciarSemanal()
    {
        if (!S.Demo)
        {
            _relogioSemanal.Start();
        }
    }

    /// <summary>A cada minuto: começa se passou uma semana, o PC está parado há 10 min e nada está em tela cheia; pausa se um jogo abrir.</summary>
    private async Task TickSemanalAsync()
    {
        var telaCheia = CataCarnica.Windows.Sistema.Ociosidade.TelaCheia();
        if (Fase == FaseProtecao.Verificando)
        {
            if (Automatica && telaCheia && !_pausadaPorJogo)
            {
                _pausadaPorJogo = true;
                RegistroApp.Info("Verificação semanal: pausada porque algo abriu em tela cheia");
                _cts?.Cancel();
            }
            else if (Automatica)
            {
                _main.DicaBandeja($"Verificando… {Percentual:0}%");
            }

            return;
        }

        if (!VerificarTodaSemana || telaCheia || CataCarnica.Windows.Sistema.Ociosidade.Parado() < TimeSpan.FromMinutes(10))
        {
            return;
        }

        if (_pausadaPorJogo && Fase == FaseProtecao.Parada && Automatica)
        {
            _pausadaPorJogo = false;
            RegistroApp.Info("Verificação semanal: continuando de onde parou");
            await ExecutarAsync();
            return;
        }

        if (Fase is not (FaseProtecao.Pronta or FaseProtecao.Resultado)
            || S.Configuracoes.UltimaVerificacaoEm is { } u && DateTimeOffset.Now - u < TimeSpan.FromDays(7))
        {
            return;
        }

        await VerificarAsync(RaizesPadrao.Where(Directory.Exists).ToList(), PastasPadrao, comProgramas: true, automatica: true);
    }

    // ---------- Verificar ----------
    private static IReadOnlyList<string> RaizesPadrao =>
    [
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"),
        Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
    ];

    [RelayCommand]
    private Task VerificarAgora() => VerificarAsync(RaizesPadrao.Where(Directory.Exists).ToList(), PastasPadrao, comProgramas: true);

    [RelayCommand]
    private async Task EscolherPasta()
    {
        var d = new OpenFolderDialog { Title = "Escolha a pasta para verificar" };
        if (d.ShowDialog() == true)
        {
            await VerificarAsync([d.FolderName], Path.GetFileName(d.FolderName.TrimEnd('\\')), comProgramas: false);
        }
    }

    [RelayCommand]
    private void AbrirComoAdministrador() => ReabrirElevado(null, ArgumentoVerificarAgora);

    /// <summary>Uma parte da verificação: uma pasta (ou lista de arquivos) enumerada só quando chega a vez dela.</summary>
    private sealed record Etapa(string Nome, IReadOnlyList<string> Raizes, bool RaizDeVolume = false);

    private readonly Queue<Etapa> _etapas = new();
    private int _etapasTotal;
    private int _etapaAtual;
    private int _verificados;
    private TimeSpan _tempoAtivo;
    private bool _completa;
    private int _naoLidosTotal;
    private bool _comProgramas;
    private bool _arquivosFeitos;
    private ResultadoProgramas? _programas;
    private bool _vtFeito;
    private int _pulados;
    private CacheVerificacao? _cache;

    private string ArquivoCache => Path.Combine(S.Caminhos.Raiz, "cache-verificacao.bin");

    [ObservableProperty]
    public partial string? EtapaTexto { get; set; }

    /// <summary>Arquivos, pastas ou discos escolhidos no botão direito. Com uma verificação rodando, entra na fila dela.</summary>
    public async Task VerificarPedidosAsync(IReadOnlyList<string> caminhos)
    {
        RegistroApp.Info($"Botão direito: verificar {caminhos.Count} item(ns) · {string.Join(" | ", caminhos.Take(5))}");
        var nome = caminhos.Count == 1
            ? (Path.GetFileName(caminhos[0]) is { Length: > 0 } n ? n : caminhos[0])
            : $"{caminhos.Count} itens escolhidos";
        _main.IrPara(this);
        if (Fase == FaseProtecao.Verificando)
        {
            _etapas.Enqueue(new Etapa(nome, caminhos));
            _etapasTotal++;
            return;
        }

        await VerificarAsync(caminhos, nome, comProgramas: false);
    }

    private async Task VerificarAsync(IReadOnlyList<string> raizes, string nomeEscopo, bool comProgramas, bool automatica = false)
    {
        if (Fase == FaseProtecao.Verificando)
        {
            return;
        }

        IniciarNova(nomeEscopo, completa: false, comProgramas);
        Automatica = automatica;
        _etapas.Enqueue(new Etapa(nomeEscopo, raizes));
        _etapasTotal = 1;
        await ExecutarAsync();
    }

    [RelayCommand]
    private async Task VerificarPcInteiro()
    {
        if (Fase == FaseProtecao.Verificando)
        {
            return;
        }

        var discos = VerificacaoCompleta.Discos(S.Volumes.Listar());
        if (discos.Count == 0)
        {
            Informar("Não encontrei nenhum disco interno pronto para verificar.");
            return;
        }

        var nomes = VerificacaoCompleta.Discos(discos);
        if (!Administrador)
        {
            var escolha = MessageBox.Show(Application.Current?.MainWindow!,
                "Para ver todos os arquivos, inclusive os que sua conta não tem permissão de abrir (pastas do Windows, de outros usuários e de programas), " +
                "o CataCarniça precisa ser aberto como administrador.\n\nSim: reabrir como administrador e começar.\nNão: verificar só o que sua conta consegue abrir.",
                "CataCarniça", MessageBoxButton.YesNoCancel, MessageBoxImage.Question, MessageBoxResult.Yes);
            if (escolha == MessageBoxResult.Cancel)
            {
                return;
            }

            if (escolha == MessageBoxResult.Yes)
            {
                ReabrirElevado(null, ArgumentoVerificarPc);
                return;
            }
        }

        if (!Confirmar($"Verificar o PC inteiro?\n\nO CataCarniça vai ler todos os arquivos de {nomes}, além dos programas abertos e instalados. Pode levar de 30 minutos a algumas horas, conforme o tamanho dos discos.\n\n" +
            "Dá para usar o PC enquanto isso e parar quando quiser. O PC não entra em suspensão até terminar."))
        {
            return;
        }

        IniciarNova("PC inteiro (" + string.Join(", ", discos.Select(d => d.TrimEnd('\\'))) + ")", completa: true, comProgramas: true);
        // Uma etapa por pasta do primeiro nível de cada disco: a lista de arquivos fica pequena e dá para mostrar onde está.
        foreach (var disco in discos)
        {
            var soltos = new List<string>();
            IEnumerable<string> filhos;
            try
            {
                filhos = Directory.EnumerateFileSystemEntries(disco).Order(StringComparer.OrdinalIgnoreCase).ToList();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                RegistrarNaoLido($"{disco}: {ex.Message}");
                continue;
            }

            foreach (var f in filhos)
            {
                if (Directory.Exists(f))
                {
                    _etapas.Enqueue(new Etapa(f, [f]));
                }
                else if (!VerificacaoCompleta.Ignorar(f, S.Caminhos.Raiz))
                {
                    soltos.Add(f);
                }
            }

            if (soltos.Count > 0)
            {
                _etapas.Enqueue(new Etapa(disco, soltos));
            }
        }

        _etapasTotal = _etapas.Count;
        await ExecutarAsync();
    }

    private void IniciarNova(string escopo, bool completa, bool comProgramas)
    {
        LimparResultado();
        _etapas.Clear();
        _restantes = [];
        _etapaAtual = 0;
        _verificados = 0;
        _naoLidosTotal = 0;
        _tempoAtivo = TimeSpan.Zero;
        _completa = completa;
        _escopo = escopo;
        _comProgramas = comProgramas;
        _arquivosFeitos = false;
        _programas = null;
        _vtFeito = false;
        _pulados = 0;
        Automatica = false;
        _pausadaPorJogo = false;
        Liberados.Clear();
        LiberadosAbertos = false;
        ComPassos = comProgramas;
        PercentualProgramas = 0;
        foreach (var (p, i) in Passos.Select((p, i) => (p, i)))
        {
            p.Estado = 0;
            p.Texto = i switch
            {
                0 => "Arquivos",
                1 => "Programas abertos",
                2 => "Instalados e o que abre com o Windows",
                _ => "Confirmar no VirusTotal o que pareceu suspeito",
            };
        }

        Feitos = Total = 0;
        EtapaTexto = null;
        ArquivoAtual = null;
    }

    private string _escopo = PastasPadrao;

    private async Task ExecutarAsync()
    {
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        Fase = FaseProtecao.Verificando;
        Demorando = false;
        _relogioDemora.Start();
        var inicio = DateTime.UtcNow;
        if (_completa)
        {
            _ = CataCarnica.Windows.Sistema.EnergiaWindows.ManterAcordado(true);
            if (Administrador)
            {
                _ = CataCarnica.Windows.Seguranca.Proprio.LeituraProtegida.Ativar();
            }
        }

        var cancelado = false;
        RegistroApp.Info($"Verificação começou · {(_completa ? "PC inteiro" : _escopo)}{(_comProgramas ? " + programas" : string.Empty)}{(Automatica ? " · automática" : string.Empty)}");
        var fundo = !S.Demo && CataCarnica.Windows.Sistema.PrioridadeBaixa.Entrar();
        _cache ??= await Task.Run(() => CacheVerificacao.Carregar(ArquivoCache, S.Regras.Versao), CancellationToken.None);
        try
        {
            if (!_arquivosFeitos)
            {
                Passos[0].Estado = 1;
                cancelado = await VerificarArquivosAsync(ct);
                if (!cancelado)
                {
                    _arquivosFeitos = true;
                    Passos[0].Estado = 2;
                    Passos[0].Texto = $"Arquivos: {ExplicacaoVerificacao.Numero(_verificados - _pulados)} verificados"
                                      + (_pulados > 0 ? $" · {ExplicacaoVerificacao.Numero(_pulados)} sem mudança, pulados" : string.Empty);
                }
            }

            if (!cancelado && _comProgramas && _programas is null)
            {
                cancelado = await VerificarProgramasAsync(ct);
            }

            if (!cancelado && !_vtFeito)
            {
                cancelado = await ConfirmarNoVirusTotalAsync(ct);
            }
        }
        finally
        {
            if (fundo)
            {
                CataCarnica.Windows.Sistema.PrioridadeBaixa.Sair();
            }

            try
            {
                var c = _cache;
                await Task.Run(() => c?.Salvar(ArquivoCache), CancellationToken.None);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }

            _relogioDemora.Stop();
            Demorando = false;
            _tempoAtivo += DateTime.UtcNow - inicio;
            if (_completa)
            {
                _ = CataCarnica.Windows.Sistema.EnergiaWindows.ManterAcordado(false);
                CataCarnica.Windows.Seguranca.Proprio.LeituraProtegida.Desativar();
            }

            _cts.Dispose();
            _cts = null;
            _main.DicaBandeja(null);
        }

        RegistroApp.Info($"Verificação {(cancelado || ct.IsCancellationRequested ? "parada" : "terminou")} · {_verificados} arquivos ({_pulados} pulados sem mudança) · {_naoLidosTotal} não deu para abrir · "
            + $"{_achados.Count} achados ({_achados.Count(a => a.EhVirus)} vírus) · {(int)_tempoAtivo.TotalSeconds}s"
            + (_programas is { } pr ? $" · {pr.ProcessosVistos} processos, {pr.Instalados} instalados, {pr.Inicializacao} na inicialização, {pr.Extensoes} extensões" : string.Empty));
        foreach (var a in _achados)
        {
            RegistroApp.Info($"  achado: {a.Etiqueta} · {a.Nome} · {a.Onde} · {a.Frase}");
        }

        if (cancelado || ct.IsCancellationRequested)
        {
            ParadaTexto = _pausadaPorJogo
                ? "A verificação semanal pausou porque algo abriu em tela cheia. Ela continua sozinha quando o PC ficar parado."
                : $"{ExplicacaoVerificacao.Numero(_verificados)} arquivos verificados até agora, "
                  + (_achados.Count == 0 ? "nada encontrado neles." : $"{_achados.Count} precisam de atenção.");
            Fase = FaseProtecao.Parada;
            AtualizarLista();
            return;
        }

        if (_verificados == 0 && _programas is null)
        {
            ResumoTitulo = "Não há arquivos para verificar";
            ResumoTexto = $"As pastas escolhidas ({_escopo}) estão vazias ou não deu para abrir.";
            Fase = FaseProtecao.Resultado;
            AtualizarLista();
            return;
        }

        FecharResultado();
        await S.SalvarConfiguracoesAsync(S.Configuracoes with
        {
            UltimaVerificacaoEm = DateTimeOffset.Now,
            UltimaVerificacaoArquivos = _verificados,
            UltimaVerificacaoAchados = _achados.Count,
            UltimaVerificacaoAutomatica = Automatica,
        });
        AtualizarUltima();
        OnPropertyChanged(nameof(SemanalTexto));
        if (Automatica && _achados.Count > 0)
        {
            var n = _achados.Count;
            _main.Alertar($"Verificação semanal: {n} {(n == 1 ? "coisa precisa" : "coisas precisam")} da sua atenção", "Clique para ver.", () => _main.IrPara(this));
        }
        await S.RegistrarAsync(TipoRegistro.Varredura, $"Procura por vírus ({_escopo})", ResumoTitulo ?? string.Empty, _achados.Count == 0 ? "Concluída" : "Com achados",
            new() { ["arquivos"] = _verificados.ToString(Formatos.PtBr), ["achados"] = _achados.Count.ToString(Formatos.PtBr) });
    }

    /// <summary>Passo 1. Devolve verdadeiro se foi parado.</summary>
    private async Task<bool> VerificarArquivosAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            if (_restantes.Count == 0)
            {
                if (!_etapas.TryDequeue(out var etapa))
                {
                    return false;
                }

                _etapaAtual++;
                EtapaTexto = _completa ? $"Parte {_etapaAtual} de {_etapasTotal}: {etapa.Nome}" : null;
                Feitos = Total = 0;
                var en = await Task.Run(() => EnumeradorAlvos.Enumerar(etapa.Raizes, new LimitesEnumeracao(MaxArquivos: 1_000_000), etapa.RaizDeVolume, ct), CancellationToken.None);
                if (en.Cancelado)
                {
                    _etapas.Enqueue(etapa); // volta para a fila: "continuar" refaz esta parte
                    return true;
                }

                foreach (var ig in en.Ignorados.Where(i => i.Motivo.StartsWith("Sem permissão", StringComparison.Ordinal) && !VerificacaoCompleta.PastaSoDaMicrosoft(i.Caminho + "\\")))
                {
                    RegistrarNaoLido($"{ig.Caminho}: o Windows não deixou abrir esta pasta");
                }

                // Só os tipos que podem rodar código (programas, scripts, atalhos, compactados, documentos com macro):
                // foto, vídeo, música e texto não viram vírus sozinhos (pedido do Dev).
                var lista0 = en.Arquivos.Where(a => !VerificacaoCompleta.Ignorar(a, S.Caminhos.Raiz) && TiposQueRodam.PodeRodar(a)).ToList();
                Total = lista0.Count;
                _restantes = await Task.Run(() => PularInalterados(lista0), CancellationToken.None);
                Feitos = Total - _restantes.Count;
                if (_restantes.Count == 0)
                {
                    continue;
                }
            }

            var prog = new Progress<ResultadoItem>(r =>
            {
                Feitos++;
                ArquivoAtual = r.Caminho;
                Passos[0].Texto = $"Arquivos: {ProgressoTexto}" + (_pulados > 0 ? $" · {ExplicacaoVerificacao.Numero(_pulados)} sem mudança, pulados" : string.Empty);
            });
            var lista = _restantes.ToList();
            var feitosAntes = Total - lista.Count;
            var r = await Task.Run(() => S.MotorProprio.VarrerAsync(lista, prog, ct), CancellationToken.None);
            var feitosAgora = new HashSet<string>(r.Itens.Select(i => i.Caminho), StringComparer.OrdinalIgnoreCase);
            _restantes = lista.Where(c => !feitosAgora.Contains(c)).ToList();
            foreach (var item in r.Itens)
            {
                Registrar(item);
            }

            await Task.Run(() => LembrarLimpos(r.Itens), CancellationToken.None);

            _verificados += r.Itens.Count;
            Feitos = feitosAntes + r.Itens.Count;
            if (_completa)
            {
                AtualizarLista();
            }

            if (r.Cancelado)
            {
                return true;
            }
        }

        return true;
    }

    /// <summary>Passos 2 a 4. Devolve verdadeiro se foi parado.</summary>
    private async Task<bool> VerificarProgramasAsync(CancellationToken ct)
    {
        Passos[1].Estado = 1;
        var prog = new Progress<PassoProgramas>(p =>
        {
            for (var i = 1; i < p.Passo - 1; i++)
            {
                Passos[i].Estado = 2;
            }

            Passos[p.Passo - 1].Estado = 1;
            Passos[p.Passo - 1].Texto = p.Texto;
            ArquivoAtual = p.Atual ?? ArquivoAtual;
            PercentualProgramas = p.Passo switch { 2 => 10, 3 => 55, _ => 80 };
        });
        try
        {
            _programas = await Task.Run(() => S.Programas.ExecutarAsync(null, prog, ct), CancellationToken.None);
        }
        catch (OperationCanceledException)
        {
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception
                                   or System.Runtime.InteropServices.COMException or System.Net.Http.HttpRequestException)
        {
            foreach (var p in Passos)
            {
                p.Estado = 2;
            }

            Passos[1].Texto = "Programas: não deu para terminar";
            Mensagem = "Não deu para olhar os programas desta vez: " + ex.Message;
            return false;
        }

        foreach (var p in Passos)
        {
            p.Estado = 2;
        }

        Passos[1].Texto = $"Programas abertos: {ExplicacaoVerificacao.Numero(_programas.ProcessosVistos)} vistos";
        Passos[2].Texto = $"Instalados e o que abre com o Windows: {ExplicacaoVerificacao.Numero(_programas.Instalados + _programas.Inicializacao)} vistos";
        PercentualProgramas = 100;
        foreach (var a in _programas.Achados)
        {
            _achados.Add(new AchadoProtecaoVM(a));
        }

        AtualizarContagemAoVivo();

        ProgramasNaoVistosTexto = _programas.NaoDeuParaVer > 0 && !Administrador
            ? $"Não deu para ver {ExplicacaoVerificacao.Numero(_programas.NaoDeuParaVer)} programas abertos (precisa de administrador)"
            : null;
        AvisoVirusTotal = _programas.AvisoVirusTotal;
        return false;
    }

    /// <summary>Arquivos que não mudaram desde a última verificação limpa e cujo SHA-256 não entrou na lista de vírus: não são lidos de novo.</summary>
    private List<string> PularInalterados(List<string> arquivos)
    {
        if (_cache is not { } cache)
        {
            return arquivos;
        }

        var ler = new List<string>(arquivos.Count);
        foreach (var a in arquivos)
        {
            try
            {
                var fi = new FileInfo(a);
                if (fi.Exists && cache.Inalterado(a, fi.Length, fi.LastWriteTimeUtc.Ticks, out var sha) && S.Bases.Procurar(sha) is null)
                {
                    _pulados++;
                    _verificados++;
                    continue;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }

            ler.Add(a);
        }

        return ler;
    }

    private void LembrarLimpos(IReadOnlyList<ResultadoItem> itens)
    {
        if (_cache is not { } cache)
        {
            return;
        }

        foreach (var i in itens)
        {
            try
            {
                if (i.Estado == EstadoItem.SemDeteccaoLocal && i.Sha256 is { } hex && Hash256.TentarHex(hex, out var h))
                {
                    var fi = new FileInfo(i.Caminho);
                    if (fi.Exists)
                    {
                        cache.Guardar(i.Caminho, fi.Length, fi.LastWriteTimeUtc.Ticks, h);
                    }
                }
                else
                {
                    cache.Remover(i.Caminho);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    /// <summary>Passo 4: o que só "pareceu suspeito" é conferido no VirusTotal (até 20 por verificação). Devolve verdadeiro se foi parado.</summary>
    private async Task<bool> ConfirmarNoVirusTotalAsync(CancellationToken ct)
    {
        _vtFeito = true;
        var duvidas = _achados.Where(a => !a.EhVirus && a.Sha256 is not null && (a.Tipo is TipoAlvo.Arquivo or TipoAlvo.ProgramaAberto or TipoAlvo.Inicializacao))
            .OrderBy(a => a.Programa?.Fraco == true).Take(VerificacaoProgramas.MaximoVirusTotal).ToList();
        if (duvidas.Count == 0)
        {
            Passos[3].Estado = 2;
            Passos[3].Texto = "VirusTotal: nada para confirmar";
            return false;
        }

        if (!S.TemVirusTotal)
        {
            Passos[3].Estado = 2;
            Passos[3].Texto = "VirusTotal: não disponível nesta versão";
            MarcarSemConfirmacao(duvidas, "Não deu para confirmar no VirusTotal.");
            return false;
        }

        Passos[3].Estado = 1;
        for (var i = 0; i < duvidas.Count; i++)
        {
            if (ct.IsCancellationRequested)
            {
                return true;
            }

            Passos[3].Texto = $"Perguntando ao VirusTotal: {i + 1} de {duvidas.Count} (ele responde até 4 por minuto)";
            PercentualProgramas = 80 + (20.0 * i / duvidas.Count);
            var a = duvidas[i];
            CataCarnica.Core.Reputation.ResultadoReputacao r;
            try
            {
                r = await S.Reputacao.ConsultarAsync(a.Sha256!, ct);
            }
            catch (OperationCanceledException)
            {
                return true;
            }

            AtualizarContagemAoVivo();
            switch (r.Estado)
            {
                case CataCarnica.Core.Reputation.EstadoReputacao.Deteccoes or CataCarnica.Core.Reputation.EstadoReputacao.ZeroSinalizando:
                    var m = r.Maliciosos ?? 0;
                    var total = r.TotalMotores ?? 0;
                    var heuristicoSo = a.Tipo == TipoAlvo.Arquivo || a.Programa?.Fraco == true;
                    if (m == 0 && (r.Suspeitos ?? 0) == 0 && heuristicoSo)
                    {
                        _achados.Remove(a);
                        Liberados.Add($"{a.Nome} · {a.Onde}");
                    }
                    else
                    {
                        Trocar(a, m, total);
                    }

                    break;
                case CataCarnica.Core.Reputation.EstadoReputacao.Desconhecido:
                    Trocar(a, null, null, " O VirusTotal nunca viu este arquivo.");
                    break;
                case CataCarnica.Core.Reputation.EstadoReputacao.LimiteAtingido:
                    AvisoVirusTotal = $"O limite de hoje do VirusTotal acabou. {(duvidas.Count - i == 1 ? "O outro fica" : $"Os outros {duvidas.Count - i} ficam")} para amanhã.";
                    MarcarSemConfirmacao(duvidas.Skip(i), "Não deu para confirmar no VirusTotal (limite do dia).");
                    i = duvidas.Count;
                    break;
                default:
                    AvisoVirusTotal = "Sem internet: o VirusTotal ficou de fora desta vez.";
                    MarcarSemConfirmacao(duvidas.Skip(i), "Não deu para confirmar no VirusTotal (sem internet).");
                    i = duvidas.Count;
                    break;
            }
        }

        AtualizarContagemAoVivo();
        Passos[3].Estado = 2;
        Passos[3].Texto = Liberados.Count > 0 ? $"VirusTotal: {Liberados.Count} liberados" : "VirusTotal: conferido";
        OnPropertyChanged(nameof(TemLiberados));
        OnPropertyChanged(nameof(LiberadosTexto));
        return false;
    }

    private void MarcarSemConfirmacao(IEnumerable<AchadoProtecaoVM> itens, string frase)
    {
        foreach (var a in itens.ToList())
        {
            Trocar(a, null, null, " " + frase);
        }
    }

    /// <summary>Troca o item pela versão com a resposta do VirusTotal (5 ou mais antivírus acusando = vírus conhecido).</summary>
    private void Trocar(AchadoProtecaoVM a, int? maliciosos, int? total, string? extra = null)
    {
        var i = _achados.IndexOf(a);
        if (i < 0)
        {
            return;
        }

        var texto = extra ?? (maliciosos == 0 ? $" No VirusTotal, nenhum de {total} antivírus acusa." : $" No VirusTotal, {maliciosos} de {total} antivírus acusam.");
        var gravidade = maliciosos >= 5 ? GravidadeAchado.Virus : a.Gravidade;
        _achados[i] = a.Programa is { } p
            ? new AchadoProtecaoVM(p with { Frase = p.Frase + texto, Gravidade = gravidade, Fraco = false })
            : new AchadoProtecaoVM(a.Resultado!, a.Frase + texto, gravidade);
    }

    public ObservableCollection<string> Liberados { get; } = [];

    public bool TemLiberados => Liberados.Count > 0;

    public string LiberadosTexto => Liberados.Count == 1
        ? "1 pareceu suspeito, mas o VirusTotal disse que está limpo"
        : $"{Liberados.Count} pareciam suspeitos, mas o VirusTotal disse que estão limpos";

    [ObservableProperty]
    public partial bool LiberadosAbertos { get; set; }

    [RelayCommand]
    private void AlternarLiberados() => LiberadosAbertos = !LiberadosAbertos;

    private void LimparResultado()
    {
        _achados.Clear();
        NaoLidos.Clear();
        _naoLidosTotal = 0;
        NaoLidosTexto = null;
        NaoLidosAbertos = false;
        ProgramasNaoVistosTexto = null;
        AvisoVirusTotal = null;
        SemNadaTexto = null;
        IgnoradosNaContaTexto = null;
        foreach (var g in Grupos)
        {
            g.MostrandoTodos = false;
        }

        QuantidadeAchados = 0;
        AtualizarContagemAoVivo();
        DesfazerTexto = null;
        _desfazer = null;
        AtualizarLista();
    }

    private IEnumerable<GrupoProtecaoVM> Grupos => [GrupoVirus, GrupoAbertos, GrupoInstalados, GrupoExtensoes, GrupoArquivos];

    // ---------- Contagem ao vivo ----------
    [ObservableProperty]
    public partial string EncontradosTexto { get; set; } = "Nada encontrado até agora.";

    [ObservableProperty]
    public partial bool EncontrouAlgo { get; set; }

    private void AtualizarContagemAoVivo()
    {
        var virus = _achados.Count(a => a.EhVirus);
        var outros = _achados.Count - virus;
        EncontrouAlgo = _achados.Count > 0;
        EncontradosTexto = _achados.Count == 0 ? "Nada encontrado até agora."
            : "Encontrado até agora: " + string.Join(" · ", new[]
            {
                virus == 0 ? null : virus == 1 ? "1 vírus conhecido" : $"{virus} vírus conhecidos",
                outros == 0 ? null : outros == 1 ? "1 suspeito" : $"{outros} suspeitos",
            }.OfType<string>());
    }

    private void Registrar(ResultadoItem r)
    {
        switch (r.Estado)
        {
            case EstadoItem.DeteccaoLocal or EstadoItem.Suspeito:
                var a = new AchadoProtecaoVM(r, ExplicacaoVerificacao.Explicar(r, FamiliasDasRegras));
                if (S.Ignorados.Contem(a.Chave))
                {
                    return;
                }

                if (!File.Exists(r.Caminho))
                {
                    a.Aviso = "O arquivo não existe mais.";
                }

                _achados.Add(a);
                AtualizarContagemAoVivo();
                break;
            case EstadoItem.Falha or EstadoItem.Inconclusivo:
                RegistrarNaoLido($"{r.Caminho}: {r.Motivo}");
                break;
        }
    }

    /// <summary>Numa verificação do PC inteiro o Windows protege milhares de arquivos: guarda só os 500 primeiros nomes.</summary>
    private void RegistrarNaoLido(string texto)
    {
        _naoLidosTotal++;
        if (NaoLidos.Count < 500)
        {
            NaoLidos.Add(texto);
        }
    }

    private IReadOnlyDictionary<string, string> FamiliasDasRegras =>
        _familias ??= S.Regras.Regras.Where(r => r.Efeito == EfeitoRegra.Pontos).ToDictionary(r => r.Id, r => r.Familia);

    private IReadOnlyDictionary<string, string>? _familias;

    private void FecharResultado()
    {
        var duracao = VerificacaoCompleta.Duracao(_tempoAtivo);
        var partes = new List<string> { $"{ExplicacaoVerificacao.Numero(_verificados)} arquivos" };
        if (_programas is { } p)
        {
            partes.Add($"{ExplicacaoVerificacao.Numero(p.ProcessosVistos)} programas abertos");
            partes.Add($"{ExplicacaoVerificacao.Numero(p.Instalados)} programas instalados");
        }

        var olhamos = "Olhamos " + Juntar(partes) + " em " + duracao + ".";
        if (_achados.Count == 0)
        {
            ResumoTitulo = "Nada encontrado";
            ResumoTexto = olhamos + " Isso não garante um PC 100% limpo.";
        }
        else
        {
            ResumoTitulo = _achados.Count == 1 ? "1 coisa precisa da sua atenção" : $"{ExplicacaoVerificacao.Numero(_achados.Count)} coisas precisam da sua atenção";
            ResumoTexto = olhamos + (_programas is null ? " Nada foi apagado." : " Nada foi apagado, fechado ou desinstalado.");
        }

        var ignorados = S.Ignorados.Itens.Count;
        IgnoradosNaContaTexto = ignorados == 0 ? null : ignorados == 1 ? "Você ignorou 1 coisa, que não entrou nesta conta" : $"Você ignorou {ignorados} coisas, que não entraram nesta conta";
        Fase = FaseProtecao.Resultado;
        AtualizarLista();
    }

    private static string Juntar(List<string> partes) => partes.Count switch
    {
        1 => partes[0],
        _ => string.Join(", ", partes[..^1]) + " e " + partes[^1],
    };

    private void AtualizarLista()
    {
        var virus = _achados.Where(a => a.EhVirus).OrderBy(a => a.Tipo == TipoAlvo.ProgramaAberto ? 0 : 1).ToList();
        foreach (var a in _achados)
        {
            a.Destaque = false;
        }

        if (virus.FirstOrDefault(a => a.TemPrincipal) is { } primeiro)
        {
            primeiro.Destaque = true; // um único botão principal por tela
        }

        GrupoVirus.Definir(virus);
        GrupoAbertos.Definir(_achados.Where(a => !a.EhVirus && a.Tipo == TipoAlvo.ProgramaAberto));
        GrupoInstalados.Definir(_achados.Where(a => !a.EhVirus && a.Tipo is TipoAlvo.Instalado or TipoAlvo.Inicializacao).OrderBy(a => a.Gravidade));
        GrupoExtensoes.Definir(_achados.Where(a => !a.EhVirus && a.Tipo == TipoAlvo.Extensao).OrderBy(a => a.Gravidade));
        GrupoArquivos.Definir(_achados.Where(a => !a.EhVirus && a.Tipo == TipoAlvo.Arquivo));
        QuantidadeAchados = _achados.Count;

        if (Fase == FaseProtecao.Resultado)
        {
            var partes = new List<string>();
            var arquivosComAchado = _achados.Count(a => a.Tipo == TipoAlvo.Arquivo);
            partes.Add($"{ExplicacaoVerificacao.Numero(Math.Max(0, _verificados - arquivosComAchado))} arquivos");
            if (_programas is { } p)
            {
                var pidsComAchado = _achados.Where(a => a.Programa?.Tipo == TipoAlvo.ProgramaAberto).Sum(a => a.Programa!.Pids.Count);
                partes.Add($"{ExplicacaoVerificacao.Numero(Math.Max(0, p.ProcessosVistos - pidsComAchado))} programas abertos");
                partes.Add($"{ExplicacaoVerificacao.Numero(Math.Max(0, p.Instalados - _achados.Count(a => a.Tipo == TipoAlvo.Instalado)))} instalados");
                if (p.Extensoes > 0)
                {
                    partes.Add($"{ExplicacaoVerificacao.Numero(Math.Max(0, p.Extensoes - _achados.Count(a => a.Tipo == TipoAlvo.Extensao)))} extensões");
                }
            }

            SemNadaTexto = TemAchados ? "Sem nada: " + Juntar(partes) + "." : null;
        }

        NaoLidosTexto = _naoLidosTotal == 0 ? null
            : (_naoLidosTotal == 1 ? "1 arquivo não deu para abrir" : $"{ExplicacaoVerificacao.Numero(_naoLidosTotal)} arquivos não deu para abrir")
              + " (em uso por outro programa ou trancados pelo Windows). É normal.";
        OnPropertyChanged(nameof(MostrarSemLista));
    }

    private void Tirar(AchadoProtecaoVM a, string texto, Func<Task<string?>>? desfazer)
    {
        _achados.Remove(a);
        AtualizarLista();
        DesfazerTexto = texto;
        _desfazer = desfazer is null ? null : async () =>
        {
            var erro = await desfazer();
            if (erro is null)
            {
                a.Aviso = null;
                _achados.Add(a);
                AtualizarLista();
            }

            return erro;
        };
        OnPropertyChanged(nameof(PodeDesfazer));
    }

    [RelayCommand]
    private void Parar() => _cts?.Cancel();

    [RelayCommand]
    private Task ContinuarDeOndeParou() => ExecutarAsync();

    [RelayCommand]
    private static void AlternarPorque(AchadoProtecaoVM? a)
    {
        if (a is not null)
        {
            a.PorqueAberto = !a.PorqueAberto;
        }
    }

    [RelayCommand]
    private static void AlternarDetalhes(AchadoProtecaoVM? a)
    {
        if (a is not null)
        {
            a.DetalhesAbertos = !a.DetalhesAbertos;
        }
    }

    [RelayCommand]
    private void AlternarNaoLidos() => NaoLidosAbertos = !NaoLidosAbertos;

    // ---------- Ações ----------
    [RelayCommand]
    private async Task PorDeLado(AchadoProtecaoVM? a)
    {
        if (a?.Caminho is not { } caminho)
        {
            return;
        }

        if (!File.Exists(caminho))
        {
            a.Aviso = "O arquivo não existe mais.";
            a.AvisoErro = false;
            return;
        }

        var r = await Task.Run(() => S.Quarentena.Mover(caminho, a.Sha256 ?? string.Empty, MotorProprio.NomeMotor, a.Etiqueta + ": " + a.Frase));
        if (!r.Sucesso)
        {
            a.Aviso = r.Mensagem.Contains("em uso", StringComparison.Ordinal)
                ? "Outro programa está usando este arquivo. Feche-o e tente de novo."
                : r.Mensagem;
            a.AvisoErro = true;
            return;
        }

        var item = S.Quarentena.Listar().FirstOrDefault(i => string.Equals(i.CaminhoOriginal, Path.GetFullPath(caminho), StringComparison.OrdinalIgnoreCase));
        AtualizarPostosDeLado();
        Tirar(a, $"\"{a.Nome}\" foi posto de lado.", item is null ? null : () =>
        {
            var d = S.Quarentena.Restaurar(item.Id);
            AtualizarPostosDeLado();
            return Task.FromResult(d.Sucesso ? null : d.Mensagem);
        });
        await S.RegistrarAsync(TipoRegistro.Varredura, "Posto de lado", a.Nome, "Concluída", new() { ["sha256"] = a.Sha256 ?? string.Empty });
    }

    [RelayCommand]
    private Task PrincipalDoItem(AchadoProtecaoVM? a) => a?.PodeFecharEPorDeLado == true ? FecharAsync(a, porDeLado: true) : PorDeLado(a);

    [RelayCommand]
    private async Task Fechar(AchadoProtecaoVM? a) => await FecharAsync(a, porDeLado: false);

    [RelayCommand]
    private async Task FecharEPorDeLado(AchadoProtecaoVM? a) => await FecharAsync(a, porDeLado: true);

    private async Task FecharAsync(AchadoProtecaoVM? a, bool porDeLado, bool sozinho = false)
    {
        if (a?.Programa is not { } p || p.Caminho is not { } caminho || a.Ocupado)
        {
            return;
        }

        if (a.Programa.NomeDoWindows && sozinho)
        {
            a.Aviso = "Tem nome de programa do Windows: só fecho com o seu clique.";
            a.AvisoErro = true;
            return;
        }

        if (a.Programa.NomeDoWindows && !Confirmar($"Fechar \"{a.Nome}\"?\n\nO nome é de um programa do Windows, mas este está fora da pasta do Windows. Fechar não desliga o PC."))
        {
            return;
        }

        a.Ocupado = true;
        try
        {
            var r = await Task.Run(() => AcoesProgramas.Fechar(p.Pids, caminho));
            switch (r)
            {
                case ResultadoFechar.SemPermissao:
                    a.Aviso = "O Windows não deixou fechar este programa. Abra o CataCarniça como administrador e tente de novo.";
                    a.AvisoErro = true;
                    return;
                case ResultadoFechar.JaFechou when !porDeLado:
                    a.Aviso = "Este programa já fechou.";
                    a.AvisoErro = false;
                    return;
            }

            await S.RegistrarAsync(TipoRegistro.Varredura, "Programa fechado", a.Nome, "Concluída", new() { ["caminho"] = caminho });
            if (!porDeLado)
            {
                Tirar(a, $"\"{a.Nome}\" foi fechado.", null);
                return;
            }

            await Task.Delay(500); // o Windows solta o arquivo logo depois que o processo sai
            if (!File.Exists(caminho))
            {
                Tirar(a, $"\"{a.Nome}\" foi fechado. O arquivo já não estava lá.", null);
                return;
            }

            var q = await Task.Run(() => S.Quarentena.Mover(caminho, a.Sha256 ?? string.Empty, MotorProprio.NomeMotor, a.Etiqueta + ": " + a.Frase));
            if (!q.Sucesso)
            {
                a.Aviso = "Fechei o programa, mas não deu para pôr de lado: " + q.Mensagem;
                a.AvisoErro = true;
                return;
            }

            var item = S.Quarentena.Listar().FirstOrDefault(i => string.Equals(i.CaminhoOriginal, Path.GetFullPath(caminho), StringComparison.OrdinalIgnoreCase));
            AtualizarPostosDeLado();
            Tirar(a, $"\"{a.Nome}\" foi fechado e posto de lado.", item is null ? null : () =>
            {
                var d = S.Quarentena.Restaurar(item.Id);
                AtualizarPostosDeLado();
                return Task.FromResult(d.Sucesso ? null : d.Mensagem);
            });
        }
        finally
        {
            a.Ocupado = false;
        }
    }

    [RelayCommand]
    private async Task TirarDaInicializacao(AchadoProtecaoVM? a)
    {
        if (a?.Programa?.Inicializacao is not { } item || a.Ocupado)
        {
            return;
        }

        a.Ocupado = true;
        try
        {
            var (feito, erro) = await Task.Run(() => AcoesProgramas.Tirar(item, S.PastaInicializacaoGuardada));
            if (feito is null)
            {
                a.Aviso = erro;
                a.AvisoErro = erro is not "Já não abre com o Windows.";
                return;
            }

            await S.DiarioInicializacao.AdicionarAsync(feito);
            await S.RegistrarAsync(TipoRegistro.Varredura, "Tirado da inicialização", a.Nome, "Concluída", new() { ["origem"] = item.Origem });
            Tirar(a, $"\"{(item.Tipo == TipoInicializacao.Tarefa || item.Tipo == TipoInicializacao.Servico ? item.Nome : a.Nome)}\" não abre mais com o Windows.", async () =>
            {
                var e = await Task.Run(() => AcoesProgramas.Devolver(feito));
                if (e is null)
                {
                    await S.DiarioInicializacao.RemoverAsync(feito.Id);
                }

                return e;
            });
        }
        finally
        {
            a.Ocupado = false;
        }
    }

    [RelayCommand]
    private async Task Desinstalar(AchadoProtecaoVM? a)
    {
        if (a?.Programa?.Instalado is not { } p || a.Ocupado)
        {
            return;
        }

        if (!ColetorProgramas.AindaInstalado(p))
        {
            a.Aviso = "Já não está instalado.";
            a.AvisoErro = false;
            return;
        }

        if (!Confirmar($"Desinstalar \"{p.Nome}\"?\n\nVou abrir o desinstalador do próprio programa. Quando ele terminar, confiro de novo."))
        {
            return;
        }

        a.Ocupado = true;
        a.Aviso = "Esperando o desinstalador terminar…";
        a.AvisoErro = false;
        try
        {
            var ainda = await AcoesProgramas.DesinstalarAsync(p, CancellationToken.None);
            if (ainda is null)
            {
                a.Aviso = "O desinstalador não abriu. Desinstale pelas Configurações do Windows.";
                a.AvisoErro = true;
                return;
            }

            if (ainda.Value)
            {
                a.Aviso = "Ainda está instalado. Se o desinstalador não abriu, tente de novo ou desinstale pelas Configurações do Windows.";
                a.AvisoErro = false;
                return;
            }

            await S.RegistrarAsync(TipoRegistro.Varredura, "Programa desinstalado", p.Nome, "Concluída");
            Tirar(a, $"\"{p.Nome}\" foi desinstalado.", null);
        }
        finally
        {
            a.Ocupado = false;
        }
    }

    [RelayCommand]
    private async Task TirarPolitica(AchadoProtecaoVM? a)
    {
        if (a?.Programa?.Extensao?.Politica is not { } pol || a.Ocupado)
        {
            return;
        }

        if (!Confirmar($"Tirar a instalação forçada de \"{a.Nome}\"?\n\nVou apagar a política do Windows que obriga o {a.Programa.Extensao.Navegador} a ter esta extensão. Na próxima vez que o navegador abrir, ela sai sozinha (ou você remove pela página de extensões)."))
        {
            return;
        }

        var erro = await Task.Run(() => ColetorExtensoes.TirarPolitica(pol));
        if (erro is not null)
        {
            a.Aviso = erro;
            a.AvisoErro = true;
            RegistroApp.Aviso($"Extensão: não tirei a política de {a.Nome}: {erro}");
            return;
        }

        await S.RegistrarAsync(TipoRegistro.Varredura, "Instalação forçada tirada", a.Nome, "Concluída", new() { ["chave"] = pol.Chave, ["valor"] = pol.Valor });
        Tirar(a, $"A instalação forçada de \"{a.Nome}\" foi tirada.", () => Task.FromResult(ColetorExtensoes.DevolverPolitica(pol)));
    }

    [RelayCommand]
    private static void AbrirExtensoes(AchadoProtecaoVM? a)
    {
        if (a?.Programa?.Extensao is { } e)
        {
            RegistroApp.Info($"Abrindo a página de extensões do {e.Navegador}");
            ColetorExtensoes.AbrirPagina(e);
        }
    }

    [RelayCommand]
    private async Task Ignorar(AchadoProtecaoVM? a)
    {
        if (a is null)
        {
            return;
        }

        if (a.EhVirus && !Confirmar($"Ignorar um vírus conhecido?\n\n\"{a.Nome}\" está na lista de vírus. Ignorando, o app não avisa mais sobre ele, mas ele continua no PC.", icone: MessageBoxImage.Warning))
        {
            return;
        }

        var item = new ItemIgnorado(a.Tipo, a.Chave, a.Nome, a.Onde, DateTimeOffset.Now);
        await S.Ignorados.AdicionarAsync(item);
        AtualizarIgnorados();
        Tirar(a, $"\"{a.Nome}\" foi ignorado.", async () =>
        {
            await S.Ignorados.RemoverAsync(item.Chave);
            AtualizarIgnorados();
            return null;
        });
    }

    [RelayCommand]
    private async Task Desfazer()
    {
        if (_desfazer is not { } d)
        {
            DesfazerTexto = null;
            return;
        }

        _desfazer = null;
        var erro = await d();
        DesfazerTexto = erro;
        OnPropertyChanged(nameof(PodeDesfazer));
    }

    // ---------- Postos de lado e ignorados ----------
    private FaseProtecao _faseAnterior = FaseProtecao.Pronta;

    [RelayCommand]
    private void AbrirPostosDeLado()
    {
        AtualizarPostosDeLado();
        if (EmPaginaPrincipal)
        {
            _faseAnterior = Fase;
        }

        Fase = FaseProtecao.PostosDeLado;
    }

    [RelayCommand]
    private void AbrirIgnorados()
    {
        AtualizarIgnorados();
        if (EmPaginaPrincipal)
        {
            _faseAnterior = Fase;
        }

        Fase = FaseProtecao.Ignorados;
    }

    [RelayCommand]
    private void Voltar() => Fase = _faseAnterior is FaseProtecao.PostosDeLado or FaseProtecao.Ignorados or FaseProtecao.Verificando ? FaseProtecao.Pronta : _faseAnterior;

    [RelayCommand]
    private async Task VoltarAAvisar(ItemIgnoradoVM? i)
    {
        if (i is null)
        {
            return;
        }

        await S.Ignorados.RemoverAsync(i.Item.Chave);
        AtualizarIgnorados();
        Mensagem = $"\"{i.Nome}\" volta a aparecer na próxima verificação.";
    }

    [RelayCommand]
    private async Task Devolver(ItemPostoDeLadoVM? i)
    {
        if (i is null || !Confirmar($"Devolver \"{i.Nome}\" para {Path.GetDirectoryName(i.Item.CaminhoOriginal)}?\n\nEle foi posto de lado porque: {i.Item.Motivo}\n\nSó devolva se tiver certeza de que é seguro."))
        {
            return;
        }

        var r = await Task.Run(() => S.Quarentena.Restaurar(i.Item.Id));
        Mensagem = r.Mensagem;
        AtualizarPostosDeLado();
    }

    [RelayCommand]
    private void ApagarDeVez(ItemPostoDeLadoVM? i)
    {
        if (i is null || !Confirmar($"Apagar \"{i.Nome}\" de vez? Depois não dá para devolver.", icone: MessageBoxImage.Warning))
        {
            return;
        }

        Mensagem = S.Quarentena.Excluir(i.Item.Id).Mensagem;
        AtualizarPostosDeLado();
    }

    // ---------- Proteção em tempo real ----------
    /// <summary>Liga ou desliga o tempo real (downloads, programas que abrem, conexões). Chamado na abertura e ao mudar a chave.</summary>
    public void AplicarVigia()
    {
        S.Monitor?.Dispose();
        S.Monitor = null;
        S.Vigia?.Dispose();
        S.Vigia = null;
        if (S.Demo || !S.Configuracoes.VigiarDownloads)
        {
            return;
        }

        var m = new MonitorPastas(RaizesPadrao.Select(p => new PastaMonitorada(p, false)), AoArquivoNovoAsync);
        m.Iniciar();
        S.Monitor = m;
        var v = new VigiaTempoReal(S.Programas, () => S.Listas.Servidores, () => S.Listas.Certificados, S.Ignorados.Contem, AoAlerta);
        v.Iniciar();
        S.Vigia = v;
    }

    private void AoAlerta(AlertaTempoReal alerta)
    {
        if (Application.Current?.Dispatcher is not { } disp)
        {
            return;
        }

        disp.InvokeAsync(async () =>
        {
            var a = new AchadoProtecaoVM(alerta.Achado);
            await S.RegistrarAsync(TipoRegistro.Varredura, "Proteção em tempo real", alerta.Titulo, alerta.Achado.Gravidade.ToString());

            // Vírus conhecido que abriu: fecha e põe de lado sozinho (pedido do Dev, 09/12). Conexão suspeita só avisa.
            if (alerta.Tipo == TipoAlerta.ProgramaAberto && alerta.Achado.VirusConhecido && S.Configuracoes.PorDeLadoSozinho && !S.Demo)
            {
                await FecharAsync(a, porDeLado: true, sozinho: true);
                if (a.Aviso is null)
                {
                    RegistroApp.Info($"Proteção: vírus conhecido aberto, fechado e posto de lado sozinho · {a.Caminho}");
                    AvisarPostoDeLado(a.Nome, "Era um vírus conhecido e estava aberto. O CataCarniça fechou o programa e tirou o arquivo de onde estava.", false);
                    return;
                }

                RegistroApp.Aviso($"Proteção: não deu para fechar e pôr de lado sozinho · {a.Caminho} · {a.Aviso}");
            }

            _main.Alertar(alerta.Titulo, alerta.Texto, () => MostrarAchado(a, "A proteção em tempo real encontrou isto agora."));
        });
    }

    /// <summary>Balão, faixa e registro de algo que a proteção pôs de lado sozinha; o clique abre "Arquivos postos de lado".</summary>
    private void AvisarPostoDeLado(string nome, string texto, bool teste)
    {
        AtualizarPostosDeLado();
        _main.Alertar($"Vírus posto de lado: {nome}", texto + " Se precisar dele, clique e use Devolver.", () =>
        {
            AbrirPostosDeLado();
            _main.IrPara(this);
        });
        _main.AvisoTom = teste ? Tom.Atencao : Tom.Ruim;
        _main.AvisoDestino = null;
        _main.AvisoGlobal = $"Vírus posto de lado: {nome}";
    }

    /// <summary>
    /// Põe de lado sem ninguém clicar. O navegador pode ainda estar terminando de gravar ou o antivírus do Windows lendo o
    /// arquivo, então tenta algumas vezes enquanto ele estiver em uso.
    /// </summary>
    private async Task<string?> PorDeLadoSozinhoAsync(string caminho, string? sha, string motivo)
    {
        for (var i = 0; ; i++)
        {
            if (!File.Exists(caminho))
            {
                return "O arquivo já não estava lá.";
            }

            var r = await Task.Run(() => S.Quarentena.Mover(caminho, sha ?? string.Empty, MotorProprio.NomeMotor, motivo));
            if (r.Sucesso)
            {
                return null;
            }

            if (i >= 4 || !r.Mensagem.Contains("em uso", StringComparison.Ordinal))
            {
                return r.Mensagem;
            }

            await Task.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary>Abre a Proteção já no item (clique no aviso perto do relógio).</summary>
    private void MostrarAchado(AchadoProtecaoVM a, string texto)
    {
        if (Fase is FaseProtecao.Verificando)
        {
            _main.IrPara(this);
            return;
        }

        if (Fase is not FaseProtecao.Resultado)
        {
            LimparResultado();
        }

        if (!_achados.Any(x => x.Chave == a.Chave))
        {
            _achados.Add(a);
        }

        ResumoTitulo = _achados.Count == 1 ? "1 coisa precisa da sua atenção" : $"{_achados.Count} coisas precisam da sua atenção";
        ResumoTexto = texto + " O CataCarniça não fechou nem apagou nada.";
        Fase = FaseProtecao.Resultado;
        AtualizarLista();
        _main.IrPara(this);
    }

    private async Task AoArquivoNovoAsync(string caminho, CancellationToken ct)
    {
        if (!TiposQueRodam.PodeRodar(caminho))
        {
            return;
        }

        var r = await Task.Run(() => S.MotorProprio.Analisar(caminho, ct), ct).ConfigureAwait(false);
        if (r.Estado is not (EstadoItem.DeteccaoLocal or EstadoItem.Suspeito) || S.Ignorados.Contem(AnalisadorProgramas.ChaveArquivo(r.Sha256, r.Caminho))
            || Application.Current?.Dispatcher is not { } disp)
        {
            return;
        }

        await disp.InvokeAsync(async () =>
        {
            var a = new AchadoProtecaoVM(r, ExplicacaoVerificacao.Explicar(r, FamiliasDasRegras));
            var nome = Path.GetFileName(caminho);
            await S.RegistrarAsync(TipoRegistro.Varredura, "Proteção em tempo real", $"{nome}: {a.Etiqueta}", r.Estado.ToString());

            // Vírus conhecido no download: põe de lado sozinho (pedido do Dev, 09/12). Suspeito continua só avisando.
            if (a.EhVirus && S.Configuracoes.PorDeLadoSozinho && !S.Demo)
            {
                var erro = await PorDeLadoSozinhoAsync(caminho, r.Sha256, a.Etiqueta + ": " + a.Frase);
                if (erro is null)
                {
                    RegistroApp.Info($"Proteção: download posto de lado sozinho · {caminho} · {a.Etiqueta}");
                    await S.RegistrarAsync(TipoRegistro.Varredura, "Posto de lado sozinho", nome, "Concluída", new() { ["sha256"] = r.Sha256 ?? string.Empty });
                    AvisarPostoDeLado(nome, a.EhTeste
                        ? "Era o arquivo de teste EICAR: a proteção funcionou. Ele foi tirado da pasta de downloads."
                        : "Era um vírus conhecido. O CataCarniça tirou o arquivo da pasta de downloads antes que ele abrisse.", a.EhTeste);
                    return;
                }

                RegistroApp.Aviso($"Proteção: não deu para pôr de lado sozinho · {caminho} · {erro}");
            }

            var titulo = a.EhVirus ? $"Vírus no download: {nome}" : $"Download suspeito: {nome}";
            _main.Alertar(titulo, a.Frase + " Clique para ver.", () => MostrarAchado(a, "A proteção em tempo real encontrou este download."));
            _main.AvisoTom = Tom.Ruim;
            _main.AvisoDestino = null;
            _main.AvisoGlobal = titulo;
        });
    }
}
