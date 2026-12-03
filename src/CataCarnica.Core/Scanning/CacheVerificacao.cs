using System.Buffers.Binary;
using System.Text;
using CataCarnica.Core.Scanning.Proprio;

namespace CataCarnica.Core.Scanning;

/// <summary>
/// Lembra os arquivos que já deram "nada encontrado" (tamanho, data e SHA-256). Na próxima verificação, o que não mudou
/// não é lido de novo: só o SHA-256 guardado é comparado com a lista de vírus do dia. Guarda só um número do caminho,
/// não o caminho em si. Se as regras do motor mudarem, o cache é descartado.
/// </summary>
public sealed class CacheVerificacao
{
    private static ReadOnlySpan<byte> Magia => "CCV1"u8;

    private readonly Dictionary<ulong, (long Tamanho, long Data, Hash256 Sha)> _itens = [];
    private readonly Lock _trava = new();

    public CacheVerificacao(string versaoRegras)
    {
        VersaoRegras = versaoRegras ?? string.Empty;
    }

    public string VersaoRegras { get; }

    public int Quantidade
    {
        get
        {
            lock (_trava)
            {
                return _itens.Count;
            }
        }
    }

    /// <summary>FNV-1a de 64 bits do caminho em maiúsculas (o Windows não diferencia maiúsculas).</summary>
    public static ulong Chave(string caminho)
    {
        var h = 14695981039346656037UL;
        foreach (var ch in caminho.ToUpperInvariant())
        {
            h ^= ch;
            h *= 1099511628211UL;
        }

        return h;
    }

    public bool Inalterado(string caminho, long tamanho, long data, out Hash256 sha)
    {
        lock (_trava)
        {
            if (_itens.TryGetValue(Chave(caminho), out var e) && e.Tamanho == tamanho && e.Data == data)
            {
                sha = e.Sha;
                return true;
            }
        }

        sha = default;
        return false;
    }

    public void Guardar(string caminho, long tamanho, long data, Hash256 sha)
    {
        lock (_trava)
        {
            _itens[Chave(caminho)] = (tamanho, data, sha);
        }
    }

    public void Remover(string caminho)
    {
        lock (_trava)
        {
            _itens.Remove(Chave(caminho));
        }
    }

    public void Salvar(string arquivo)
    {
        var regras = Encoding.UTF8.GetBytes(VersaoRegras);
        var tmp = arquivo + ".tmp";
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(arquivo))!);
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
        {
            Span<byte> cab = stackalloc byte[12];
            Magia.CopyTo(cab);
            List<KeyValuePair<ulong, (long Tamanho, long Data, Hash256 Sha)>> copia;
            lock (_trava)
            {
                copia = [.. _itens];
            }

            BinaryPrimitives.WriteInt32LittleEndian(cab[4..], regras.Length);
            BinaryPrimitives.WriteInt32LittleEndian(cab[8..], copia.Count);
            fs.Write(cab);
            fs.Write(regras);
            Span<byte> e = stackalloc byte[56];
            foreach (var (k, v) in copia)
            {
                BinaryPrimitives.WriteUInt64LittleEndian(e, k);
                BinaryPrimitives.WriteInt64LittleEndian(e[8..], v.Tamanho);
                BinaryPrimitives.WriteInt64LittleEndian(e[16..], v.Data);
                v.Sha.Escrever(e[24..]);
                fs.Write(e);
            }
        }

        File.Move(tmp, arquivo, overwrite: true);
    }

    /// <summary>Lê o cache; arquivo ausente, corrompido ou de outra versão das regras = cache vazio.</summary>
    public static CacheVerificacao Carregar(string arquivo, string versaoRegras)
    {
        var c = new CacheVerificacao(versaoRegras);
        try
        {
            if (!File.Exists(arquivo))
            {
                return c;
            }

            using var fs = new FileStream(arquivo, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.SequentialScan);
            Span<byte> cab = stackalloc byte[12];
            fs.ReadExactly(cab);
            if (!cab[..4].SequenceEqual(Magia))
            {
                return c;
            }

            var tamRegras = BinaryPrimitives.ReadInt32LittleEndian(cab[4..]);
            var n = BinaryPrimitives.ReadInt32LittleEndian(cab[8..]);
            if (tamRegras is < 0 or > 256 || n < 0 || fs.Length != 12 + tamRegras + (56L * n))
            {
                return c;
            }

            var regras = new byte[tamRegras];
            fs.ReadExactly(regras);
            if (Encoding.UTF8.GetString(regras) != versaoRegras)
            {
                return c;
            }

            Span<byte> e = stackalloc byte[56];
            for (var i = 0; i < n; i++)
            {
                fs.ReadExactly(e);
                c._itens[BinaryPrimitives.ReadUInt64LittleEndian(e)] = (BinaryPrimitives.ReadInt64LittleEndian(e[8..]), BinaryPrimitives.ReadInt64LittleEndian(e[16..]), Hash256.De(e[24..]));
            }
        }
        catch (IOException)
        {
            return new CacheVerificacao(versaoRegras);
        }

        return c;
    }
}

/// <summary>Tipos de arquivo que podem rodar ou carregar código (a verificação do PC inteiro olha só estes).</summary>
public static class TiposQueRodam
{
    private static readonly HashSet<string> Extensoes = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".dll", ".scr", ".sys", ".com", ".pif", ".cpl", ".ocx", ".drv", ".efi", ".msi", ".msp", ".msix", ".appx", ".jar",
        ".ps1", ".psm1", ".psd1", ".bat", ".cmd", ".vbs", ".vbe", ".js", ".jse", ".wsf", ".wsh", ".hta", ".lnk", ".url", ".reg", ".inf", ".scf",
        ".zip", ".rar", ".7z", ".cab", ".iso", ".img", ".vhd", ".vhdx",
        ".docm", ".xlsm", ".pptm", ".dotm", ".xltm", ".xlam", ".ppam", ".doc", ".xls", ".ppt", ".rtf", ".pdf", ".chm", ".one",
    };

    public static bool PodeRodar(string caminho)
    {
        var ext = Path.GetExtension(caminho);
        return ext.Length == 0 || Extensoes.Contains(ext);
    }
}
