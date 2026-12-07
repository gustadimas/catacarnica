using System.IO.Enumeration;

namespace CataCarnica.Core.Storage;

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
