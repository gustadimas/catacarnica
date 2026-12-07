using System.Globalization;
using System.Text.Json.Serialization;

namespace CataCarnica.Core.Games;

/// <summary>
/// Junta os quadros de uma partida inteira sem guardar cada um: histograma de 0,05 ms até 1 s. Dá a média e o 1% low
/// (média do 1% de quadros mais lentos, a mesma conta do <see cref="MetricasAoVivo"/>).
/// </summary>
public sealed class AcumuladorPartida
{
    private const double Passo = 0.05;
    private const int Faixas = 20_000; // até 1000 ms
    private readonly int[] _hist = new int[Faixas + 1];
    private readonly double[] _somaFaixa = new double[Faixas + 1];
    private readonly object _trava = new();

    public long Quadros { get; private set; }

    public double SomaMs { get; private set; }

    public void Adicionar(double ms)
    {
        if (!(ms > 0) || double.IsInfinity(ms))
        {
            return;
        }

        var i = Math.Min(Faixas, (int)(ms / Passo));
        lock (_trava)
        {
            _hist[i]++;
            _somaFaixa[i] += ms;
            Quadros++;
            SomaMs += ms;
        }
    }

    public double Segundos => SomaMs / 1000;

    public double? Fps => Quadros == 0 ? null : 1000.0 * Quadros / SomaMs;

    public double? Low1
    {
        get
        {
            lock (_trava)
            {
                if (Quadros == 0)
                {
                    return null;
                }

                var k = CalculadoraMetricas.KLow((int)Math.Min(int.MaxValue, Quadros), 100);
                double soma = 0;
                var faltam = k;
                for (var i = Faixas; i >= 0 && faltam > 0; i--)
                {
                    if (_hist[i] == 0)
                    {
                        continue;
                    }

                    var usar = Math.Min(faltam, _hist[i]);
                    soma += _somaFaixa[i] / _hist[i] * usar;
                    faltam -= usar;
                }

                return 1000.0 * k / soma;
            }
        }
    }

    /// <summary>A partida vale se teve pelo menos um minuto de jogo e mil quadros.</summary>
    public bool Vale => Segundos >= 60 && Quadros >= 1000;
}

/// <summary>Uma partida medida.</summary>
public sealed record PartidaFps(string Jogo, DateTimeOffset Em, double Fps, double Low1, double Segundos);

/// <summary>Partidas guardadas (fps.json, as 20 mais novas de cada jogo).</summary>
public sealed class HistoricoFps
{
    public const int PorJogo = 20;

    public List<PartidaFps> Partidas { get; set; } = [];

    /// <summary>Jogos cuja última partida não deu para ler.</summary>
    public List<string> FalhouUltima { get; set; } = [];

    public void Adicionar(PartidaFps p)
    {
        ArgumentNullException.ThrowIfNull(p);
        Partidas.Add(p);
        FalhouUltima.RemoveAll(j => string.Equals(j, p.Jogo, StringComparison.OrdinalIgnoreCase));
        var doJogo = Partidas.Where(x => string.Equals(x.Jogo, p.Jogo, StringComparison.OrdinalIgnoreCase)).OrderBy(x => x.Em).ToList();
        foreach (var velha in doJogo.Take(Math.Max(0, doJogo.Count - PorJogo)))
        {
            Partidas.Remove(velha);
        }
    }

    public void Falhou(string jogo)
    {
        if (!FalhouUltima.Contains(jogo, StringComparer.OrdinalIgnoreCase))
        {
            FalhouUltima.Add(jogo);
        }
    }

    public IReadOnlyList<PartidaFps> DoJogo(string jogo) =>
        [.. Partidas.Where(x => string.Equals(x.Jogo, jogo, StringComparison.OrdinalIgnoreCase)).OrderBy(x => x.Em)];
}

[JsonSerializable(typeof(HistoricoFps))]
public sealed partial class FpsJsonContext : JsonSerializerContext;

/// <summary>A linha "FPS antes e depois" de cada jogo (estados.md §6c, 07/12).</summary>
public static class ComparacaoFps
{
    /// <summary>Quantas partidas de cada lado entram na média.</summary>
    public const int Partidas = 3;

    /// <summary>Diferença abaixo disso é "ficou igual" (a variação normal de uma partida para outra).</summary>
    public const double Igual = 3;

    /// <param name="otimizadoEm">Quando os ajustes deste jogo foram aplicados por último (null: nunca).</param>
    public static string Texto(IReadOnlyList<PartidaFps> partidas, DateTimeOffset? otimizadoEm, bool ultimaFalhou)
    {
        ArgumentNullException.ThrowIfNull(partidas);
        if (partidas.Count == 0)
        {
            return ultimaFalhou ? "Não consegui ler o FPS da última partida." : "Jogue uma partida para medir o FPS.";
        }

        if (otimizadoEm is not { } corte)
        {
            var (f, l, n) = Media(partidas.TakeLast(Partidas));
            return $"FPS {N(f)} (1% low {N(l)}) · {Qtd(n)}";
        }

        var antes = partidas.Where(p => p.Em < corte).TakeLast(Partidas).ToList();
        var depois = partidas.Where(p => p.Em >= corte).TakeLast(Partidas).ToList();
        if (depois.Count == 0)
        {
            var (f, l, _) = Media(antes);
            return $"Antes: {N(f)} FPS (1% low {N(l)}) · jogue depois de otimizar para comparar";
        }

        if (antes.Count == 0)
        {
            var (f, l, n) = Media(depois);
            return $"Depois de otimizar: {N(f)} FPS (1% low {N(l)}) · {Qtd(n)}";
        }

        var (fa, la, na) = Media(antes);
        var (fd, ld, nd) = Media(depois);
        var dif = (fd - fa) / fa * 100;
        var baseTxt = $"FPS {N(fa)} → {N(fd)}";
        var low = $"1% low {N(la)} → {N(ld)}";
        if (Math.Abs(dif) < Igual)
        {
            return $"{baseTxt} · {low} · ficou igual";
        }

        var sinal = dif > 0 ? "+" : "−";
        var cauda = dif > 0 ? $"média de {Math.Min(na, nd)} {(Math.Min(na, nd) == 1 ? "partida" : "partidas")}" : "mapa e cena mudam o número";
        return $"{baseTxt} ({sinal}{N(Math.Abs(dif))}%) · {low} · {cauda}";
    }

    private static (double Fps, double Low, int N) Media(IEnumerable<PartidaFps> p)
    {
        var l = p.ToList();
        return (l.Average(x => x.Fps), l.Average(x => x.Low1), l.Count);
    }

    private static string Qtd(int n) => n == 1 ? "1 partida" : $"média de {n} partidas";

    private static string N(double v) => Math.Round(v, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture);
}
