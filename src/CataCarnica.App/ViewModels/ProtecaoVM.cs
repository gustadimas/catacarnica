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
    public AchadoProtecaoVM(ResultadoItem r, string explicacao)
    {
        Resultado = r;
        Tipo = TipoAlvo.Arquivo;
        Gravidade = r.Estado == EstadoItem.DeteccaoLocal ? GravidadeAchado.Virus : GravidadeAchado.Suspeito;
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

    public string Etiqueta => Gravidade switch
    {
        GravidadeAchado.Virus => "Vírus conhecido",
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
    private CancellationTokenSource? _cts;
    private List<string> _restantes = [];
    private bool _carregando;

    public ProtecaoVM(Servicos s, MainViewModel main)
        : base(s, "Proteção", "")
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
        _carregando = true;
        VigiarDownloads = s.Configuracoes.VigiarDownloads;
        _carregando = false;
        Passos = [new("Arquivos"), new("Programas abertos"), new("Instalados e o que abre com o Windows"), new("Perguntar ao VirusTotal sobre o que ficou em dúvida")];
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
        nameof(MostrarVigia), nameof(MostrarChaves), nameof(MostrarChavesNoTopo), nameof(EmPaginaPrincipal), nameof(MostrarSemLista))]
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

    // ---------- Listas, chaves, vigia ----------
    [ObservableProperty]
    public partial string? ListaTexto { get; set; }

    [ObservableProperty]
    public partial bool ListaAtencao { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TemListaAcao))]
    public partial string? ListaAcaoTexto { get; set; }

    public bool TemListaAcao => ListaAcaoTexto is not null;

    public bool TemListaHashes => S.Bases.Estados(DateTimeOffset.Now).Any(e => e.Existe && e.Fonte != ColecaoBasesHashes.FonteUsuario);

    /// <summary>Verificou sem lista: avisa acima do resultado, dizendo por quê.</summary>
    public bool MostrarSemLista => EmResultado && !TemListaHashes;

    public string SemListaTexto
    {
        get
        {
            const string so = "esta verificação achou vírus só pelo comportamento.";
            if (!S.ChaveMalwareBazaar.Existe)
            {
                return "Sem a lista, só acho vírus pelo comportamento.";
            }

            var est = S.Listas.Estado;
            return S.Listas.Atualizando ? "A lista de vírus ainda está baixando, então " + so
                : est.ChaveRecusada ? "O abuse.ch recusou a chave, então " + so
                : est.UltimoErro is { } e ? $"A lista não baixou ({e.TrimEnd('.')}), então " + so
                : "A lista de vírus ainda não baixou, então " + so;
        }
    }

    public string? SemListaAcaoTexto => !S.ChaveMalwareBazaar.Existe ? "Ligar listas"
        : S.Listas.Atualizando ? null
        : S.Listas.Estado.ChaveRecusada ? "Trocar chave"
        : S.Listas.Estado.UltimoErro is not null ? "Tentar de novo"
        : "Baixar agora";

    public bool TemSemListaAcao => SemListaAcaoTexto is not null;

    [RelayCommand]
    private async Task SemListaAcao()
    {
        if (!S.ChaveMalwareBazaar.Existe || S.Listas.Estado.ChaveRecusada)
        {
            ChavesAbertas = true;
            return;
        }

        await AtualizarListasAsync(true);
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MostrarChaves), nameof(MostrarChavesNoTopo))]
    public partial bool ChavesAbertas { get; set; }

    /// <summary>No pé da tela: primeira vez (falta chave) ou aberto em "Chaves e listas" com a tela pronta.</summary>
    public bool MostrarChaves => !MostrarChavesNoTopo && Fase is FaseProtecao.Pronta or FaseProtecao.Resultado && (ChavesAbertas || !S.ChaveMalwareBazaar.Existe || !S.Chave.Existe);

    /// <summary>Aberto pelo resultado ("Ligar listas", "Trocar chave"): aparece logo abaixo do resumo, onde a pessoa está olhando.</summary>
    public bool MostrarChavesNoTopo => EmResultado && ChavesAbertas;

    [ObservableProperty]
    public partial string? ChaveAbuse { get; set; }

    [ObservableProperty]
    public partial string? ChaveVirusTotal { get; set; }

    public string DicaChaveAbuse => S.ChaveMalwareBazaar.Existe ? "Chave salva. Cole outra para trocar." : "Cole a chave aqui";

    public string DicaChaveVirusTotal => S.Chave.Existe ? "Chave salva. Cole outra para trocar." : "Cole a chave aqui";

    public static string RotaChaveAbuse => RotasWindows.ChaveAbuse;

    public static string RotaChaveVirusTotal => RotasWindows.ChaveVirusTotal;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TemSemAntivirus))]
    public partial string? SemAntivirusTexto { get; set; }

    public bool TemSemAntivirus => SemAntivirusTexto is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VigiarTexto))]
    public partial bool VigiarDownloads { get; set; }

    public string VigiarTexto => VigiarDownloads
        ? "Ligado. Cada arquivo baixado é verificado assim que termina, enquanto o CataCarniça estiver aberto."
        : "Desligado. Só verifica quando você mandar.";

    async partial void OnVigiarDownloadsChanged(bool value)
    {
        if (_carregando)
        {
            return;
        }

        await S.SalvarConfiguracoesAsync(S.Configuracoes with { VigiarDownloads = value });
        AplicarVigia();
    }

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
        OnPropertyChanged(nameof(MostrarChaves));
        _ = LerAntivirusAsync();
        return Task.CompletedTask;
    }

    private async Task LerAntivirusAsync()
    {
        if (S.Demo)
        {
            return;
        }

        var avs = await Task.Run(CataCarnica.Windows.Seguranca.LeitorDefender.ListarAntivirus);
        SemAntivirusTexto = avs.Any(a => a.Contains("(ligado", StringComparison.Ordinal))
            ? null
            : "O Windows está sem antivírus em tempo real. O CataCarniça vigia os downloads enquanto está aberto.";
    }

    private void AtualizarUltima()
    {
        var c = S.Configuracoes;
        UltimaVerificacaoTexto = c.UltimaVerificacaoEm is { } em
            ? $"Última verificação: {em.ToLocalTime():dd/MM, HH}h{em.ToLocalTime():mm} · "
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

    // ---------- Listas do abuse.ch ----------
    /// <summary>Na abertura do app e a cada hora: baixa as listas se passou um dia (só com a chave salva).</summary>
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
        if (S.Demo || S.ChaveMalwareBazaar.Ler() is not { Length: > 0 } chave || S.Listas.Atualizando || (!forcar && !S.Listas.Vencida(DateTimeOffset.Now)))
        {
            AtualizarTextoLista();
            return;
        }

        ListaTexto = "Atualizando a lista de vírus…";
        ListaAtencao = false;
        ListaAcaoTexto = null;
        AvisarLista();
        var prog = new Progress<string>(t => ListaTexto = t);
        try
        {
            await Task.Run(() => S.Listas.AtualizarAsync(chave, forcar, prog, CancellationToken.None));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            S.Listas.Estado.UltimoErro = "Não deu para salvar a lista: " + ex.Message;
        }

        AtualizarTextoLista();
        AvisarLista();
    }

    private void AvisarLista()
    {
        OnPropertyChanged(nameof(TemListaHashes));
        OnPropertyChanged(nameof(MostrarSemLista));
        OnPropertyChanged(nameof(SemListaTexto));
        OnPropertyChanged(nameof(SemListaAcaoTexto));
        OnPropertyChanged(nameof(TemSemListaAcao));
    }

    private void AtualizarTextoLista()
    {
        var est = S.Listas.Estado;
        if (!S.ChaveMalwareBazaar.Existe)
        {
            ListaTexto = TemListaHashes ? DescreverLista() : null;
            ListaAtencao = false;
            ListaAcaoTexto = null;
            return;
        }

        if (est.ChaveRecusada)
        {
            ListaTexto = "O abuse.ch recusou a chave.";
            ListaAtencao = true;
            ListaAcaoTexto = "Trocar chave";
            return;
        }

        if (est.UltimoErro is { } erro)
        {
            var antes = est.UltimoSucesso is { } u ? $" Usando a de {u.ToLocalTime():dd/MM}." : string.Empty;
            ListaTexto = (erro.StartsWith("Sem internet", StringComparison.Ordinal) ? "Não deu para atualizar a lista (sem internet)." : "Não deu para atualizar a lista: " + erro) + antes;
            ListaAtencao = true;
            ListaAcaoTexto = "Tentar de novo";
            return;
        }

        ListaTexto = DescreverLista();
        ListaAtencao = false;
        ListaAcaoTexto = null;
    }

    private string DescreverLista()
    {
        var agora = DateTimeOffset.Now;
        var virus = S.Bases.Estados(agora).Where(e => e.Existe).Sum(e => e.Quantidade);
        var quando = S.Listas.Estado.UltimoSucesso ?? S.Bases.Estados(agora).Where(e => e.Existe).Max(e => e.DataImportacao);
        var data = quando is { } q
            ? (q.ToLocalTime().Date == DateTime.Today ? $"hoje, {q.ToLocalTime():HH}h{q.ToLocalTime():mm}" : $"em {q.ToLocalTime():dd/MM}")
            : "sem data";
        var servidores = S.Listas.Servidores.Quantidade;
        return $"Lista de vírus atualizada {data} · {ExplicacaoVerificacao.Numero(virus)} vírus"
               + (servidores > 0 ? $" · {ExplicacaoVerificacao.Numero(servidores)} servidores de vírus" : string.Empty);
    }

    [RelayCommand]
    private async Task ListaAcao()
    {
        if (S.Listas.Estado.ChaveRecusada)
        {
            ChavesAbertas = true;
            return;
        }

        await AtualizarListasAsync(true);
    }

    [RelayCommand]
    private void AlternarChaves() => ChavesAbertas = !ChavesAbertas;

    [RelayCommand]
    private async Task SalvarChaves()
    {
        var abuse = ChaveAbuse?.Trim();
        var vt = ChaveVirusTotal?.Trim();
        if (string.IsNullOrEmpty(abuse) && string.IsNullOrEmpty(vt))
        {
            Mensagem = "Cole pelo menos uma chave.";
            return;
        }

        if (!string.IsNullOrEmpty(abuse))
        {
            S.ChaveMalwareBazaar.Salvar(abuse);
            S.Listas.Estado.ChaveRecusada = false;
            S.Listas.Estado.UltimoErro = null;
        }

        if (!string.IsNullOrEmpty(vt))
        {
            S.Chave.Salvar(vt);
            S.Reputacao.RedefinirCredencial();
            await S.SalvarConfiguracoesAsync(S.Configuracoes with { ReputacaoAtivada = true, ConsentimentoReputacao = true });
        }

        ChaveAbuse = ChaveVirusTotal = null;
        ChavesAbertas = false;
        Mensagem = "Chaves salvas.";
        OnPropertyChanged(nameof(MostrarChaves));
        OnPropertyChanged(nameof(MostrarChavesNoTopo));
        AvisarLista();
        OnPropertyChanged(nameof(DicaChaveAbuse));
        OnPropertyChanged(nameof(DicaChaveVirusTotal));
        if (!string.IsNullOrEmpty(abuse))
        {
            await AtualizarListasAsync(true);
        }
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

    [ObservableProperty]
    public partial string? EtapaTexto { get; set; }

    private async Task VerificarAsync(IReadOnlyList<string> raizes, string nomeEscopo, bool comProgramas)
    {
        if (Fase == FaseProtecao.Verificando)
        {
            return;
        }

        IniciarNova(nomeEscopo, completa: false, comProgramas);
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
                _ => "Perguntar ao VirusTotal sobre o que ficou em dúvida",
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
                    Passos[0].Texto = $"Arquivos: {ExplicacaoVerificacao.Numero(_verificados)} verificados";
                }
            }

            if (!cancelado && _comProgramas && _programas is null)
            {
                cancelado = await VerificarProgramasAsync(ct);
            }
        }
        finally
        {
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
        }

        if (cancelado || ct.IsCancellationRequested)
        {
            ParadaTexto = $"{ExplicacaoVerificacao.Numero(_verificados)} arquivos verificados até agora, "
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
        });
        AtualizarUltima();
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

                foreach (var ig in en.Ignorados.Where(i => i.Motivo.StartsWith("Acesso negado", StringComparison.Ordinal)))
                {
                    RegistrarNaoLido($"{ig.Caminho}: pasta sem permissão de leitura");
                }

                _restantes = en.Arquivos.Where(a => !VerificacaoCompleta.Ignorar(a, S.Caminhos.Raiz)).ToList();
                Total = _restantes.Count;
                if (_restantes.Count == 0)
                {
                    continue;
                }
            }

            var prog = new Progress<ResultadoItem>(r =>
            {
                Feitos++;
                ArquivoAtual = r.Caminho;
                Passos[0].Texto = $"Arquivos: {ProgressoTexto}";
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
            var vt = S.Chave.Existe && S.Configuracoes.ReputacaoAtivada ? S.Reputacao : null;
            _programas = await Task.Run(() => S.Programas.ExecutarAsync(vt, prog, ct), CancellationToken.None);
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

        ProgramasNaoVistosTexto = _programas.NaoDeuParaVer > 0 && !Administrador
            ? $"Não deu para ver {ExplicacaoVerificacao.Numero(_programas.NaoDeuParaVer)} programas abertos (precisa de administrador)"
            : null;
        AvisoVirusTotal = _programas.AvisoVirusTotal;
        return false;
    }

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
        DesfazerTexto = null;
        _desfazer = null;
        AtualizarLista();
    }

    private IEnumerable<GrupoProtecaoVM> Grupos => [GrupoVirus, GrupoAbertos, GrupoInstalados, GrupoArquivos];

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
            }

            SemNadaTexto = TemAchados ? "Sem nada: " + Juntar(partes) + "." : null;
        }

        NaoLidosTexto = _naoLidosTotal == 0 ? null
            : _naoLidosTotal == 1 ? "1 arquivo não pôde ser lido (em uso ou sem permissão)."
            : $"{ExplicacaoVerificacao.Numero(_naoLidosTotal)} arquivos não puderam ser lidos (em uso, protegidos pelo Windows ou sem permissão)"
              + (_naoLidosTotal > NaoLidos.Count ? $"; mostrando os {NaoLidos.Count} primeiros." : ".");
        AvisarLista();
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

    private async Task FecharAsync(AchadoProtecaoVM? a, bool porDeLado)
    {
        if (a?.Programa is not { } p || p.Caminho is not { } caminho || a.Ocupado)
        {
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

    [RelayCommand]
    private void OpcoesAvancadas() => _main.IrPara(_main.Varredura);

    // ---------- Vigiar novos downloads ----------
    /// <summary>Liga ou desliga o vigia conforme a configuração. Chamado na abertura do app e ao mudar a chave.</summary>
    public void AplicarVigia()
    {
        S.Monitor?.Dispose();
        S.Monitor = null;
        if (S.Demo || !S.Configuracoes.VigiarDownloads)
        {
            return;
        }

        var m = new MonitorPastas(RaizesPadrao.Select(p => new PastaMonitorada(p, false)), AoArquivoNovoAsync);
        m.Iniciar();
        S.Monitor = m;
    }

    private async Task AoArquivoNovoAsync(string caminho, CancellationToken ct)
    {
        var r = await Task.Run(() => S.MotorProprio.Analisar(caminho, ct), ct).ConfigureAwait(false);
        if (r.Estado is not (EstadoItem.DeteccaoLocal or EstadoItem.Suspeito) || S.Ignorados.Contem(AnalisadorProgramas.ChaveArquivo(r.Sha256, r.Caminho))
            || Application.Current?.Dispatcher is not { } disp)
        {
            return;
        }

        await disp.InvokeAsync(async () =>
        {
            if (Fase is FaseProtecao.Pronta or FaseProtecao.Resultado)
            {
                if (Fase == FaseProtecao.Pronta)
                {
                    LimparResultado();
                }

                Registrar(r);
                ResumoTitulo = _achados.Count == 1 ? "1 coisa precisa da sua atenção" : $"{_achados.Count} coisas precisam da sua atenção";
                ResumoTexto = "O \"Vigiar novos downloads\" encontrou este arquivo. O CataCarniça não apagou nada.";
                Fase = FaseProtecao.Resultado;
                AtualizarLista();
            }

            _main.AvisoTom = Tom.Ruim;
            _main.AvisoDestino = null;
            _main.AvisoGlobal = $"Download suspeito: {Path.GetFileName(caminho)}";
            await S.RegistrarAsync(TipoRegistro.Varredura, "Vigiar novos downloads", $"{Path.GetFileName(caminho)}: {ExplicacaoVerificacao.Etiqueta(r.Estado)}", r.Estado.ToString());
        });
    }
}
