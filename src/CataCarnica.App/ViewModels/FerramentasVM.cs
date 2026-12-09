using System.Collections.ObjectModel;
using System.Windows;
using CataCarnica.Core.Actions;
using CataCarnica.Core.Common;
using CataCarnica.Core.Ferramentas;
using CataCarnica.Core.History;
using CataCarnica.Windows.Sistema;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CataCarnica.App.ViewModels;

// Mais ferramentas: Consertar o Windows, Pontos de restauração e Drivers instalados (estados.md §9, pedido do Dev em 09/12).

/// <summary>Um conserto na tela: botão, o que acontece, e o andamento enquanto roda.</summary>
public sealed partial class ConsertoVM(Conserto c) : ObservableObject
{
    public Conserto C { get; } = c;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PodeRodar), nameof(TemPorcentagem))]
    public partial bool Rodando { get; set; }

    public bool PodeRodar => !Rodando;

    [ObservableProperty]
    public partial string? Andamento { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TemPorcentagem))]
    public partial double? Porcentagem { get; set; }

    public bool TemPorcentagem => Rodando && Porcentagem is not null;

    [ObservableProperty]
    public partial string? Resultado { get; set; }

    [ObservableProperty]
    public partial CataCarnica.Core.Simples.Tom TomResultado { get; set; }
}

public sealed partial class ConsertarVM : PaginaVM
{
    public ConsertarVM(Servicos s)
        : base(s, "Consertar o Windows", "")
    {
        foreach (var c in CatalogoConsertos.Todos)
        {
            Consertos.Add(new ConsertoVM(c));
        }
    }

    public override string Descricao => "Internet, som, tela, barra de tarefas, Bluetooth, arquivos do Windows e disco.";

    public ObservableCollection<ConsertoVM> Consertos { get; } = [];

    [RelayCommand]
    private async Task Rodar(ConsertoVM? vm)
    {
        if (vm is null || vm.Rodando)
        {
            return;
        }

        if (S.Demo)
        {
            Informar("No modo de demonstração os consertos não rodam.");
            return;
        }

        if (Consertos.Any(c => c.Rodando))
        {
            Informar("Espere o conserto que está rodando terminar.");
            return;
        }

        if (vm.C.Aviso is { } aviso && !Confirmar(aviso))
        {
            return;
        }

        vm.Rodando = true;
        vm.Resultado = null;
        vm.Porcentagem = null;
        vm.Andamento = "Começando…";
        var progresso = new Progress<(string Texto, double? Pct)>(p =>
        {
            vm.Andamento = p.Texto;
            vm.Porcentagem = p.Pct;
        });
        try
        {
            var problema = await ExecutorConsertos.RodarAsync(vm.C, progresso, CancellationToken.None);
            vm.Resultado = problema ?? vm.C.Feito;
            vm.TomResultado = problema is null ? CataCarnica.Core.Simples.Tom.Bom : CataCarnica.Core.Simples.Tom.Atencao;
            await S.RegistrarAsync(TipoRegistro.Acao, "Consertar o Windows", $"{vm.C.Titulo}: {vm.Resultado}", problema is null ? "Concluída" : "Parcial");
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            vm.Resultado = "Não deu para rodar: " + ex.Message;
            vm.TomResultado = CataCarnica.Core.Simples.Tom.Atencao;
            RegistroApp.Erro("Consertar o Windows · " + vm.C.Titulo, ex);
        }
        finally
        {
            vm.Rodando = false;
            vm.Andamento = null;
        }
    }
}

public sealed partial class PontosVM : PaginaVM
{
    public PontosVM(Servicos s)
        : base(s, "Pontos de restauração", "")
    {
    }

    public override string Descricao => "Os pontos que o Windows guardou e um botão para criar um agora.";

    public ObservableCollection<PontoLido> Pontos { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Vazio))]
    public partial bool Lendo { get; set; }

    public bool Vazio => !Lendo && Pontos.Count == 0;

    [ObservableProperty]
    public partial string? Resultado { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PodeCriar))]
    public partial bool Criando { get; set; }

    public bool PodeCriar => !Criando;

    public string RotaRestaurar => RotasWindows.RestauracaoSistema;

    public string RotaProtecao => RotasWindows.ProtecaoSistema;

    public override async Task AoEntrarAsync() => await LerAsync();

    private async Task<IReadOnlyList<PontoLido>> LerAsync()
    {
        if (S.Demo)
        {
            return [];
        }

        Lendo = true;
        try
        {
            var lista = await LeitorFerramentas.PontosAsync(CancellationToken.None);
            Pontos.Clear();
            foreach (var p in lista)
            {
                Pontos.Add(p);
            }

            return lista;
        }
        finally
        {
            Lendo = false;
            OnPropertyChanged(nameof(Vazio));
        }
    }

    [RelayCommand]
    private async Task CriarAgora()
    {
        if (S.Demo || Criando)
        {
            return;
        }

        Criando = true;
        Resultado = "Criando o ponto… pode levar um minuto.";
        try
        {
            var antes = Pontos.ToList();
            var r = await PontoRestauracao.CriarAsync("CataCarniça: ponto criado por você", CancellationToken.None);
            var depois = await LerAsync();
            Resultado = r switch
            {
                ResultadoPontoRestauracao.ProtecaoDesligada => "A Proteção do Sistema está desligada no disco C, então o Windows não cria pontos. Ligue em \"Proteção do Sistema\".",
                ResultadoPontoRestauracao.PrecisaAdmin => "Precisa abrir o CataCarniça como administrador.",
                _ => PontosRestauracao.DepoisDeCriar(antes, depois),
            };
            await S.RegistrarAsync(TipoRegistro.Acao, "Ponto de restauração", Resultado, r == ResultadoPontoRestauracao.Criado ? "Concluída" : "Parcial");
        }
        finally
        {
            Criando = false;
        }
    }
}

public sealed partial class DriversVM : PaginaVM
{
    public DriversVM(Servicos s)
        : base(s, "Drivers instalados", "")
    {
    }

    public override string Descricao => "Vídeo, áudio, rede, chipset e periféricos, com a versão de cada um.";

    public ObservableCollection<GrupoDrivers> Grupos { get; } = [];

    [ObservableProperty]
    public partial bool Lendo { get; set; }

    [ObservableProperty]
    public partial string? Mensagem2 { get; set; }

    public string RotaOpcionais => RotasWindows.DriversOpcionais;

    private DateTime? _lidoEm;

    public override async Task AoEntrarAsync()
    {
        if (S.Demo || (_lidoEm is { } em && DateTime.UtcNow - em < TimeSpan.FromMinutes(5)))
        {
            return;
        }

        Lendo = true;
        Mensagem2 = null;
        try
        {
            var grupos = DriversInstalados.Agrupar(await LeitorFerramentas.DriversAsync(CancellationToken.None));
            Grupos.Clear();
            foreach (var g in grupos)
            {
                Grupos.Add(g);
            }

            _lidoEm = DateTime.UtcNow;
            Mensagem2 = grupos.Count == 0 ? "Não deu para ler os drivers agora." : null;
        }
        finally
        {
            Lendo = false;
        }
    }
}
