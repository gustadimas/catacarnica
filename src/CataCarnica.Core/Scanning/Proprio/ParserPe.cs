using System.Buffers.Binary;
using System.Text;

namespace CataCarnica.Core.Scanning.Proprio;

/// <summary>Acesso aleatório somente leitura a um conteúdo (arquivo aberto ou memória).</summary>
public interface IFonteBytes
{
    long Tamanho { get; }

    /// <summary>Lê até <c>destino.Length</c> bytes em <paramref name="offset"/>; devolve quantos leu.</summary>
    int Ler(long offset, Span<byte> destino);
}

public sealed class FonteMemoria(ReadOnlyMemory<byte> dados) : IFonteBytes
{
    public long Tamanho => dados.Length;

    public int Ler(long offset, Span<byte> destino)
    {
        if (offset < 0 || offset >= dados.Length)
        {
            return 0;
        }

        var n = (int)Math.Min(destino.Length, dados.Length - offset);
        dados.Span.Slice((int)offset, n).CopyTo(destino);
        return n;
    }
}

public sealed class FonteArquivo(Microsoft.Win32.SafeHandles.SafeFileHandle handle, long tamanho) : IFonteBytes
{
    public long Tamanho => tamanho;

    public int Ler(long offset, Span<byte> destino)
    {
        if (offset < 0 || offset >= tamanho)
        {
            return 0;
        }

        var total = 0;
        while (total < destino.Length)
        {
            var n = RandomAccess.Read(handle, destino[total..], offset + total);
            if (n <= 0)
            {
                break;
            }

            total += n;
        }

        return total;
    }
}

public sealed record SecaoPe(string Nome, uint EnderecoVirtual, uint TamanhoVirtual, uint PonteiroBruto, uint TamanhoBruto, uint Caracteristicas)
{
    public bool Executavel => (Caracteristicas & 0x2000_0000) != 0 || (Caracteristicas & 0x20) != 0;

    public bool Gravavel => (Caracteristicas & 0x8000_0000) != 0;

    public bool ContemRva(uint rva) => rva >= EnderecoVirtual && rva < EnderecoVirtual + Math.Max(TamanhoVirtual, TamanhoBruto);
}

public sealed record RecursoPe(long Offset, uint Tamanho);

