using System.Text.RegularExpressions;

namespace CataCarnica.Core.Scanning.Defender;

public enum SituacaoDefender
{
    Indisponivel,
    Inativo,
    Passivo,
    Ativo,
    AcessoInsuficiente,
}

/// <summary>Leitura bruta de MSFT_MpComputerStatus (ou erro HRESULT da consulta).</summary>
public sealed record LeituraDefender(
    int? HResultErro,
    string? AMRunningMode,
    bool? AMServiceEnabled,
    bool? AntivirusEnabled,
    bool? RealTimeProtectionEnabled,
    string? AntivirusSignatureVersion,
    DateTimeOffset? AntivirusSignatureLastUpdated,
    uint? AntivirusSignatureAge,
    bool? DefenderSignaturesOutOfDate,
    bool MpCmdRunEncontrado,
    IReadOnlyList<string> AntivirusRegistrados)
{
    public static LeituraDefender ComErro(int hresult, bool mpCmdRun = false) =>
        new(hresult, null, null, null, null, null, null, null, null, mpCmdRun, []);
}

public sealed record EstadoDefender(
    SituacaoDefender Situacao,
    string Titulo,
    string Detalhe,
    bool? ProtecaoTempoReal,
    string? VersaoAssinaturas,
    DateTimeOffset? AssinaturasAtualizadasEm,
    bool AssinaturasVelhas,
    bool SegundaOpiniaoDisponivel);

/// <summary>
/// Interpreta o estado do Defender em cinco situações distintas. Um erro de consulta informa
/// indisponibilidade de verificação, não prova ausência de proteção. (docs/research/A §4)
/// </summary>
public static class InterpretadorDefender
{
    public const int WbemInvalidNamespace = unchecked((int)0x8004100E);
    public const int WbemInvalidClass = unchecked((int)0x80041010);
    public const int WbemAccessDenied = unchecked((int)0x80041003);
    public const int EAccessDenied = unchecked((int)0x80070005);
    public const int DefenderServicoDesativado = unchecked((int)0x800106BA);

    public static EstadoDefender Interpretar(LeituraDefender l)
    {
        ArgumentNullException.ThrowIfNull(l);
        var outros = l.AntivirusRegistrados.Where(n => !n.Contains("Defender", StringComparison.OrdinalIgnoreCase)).ToList();
        var velhas = l.DefenderSignaturesOutOfDate == true || l.AntivirusSignatureAge is > 3 and not 65535;
        var outrosTexto = outros.Count > 0 ? " Antivírus registrado na Segurança do Windows: " + string.Join(", ", outros) + "." : string.Empty;

        if (l.HResultErro is WbemAccessDenied or EAccessDenied)
        {
            return new(SituacaoDefender.AcessoInsuficiente, "Acesso insuficiente para ler o Defender",
                "A conta atual não pôde consultar o estado do Microsoft Defender. Isso não indica se há proteção ativa. Confira em Segurança do Windows." + outrosTexto,
                null, null, null, false, false);
        }

        if (l.HResultErro is WbemInvalidNamespace or WbemInvalidClass)
        {
            return new(SituacaoDefender.Indisponivel, "Defender não encontrado",
                "A interface de estado do Microsoft Defender não existe neste Windows (componente removido, edição sem Defender ou imagem modificada). Isso não prova ausência de outra proteção." + outrosTexto,
                null, null, null, false, false);
        }

        if (l.HResultErro is DefenderServicoDesativado)
        {
            return Inativo("O serviço do Microsoft Defender está desativado.");
        }

        if (l.HResultErro is { } outro)
        {
            return new(SituacaoDefender.Indisponivel, "Verificação do Defender indisponível",
                $"A consulta falhou (HRESULT 0x{outro:X8}). O estado da proteção não pôde ser verificado." + outrosTexto,
                null, null, null, false, false);
        }

        var modo = l.AMRunningMode ?? string.Empty;
        if (l.AMServiceEnabled == false || l.AntivirusEnabled == false)
        {
            return Inativo("O motor antivírus do Defender está desligado (AMServiceEnabled/AntivirusEnabled = falso).");
        }

        if (modo.Contains("Passive", StringComparison.OrdinalIgnoreCase) || modo.Contains("EDR Block", StringComparison.OrdinalIgnoreCase))
        {
            return new(SituacaoDefender.Passivo, "Defender em modo passivo",
                $"Modo informado: {modo}. A proteção em tempo real do Defender não é a principal neste PC." + outrosTexto,
                l.RealTimeProtectionEnabled, l.AntivirusSignatureVersion, l.AntivirusSignatureLastUpdated, velhas, l.MpCmdRunEncontrado);
        }

        if (string.Equals(modo, "Normal", StringComparison.OrdinalIgnoreCase) && l.AMServiceEnabled == true && l.AntivirusEnabled == true)
        {
            var rt = l.RealTimeProtectionEnabled switch
            {
                true => "Proteção em tempo real ligada.",
                false => "Proteção em tempo real DESLIGADA.",
                null => "Estado da proteção em tempo real não informado.",
            };
            return new(SituacaoDefender.Ativo, "Defender ativo", rt + (velhas ? " Assinaturas desatualizadas." : string.Empty),
                l.RealTimeProtectionEnabled, l.AntivirusSignatureVersion, l.AntivirusSignatureLastUpdated, velhas, l.MpCmdRunEncontrado);
        }

        return Inativo(string.IsNullOrEmpty(modo) ? "Modo de execução não informado." : $"Modo de execução: {modo}.");

        EstadoDefender Inativo(string motivo) => new(SituacaoDefender.Inativo, "Defender inativo",
            motivo + outrosTexto, l.RealTimeProtectionEnabled, l.AntivirusSignatureVersion, l.AntivirusSignatureLastUpdated, velhas, false);
    }

