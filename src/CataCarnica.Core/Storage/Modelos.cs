namespace CataCarnica.Core.Storage;

/// <summary>Identidade estável de um item para revalidação antes de agir.</summary>
public sealed record IdentidadeArquivo(
    ulong? SerialVolume,
    string? IdArquivo,
    long Tamanho,
    DateTime UltimaEscritaUtc,
    uint Atributos)
{
    public bool Corresponde(IdentidadeArquivo outra, bool ehPasta)
    {
        ArgumentNullException.ThrowIfNull(outra);
        if (SerialVolume is not null && outra.SerialVolume is not null && SerialVolume != outra.SerialVolume)
        {
            return false;
        }

        if (IdArquivo is not null && outra.IdArquivo is not null && !string.Equals(IdArquivo, outra.IdArquivo, StringComparison.Ordinal))
        {
            return false;
        }

        const uint relevantes = AtributosArquivo.ReparsePoint | AtributosArquivo.RecallOnOpen | AtributosArquivo.RecallOnDataAccess | AtributosArquivo.Offline | AtributosArquivo.Directory;
        if ((Atributos & relevantes) != (outra.Atributos & relevantes))
        {
            return false;
        }

        return ehPasta || (Tamanho == outra.Tamanho && UltimaEscritaUtc == outra.UltimaEscritaUtc);
    }
}

public static class AtributosArquivo
{
    public const uint ReadOnly = 0x1;
    public const uint Hidden = 0x2;
    public const uint System = 0x4;
    public const uint Directory = 0x10;
    public const uint Sparse = 0x200;
    public const uint ReparsePoint = 0x400;
    public const uint Compressed = 0x800;
    public const uint Offline = 0x1000;
    public const uint RecallOnOpen = 0x0004_0000;
    public const uint Pinned = 0x0008_0000;
    public const uint Unpinned = 0x0010_0000;
    public const uint RecallOnDataAccess = 0x0040_0000;

    public static bool EhPlaceholderNuvem(uint a) => (a & (RecallOnOpen | RecallOnDataAccess | Offline)) != 0;

    public static bool EhLink(uint a) => (a & ReparsePoint) != 0;
}

/// <summary>Entrada produzida pelo enumerador de disco (só metadados).</summary>
public readonly record struct EntradaDisco(
    string Caminho,
    bool EhPasta,
    long TamanhoLogico,
    long? TamanhoAlocado,
    uint Atributos,
    uint TagReparse,
    DateTime UltimaEscritaUtc,
    ulong? SerialVolume,
    string? IdArquivo);

public sealed record ItemIgnorado(string Caminho, string Motivo);

public sealed record VolumeInfo(
    string Raiz,
    string? Rotulo,
    string? SistemaArquivos,
    string Tipo,
    bool Pronto,
    long? Capacidade,
    long? LivreParaUsuario,
    long? LivreTotal)
{
    public long? Usado => Capacidade - LivreTotal;

    public double? FracaoUsada => Capacidade is > 0 && Usado is { } u ? (double)u / Capacidade.Value : null;

    public string Nome => string.IsNullOrWhiteSpace(Rotulo) ? Raiz : $"{Rotulo} ({Raiz.TrimEnd('\\')})";
}

public interface IVolumes
{
    IReadOnlyList<VolumeInfo> Listar();

    VolumeInfo? Ler(string raiz);
}

public interface IEnumeradorDisco
{
    /// <summary>Indica se o enumerador fornece tamanho alocado e identidade de arquivo.</summary>
    bool ForneceAlocadoEIdentidade { get; }

    /// <summary>Lista os filhos diretos de uma pasta sem seguir links nem abrir arquivos.</summary>
    IEnumerable<EntradaDisco> ListarFilhos(string pasta);

    IdentidadeArquivo? LerIdentidade(string caminho);
}