public sealed record InfoPe(
    ushort Maquina,
    bool Pe32Mais,
    bool Dll,
    uint PontoEntrada,
    IReadOnlyList<SecaoPe> Secoes,
    IReadOnlyList<string> Importacoes,
    int Dlls,
    bool TlsComCallbacks,
    long OffsetAssinatura,
    uint TamanhoAssinatura,
    long FimDados,
    IReadOnlyList<RecursoPe> Rcdata,
    IReadOnlyList<string> Problemas)
{
    public long Overlay(long tamanhoArquivo) => Math.Max(0, tamanhoArquivo - FimDados);

    public SecaoPe? SecaoDoPontoEntrada => Secoes.FirstOrDefault(s => s.ContemRva(PontoEntrada));

    public bool Importa(string funcao) => Importacoes.Contains(funcao, StringComparer.OrdinalIgnoreCase);

    public bool ImportaPrefixo(string prefixo) => Importacoes.Any(f => f.StartsWith(prefixo, StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// Parser PE próprio, somente leitura e com limites em tudo (docs/research/v2/V §6).
/// Arquivo malformado nunca lança exceção: devolve nulo (não é PE) ou registra o problema.
/// </summary>
public static class ParserPe
{
    public const int MaximoSecoes = 96;
    public const int MaximoDlls = 256;
    public const int MaximoFuncoes = 2000;
    private const int MaximoRecursos = 256;

    public static bool PareceMz(ReadOnlySpan<byte> inicio) => inicio.Length >= 2 && inicio[0] == (byte)'M' && inicio[1] == (byte)'Z';

    public static InfoPe? Ler(IFonteBytes fonte)
    {
        ArgumentNullException.ThrowIfNull(fonte);
        var problemas = new List<string>();
        var cab = new byte[(int)Math.Min(fonte.Tamanho, 4096)];
        var lidos = fonte.Ler(0, cab);
        var d = cab.AsSpan(0, lidos);
        if (d.Length < 64 || !PareceMz(d))
        {
            return null;
        }

        var e = BinaryPrimitives.ReadInt32LittleEndian(d[0x3C..]);
        if (e < 0 || e > fonte.Tamanho - 24)
        {
            return Malformado("e_lfanew aponta para fora do arquivo");
        }

        Span<byte> fh = stackalloc byte[24];
        if (fonte.Ler(e, fh) != 24 || !fh[..4].SequenceEqual("PE\0\0"u8))
        {
            return Malformado("assinatura PE ausente");
        }

        var maquina = BinaryPrimitives.ReadUInt16LittleEndian(fh[4..]);
        var nSecoes = BinaryPrimitives.ReadUInt16LittleEndian(fh[6..]);
        var tamOpt = BinaryPrimitives.ReadUInt16LittleEndian(fh[20..]);
        var caracteristicas = BinaryPrimitives.ReadUInt16LittleEndian(fh[22..]);
        if (nSecoes > MaximoSecoes)
        {
            return Malformado($"{nSecoes} seções (limite {MaximoSecoes})");
        }

        var opt = new byte[Math.Min((int)tamOpt, 1024)];
        if (fonte.Ler(e + 24, opt) != opt.Length || opt.Length < 2)
        {
            return Malformado("cabeçalho opcional truncado");
        }

        var magia = BinaryPrimitives.ReadUInt16LittleEndian(opt);
        var pe32Mais = magia == 0x20B;
        if (magia is not (0x10B or 0x20B))
        {
            problemas.Add("magia do cabeçalho opcional desconhecida");
        }

        var ep = opt.Length >= 20 ? BinaryPrimitives.ReadUInt32LittleEndian(opt.AsSpan(16)) : 0;
        var baseDirs = pe32Mais ? 112 : 96;
        var nDirs = opt.Length >= baseDirs ? BinaryPrimitives.ReadUInt32LittleEndian(opt.AsSpan(baseDirs - 4)) : 0;
        (uint Rva, uint Tamanho) Dir(int i) =>
            i < nDirs && baseDirs + (i * 8) + 8 <= opt.Length
                ? (BinaryPrimitives.ReadUInt32LittleEndian(opt.AsSpan(baseDirs + (i * 8))), BinaryPrimitives.ReadUInt32LittleEndian(opt.AsSpan(baseDirs + (i * 8) + 4)))
                : (0u, 0u);

        var secoes = new List<SecaoPe>(nSecoes);
        var tabela = new byte[nSecoes * 40];
        if (fonte.Ler(e + 24 + tamOpt, tabela) != tabela.Length)
        {
            return Malformado("tabela de seções truncada");
        }

        long fim = e + 24 + tamOpt + tabela.Length;
        for (var i = 0; i < nSecoes; i++)
        {
            var s = tabela.AsSpan(i * 40, 40);
            var nome = Encoding.ASCII.GetString(s[..8]).TrimEnd('\0');
            var sec = new SecaoPe(nome,
                BinaryPrimitives.ReadUInt32LittleEndian(s[12..]),
                BinaryPrimitives.ReadUInt32LittleEndian(s[8..]),
                BinaryPrimitives.ReadUInt32LittleEndian(s[20..]),
                BinaryPrimitives.ReadUInt32LittleEndian(s[16..]),
                BinaryPrimitives.ReadUInt32LittleEndian(s[36..]));
            secoes.Add(sec);
            if (sec.TamanhoBruto > 0)
            {
                if ((long)sec.PonteiroBruto + sec.TamanhoBruto > fonte.Tamanho)
                {
                    problemas.Add($"seção {nome} passa do fim do arquivo");
                }

                fim = Math.Max(fim, (long)sec.PonteiroBruto + sec.TamanhoBruto);
            }
        }

        long OffsetDe(uint rva)
        {
            foreach (var s in secoes)
            {
                if (rva >= s.EnderecoVirtual && rva < s.EnderecoVirtual + Math.Max(s.TamanhoVirtual, s.TamanhoBruto))
                {
                    var off = (long)s.PonteiroBruto + (rva - s.EnderecoVirtual);
                    return off < (long)s.PonteiroBruto + s.TamanhoBruto ? off : -1;
                }
            }

            return rva < fonte.Tamanho && rva < 4096 ? rva : -1; // cabeçalhos mapeados 1:1
        }

        var (impRva, _) = Dir(1);
        var (importacoes, dlls) = impRva != 0 ? LerImportacoes(fonte, OffsetDe, impRva, pe32Mais, problemas) : ([], 0);

        var tls = false;
        var (tlsRva, _) = Dir(9);
        if (tlsRva != 0 && OffsetDe(tlsRva) is var tlsOff and >= 0)
        {
            Span<byte> t = stackalloc byte[32];
            if (fonte.Ler(tlsOff, t) == 32)
            {
                tls = pe32Mais ? BinaryPrimitives.ReadUInt64LittleEndian(t[24..]) != 0 : BinaryPrimitives.ReadUInt32LittleEndian(t[12..]) != 0;
            }
        }

        // Diretório de segurança: offset de ARQUIVO (não RVA).
        var (segOff, segTam) = Dir(4);
        if (segOff != 0 && segTam != 0)
        {
            if ((long)segOff + segTam <= fonte.Tamanho)
            {
                fim = Math.Max(fim, (long)segOff + segTam);
            }
            else
            {
                problemas.Add("diretório de assinatura passa do fim do arquivo");
            }
        }

        var (resRva, _) = Dir(2);
        var rcdata = resRva != 0 ? LerRcdata(fonte, OffsetDe, resRva) : [];
        return new InfoPe(maquina, pe32Mais, (caracteristicas & 0x2000) != 0, ep, secoes, importacoes, dlls, tls,
            segOff, segTam, fim, rcdata, problemas);

        static InfoPe Malformado(string motivo) =>
            new(0, false, false, 0, [], [], 0, false, 0, 0, 0, [], [motivo]);
    }

    private static (IReadOnlyList<string>, int) LerImportacoes(IFonteBytes f, Func<uint, long> offsetDe, uint rva, bool pe32Mais, List<string> problemas)
    {
        var funcoes = new List<string>();
        var dlls = 0;
        var descOff = offsetDe(rva);
        if (descOff < 0)
        {
            problemas.Add("tabela de importação fora das seções");
            return (funcoes, 0);
        }

        Span<byte> desc = stackalloc byte[20];
        Span<byte> thunk = stackalloc byte[8];
        var tamThunk = pe32Mais ? 8 : 4;
        for (var i = 0; i < MaximoDlls; i++)
        {
            if (f.Ler(descOff + (i * 20), desc) != 20)
            {
                problemas.Add("tabela de importação truncada");
                break;
            }

            var oft = BinaryPrimitives.ReadUInt32LittleEndian(desc);
            var nome = BinaryPrimitives.ReadUInt32LittleEndian(desc[12..]);
            var ft = BinaryPrimitives.ReadUInt32LittleEndian(desc[16..]);
            if (oft == 0 && nome == 0 && ft == 0)
            {
                break;
            }

            dlls++;
            var lista = offsetDe(oft != 0 ? oft : ft);
            if (lista < 0)
            {
                continue;
            }

            for (var j = 0; j < MaximoFuncoes && funcoes.Count < MaximoFuncoes; j++)
            {
                if (f.Ler(lista + (j * tamThunk), thunk[..tamThunk]) != tamThunk)
                {
                    break;
                }

                var v = pe32Mais ? BinaryPrimitives.ReadUInt64LittleEndian(thunk) : BinaryPrimitives.ReadUInt32LittleEndian(thunk);
                if (v == 0)
                {
                    break;
                }

                var ordinal = pe32Mais ? (v & 0x8000_0000_0000_0000) != 0 : (v & 0x8000_0000) != 0;
                if (ordinal)
                {
                    continue;
                }

                var nomeOff = offsetDe((uint)(v & 0x7FFF_FFFF));
                if (nomeOff >= 0 && LerAscii(f, nomeOff + 2, 128) is { Length: > 0 } fn)
                {
                    funcoes.Add(fn);
                }
            }
        }

        return (funcoes, dlls);
    }

    private static List<RecursoPe> LerRcdata(IFonteBytes f, Func<uint, long> offsetDe, uint resRva)
    {
        var r = new List<RecursoPe>();
        var baseOff = offsetDe(resRva);
        if (baseOff < 0)
        {
            return r;
        }

        Span<byte> dir = stackalloc byte[16];
        Span<byte> ent = stackalloc byte[8];
        Span<byte> dado = stackalloc byte[8];

        // raiz → tipo 10 (RCDATA) → nomes → idiomas → IMAGE_RESOURCE_DATA_ENTRY
        var tipo = Entradas(f, baseOff, 0, dir, ent).FirstOrDefault(x => x.Id == 10 && x.Subdir);
        if (tipo.Offset == 0)
        {
            return r;
        }

        foreach (var nome in Entradas(f, baseOff, tipo.Offset, dir, ent).Where(x => x.Subdir).Take(MaximoRecursos))
        {
            foreach (var idioma in Entradas(f, baseOff, nome.Offset, dir, ent).Where(x => !x.Subdir).Take(8))
            {
                if (f.Ler(baseOff + idioma.Offset, dado) != 8)
                {
                    continue;
                }

                var off = offsetDe(BinaryPrimitives.ReadUInt32LittleEndian(dado));
                var tam = BinaryPrimitives.ReadUInt32LittleEndian(dado[4..]);
                if (off >= 0 && off + tam <= f.Tamanho)
                {
                    r.Add(new RecursoPe(off, tam));
                }

                if (r.Count >= MaximoRecursos)
                {
                    return r;
                }
            }
        }

        return r;

        static List<(uint Id, uint Offset, bool Subdir)> Entradas(IFonteBytes f, long baseOff, uint rel, Span<byte> dir, Span<byte> ent)
        {
            var l = new List<(uint, uint, bool)>();
            if (f.Ler(baseOff + rel, dir) != 16)
            {
                return l;
            }

            var n = Math.Min(BinaryPrimitives.ReadUInt16LittleEndian(dir[12..]) + BinaryPrimitives.ReadUInt16LittleEndian(dir[14..]), MaximoRecursos);
            for (var i = 0; i < n; i++)
            {
                if (f.Ler(baseOff + rel + 16 + (i * 8), ent) != 8)
                {
                    break;
                }

                var id = BinaryPrimitives.ReadUInt32LittleEndian(ent);
                var o = BinaryPrimitives.ReadUInt32LittleEndian(ent[4..]);
                l.Add((id, o & 0x7FFF_FFFF, (o & 0x8000_0000) != 0));
            }

            return l;
        }
    }

    private static string LerAscii(IFonteBytes f, long off, int max)
    {
        Span<byte> b = stackalloc byte[max];
        var n = f.Ler(off, b);
        var fim = b[..n].IndexOf((byte)0);
        if (fim < 0)
        {
            return string.Empty;
        }

        foreach (var c in b[..fim])
        {
            if (c is < 0x20 or > 0x7E)
            {
                return string.Empty;
            }
        }

        return Encoding.ASCII.GetString(b[..fim]);
    }

    public static double Entropia(ReadOnlySpan<byte> d)
    {
        if (d.IsEmpty)
        {
            return 0;
        }

        Span<int> freq = stackalloc int[256];
        foreach (var b in d)
        {
            freq[b]++;
        }

        double h = 0;
        foreach (var c in freq)
        {
            if (c > 0)
            {
                var p = (double)c / d.Length;
                h -= p * Math.Log2(p);
            }
        }

        return h;
    }

    /// <summary>Entropia de um trecho do arquivo, lendo no máximo <paramref name="maximo"/> bytes.</summary>
    public static double EntropiaTrecho(IFonteBytes f, long offset, long tamanho, int maximo = 8 << 20)
    {
        ArgumentNullException.ThrowIfNull(f);
        var n = (int)Math.Clamp(Math.Min(tamanho, f.Tamanho - offset), 0, maximo);
        if (n <= 0)
        {
            return 0;
        }

        var buf = new byte[n];
        var lidos = f.Ler(offset, buf);
        return Entropia(buf.AsSpan(0, lidos));
    }
}
