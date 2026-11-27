using System.Globalization;
using System.Text.RegularExpressions;

namespace CataCarnica.Core.Sensors;

/// <summary>Interpretação de nomes de instância dos contadores PDH (GPU Engine, GPU Adapter Memory, Processor Information).</summary>
public static partial class InstanciasPdh
{
    [GeneratedRegex(@"luid_0x(?<hi>[0-9A-Fa-f]{8})_0x(?<lo>[0-9A-Fa-f]{8})", RegexOptions.CultureInvariant)]
    private static partial Regex ReLuid();

    [GeneratedRegex(@"engtype_(?<t>[A-Za-z0-9 ]+)$", RegexOptions.CultureInvariant)]
    private static partial Regex ReEngType();

    /// <summary>LUID no mesmo formato do DXGI: (HighPart &lt;&lt; 32) | LowPart.</summary>
    public static long? Luid(string instancia)
    {
        var m = ReLuid().Match(instancia ?? string.Empty);
        if (!m.Success)
        {
            return null;
        }

        var hi = long.Parse(m.Groups["hi"].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        var lo = long.Parse(m.Groups["lo"].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return (hi << 32) | lo;
    }

    /// <summary>
    /// Uso por GPU no estilo do Gerenciador de Tarefas: soma os processos por (LUID, tipo de engine) e toma o máximo entre os tipos.
    /// Devolve também o uso por tipo (3D, VideoDecode, Copy…).
    /// </summary>
    public static Dictionary<long, (double Total, Dictionary<string, double> PorTipo)> UsoGpu(IEnumerable<(string Instancia, double Valor)> itens)
    {
        ArgumentNullException.ThrowIfNull(itens);
        var r = new Dictionary<long, (double, Dictionary<string, double>)>();
        foreach (var (inst, v) in itens)
        {
            if (Luid(inst) is not { } luid)
            {
                continue;
            }

            var tipo = ReEngType().Match(inst) is { Success: true } m ? m.Groups["t"].Value : "?";
            if (!r.TryGetValue(luid, out var e))
            {
                e = (0, new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase));
            }

            e.Item2[tipo] = e.Item2.GetValueOrDefault(tipo) + v;
            r[luid] = (Math.Min(100, e.Item2.Values.Max()), e.Item2);
        }

        return r;
    }

    /// <summary>"0,3" → núcleo 3 do grupo 0; ignora _Total e "0,_Total".</summary>
    public static (int Grupo, int Nucleo)? Nucleo(string instancia)
    {
        var p = (instancia ?? string.Empty).Split(',');
        return p.Length == 2 && int.TryParse(p[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var g)
            && int.TryParse(p[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? (g, n) : null;
    }
}
