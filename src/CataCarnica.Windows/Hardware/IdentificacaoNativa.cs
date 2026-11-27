using System.Numerics;
using System.Runtime.Intrinsics.X86;
using System.Runtime.Versioning;
using CataCarnica.Core.Sensors;
using CataCarnica.Windows.Sensores.Interop;

namespace CataCarnica.Windows.Hardware;

/// <summary>Identificação estilo CPU-Z sem driver: instrução CPUID, topologia do Windows e tabela SMBIOS.</summary>
[SupportedOSPlatform("windows")]
public static unsafe class IdentificacaoNativa
{
    public static InfoCpu? Cpu()
    {
        if (!X86Base.IsSupported)
        {
            return null;
        }

        var (_, b0, c0, d0) = X86Base.CpuId(0, 0);
        var fabricante = LeitorCpuId.Texto(b0, d0, c0);
        var (maxExt, _, _, _) = X86Base.CpuId(unchecked((int)0x80000000), 0);
        var modelo = fabricante;
        if ((uint)maxExt >= 0x80000004)
        {
            var regs = new List<int>();
            for (var leaf = 0x80000002u; leaf <= 0x80000004u; leaf++)
            {
                var (a, b, c, d) = X86Base.CpuId(unchecked((int)leaf), 0);
                regs.AddRange([a, b, c, d]);
            }

            modelo = LeitorCpuId.Texto([.. regs]);
        }

        var (eax1, _, _, _) = X86Base.CpuId(1, 0);
        var (fam, mod, step) = LeitorCpuId.DecodificarFolha1(eax1);
        var (nucleos, threads, eficiencia) = Topologia();
        return new InfoCpu(fabricante, modelo, fam, mod, step, nucleos, threads, eficiencia);
    }

    private static (int Nucleos, int Threads, int NucleosE) Topologia()
    {
        uint len = 0;
        Win.GetLogicalProcessorInformationEx(Win.RelationProcessorCore, null, ref len);
        if (len == 0)
        {
            return (Environment.ProcessorCount, Environment.ProcessorCount, 0);
        }

        var buf = new byte[len];
        fixed (byte* p = buf)
        {
            if (!Win.GetLogicalProcessorInformationEx(Win.RelationProcessorCore, p, ref len))
            {
                return (Environment.ProcessorCount, Environment.ProcessorCount, 0);
            }

            int nucleos = 0, threads = 0, maxClasse = 0;
            var classes = new List<byte>();
            for (uint off = 0; off < len;)
            {
                var rec = p + off;
                var tamanho = *(uint*)(rec + 4);
                if (tamanho == 0)
                {
                    break;
                }

                nucleos++;
                var classe = rec[9];
                classes.Add(classe);
                maxClasse = Math.Max(maxClasse, classe);
                var grupos = *(ushort*)(rec + 30);
                for (var g = 0; g < grupos; g++)
                {
                    threads += BitOperations.PopCount(*(ulong*)(rec + 32 + (g * 16)));
                }

                off += tamanho;
            }

            // Em CPU híbrida, os núcleos de eficiência têm a classe mais baixa.
            var eficiencia = maxClasse > 0 ? classes.Count(c => c < maxClasse) : 0;
            return (nucleos, threads, eficiencia);
        }
    }

    public static IReadOnlyList<ModuloMemoria> Memoria()
    {
        var tamanho = Win.GetSystemFirmwareTable(Win.RSMB, 0, null, 0);
        if (tamanho == 0)
        {
            return [];
        }

        var buf = new byte[tamanho];
        fixed (byte* p = buf)
        {
            return Win.GetSystemFirmwareTable(Win.RSMB, 0, p, tamanho) == 0 ? [] : LeitorSmbios.Memoria(buf);
        }
    }
}
