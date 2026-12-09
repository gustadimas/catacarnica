using System.Buffers.Binary;
using System.Text;

namespace CataCarnica.Core.Storage;

/// <summary>Um registro da MFT já lido (só o que o Espaço em disco usa).</summary>
public sealed class RegistroMft
{
    public uint Pai { get; set; }
    public string? Nome { get; set; }
    public byte EspacoNome { get; set; } = 255;
    public bool Pasta { get; set; }
    public long Tamanho { get; set; }
    public long Escrita { get; set; }
    public long Acesso { get; set; }
    public bool EmUso { get; set; }
}

/// <summary>
/// Formato da MFT do NTFS (ideia do WizTree: ler a tabela direto em vez de pasta a pasta). Só bytes, sem acesso ao
/// disco, para dar para testar. Referência: documentação pública do formato NTFS (registro FILE, atributos 0x10/0x30/0x80,
/// lista de trechos).
/// </summary>
public static class FormatoMft
{
    public const uint RegistroRaiz = 5;

    /// <summary>Aplica as correções de sequência (update sequence array) de um registro.</summary>
    public static bool Corrigir(Span<byte> r, int bytesSetor)
    {
        if (r.Length < 48 || r[0] != (byte)'F' || r[1] != (byte)'I' || r[2] != (byte)'L' || r[3] != (byte)'E')
        {
            return false;
        }

        var usaOff = BinaryPrimitives.ReadUInt16LittleEndian(r[4..]);
        var usaQtd = BinaryPrimitives.ReadUInt16LittleEndian(r[6..]);
        if (usaOff + (usaQtd * 2) > r.Length)
        {
            return false;
        }

        var usn = BinaryPrimitives.ReadUInt16LittleEndian(r[usaOff..]);
        for (var i = 1; i < usaQtd; i++)
        {
            var fim = (i * bytesSetor) - 2;
            if (fim + 2 > r.Length || BinaryPrimitives.ReadUInt16LittleEndian(r[fim..]) != usn)
            {
                return false;
            }

            r[fim] = r[usaOff + (i * 2)];
            r[fim + 1] = r[usaOff + (i * 2) + 1];
        }

        return true;
    }

    /// <summary>Lê um registro e junta no registro base (os de extensão completam o base).</summary>
    public static void Ler(Span<byte> r, uint indice, int bytesSetor, RegistroMft?[] registros)
    {
        if (!Corrigir(r, bytesSetor))
        {
            return;
        }

        var flags = BinaryPrimitives.ReadUInt16LittleEndian(r[0x16..]);
        if ((flags & 1) == 0)
        {
            return;
        }

        var baseRef = (uint)(BinaryPrimitives.ReadUInt64LittleEndian(r[0x20..]) & 0xFFFF_FFFF_FFFF);
        var alvo = baseRef != 0 ? baseRef : indice;
        if (alvo >= registros.Length)
        {
            return;
        }

        var reg = registros[alvo] ??= new RegistroMft();
        if (baseRef == 0)
        {
            reg.EmUso = true;
            reg.Pasta = (flags & 2) != 0;
        }

        int off = BinaryPrimitives.ReadUInt16LittleEndian(r[0x14..]);
        while (off + 16 <= r.Length)
        {
            var tipo = BinaryPrimitives.ReadUInt32LittleEndian(r[off..]);
            if (tipo == 0xFFFF_FFFF)
            {
                break;
            }

            var tam = (int)BinaryPrimitives.ReadUInt32LittleEndian(r[(off + 4)..]);
            if (tam <= 0 || off + tam > r.Length)
            {
                break;
            }

            var a = r.Slice(off, tam);
            var naoResidente = a[8] != 0;
            var nomeAtributo = a[9];
            if (tipo == 0x10 && !naoResidente)
            {
                var v = a[BinaryPrimitives.ReadUInt16LittleEndian(a[0x14..])..];
                reg.Escrita = BinaryPrimitives.ReadInt64LittleEndian(v[8..]);
                reg.Acesso = BinaryPrimitives.ReadInt64LittleEndian(v[24..]);
            }
            else if (tipo == 0x30 && !naoResidente)
            {
                var v = a[BinaryPrimitives.ReadUInt16LittleEndian(a[0x14..])..];
                var espaco = v[0x41];
                // Nome DOS (8.3) só se não houver outro; nomes Win32/POSIX ganham.
                if (espaco != 2 || reg.Nome is null)
                {
                    if (reg.Nome is null || reg.EspacoNome == 2)
                    {
                        reg.Pai = (uint)(BinaryPrimitives.ReadUInt64LittleEndian(v) & 0xFFFF_FFFF_FFFF);
                        reg.Nome = Encoding.Unicode.GetString(v.Slice(0x42, v[0x40] * 2));
                        reg.EspacoNome = espaco;
                    }
                }
            }
            else if (tipo == 0x80 && nomeAtributo == 0)
            {
                if (naoResidente)
                {
                    if (BinaryPrimitives.ReadInt64LittleEndian(a[0x10..]) == 0)
                    {
                        reg.Tamanho = TamanhoNoDisco(a);
                    }
                }
            }

            off += tam;
        }
    }

