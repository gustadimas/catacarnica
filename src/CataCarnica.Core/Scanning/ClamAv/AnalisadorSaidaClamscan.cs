using System.Globalization;
using System.Text.RegularExpressions;

namespace CataCarnica.Core.Scanning.ClamAv;

public enum TipoLinhaClamscan
{
    Ok,
    Encontrado,
    Erro,
    Vazio,
    Excluido,
    NaoAbriu,
    NaoSuportado,
    AvisoLib,
    ResumoCabecalho,
    ResumoCampo,
    NaoReconhecida,
}

public sealed record LinhaClamscan(TipoLinhaClamscan Tipo, string? Caminho, string? Assinatura, string? Mensagem, string? Chave = null);

public enum ClasseAssinatura
{
    Deteccao,
    Suspeita,
    LimiteExcedido,
    Criptografado,
    Teste,
}

public sealed record ResumoClamscan(
    long? ArquivosVerificados,
    long? ArquivosInfectados,
    long? TotalErros,
    string? VersaoMotor,
    long? AssinaturasConhecidas);

/// <summary>
/// Interpreta a saída do clamscan 1.5.x linha a linha (formatos literais de clamscan/manager.c e clamscan.c,
/// ver docs/research/A-varredura-local.md §3.4).
/// </summary>
public static partial class AnalisadorSaidaClamscan
{
    [GeneratedRegex(@"^-{11} SCAN SUMMARY -{11}$", RegexOptions.CultureInvariant)]
    private static partial Regex ReCabecalho();

    [GeneratedRegex(@"^(?<k>Known viruses|Engine version|Scanned directories|Scanned files|Infected files|Total errors|Data scanned|Data read|Time|Start Date|End Date):\s+(?<v>.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex ReResumo();

    [GeneratedRegex(@"^LibClamAV (?<lvl>Warning|Error): (?<msg>.*)$", RegexOptions.CultureInvariant)]
    private static partial Regex ReLib();

    [GeneratedRegex(@"^(?:WARNING: )?Can't open file (?<path>.+): (?<msg>.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex ReNaoAbriu();

    [GeneratedRegex(@"^(?:WARNING: )?(?<path>.+): (?<msg>Not supported file type|Can't access file)$", RegexOptions.CultureInvariant)]
    private static partial Regex ReNaoSuportado();

    [GeneratedRegex(@"^(?<path>.+): OK$", RegexOptions.CultureInvariant)]
    private static partial Regex ReOk();

    [GeneratedRegex(@"^(?<path>.+): (?<sig>[^\s:]+) FOUND$", RegexOptions.CultureInvariant)]
    private static partial Regex ReFound();

    [GeneratedRegex(@"^(?<path>.+): Empty file$", RegexOptions.CultureInvariant)]
    private static partial Regex ReVazio();

    [GeneratedRegex(@"^(?<path>.+): (?<msg>Excluded(?: \(/proc\))?|Symbolic link)$", RegexOptions.CultureInvariant)]
    private static partial Regex ReExcluido();

    [GeneratedRegex(@"^(?<path>.+): (?<msg>.+) ERROR$", RegexOptions.CultureInvariant)]
    private static partial Regex ReErro();

    public static LinhaClamscan Interpretar(string linha)
    {
        ArgumentNullException.ThrowIfNull(linha);
        linha = linha.TrimEnd('\r');
        Match m;
        if (ReCabecalho().IsMatch(linha))
        {
            return new(TipoLinhaClamscan.ResumoCabecalho, null, null, null);
        }

        if ((m = ReResumo().Match(linha)).Success)
        {
            return new(TipoLinhaClamscan.ResumoCampo, null, null, m.Groups["v"].Value.Trim(), m.Groups["k"].Value);
        }

        if ((m = ReLib().Match(linha)).Success)
        {
            return new(TipoLinhaClamscan.AvisoLib, null, null, m.Groups["msg"].Value);
        }

        if ((m = ReNaoAbriu().Match(linha)).Success)
        {
            return new(TipoLinhaClamscan.NaoAbriu, m.Groups["path"].Value, null, m.Groups["msg"].Value);
        }

        if ((m = ReNaoSuportado().Match(linha)).Success)
        {
            return new(TipoLinhaClamscan.NaoSuportado, m.Groups["path"].Value, null, m.Groups["msg"].Value);
        }

        if ((m = ReOk().Match(linha)).Success)
        {
            return new(TipoLinhaClamscan.Ok, m.Groups["path"].Value, null, null);
        }

        if ((m = ReFound().Match(linha)).Success)
        {
            return new(TipoLinhaClamscan.Encontrado, m.Groups["path"].Value, m.Groups["sig"].Value, null);
        }

        if ((m = ReVazio().Match(linha)).Success)
        {
            return new(TipoLinhaClamscan.Vazio, m.Groups["path"].Value, null, "Arquivo vazio");
        }

        if ((m = ReExcluido().Match(linha)).Success)
        {
            return new(TipoLinhaClamscan.Excluido, m.Groups["path"].Value, null, m.Groups["msg"].Value);
        }

        if ((m = ReErro().Match(linha)).Success)
        {
            return new(TipoLinhaClamscan.Erro, m.Groups["path"].Value, null, m.Groups["msg"].Value);
        }

        return new(TipoLinhaClamscan.NaoReconhecida, null, null, linha);
    }

    public static ClasseAssinatura Classificar(string assinatura)
    {
        ArgumentNullException.ThrowIfNull(assinatura);
        if (assinatura.StartsWith("Heuristics.Limits.Exceeded", StringComparison.Ordinal))
        {
            return ClasseAssinatura.LimiteExcedido;
        }

        if (assinatura.StartsWith("Heuristics.Encrypted", StringComparison.Ordinal))
        {
            return ClasseAssinatura.Criptografado;
        }

        if (assinatura.StartsWith("Heuristics.", StringComparison.Ordinal))
        {
            return ClasseAssinatura.Suspeita;
        }

        return assinatura.EndsWith(".UNOFFICIAL", StringComparison.Ordinal) ? ClasseAssinatura.Teste : ClasseAssinatura.Deteccao;
    }

    public static ResumoClamscan? LerResumo(IEnumerable<string> linhas)
    {
        ArgumentNullException.ThrowIfNull(linhas);
        var dentro = false;
        var campos = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var l in linhas)
        {
            var i = Interpretar(l);
            if (i.Tipo == TipoLinhaClamscan.ResumoCabecalho)
            {
                dentro = true;
            }
            else if (dentro && i.Tipo == TipoLinhaClamscan.ResumoCampo && i.Chave is not null)
            {
                campos[i.Chave] = i.Mensagem ?? string.Empty;
            }
        }

        if (!dentro)
        {
            return null;
        }

        return new ResumoClamscan(
            Numero("Scanned files"),
            Numero("Infected files"),
            Numero("Total errors") ?? 0,
            campos.GetValueOrDefault("Engine version"),
            Numero("Known viruses"));

        long? Numero(string chave) =>
            campos.TryGetValue(chave, out var v) && long.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : null;
    }
}
