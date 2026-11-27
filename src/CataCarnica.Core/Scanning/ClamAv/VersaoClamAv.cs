using System.Globalization;
using System.Text.RegularExpressions;

namespace CataCarnica.Core.Scanning.ClamAv;

public sealed record VersaoClamAv(Version Motor, long? VersaoBase, DateTimeOffset? DataBase)
{
    /// <summary>Política de suporte lida em 26/11/2026 (docs/research/A §1): 1.5.x estável; 1.4.x LTS com EOL em 15/08/2027.</summary>
    public string? AvisoSuporte(DateTimeOffset hoje)
    {
        if (Motor.Major == 1 && Motor.Minor == 4)
        {
            return hoje < new DateTimeOffset(2027, 8, 15, 0, 0, 0, TimeSpan.Zero)
                ? "ClamAV 1.4 LTS: suportado até 15/08/2027."
                : "ClamAV 1.4 LTS fora do suporte desde 15/08/2027. Atualize o motor.";
        }

        if (Motor.Major < 1 || (Motor.Major == 1 && Motor.Minor < 4))
        {
            return "Versão do ClamAV fora do suporte. Atualize pelo pacote oficial.";
        }

        return null;
    }
}

public sealed record InfoSigtool(string? Arquivo, long? Versao, DateTimeOffset? Construcao, long? Assinaturas, bool? VerificacaoOk);

/// <summary>Leitura de "clamscan --version" e "sigtool --info".</summary>
public static partial class LeitorVersaoClamAv
{
    [GeneratedRegex(@"^ClamAV (?<ver>\d+\.\d+\.\d+)(?:/(?<db>\d+)/(?<date>.+))?$", RegexOptions.CultureInvariant)]
    private static partial Regex ReVersao();

    private static readonly string[] FormatosCtime = ["ddd MMM d HH:mm:ss yyyy", "ddd MMM dd HH:mm:ss yyyy"];

    public static VersaoClamAv? LerVersao(string? linha)
    {
        if (string.IsNullOrWhiteSpace(linha))
        {
            return null;
        }

        var m = ReVersao().Match(linha.Trim());
        if (!m.Success || !Version.TryParse(m.Groups["ver"].Value, out var v))
        {
            return null;
        }

        long? db = long.TryParse(m.Groups["db"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var d) ? d : null;
        DateTimeOffset? data = LerCtime(m.Groups["date"].Value);
        return new VersaoClamAv(v, db, data);
    }

    /// <summary>ctime em hora local: "Wed Nov 25 09:12:34 2026" (dia com espaço à esquerda).</summary>
    public static DateTimeOffset? LerCtime(string? texto)
    {
        if (string.IsNullOrWhiteSpace(texto))
        {
            return null;
        }

        var limpo = MultiplosEspacos().Replace(texto.Trim(), " ");
        return DateTime.TryParseExact(limpo, FormatosCtime, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var dt)
            ? new DateTimeOffset(dt)
            : null;
    }

    [GeneratedRegex(@"\s{2,}")]
    private static partial Regex MultiplosEspacos();

    /// <summary>
    /// "Build time: 25 Nov 2026 09:12 -0500" (formato do sigtool, ver A §3.2). Tenta também o ctime.
    /// </summary>
    public static InfoSigtool LerSigtool(IEnumerable<string> linhas)
    {
        ArgumentNullException.ThrowIfNull(linhas);
        string? arquivo = null;
        long? versao = null;
        long? assinaturas = null;
        DateTimeOffset? construcao = null;
        bool? ok = null;
        foreach (var bruta in linhas)
        {
            var l = bruta.Trim();
            if (l.StartsWith("File:", StringComparison.Ordinal))
            {
                arquivo = l[5..].Trim();
            }
            else if (l.StartsWith("Version:", StringComparison.Ordinal) && long.TryParse(l[8..].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v))
            {
                versao = v;
            }
            else if (l.StartsWith("Signatures:", StringComparison.Ordinal) && long.TryParse(l[11..].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var s))
            {
                assinaturas = s;
            }
            else if (l.StartsWith("Build time:", StringComparison.Ordinal))
            {
                var t = MultiplosEspacos().Replace(l[11..].Trim(), " ");
                construcao = DateTimeOffset.TryParseExact(t, ["d MMM yyyy HH:mm zzz", "dd MMM yyyy HH:mm zzz"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var dto)
                    ? dto
                    : LerHorarioComFusoCompacto(t) ?? LerCtime(t);
            }
            else if (l.StartsWith("Verification OK", StringComparison.Ordinal))
            {
                ok = true;
            }
            else if (l.Contains("Verification FAILED", StringComparison.OrdinalIgnoreCase))
            {
                ok = false;
            }
        }

        return new InfoSigtool(arquivo, versao, construcao, assinaturas, ok);
    }

    private static DateTimeOffset? LerHorarioComFusoCompacto(string t)
    {
        // "25 Nov 2026 09:12 -0500"
        var partes = t.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (partes.Length != 5 || partes[4].Length != 5)
        {
            return null;
        }

        var fuso = partes[4].Insert(3, ":");
        var texto = string.Join(' ', partes[..4]) + " " + fuso;
        return DateTimeOffset.TryParseExact(texto, ["d MMM yyyy HH:mm zzz"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var dto) ? dto : null;
    }

    /// <summary>Idade da base: até 2 dias atualizada; 3–7 aviso; mais de 7 desatualizada.</summary>
    public static EstadoBase AvaliarIdade(DateTimeOffset? construcao, DateTimeOffset agora)
    {
        if (construcao is null)
        {
            return EstadoBase.IdadeIndisponivel;
        }

        var dias = (agora - construcao.Value).TotalDays;
        return dias <= 2 ? EstadoBase.Atualizada : dias <= 7 ? EstadoBase.Aviso : EstadoBase.Desatualizada;
    }
}
