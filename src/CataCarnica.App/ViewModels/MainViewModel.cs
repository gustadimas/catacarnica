using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CataCarnica.App.ViewModels;

/// <summary>
/// Navegação simples (DESIGN.md 2026-11-27): 4 áreas + "Mais ferramentas". As telas antigas continuam, sem sair do app,
/// atrás de "Mais ferramentas" (esconder sem apagar).
/// </summary>
public sealed partial class MainViewModel : ObservableObject
{
    public MainViewModel(Servicos s)
    {
        ArgumentNullException.ThrowIfNull(s);
        Servicos = s;
        Sensores = new SensoresVM(s);
        Varredura = new VarreduraVM(s);
        Hardware = new HardwareVM(s);
        Armazenamento = new ArmazenamentoVM(s);
        Diagnostico = new DiagnosticoVM(s, this);
        Acoes = new AcoesVM(s);
        Configuracoes = new ConfiguracoesVM(s);

        Inicio = new InicioVM(s, this);
        Protecao = new ProtecaoVM(s, this);
        Otimizar = new OtimizarVM(s, this);
        Desempenho = new DesempenhoVM(s, this);
        Espaco = new EspacoVM(s, this);
        MaisFerramentas = new MaisFerramentasVM(s, this) { Separador = true };
        Ferramentas = [Hardware, Diagnostico, Acoes, Sensores, Configuracoes, Varredura, Armazenamento];
        Paginas = [Inicio, Protecao, Otimizar, Desempenho, Espaco, MaisFerramentas];
        PaginaAtual = Inicio;
        Protecao.AplicarVigia();
        Otimizar.AplicarModoPartida();
    }

    public Servicos Servicos { get; }

    public bool Demo => Servicos.Demo;

    /// <summary>Itens do menu lateral.</summary>
    public ObservableCollection<PaginaVM> Paginas { get; }

    /// <summary>Telas que ficam em "Mais ferramentas".</summary>
    public IReadOnlyList<PaginaVM> Ferramentas { get; }

    public InicioVM Inicio { get; }
    public ProtecaoVM Protecao { get; }
    public OtimizarVM Otimizar { get; }
    public DesempenhoVM Desempenho { get; }
    public EspacoVM Espaco { get; }
    public MaisFerramentasVM MaisFerramentas { get; }

    public SensoresVM Sensores { get; }
    public VarreduraVM Varredura { get; }
    public HardwareVM Hardware { get; }
    public ArmazenamentoVM Armazenamento { get; }
    public DiagnosticoVM Diagnostico { get; }
    public AcoesVM Acoes { get; }
    public ConfiguracoesVM Configuracoes { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EmFerramenta))]
    public partial PaginaVM? PaginaAtual { get; set; }

    /// <summary>Página escolhida no menu lateral (as ferramentas não aparecem nele).</summary>
    public PaginaVM? ItemMenu
    {
        get => PaginaAtual is { } p && Paginas.Contains(p) ? p : EmFerramenta ? MaisFerramentas : null;
        set
        {
            if (value is not null && !ReferenceEquals(value, ItemMenu))
            {
                PaginaAtual = value;
            }
        }
    }

    /// <summary>Uma tela de "Mais ferramentas" está aberta: mostra o caminho de volta.</summary>
    public bool EmFerramenta => PaginaAtual is { } p && Ferramentas.Contains(p);

    /// <summary>Aviso que vale para o app todo (ex.: download suspeito achado pelo "Vigiar novos downloads").</summary>
    [ObservableProperty]
    public partial string? AvisoGlobal { get; set; }

    /// <summary>Cor do ponto do aviso (vermelho para download suspeito, cinza para informação).</summary>
    [ObservableProperty]
    public partial CataCarnica.Core.Simples.Tom AvisoTom { get; set; } = CataCarnica.Core.Simples.Tom.Ruim;

    /// <summary>Para onde "Ver" leva; nulo = Proteção.</summary>
    public PaginaVM? AvisoDestino { get; set; }

    partial void OnPaginaAtualChanged(PaginaVM? oldValue, PaginaVM? newValue)
    {
        OnPropertyChanged(nameof(ItemMenu));
        if (oldValue is not null)
        {
            _ = oldValue.AoSairAsync();
        }

        if (newValue is not null)
        {
            _ = newValue.AoEntrarAsync();
        }
    }

    public void IrPara(PaginaVM pagina) => PaginaAtual = pagina;

    [RelayCommand]
    private void VoltarParaFerramentas() => PaginaAtual = MaisFerramentas;

    [RelayCommand]
    private void VerAviso()
    {
        AvisoGlobal = null;
        PaginaAtual = AvisoDestino ?? Protecao;
    }

    [RelayCommand]
    private void FecharAviso() => AvisoGlobal = null;

    public Task EncerrarAsync() => PaginaAtual?.AoSairAsync() ?? Task.CompletedTask;
}

/// <summary>Cartões das ferramentas de uso raro.</summary>
public sealed partial class MaisFerramentasVM(Servicos s, MainViewModel main) : PaginaVM(s, "Mais ferramentas", "")
{
    public IReadOnlyList<PaginaVM> Ferramentas => main.Ferramentas;

    [RelayCommand]
    private void Abrir(PaginaVM? p)
    {
        if (p is not null)
        {
            main.IrPara(p);
        }
    }
}