    /// <summary>
    /// Decodificação NÃO documentada (comunidade) de productState do SecurityCenter2. Só para exibição.
    /// </summary>
    public static (bool Ligado, bool AssinaturasEmDia) DecodificarProductState(uint productState) =>
        (((productState >> 12) & 0xF) == 1, ((productState >> 4) & 0xF) == 0);
}

public enum ResultadoMpCmdRun
{
    SemAmeacas,
    AmeacaEncontrada,
    AcessoInsuficiente,
    Inconclusivo,
}

public sealed record LeituraMpCmdRun(ResultadoMpCmdRun Resultado, IReadOnlyList<string> Ameacas, string Detalhe);

/// <summary>Saída de MpCmdRun -Scan -ScanType 3 -File -DisableRemediation (formato provisório; ver A §3.9, T18).</summary>
public static partial class AnalisadorMpCmdRun
{
    [GeneratedRegex(@"^Scanning (?<path>.+) found (?<n>no|\d+) threats\.$", RegexOptions.CultureInvariant)]
    private static partial Regex ReScanning();

    [GeneratedRegex(@"^Threat\s+:\s+(?<name>.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex ReThreat();

    public static LeituraMpCmdRun Interpretar(int? codigo, IEnumerable<string> linhas)
    {
        ArgumentNullException.ThrowIfNull(linhas);
        var lista = linhas.Select(l => l.Trim()).ToList();
        var ameacas = lista.Select(l => ReThreat().Match(l)).Where(m => m.Success).Select(m => m.Groups["name"].Value.Trim()).ToList();
        var scanning = lista.Select(l => ReScanning().Match(l)).FirstOrDefault(m => m.Success);
        var negado = codigo == InterpretadorDefender.EAccessDenied
            || lista.Any(l => l.Contains("80070005", StringComparison.OrdinalIgnoreCase));

        if (negado)
        {
            return new(ResultadoMpCmdRun.AcessoInsuficiente, [], "O Defender recusou a varredura com a conta atual (acesso negado).");
        }

        if (ameacas.Count > 0 || (scanning is not null && scanning.Groups["n"].Value != "no"))
        {
            return new(ResultadoMpCmdRun.AmeacaEncontrada, ameacas, "O Defender reportou ameaça na saída do comando. Nada foi removido por este app.");
        }

        if (codigo == 0 && scanning is { } s && s.Groups["n"].Value == "no")
        {
            return new(ResultadoMpCmdRun.SemAmeacas, [], "O Defender não reportou ameaças neste alvo.");
        }

        return new(ResultadoMpCmdRun.Inconclusivo, [],
            "Saída do Defender não reconhecida (versão ou idioma diferentes). O resultado é inconclusivo.");
    }
}
