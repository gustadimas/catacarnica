using System.Collections.ObjectModel;
using CataCarnica.Core.Common;
using CataCarnica.Core.Games;
using CataCarnica.Core.History;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;

namespace CataCarnica.App.ViewModels;

public sealed partial class CapturaVM : ObservableObject
{
    public CapturaVM(CapturaImportada c)
    {
        Captura = c;
        Fluxo = c.FluxoPadrao;
    }

    public CapturaImportada Captura { get; }

    public string Arquivo => Captura.Origem;

    public string Esquema => Captura.Esquema switch
    {
        EsquemaPresentMon.V1 => "PresentMon 1.x (ou --v1_metrics)",
        EsquemaPresentMon.V2Unificado => "PresentMon 2.3.1+",
        EsquemaPresentMon.V2Puro => "PresentMon 2.1–2.3.0",
        EsquemaPresentMon.V200 => "PresentMon 2.0.0",
        _ => "?",
    };

    public IReadOnlyList<FluxoCaptura> Fluxos => Captura.Fluxos;

    [ObservableProperty]
    public partial FluxoCaptura? Fluxo { get; set; }

    public string Avisos => string.Join(" ", Captura.Avisos);
}

public sealed record LinhaMetricaVM(string Metrica, string A, string B, string Delta, string Rotulo);

public sealed partial class JogosVM : PaginaVM
{
    public JogosVM(Servicos s)
        : base(s, "Comparar jogos", "")
    {
    }

    public override string Descricao => "Compara duas gravações de FPS, por exemplo antes e depois de mudar um ajuste.";

    public ObservableCollection<CapturaVM> CapturasA { get; } = [];
    public ObservableCollection<CapturaVM> CapturasB { get; } = [];
    public ObservableCollection<LinhaMetricaVM> Linhas { get; } = [];
    public ObservableCollection<string> Avisos { get; } = [];

    public IReadOnlyList<string> Series { get; } = ["Apresentação (MsBetweenPresents)", "Exibição (MsBetweenDisplayChange)"];

    [ObservableProperty]
    public partial string SerieEscolhida { get; set; } = "Apresentação (MsBetweenPresents)";

