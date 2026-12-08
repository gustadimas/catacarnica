using CataCarnica.Core.Common;

namespace CataCarnica.Core.Hardware;

/// <summary>Campo exibível com origem, unidade, horário e disponibilidade.</summary>
public sealed record CampoHardware(
    string Rotulo,
    string? Valor,
    string Origem,
    DateTimeOffset ColetadoEm,
    Disponibilidade Disponibilidade = Disponibilidade.Disponivel,
    string? Motivo = null)
{
    public string ValorExibido => Disponibilidade == Disponibilidade.Disponivel && !string.IsNullOrWhiteSpace(Valor)
        ? Valor!
        : EstadoAcaoTexto.Rotulo(Disponibilidade == Disponibilidade.Disponivel ? Disponibilidade.Ausente : Disponibilidade)
          + (Motivo is null ? string.Empty : $" ({Motivo})");
}

public sealed record SecaoHardware(string Nome, IReadOnlyList<CampoHardware> Campos);

public sealed record GpuInfo(
    string Nome,
    string? Driver,
    DateTime? DataDriver,
    long? MemoriaDedicada,
    long? MemoriaCompartilhada,
    bool AdaptadorSoftware,
    string OrigemMemoria);

public sealed record DiscoFisicoInfo(
    string Nome,
    string Midia,
    string Barramento,
    long? Tamanho,
    string Saude,
    int? TemperaturaC,
    int? DesgastePercentual,
    string? MotivoSmartIndisponivel);

public sealed record VersaoWindows(string? Nome, string? DisplayVersion, int? Build, int? Ubr, string? Edicao, string? Arquitetura);

public sealed record InventarioHardware(
    IReadOnlyList<SecaoHardware> Secoes,
    VersaoWindows? Windows,
    IReadOnlyList<GpuInfo> Gpus,
    IReadOnlyList<DiscoFisicoInfo> Discos,
    IReadOnlyList<string> Avisos,
    DateTimeOffset Em);

public interface IColetorHardware
{
    Task<InventarioHardware> ColetarAsync(CancellationToken ct);
}

public static class MapeamentoHardware
{
    private static readonly string[] Sentinelas =
        ["To be filled by O.E.M.", "Default string", "System Product Name", "Not Applicable", "N/A", "None", "0", "Unknown", "Undefined"];

    public static bool EhNaoInformado(string? valor) =>
        string.IsNullOrWhiteSpace(valor) || Sentinelas.Any(s => string.Equals(valor.Trim(), s, StringComparison.OrdinalIgnoreCase));

    public static string Midia(int? codigo) => codigo switch
    {
        3 => "HDD",
        4 => "SSD",
        5 => "SCM",
        0 or null => "Não especificado",
        _ => $"Código {codigo}",
    };

    public static string Barramento(int? codigo) => codigo switch
    {
        1 => "SCSI",
        2 => "ATAPI",
        3 => "ATA",
        4 => "IEEE 1394",
        5 => "SSA",
        6 => "Fibre Channel",
        7 => "USB",
        8 => "RAID",
        9 => "iSCSI",
        10 => "SAS",
        11 => "SATA",
        12 => "SD",
        13 => "MMC",
        15 => "Virtual (arquivo)",
        16 => "Espaços de Armazenamento",
        17 => "NVMe",
        _ => "Desconhecido",
    };

    public static string Saude(int? codigo) => codigo switch
    {
        0 => "Saudável",
        1 => "Aviso",
        2 => "Não saudável",
        _ => "Desconhecida",
    };

    public static bool BarramentoSemSmartProvavel(int? codigo) => codigo is 7 or 8 or 15 or 16;

    public static string TipoMemoriaSmbios(uint? codigo) => codigo switch
    {
        20 => "DDR",
        21 => "DDR2",
        24 => "DDR3",
        26 => "DDR4",
        27 => "LPDDR",
        28 => "LPDDR2",
        29 => "LPDDR3",
        30 => "LPDDR4",
        34 => "DDR5",
        35 => "LPDDR5",
        null or 0 => "Não informado",
        _ => $"SMBIOS {codigo}",
    };

    public static string Fabricante(uint vendorId) => vendorId switch
    {
        0x10DE => "NVIDIA",
        0x1002 => "AMD",
        0x8086 => "Intel",
        0x1414 => "Microsoft",
        0x5143 => "Qualcomm",
        _ => $"0x{vendorId:X4}",
    };

    /// <summary>Ordem de confiança da VRAM: DXGI → registro qwMemorySize → registro MemorySize. AdapterRAM nunca se ≥ 0xFFF00000.</summary>
    public static (long? Bytes, string Origem) EscolherVram(long? dxgi, long? qwMemorySize, long? memorySize32, uint? adapterRam)
    {
        if (dxgi is > 0)
        {
            return (dxgi, "DXGI");
        }

        if (qwMemorySize is > 0)
        {
            return (qwMemorySize, "Registro (qwMemorySize)");
        }

        if (memorySize32 is > 0)
        {
            return (memorySize32, "Registro (MemorySize, 32 bits)");
        }

        return adapterRam is > 0 and < 0xFFF00000 ? (adapterRam, "WMI AdapterRAM (pode estar limitado a 4 GiB)") : (null, "Indisponível");
    }
}

/// <summary>Tabela de suporte do Windows 11 embutida (Microsoft Learn, atualizada em 19/11/2026). Sem consulta à rede.</summary>
public static class SuporteWindows
{
    public const string DataFonte = "19/11/2026";

    private static readonly (int Build, string Versao, DateOnly? FimHomePro, DateOnly? FimEnterprise)[] Tabela =
    [
        (28000, "26H1", new DateOnly(2028, 3, 14), new DateOnly(2029, 3, 13)),
        (26300, "26H2", new DateOnly(2028, 10, 10), new DateOnly(2029, 10, 9)),
        (26200, "25H2", new DateOnly(2027, 10, 12), new DateOnly(2028, 10, 10)),
        (26100, "24H2", new DateOnly(2026, 10, 13), new DateOnly(2027, 10, 12)),
        (22631, "23H2", new DateOnly(2025, 11, 11), new DateOnly(2026, 11, 10)),
    ];

    public static (string Situacao, bool Suportado) Avaliar(int? build, string? edicao, DateOnly hoje)
    {
        if (build is null)
        {
            return ("Versão do Windows não reconhecida", false);
        }

        if (build < 22000)
        {
            return ("Windows 10 ou anterior: verifique o suporte no site da Microsoft", false);
        }

        var linha = Tabela.FirstOrDefault(t => t.Build == build);
        if (linha.Versao is null)
        {
            return ($"Build {build} fora da tabela embutida (dados de {DataFonte})", false);
        }

        var enterprise = edicao is not null && (edicao.Contains("Enterprise", StringComparison.OrdinalIgnoreCase) || edicao.Contains("Education", StringComparison.OrdinalIgnoreCase));
        var fim = enterprise ? linha.FimEnterprise : linha.FimHomePro;
        if (fim is null)
        {
            return ($"Windows 11 {linha.Versao}: data de fim não tabelada", false);
        }

        return hoje <= fim
            ? ($"Windows 11 {linha.Versao}: suportado até {fim:dd/MM/yyyy} (dados de {DataFonte})", true)
            : ($"Windows 11 {linha.Versao}: suporte encerrado em {fim:dd/MM/yyyy}. Atualize pelo Windows Update.", false);
    }
}
