using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Data;
using CataCarnica.Core.Common;
using CataCarnica.Core.Sensors;
using CataCarnica.Windows.Sensores;
using CataCarnica.Windows.Sistema;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;

namespace CataCarnica.App.ViewModels;

public sealed partial class LinhaSensorVM(LeituraSensor l) : ObservableObject
{
    public string Id { get; } = l.Id;
    public string Grupo { get; } = l.Grupo;
    public string Nome { get; } = l.Nome;
    public string Origem { get; } = l.Origem;
    public string? Nota { get; } = l.Nota;

    [ObservableProperty]
    public partial LeituraSensor Leitura { get; set; } = l;

    public string Valor => Leitura.ValorTexto;
    public string Minimo => Leitura.MinTexto;
    public string Maximo => Leitura.MaxTexto;
    public double[] Historico => Leitura.Historico;
    public string Detalhe => Nota ?? Leitura.Motivo ?? Origem;

    partial void OnLeituraChanged(LeituraSensor value)
    {
        OnPropertyChanged(nameof(Valor));
        OnPropertyChanged(nameof(Minimo));
        OnPropertyChanged(nameof(Maximo));
        OnPropertyChanged(nameof(Historico));
        OnPropertyChanged(nameof(Detalhe));
    }
}

public sealed record CartaoSensor(string Titulo, string Valor, string Detalhe, double[] Historico);

public sealed partial class SensoresVM : PaginaVM
{
    private readonly Dictionary<string, LinhaSensorVM> _porId = new(StringComparer.Ordinal);
    private ServicoSensores? _servico;
    private IReadOnlyList<LeituraSensor> _ultima = [];

    public SensoresVM(Servicos s)
        : base(s, "Sensores ao vivo", "")
    {
        LinhasView = CollectionViewSource.GetDefaultView(Linhas);
        LinhasView.GroupDescriptions.Add(new PropertyGroupDescription(nameof(LinhaSensorVM.Grupo)));
        LinhasView.Filter = o => string.IsNullOrWhiteSpace(Filtro) || (o is LinhaSensorVM l
            && (l.Nome.Contains(Filtro, StringComparison.OrdinalIgnoreCase) || l.Grupo.Contains(Filtro, StringComparison.OrdinalIgnoreCase)));
        Administrador = AbridorWindows.EhAdministrador();
    }

    public ObservableCollection<LinhaSensorVM> Linhas { get; } = [];

    public ICollectionView LinhasView { get; }

    public ObservableCollection<CartaoSensor> Destaques { get; } = [];

    public ObservableCollection<string> Fontes { get; } = [];

    [ObservableProperty]
    public partial string Filtro { get; set; } = string.Empty;

    partial void OnFiltroChanged(string value) => LinhasView.Refresh();

    [ObservableProperty]
    public partial bool Pausado { get; set; }

    public bool Administrador { get; }

    public string AvisoLimites =>
        "Leituras ao vivo com código próprio, sem driver de terceiros: APIs do Windows e as APIs que os drivers da NVIDIA, AMD e Intel instalam. " +
        "Temperatura do processador, ventoinhas e tensões da placa-mãe exigem driver de kernel e aparecem como indisponíveis. " +
        "\"Zonas térmicas ACPI\" são sensores do firmware, não a temperatura da CPU.";

    public override Task AoEntrarAsync()
    {
        if (S.Demo)
        {
            Mensagem = "Modo de demonstração: sensores ao vivo desativados (só dados reais aparecem aqui).";
            Estado = EstadoAcao.Indisponivel;
            return Task.CompletedTask;
        }

        _servico ??= new ServicoSensores(
        [
            new ProvedorSistema(), new ProvedorPdh(), new ProvedorNvml(), new ProvedorAdlx(), new ProvedorIgcl(), new ProvedorDiscos(),
        ]);
        _servico.Atualizado += AoAtualizar;
        _servico.Iniciar();
        Estado = EstadoAcao.EmAndamento;
        Mensagem = "Coletando a cada 1 s. A coleta para quando você sai desta aba.";
        return Task.CompletedTask;
    }

    public override Task AoSairAsync()
    {
        if (_servico is not null)
        {
            _servico.Atualizado -= AoAtualizar;
            _servico.Parar();
        }

        Estado = EstadoAcao.Ociosa;
        return Task.CompletedTask;
    }

