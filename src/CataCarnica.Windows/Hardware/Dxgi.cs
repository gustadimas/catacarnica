using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace CataCarnica.Windows.Hardware;

/// <summary>
/// Enumeração de adaptadores DXGI por P/Invoke e vtable manual (IDXGIFactory1::EnumAdapters1 slot 12,
/// IDXGIAdapter1::GetDesc1 slot 10; teste C-T2 pendente). Deduplica por LUID.
/// </summary>
[SupportedOSPlatform("windows")]
internal static unsafe partial class Dxgi
{
    private static readonly Guid IidFactory1 = new("770aae78-f26f-4dba-a829-253c83d1b387");
    private const int DxgiErrorNotFound = unchecked((int)0x887A0002);

    [LibraryImport("dxgi.dll")]
    private static partial int CreateDXGIFactory1(in Guid riid, out nint fabrica);

    [StructLayout(LayoutKind.Sequential)]
    private struct DescAdaptador1
    {
        public fixed char Descricao[128];
        public uint VendorId;
        public uint DeviceId;
        public uint SubSysId;
        public uint Revision;
        public nuint MemoriaDedicadaVideo;
        public nuint MemoriaDedicadaSistema;
        public nuint MemoriaCompartilhada;
        public uint LuidBaixo;
        public int LuidAlto;
        public uint Flags;
    }

    public readonly record struct Adaptador(string Descricao, uint Fabricante, long Dedicada, long Compartilhada, bool Software, long Luid, int Saidas);

    public static List<Adaptador> Listar(List<string> avisos)
    {
        var lista = new List<Adaptador>();
        nint fabrica = 0;
        try
        {
            var hr = CreateDXGIFactory1(IidFactory1, out fabrica);
            if (hr != 0 || fabrica == 0)
            {
                avisos.Add($"DXGI indisponível (0x{hr:X8}).");
                return lista;
            }

            var vtFab = *(nint**)fabrica;
            var enumAdapters1 = (delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)vtFab[12];
            for (uint i = 0; i < 16; i++)
            {
                nint adaptador;
                hr = enumAdapters1(fabrica, i, &adaptador);
                if (hr == DxgiErrorNotFound || hr != 0)
                {
                    break;
                }

                try
                {
                    var vtAd = *(nint**)adaptador;
                    var getDesc1 = (delegate* unmanaged[Stdcall]<nint, DescAdaptador1*, int>)vtAd[10];
                    DescAdaptador1 d;
                    if (getDesc1(adaptador, &d) == 0)
                    {
                        var nome = new string(d.Descricao).TrimEnd('\0');
                        var luid = ((long)d.LuidAlto << 32) | d.LuidBaixo;
                        if (lista.All(x => x.Luid != luid))
                        {
                            lista.Add(new Adaptador(nome, d.VendorId, (long)d.MemoriaDedicadaVideo, (long)d.MemoriaCompartilhada, (d.Flags & 2) != 0, luid,
                                ContarSaidas(adaptador)));
                        }
                    }
                }
                finally
                {
                    Liberar(adaptador);
                }
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or SEHException)
        {
            avisos.Add("DXGI indisponível: " + ex.Message);
        }
        finally
        {
            if (fabrica != 0)
            {
                Liberar(fabrica);
            }
        }

        return lista;
    }

    /// <summary>Monitores ligados neste adaptador (IDXGIAdapter::EnumOutputs, slot 7). -1 se não deu para contar.</summary>
    private static int ContarSaidas(nint adaptador)
    {
        var vt = *(nint**)adaptador;
        var enumOutputs = (delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)vt[7];
        for (uint i = 0; i < 16; i++)
        {
            nint saida;
            var hr = enumOutputs(adaptador, i, &saida);
            if (hr == DxgiErrorNotFound)
            {
                return (int)i;
            }

            if (hr != 0)
            {
                return -1;
            }

            Liberar(saida);
        }

        return 16;
    }

    private static void Liberar(nint com)
    {
        var vt = *(nint**)com;
        ((delegate* unmanaged[Stdcall]<nint, uint>)vt[2])(com);
    }
}
