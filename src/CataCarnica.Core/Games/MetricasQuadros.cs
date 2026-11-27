namespace CataCarnica.Core.Games;

public sealed record MetricasQuadros(
    int Amostras,
    double DuracaoSegundos,
    double FpsMedio,
    double MedianaMs,
    double P95Ms,
    double P99Ms,
    double P1Fps,
    double Low1Fps,
    double Low01Fps,
    double MaximoMs,
    IReadOnlyList<string> Avisos)
{
    public const string FormulaFpsMedio = "FPS médio = 1000 × N ÷ Σ intervalos (ms)";
    public const string FormulaPercentil = "Percentis de frametime pelo método R-8 (Hyndman–Fan 8); P1 FPS = 1000 ÷ P99 (ms)";
    public const string FormulaLow = "1% low = 1000 × k ÷ soma dos k maiores intervalos, k = max(1, ⌈N/100⌉); 0,1% low usa k = max(1, ⌈N/1000⌉)";

    public bool Amostra1PctConfiavel => Amostras >= 1000;
}

/// <summary>Métricas de frametime calculadas com a série integral (docs/research/D §3.3).</summary>
public static class CalculadoraMetricas
{
    public const int MinimoAmostras = 10;

    public static MetricasQuadros? Calcular(IReadOnlyList<double> serieMs)
    {
        ArgumentNullException.ThrowIfNull(serieMs);
        var n = serieMs.Count;
        if (n < MinimoAmostras)
        {
            return null;
        }

        var ordenada = serieMs.ToArray();
        Array.Sort(ordenada);
        var soma = 0.0;
        foreach (var v in serieMs)
        {
            soma += v;
        }

        var p99 = PercentilR8(ordenada, 0.99);
        var k1 = KLow(n, 100);
        var k01 = KLow(n, 1000);
        var avisos = new List<string>();
        if (n < 1000)
        {
            avisos.Add("Amostra insuficiente para 1% low confiável (menos de 1.000 quadros).");
        }

        if (n < 10_000)
        {
            avisos.Add("Amostra insuficiente para 0,1% low confiável (menos de 10.000 quadros).");
        }

        return new MetricasQuadros(
            n,
            soma / 1000.0,
            1000.0 * n / soma,
            PercentilR8(ordenada, 0.50),
            PercentilR8(ordenada, 0.95),
            p99,
            1000.0 / p99,
            LowMedio(ordenada, k1),
            LowMedio(ordenada, k01),
            ordenada[^1],
            avisos);
    }

    /// <summary>k = max(1, (N + d − 1) div d), em aritmética inteira.</summary>
    public static int KLow(int n, int divisor) => Math.Max(1, (n + divisor - 1) / divisor);

    private static double LowMedio(double[] ordenada, int k)
    {
        var soma = 0.0;
        for (var i = ordenada.Length - k; i < ordenada.Length; i++)
        {
            soma += ordenada[i];
        }

        return 1000.0 * k / soma;
    }

    /// <summary>Percentil Hyndman–Fan tipo 8 (padrão do Math.NET Statistics.Quantile).</summary>
    public static double PercentilR8(IReadOnlyList<double> ordenada, double p)
    {
        ArgumentNullException.ThrowIfNull(ordenada);
        var n = ordenada.Count;
        if (n == 0)
        {
            return double.NaN;
        }

        if (p < (2.0 / 3.0) / (n + 1.0 / 3.0))
        {
            return ordenada[0];
        }

        if (p >= (n - 1.0 / 3.0) / (n + 1.0 / 3.0))
        {
            return ordenada[n - 1];
        }

        var h = ((n + 1.0 / 3.0) * p) + (1.0 / 3.0);
        var j = (int)Math.Floor(h);
        return ordenada[j - 1] + ((h - j) * (ordenada[j] - ordenada[j - 1]));
    }

    /// <summary>Coeficiente de variação com desvio-padrão amostral (n − 1).</summary>
    public static double? CoeficienteVariacao(IReadOnlyList<double> valores)
    {
        ArgumentNullException.ThrowIfNull(valores);
        if (valores.Count < 2)
        {
            return null;
        }

        var media = valores.Average();
        var s = Math.Sqrt(valores.Sum(v => (v - media) * (v - media)) / (valores.Count - 1));
        return s / media;
    }
}