    /// <summary>
    /// Espaço que o $DATA não residente ocupa no disco. Arquivo comprimido ou esparso (pastas comprimidas do Windows,
    /// CompactOS, jogos com compressão do Windows, discos virtuais) guarda o espaço reservado em 0x28 e o que ocupa de
    /// fato em 0x40; usar 0x28 nesses arquivos fazia a soma das categorias passar do espaço usado do disco.
    /// </summary>
    internal static long TamanhoNoDisco(ReadOnlySpan<byte> a)
    {
        var alocado = BinaryPrimitives.ReadInt64LittleEndian(a[0x28..]);
        var bandeiras = BinaryPrimitives.ReadUInt16LittleEndian(a[0x0C..]);
        var inicioRuns = BinaryPrimitives.ReadUInt16LittleEndian(a[0x20..]);
        if ((bandeiras & 0x8001) != 0 && inicioRuns >= 0x48 && a.Length >= 0x48)
        {
            var real = BinaryPrimitives.ReadInt64LittleEndian(a[0x40..]);
            if (real >= 0 && real <= alocado)
            {
                return real;
            }
        }

        return alocado;
    }

    /// <summary>Trechos do $DATA do registro 0 (onde a MFT está no disco).</summary>
    public static List<(long Lcn, long Clusters)> TrechosDoMft(byte[] r0)
    {
        int off = BinaryPrimitives.ReadUInt16LittleEndian(r0.AsSpan(0x14));
        while (off + 16 <= r0.Length)
        {
            var tipo = BinaryPrimitives.ReadUInt32LittleEndian(r0.AsSpan(off));
            var tam = (int)BinaryPrimitives.ReadUInt32LittleEndian(r0.AsSpan(off + 4));
            if (tipo == 0xFFFF_FFFF || tam <= 0)
            {
                break;
            }

            if (tipo == 0x80 && r0[off + 8] != 0)
            {
                return Trechos(r0.AsSpan(off + BinaryPrimitives.ReadUInt16LittleEndian(r0.AsSpan(off + 0x20)), tam - BinaryPrimitives.ReadUInt16LittleEndian(r0.AsSpan(off + 0x20))));
            }

            off += tam;
        }

        throw new InvalidDataException("A MFT não tem a lista de trechos.");
    }

    /// <summary>Decodifica a lista de trechos (runlist) de um atributo não residente.</summary>
    public static List<(long Lcn, long Clusters)> Trechos(ReadOnlySpan<byte> run)
    {
        var saida = new List<(long, long)>();
        long lcn = 0;
        var i = 0;
        while (i < run.Length && run[i] != 0)
        {
            var cab = run[i++];
            int tamLen = cab & 0xF, tamOff = cab >> 4;
            if (i + tamLen + tamOff > run.Length)
            {
                break;
            }

            long len = 0;
            for (var k = 0; k < tamLen; k++)
            {
                len |= (long)run[i + k] << (8 * k);
            }

            i += tamLen;
            if (tamLen > 8 || tamOff > 8)
            {
                break;
            }

            if (tamOff == 0)
            {
                continue; // trecho esparso
            }

            long delta = 0;
            for (var k = 0; k < tamOff; k++)
            {
                delta |= (long)run[i + k] << (8 * k);
            }

            if (tamOff < 8 && (run[i + tamOff - 1] & 0x80) != 0)
            {
                delta |= -1L << (8 * tamOff); // negativo
            }

            i += tamOff;
            lcn += delta;
            saida.Add((lcn, len));
        }

        return saida;
    }

    /// <summary>Arquivos (não pastas) em uso, cada um com o caminho da pasta montado a partir da raiz.</summary>
    public static List<ArquivoLido> Arquivos(RegistroMft?[] registros, string letra)
    {
        var caminhos = new Dictionary<uint, string?> { [RegistroRaiz] = letra };
        string? Caminho(uint rec, int profundidade)
        {
            if (caminhos.TryGetValue(rec, out var c))
            {
                return c;
            }

            if (profundidade > 512 || rec >= registros.Length || registros[rec] is not { EmUso: true, Nome: not null } r || r.Pai == rec)
            {
                return null;
            }

            var pai = Caminho(r.Pai, profundidade + 1);
            c = pai is null ? null : pai + "\\" + r.Nome;
            caminhos[rec] = c;
            return c;
        }

        var saida = new List<ArquivoLido>(registros.Length / 2);
        for (uint i = 0; i < registros.Length; i++)
        {
            if (registros[i] is not { EmUso: true, Pasta: false, Nome: not null } r)
            {
                continue;
            }

            var pasta = Caminho(r.Pai, 0);
            if (pasta is null)
            {
                continue;
            }

            saida.Add(new ArquivoLido(pasta, r.Nome, r.Tamanho, Tempo(r.Escrita), Tempo(r.Acesso), i));
        }

        return saida;
    }

    private static DateTime Tempo(long ft) => ft is > 0 and < 2650467743999999999 ? DateTime.FromFileTimeUtc(ft) : DateTime.MinValue;
}
