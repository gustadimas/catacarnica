using System.Text;

namespace CataCarnica.Core.Sensors;

public sealed record ModuloMemoria(
    string Slot,
    long? TamanhoBytes,
    string Tipo,
    int? VelocidadeMaxima,
    int? VelocidadeConfigurada,
    string? Fabricante,
    string? PartNumber,
    int? TensaoMv,
    string Formato);

/// <summary>
/// Leitura da tabela SMBIOS bruta (GetSystemFirmwareTable 'RSMB'). Só o tipo 17 (dispositivos de memória) é usado.
/// O número de série é ignorado de propósito (dado pessoal).
/// </summary>
public static class LeitorSmbios
{
    public static IReadOnlyList<ModuloMemoria> Memoria(ReadOnlySpan<byte> rsmb)
    {
        var lista = new List<ModuloMemoria>();
        if (rsmb.Length < 8)
        {
            return lista;
        }

        var tamanho = (int)BitConverter.ToUInt32(rsmb[4..8]);
        var dados = rsmb.Slice(8, Math.Min(tamanho, rsmb.Length - 8));
        var pos = 0;
        while (pos + 4 <= dados.Length)
        {
            var tipo = dados[pos];
            var len = dados[pos + 1];
            if (len < 4 || pos + len > dados.Length)
            {
                break;
            }

            var formatado = dados.Slice(pos, len);
            var fimStrings = pos + len;
            var strings = new List<string>();
            var inicioString = fimStrings;
            while (fimStrings + 1 < dados.Length && !(dados[fimStrings] == 0 && dados[fimStrings + 1] == 0))
            {
                if (dados[fimStrings] == 0)
                {
                    strings.Add(Encoding.ASCII.GetString(dados[inicioString..fimStrings]).Trim());
                    inicioString = fimStrings + 1;
                }

                fimStrings++;
            }

            if (fimStrings > inicioString)
            {
                strings.Add(Encoding.ASCII.GetString(dados[inicioString..fimStrings]).Trim());
            }

            if (tipo == 17 && len >= 0x15)
            {
                lista.Add(Tipo17(formatado.ToArray(), strings));
            }

            if (tipo == 127)
            {
                break;
            }

            pos = fimStrings + 2;
        }

        return lista;
    }

    private static ModuloMemoria Tipo17(byte[] f, List<string> s)
    {
        string? Str(int off) => off < f.Length && f[off] > 0 && f[off] <= s.Count ? s[f[off] - 1] : null;
        ushort W(int off) => off + 2 <= f.Length ? BitConverter.ToUInt16(f, off) : (ushort)0;
        uint D(int off) => off + 4 <= f.Length ? BitConverter.ToUInt32(f, off) : 0;

        long? tamanho = null;
        var size = W(0x0C);
        if (size == 0x7FFF && f.Length >= 0x20)
        {
            tamanho = (long)(D(0x1C) & 0x7FFFFFFF) * 1024 * 1024;
        }
        else if (size is not (0 or 0xFFFF))
        {
            tamanho = (size & 0x8000) != 0 ? (long)(size & 0x7FFF) * 1024 : (long)size * 1024 * 1024;
        }

        int? Vel(int offW, int offD)
        {
            if (f.Length < offW + 2)
            {
                return null;
            }

            var w = W(offW);
            if (w == 0xFFFF && f.Length >= offD + 4)
            {
                return (int)D(offD);
            }

            return w == 0 ? null : w;
        }

        var tipo = f[0x12] switch
        {
            0x12 => "DDR",
            0x13 => "DDR2",
            0x18 => "DDR3",
            0x1A => "DDR4",
            0x1B => "LPDDR",
            0x1C => "LPDDR2",
            0x1D => "LPDDR3",
            0x1E => "LPDDR4",
            0x22 => "DDR5",
            0x23 => "LPDDR5",
            0x02 => "Desconhecido",
            var x => $"Tipo 0x{x:X2}",
        };
        var formato = f[0x0E] switch
        {
            0x09 => "DIMM",
            0x0D => "SODIMM",
            _ => "Outro",
        };
        int? mv = f.Length >= 0x28 && W(0x26) > 0 ? W(0x26) : null;
        return new ModuloMemoria(Str(0x10) ?? "?", tamanho, tipo, Vel(0x15, 0x54), f.Length >= 0x22 ? Vel(0x20, 0x58) : null,
            Limpar(Str(0x17)), Limpar(Str(0x1A)), mv, formato);
    }

    private static string? Limpar(string? s) => Hardware.MapeamentoHardware.EhNaoInformado(s) ? null : s;
}

public sealed record InfoCpu(string Fabricante, string Modelo, int Familia, int ModeloNumero, int Stepping, int Nucleos, int Threads, int NucleosEficiencia);

/// <summary>Decodificação das folhas CPUID (sem driver; instrução de usuário).</summary>
public static class LeitorCpuId
{
    public static (int Familia, int Modelo, int Stepping) DecodificarFolha1(int eax)
    {
        var stepping = eax & 0xF;
        var modelo = (eax >> 4) & 0xF;
        var familia = (eax >> 8) & 0xF;
        var extModelo = (eax >> 16) & 0xF;
        var extFamilia = (eax >> 20) & 0xFF;
        var famExibida = familia == 0xF ? familia + extFamilia : familia;
        var modExibido = familia is 6 or 0xF ? (extModelo << 4) + modelo : modelo;
        return (famExibida, modExibido, stepping);
    }

    public static string Texto(params int[] registros)
    {
        ArgumentNullException.ThrowIfNull(registros);
        var bytes = new byte[registros.Length * 4];
        for (var i = 0; i < registros.Length; i++)
        {
            BitConverter.TryWriteBytes(bytes.AsSpan(i * 4), registros[i]);
        }

        return Encoding.ASCII.GetString(bytes).TrimEnd('\0').Trim();
    }
}