    // Condições do teste (registradas junto da comparação)
    [ObservableProperty] public partial string? Jogo { get; set; }
    [ObservableProperty] public partial string? VersaoJogo { get; set; }
    [ObservableProperty] public partial string? Trecho { get; set; }
    [ObservableProperty] public partial string? ResolucaoA { get; set; }
    [ObservableProperty] public partial string? ResolucaoB { get; set; }
    [ObservableProperty] public partial string? PresetA { get; set; }
    [ObservableProperty] public partial string? PresetB { get; set; }
    [ObservableProperty] public partial string? LimiteFpsA { get; set; }
    [ObservableProperty] public partial string? LimiteFpsB { get; set; }
    [ObservableProperty] public partial string? DriverA { get; set; }
    [ObservableProperty] public partial string? DriverB { get; set; }
    [ObservableProperty] public partial string? MudancaB { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<double>? SerieGraficoA { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<double>? SerieGraficoB { get; set; }

    public static string Formulas => $"{MetricasQuadros.FormulaFpsMedio}. {MetricasQuadros.FormulaPercentil}. {MetricasQuadros.FormulaLow}. " +
        "Estas definições podem divergir de métricas com nomes parecidos no CapFrameX.";

    [RelayCommand]
    private void ImportarA() => Importar(CapturasA);

    [RelayCommand]
    private void ImportarB() => Importar(CapturasB);

    [RelayCommand]
    private void LimparCapturas()
    {
        CapturasA.Clear();
        CapturasB.Clear();
        Linhas.Clear();
        Avisos.Clear();
        SerieGraficoA = SerieGraficoB = null;
    }

    private void Importar(ObservableCollection<CapturaVM> destino)
    {
        var d = new OpenFileDialog { Title = "CSV do PresentMon", Filter = "CSV (*.csv)|*.csv", Multiselect = true };
        if (d.ShowDialog() != true)
        {
            return;
        }

        foreach (var f in d.FileNames)
        {
            try
            {
                destino.Add(new CapturaVM(ImportadorPresentMon.ImportarArquivo(f)));
            }
            catch (Exception ex) when (ex is FormatoCapturaException or IOException or UnauthorizedAccessException)
            {
                Informar($"{Path.GetFileName(f)}: {ex.Message}", System.Windows.MessageBoxImage.Warning);
            }
        }
    }

    private SerieCaptura? Serie(CapturaVM c) =>
        SerieEscolhida.StartsWith("Exibição", StringComparison.Ordinal) ? c.Fluxo?.Exibicao : c.Fluxo?.Apresentacao;

    [RelayCommand]
    private async Task Comparar()
    {
        Linhas.Clear();
        Avisos.Clear();
        if (CapturasA.Count == 0)
        {
            Informar("Importe ao menos uma captura em A.");
            return;
        }

        var seriesA = CapturasA.Select(Serie).ToList();
        var seriesB = CapturasB.Select(Serie).ToList();
        if (seriesA.Concat(seriesB).Any(s => s is null))
        {
            Informar("Alguma captura não tem a série escolhida. Troque a série ou o fluxo.");
            return;
        }

        var ma = seriesA.Select(s => CalculadoraMetricas.Calcular(s!.ValoresMs)).ToList();
        var mb = seriesB.Select(s => CalculadoraMetricas.Calcular(s!.ValoresMs)).ToList();
        if (ma.Concat(mb).Any(m => m is null))
        {
            Avisos.Add($"Alguma captura tem menos de {CalculadoraMetricas.MinimoAmostras} amostras válidas; percentis não são mostrados para ela.");
        }

        SerieGraficoA = seriesA[0]!.ValoresMs;
        SerieGraficoB = seriesB.Count > 0 ? seriesB[0]!.ValoresMs : null;
        var va = ma.Where(m => m is not null).Select(m => m!).ToList();
        var vb = mb.Where(m => m is not null).Select(m => m!).ToList();
        foreach (var a in va.Concat(vb).SelectMany(m => m.Avisos).Distinct())
        {
            Avisos.Add(a);
        }

        if (va.Count == 0)
        {
            return;
        }

        if (vb.Count == 0)
        {
            var m = va[0];
            Linhas.Add(new("FPS médio", Formatos.Numero(m.FpsMedio), "—", "—", string.Empty));
            Linhas.Add(new("1% low (FPS)", Formatos.Numero(m.Low1Fps), "—", "—", string.Empty));
            Linhas.Add(new("0,1% low (FPS)", Formatos.Numero(m.Low01Fps), "—", "—", string.Empty));
            Linhas.Add(new("Mediana (ms)", Formatos.Numero(m.MedianaMs, 2), "—", "—", string.Empty));
            Linhas.Add(new("P95 (ms)", Formatos.Numero(m.P95Ms, 2), "—", "—", string.Empty));
            Linhas.Add(new("P99 (ms)", Formatos.Numero(m.P99Ms, 2), "—", "—", string.Empty));
            Linhas.Add(new("Duração (s)", Formatos.Numero(m.DuracaoSegundos), "—", "—", $"{m.Amostras} quadros"));
            return;
        }

        var condA = new CondicoesTeste(Jogo, VersaoJogo, Trecho, ResolucaoA, PresetA, LimiteFpsA, DriverA);
        var condB = new CondicoesTeste(Jogo, VersaoJogo, Trecho, ResolucaoB, PresetB, LimiteFpsB, DriverB, MudancaAplicada: MudancaB);
        var r = ComparadorAB.Comparar(va, vb, seriesA[0]!.Nome, seriesB[0]!.Nome, condA, condB, CapturasA[0].Fluxo?.ModosApresentacao, CapturasB[0].Fluxo?.ModosApresentacao);
        foreach (var l in r.Linhas)
        {
            var rotulo = l.Rotulo switch
            {
                RotuloMudanca.DentroDoRuido => "dentro do ruído entre rodadas",
                RotuloMudanca.ForaDoRuido => "fora do ruído entre rodadas",
                _ => "sem estimativa de ruído",
            };
            Linhas.Add(new(l.Metrica, Formatos.Numero(l.A, 2), Formatos.Numero(l.B, 2), (l.DeltaPercentual >= 0 ? "+" : string.Empty) + Formatos.Numero(l.DeltaPercentual, 1) + " %", rotulo));
        }

        foreach (var a in r.Avisos)
        {
            Avisos.Add(a);
        }

        Avisos.Insert(0, $"Comparação descritiva da série {r.SerieUsada}: {va.Count} captura(s) em A e {vb.Count} em B. Percentuais de CPU/GPU e temperaturas pontuais não provam gargalo.");
        var fps = r.Linhas[0];
        S.UltimaComparacaoJogo = $"{Jogo ?? "Jogo"}: FPS médio {Formatos.Numero(fps.A)} → {Formatos.Numero(fps.B)} ({Formatos.Numero(fps.DeltaPercentual)} %, {Linhas[0].Rotulo})";
        await S.RegistrarAsync(TipoRegistro.Jogo, "Comparação A/B", S.UltimaComparacaoJogo, "Concluída",
            new() { ["mudanca"] = MudancaB ?? string.Empty, ["serie"] = r.SerieUsada });
    }
}
