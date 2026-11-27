using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace CataCarnica.App.ViewModels;

public sealed partial class MainViewModel : ObservableObject
{
    public MainViewModel(Servicos s)
    {
        ArgumentNullException.ThrowIfNull(s);
        Servicos = s;
        VisaoGeral = new VisaoGeralVM(s, this);
        Sensores = new SensoresVM(s);
        Varredura = new VarreduraVM(s);
        Hardware = new HardwareVM(s);
        Armazenamento = new ArmazenamentoVM(s);
        Diagnostico = new DiagnosticoVM(s, this);
        Jogos = new JogosVM(s);
        Acoes = new AcoesVM(s);
        Configuracoes = new ConfiguracoesVM(s);
        Paginas = [VisaoGeral, Sensores, Varredura, Hardware, Armazenamento, Diagnostico, Jogos, Acoes, Configuracoes];
        PaginaAtual = VisaoGeral;
    }

    public Servicos Servicos { get; }

    public bool Demo => Servicos.Demo;

    public ObservableCollection<PaginaVM> Paginas { get; }

    public VisaoGeralVM VisaoGeral { get; }
    public SensoresVM Sensores { get; }
    public VarreduraVM Varredura { get; }
    public HardwareVM Hardware { get; }
    public ArmazenamentoVM Armazenamento { get; }
    public DiagnosticoVM Diagnostico { get; }
    public JogosVM Jogos { get; }
    public AcoesVM Acoes { get; }
    public ConfiguracoesVM Configuracoes { get; }

    [ObservableProperty]
    public partial PaginaVM? PaginaAtual { get; set; }

    partial void OnPaginaAtualChanged(PaginaVM? oldValue, PaginaVM? newValue)
    {
        if (oldValue is not null)
        {
            _ = oldValue.AoSairAsync();
        }

        var value = newValue;
        if (value is not null)
        {
            _ = value.AoEntrarAsync();
        }
    }

    public void IrPara(PaginaVM pagina) => PaginaAtual = pagina;

    public Task EncerrarAsync() => PaginaAtual?.AoSairAsync() ?? Task.CompletedTask;
}
