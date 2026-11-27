using System.Globalization;

namespace CataCarnica.Core.Common;

public static class Formatos
{
    public static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    /// <summary>Tamanho em bytes com unidades binárias (KiB, MiB, GiB, TiB).</summary>
    public static string Bytes(long bytes)
    {
        if (bytes < 0)
        {
            return "—";
        }

        string[] unidades = ["B", "KiB", "MiB", "GiB", "TiB", "PiB"];
        double valor = bytes;
        var i = 0;
        while (valor >= 1024 && i < unidades.Length - 1)
        {
            valor /= 1024;
            i++;
        }

        return i == 0
            ? string.Create(PtBr, $"{bytes} B")
            : string.Create(PtBr, $"{valor:0.##} {unidades[i]}");
    }

    public static string Bytes(long? bytes) => bytes is { } b ? Bytes(b) : "—";

    public static string DataHora(DateTimeOffset? quando) =>
        quando is { } q ? q.ToLocalTime().ToString("dd/MM/yyyy HH:mm:ss", PtBr) : "—";

    public static string Numero(double valor, int casas = 1) =>
        valor.ToString("N" + casas.ToString(CultureInfo.InvariantCulture), PtBr);

    public static string Percentual(double fracao, int casas = 1) =>
        (fracao * 100).ToString("N" + casas.ToString(CultureInfo.InvariantCulture), PtBr) + " %";
}
