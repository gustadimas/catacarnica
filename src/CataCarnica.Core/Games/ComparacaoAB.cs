namespace CataCarnica.Core.Games;

public sealed record CondicoesTeste(
    string? Jogo = null,
    string? VersaoJogo = null,
    string? Trecho = null,
    string? Resolucao = null,
    string? Preset = null,
    string? LimiteFps = null,
    string? Driver = null,
    string? PlanoEnergia = null,
    string? MudancaAplicada = null);

public enum RotuloMudanca
{
    DentroDoRuido,
    ForaDoRuido,
    SemEstimativaDeRuido,
}

public sealed record LinhaComparacao(string Metrica, double A, double B, double DeltaPercentual, bool MaiorEhMelhor, RotuloMudanca Rotulo);

public sealed record ResultadoComparacao(
    IReadOnlyList<LinhaComparacao> Linhas,
    bool Descritiva,
    string SerieUsada,
    IReadOnlyList<string> Avisos);

/// <summary>
/// Comparação A/B sempre descritiva: Δ% por métrica; "dentro do ruído" quando |Δ%| ≤ 2·max(CV_A, CV_B).
/// Só compara a mesma série dos dois lados (docs/research/D §1 item 9 e §4).
/// </summary>
public static class ComparadorAB
{
    public static ResultadoComparacao Comparar(
        IReadOnlyList<MetricasQuadros> rodadasA,
        IReadOnlyList<MetricasQuadros> rodadasB,
        string serieA,
        string serieB,
        CondicoesTeste? condA = null,
        CondicoesTeste? condB = null,
        IReadOnlyDictionary<string, int>? modosA = null,
        IReadOnlyDictionary<string, int>? modosB = null)
    {
        ArgumentNullException.ThrowIfNull(rodadasA);
        ArgumentNullException.ThrowIfNull(rodadasB);
        if (rodadasA.Count == 0 || rodadasB.Count == 0)
        {
            throw new ArgumentException("Cada lado precisa de ao menos uma captura com métricas.");
        }

        if (!string.Equals(serieA, serieB, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException($"Séries diferentes não são comparáveis ({serieA} × {serieB}).");
        }

        var avisos = new List<string>();
        var semRuido = rodadasA.Count < 2 || rodadasB.Count < 2;
        if (semRuido)
        {
            avisos.Add("Comparação descritiva de capturas soltas: sem estimativa de variação entre rodadas. Recomenda-se 3 rodadas de 60–120 s por condição.");
        }

        if (condA is not null && condB is not null)
        {
            Comparar(condA.Jogo, condB.Jogo, "jogo");
            Comparar(condA.VersaoJogo, condB.VersaoJogo, "versão do jogo");
            Comparar(condA.Trecho, condB.Trecho, "trecho/replay");
            Comparar(condA.Resolucao, condB.Resolucao, "resolução");
            Comparar(condA.Preset, condB.Preset, "preset");
            Comparar(condA.LimiteFps, condB.LimiteFps, "limite de FPS/VSync");
            Comparar(condA.Driver, condB.Driver, "driver");
        }

        if (modosA is not null && modosB is not null)
        {
            var ma = Dominante(modosA);
            var mb = Dominante(modosB);
            if (ma is not null && mb is not null && ma != mb)
            {
                avisos.Add($"Modo de apresentação diferente: A em \"{ma}\", B em \"{mb}\". A diferença pode vir daí.");
            }
        }

        var linhas = new List<LinhaComparacao>
        {
            Linha("FPS médio", m => m.FpsMedio, true),
            Linha("1% low (FPS)", m => m.Low1Fps, true),
            Linha("0,1% low (FPS)", m => m.Low01Fps, true),
            Linha("Mediana (ms)", m => m.MedianaMs, false),
            Linha("P95 (ms)", m => m.P95Ms, false),
            Linha("P99 (ms)", m => m.P99Ms, false),
        };
        return new ResultadoComparacao(linhas, true, serieA, avisos);

        LinhaComparacao Linha(string nome, Func<MetricasQuadros, double> f, bool maiorMelhor)
        {
            var va = rodadasA.Select(f).ToList();
            var vb = rodadasB.Select(f).ToList();
            var a = va.Average();
            var b = vb.Average();
            var delta = 100.0 * (b - a) / a;
            RotuloMudanca rotulo;
            if (semRuido)
            {
                rotulo = RotuloMudanca.SemEstimativaDeRuido;
            }
            else
            {
                var cv = Math.Max(CalculadoraMetricas.CoeficienteVariacao(va) ?? 0, CalculadoraMetricas.CoeficienteVariacao(vb) ?? 0);
                rotulo = Math.Abs(delta) <= 2 * cv * 100 ? RotuloMudanca.DentroDoRuido : RotuloMudanca.ForaDoRuido;
            }

            return new LinhaComparacao(nome, a, b, delta, maiorMelhor, rotulo);
        }

        void Comparar(string? x, string? y, string campo)
        {
            if (string.IsNullOrWhiteSpace(x) || string.IsNullOrWhiteSpace(y))
            {
                avisos.Add($"Condição não registrada nos dois lados: {campo}.");
            }
            else if (!string.Equals(x.Trim(), y.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                avisos.Add($"Condição diferente entre A e B: {campo} (\"{x}\" × \"{y}\").");
            }
        }

        static string? Dominante(IReadOnlyDictionary<string, int> d) =>
            d.Count == 0 ? null : d.MaxBy(kv => kv.Value).Key;
    }
}

/// <summary>Decimação min/max por coluna de pixel: preserva todos os picos no gráfico.</summary>
public static class DecimadorMinMax
{
    public static IReadOnlyList<(double X, double Y)> Decimar(IReadOnlyList<double> serieMs, int larguraPixels)
    {
        ArgumentNullException.ThrowIfNull(serieMs);
        var pontos = new List<(double X, double Y)>();
        if (serieMs.Count == 0 || larguraPixels <= 0)
        {
            return pontos;
        }

        var tempos = new double[serieMs.Count];
        var acum = 0.0;
        for (var i = 0; i < serieMs.Count; i++)
        {
            acum += serieMs[i];
            tempos[i] = acum / 1000.0;
        }

        if (serieMs.Count <= larguraPixels * 2)
        {
            for (var i = 0; i < serieMs.Count; i++)
            {
                pontos.Add((tempos[i], serieMs[i]));
            }

            return pontos;
        }

        var total = tempos[^1];
        var balde = total / larguraPixels;
        var inicio = 0;
        for (var px = 0; px < larguraPixels && inicio < serieMs.Count; px++)
        {
            var limite = (px + 1) * balde;
            var fim = inicio;
            int iMin = inicio, iMax = inicio;
            while (fim < serieMs.Count && (tempos[fim] <= limite || px == larguraPixels - 1))
            {
                if (serieMs[fim] < serieMs[iMin])
                {
                    iMin = fim;
                }

                if (serieMs[fim] > serieMs[iMax])
                {
                    iMax = fim;
                }

                fim++;
            }

            if (fim == inicio)
            {
                continue;
            }

            if (iMin <= iMax)
            {
                pontos.Add((tempos[iMin], serieMs[iMin]));
                if (iMax != iMin)
                {
                    pontos.Add((tempos[iMax], serieMs[iMax]));
                }
            }
            else
            {
                pontos.Add((tempos[iMax], serieMs[iMax]));
                pontos.Add((tempos[iMin], serieMs[iMin]));
            }

            inicio = fim;
        }

        return pontos;
    }
}