    private void AoAtualizar(IReadOnlyList<LeituraSensor> leituras)
    {
        var diag = _servico?.Diagnostico ?? [];
        Application.Current?.Dispatcher.InvokeAsync(() =>
        {
            if (Pausado)
            {
                return;
            }

            _ultima = leituras;
            foreach (var l in leituras)
            {
                if (_porId.TryGetValue(l.Id, out var vm))
                {
                    vm.Leitura = l;
                }
                else
                {
                    vm = new LinhaSensorVM(l);
                    _porId[l.Id] = vm;
                    Linhas.Add(vm);
                }
            }

            AtualizarDestaques(leituras);
            if (Fontes.Count != diag.Count || !Fontes.SequenceEqual(diag))
            {
                Fontes.Clear();
                foreach (var d in diag)
                {
                    Fontes.Add(d);
                }
            }
        });
    }

    private void AtualizarDestaques(IReadOnlyList<LeituraSensor> l)
    {
        var cartoes = new List<CartaoSensor>();
        void Add(string titulo, LeituraSensor? x, string? detalhe = null)
        {
            if (x is not null)
            {
                cartoes.Add(new CartaoSensor(titulo, x.ValorTexto, detalhe ?? $"mín {x.MinTexto} · máx {x.MaxTexto}", x.Historico));
            }
        }

        Add("CPU — uso", l.FirstOrDefault(x => x.Id == "cpu/total"));
        Add("CPU — clock efetivo", l.FirstOrDefault(x => x.Id == "cpu/clock"));
        Add("RAM em uso", l.FirstOrDefault(x => x.Id == "ram/uso"), l.FirstOrDefault(x => x.Id == "ram/carga")?.ValorTexto);
        foreach (var g in l.Where(x => x.Grupo.StartsWith("GPU", StringComparison.Ordinal)).GroupBy(x => x.Grupo).Take(2))
        {
            var temp = g.FirstOrDefault(x => x.Tipo == TipoSensor.Temperatura && x.Valor is not null);
            var uso = g.FirstOrDefault(x => x.Tipo == TipoSensor.Carga && x.Valor is not null);
            var nome = g.Key.Replace("GPU — ", string.Empty, StringComparison.Ordinal);
            Add("GPU — temperatura", temp, nome);
            Add("GPU — uso", uso, nome);
        }

        Add("Disco mais quente", l.Where(x => x.Id.StartsWith("disco/", StringComparison.Ordinal) && x.Tipo == TipoSensor.Temperatura && x.Valor is not null)
            .MaxBy(x => x.Valor));
        Destaques.Clear();
        foreach (var c in cartoes)
        {
            Destaques.Add(c);
        }
    }

    [RelayCommand]
    private void ZerarMinMax() => _servico?.ZerarMinMax();

    [RelayCommand]
    private void ExportarTxt() => Exportar("txt", ExportacaoSensores.Texto(_ultima, DateTimeOffset.Now));

    [RelayCommand]
    private void ExportarCsv() => Exportar("csv", ExportacaoSensores.Csv(_ultima));

    private void Exportar(string ext, string conteudo)
    {
        if (_ultima.Count == 0)
        {
            Informar("Ainda não há leituras.");
            return;
        }

        var d = new SaveFileDialog { FileName = $"catacarnica-sensores-{DateTime.Now:yyyyMMdd-HHmmss}.{ext}", Filter = ext.ToUpperInvariant() + $"|*.{ext}" };
        if (d.ShowDialog() == true)
        {
            File.WriteAllText(d.FileName, conteudo);
            Mensagem = "Exportado em " + d.FileName;
        }
    }

    [RelayCommand]
    private void ReiniciarComoAdministrador()
    {
        if (Administrador || !Confirmar("Reabrir o CataCarniça como administrador? Alguns contadores (ex.: SMART de discos) só respondem com elevação. O Windows vai pedir confirmação."))
        {
            return;
        }

        try
        {
            using var p = Process.Start(new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = true, Verb = "runas" });
            Application.Current.Shutdown();
        }
        catch (System.ComponentModel.Win32Exception)
        {
            Mensagem = "Elevação cancelada.";
        }
    }
}
