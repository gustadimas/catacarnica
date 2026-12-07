using System.Globalization;

namespace CataCarnica.Core.Sensors;

/// <summary>
/// A linha de temperatura da Ficha do PC (pedido do Dev, 07/12): placas de vídeo e o disco mais quente, agora e o
/// máximo desde que a ficha foi aberta. A do processador precisa de driver de kernel e não é lida.
/// </summary>
public static class ResumoTemperatura
{
    private const string PrefixoGpu = "GPU — ";

    public static string? Linha(IReadOnlyList<LeituraSensor> leituras)
    {
        ArgumentNullException.ThrowIfNull(leituras);
        var partes = new List<string>();
        foreach (var g in leituras.Where(l => l.Grupo.StartsWith(PrefixoGpu, StringComparison.Ordinal)).GroupBy(l => l.Grupo))
        {
            // A temperatura principal, não o hotspot nem a da memória.
            var t = g.FirstOrDefault(l => l.Tipo == TipoSensor.Temperatura && l.Valor is not null && l.Nome == "Temperatura");
            if (t is not null)
            {
                partes.Add(Parte(Nome(g.Key), t));
            }
        }

        var disco = leituras.Where(l => l.Id.StartsWith("disco/", StringComparison.Ordinal) && l.Tipo == TipoSensor.Temperatura && l.Valor is not null)
            .MaxBy(l => l.Valor);
        if (disco is not null)
        {
            partes.Add(Parte("disco mais quente", disco));
        }

        return partes.Count == 0 ? null : string.Join(" · ", partes);
    }

    private static string Nome(string grupo)
    {
        var n = grupo[PrefixoGpu.Length..];
        var p = n.IndexOf(" (", StringComparison.Ordinal);
        n = p > 0 ? n[..p] : n;
        foreach (var marca in new[] { "NVIDIA GeForce ", "NVIDIA ", "AMD ", "Intel(R) ", "Intel " })
        {
            if (n.StartsWith(marca, StringComparison.OrdinalIgnoreCase) && n.Length > marca.Length && !char.IsDigit(n[marca.Length]))
            {
                return n[marca.Length..];
            }
        }

        return n;
    }

    private static string Parte(string nome, LeituraSensor l)
    {
        var agora = Graus(l.Valor!.Value);
        return l.Maximo is { } max && Math.Round(max) > Math.Round(l.Valor.Value) ? $"{nome} {agora} (máx {Graus(max)})" : $"{nome} {agora}";
    }

    private static string Graus(double v) => Math.Round(v).ToString("0", CultureInfo.InvariantCulture) + " °C";
}
