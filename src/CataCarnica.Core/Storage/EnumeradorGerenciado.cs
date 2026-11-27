using System.IO.Enumeration;

namespace CataCarnica.Core.Storage;

/// <summary>
/// Enumerador portátil (fallback): FileSystemEnumerable sem recursão automática, sem pular ocultos/sistema.
/// Dá tamanho lógico e atributos; não dá tamanho alocado nem identidade de arquivo.
/// </summary>
public sealed class EnumeradorGerenciado : IEnumeradorDisco
{
    private static readonly EnumerationOptions Opcoes = new()
    {
        RecurseSubdirectories = false,
        IgnoreInaccessible = false,
        AttributesToSkip = 0,
        ReturnSpecialDirectories = false,
    };

    public bool ForneceAlocadoEIdentidade => false;

    public IEnumerable<EntradaDisco> ListarFilhos(string pasta) =>
        new FileSystemEnumerable<EntradaDisco>(pasta, Transformar, Opcoes);

    private static EntradaDisco Transformar(ref FileSystemEntry e) => new(
        e.ToFullPath(),
        e.IsDirectory,
        e.IsDirectory ? 0 : e.Length,
        null,
        (uint)e.Attributes,
        0,
        e.LastWriteTimeUtc.UtcDateTime,
        null,
        null);

    public IdentidadeArquivo? LerIdentidade(string caminho)
    {
        FileSystemInfo info = Directory.Exists(caminho) ? new DirectoryInfo(caminho) : new FileInfo(caminho);
        if (!info.Exists && info.LinkTarget is null)
        {
            return null;
        }

        var tamanho = info is FileInfo f && f.Exists ? f.Length : 0;
        return new IdentidadeArquivo(null, null, tamanho, info.LastWriteTimeUtc, (uint)info.Attributes);
    }
}

/// <summary>Volumes via DriveInfo (AvailableFreeSpace respeita cotas do usuário).</summary>
public sealed class VolumesGerenciados : IVolumes
{
    public IReadOnlyList<VolumeInfo> Listar() => DriveInfo.GetDrives().Select(Converter).ToList();

    public VolumeInfo? Ler(string raiz)
    {
        try
        {
            return Converter(new DriveInfo(raiz));
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static VolumeInfo Converter(DriveInfo d)
    {
        var tipo = d.DriveType switch
        {
            DriveType.Fixed => "Fixa",
            DriveType.Removable => "Removível",
            DriveType.Network => "Rede",
            DriveType.CDRom => "Óptica",
            DriveType.Ram => "RAM",
            DriveType.NoRootDirectory => "Sem raiz",
            _ => "Desconhecida",
        };
        try
        {
            if (!d.IsReady)
            {
                return new VolumeInfo(d.Name, null, null, tipo, false, null, null, null);
            }

            return new VolumeInfo(d.Name, d.VolumeLabel, d.DriveFormat, tipo, true, d.TotalSize, d.AvailableFreeSpace, d.TotalFreeSpace);
        }
        catch (IOException)
        {
            return new VolumeInfo(d.Name, null, null, tipo, false, null, null, null);
        }
        catch (UnauthorizedAccessException)
        {
            return new VolumeInfo(d.Name, null, null, tipo, false, null, null, null);
        }
    }
}
