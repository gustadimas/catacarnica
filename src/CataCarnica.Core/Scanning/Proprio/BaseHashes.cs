using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.IO.MemoryMappedFiles;
using System.Security.Cryptography;

namespace CataCarnica.Core.Scanning.Proprio;

/// <summary>SHA-256 como 4 inteiros big-endian: a ordem natural coincide com a ordem dos bytes.</summary>
public readonly record struct Hash256(ulong A, ulong B, ulong C, ulong D) : IComparable<Hash256>
{
    public static Hash256 De(ReadOnlySpan<byte> b)
    {
        if (b.Length < 32)
        {
            throw new ArgumentException("Hash precisa de 32 bytes.", nameof(b));
        }

        return new(
            BinaryPrimitives.ReadUInt64BigEndian(b),
            BinaryPrimitives.ReadUInt64BigEndian(b[8..]),
            BinaryPrimitives.ReadUInt64BigEndian(b[16..]),
            BinaryPrimitives.ReadUInt64BigEndian(b[24..]));
    }

    public static bool TentarHex(ReadOnlySpan<char> s, out Hash256 h)
    {
        h = default;
        if (s.Length != 64)
        {
            return false;
        }

        Span<byte> b = stackalloc byte[32];
        foreach (var ch in s)
        {
            if (!char.IsAsciiHexDigit(ch))
            {
                return false;
            }
        }

        if (Convert.FromHexString(s, b, out _, out _) != System.Buffers.OperationStatus.Done)
        {
            return false;
        }

        h = De(b);
        return true;
    }

    public void Escrever(Span<byte> destino)
    {
        BinaryPrimitives.WriteUInt64BigEndian(destino, A);
        BinaryPrimitives.WriteUInt64BigEndian(destino[8..], B);
        BinaryPrimitives.WriteUInt64BigEndian(destino[16..], C);
        BinaryPrimitives.WriteUInt64BigEndian(destino[24..], D);
    }

    public string Hex
    {
        get
        {
            Span<byte> b = stackalloc byte[32];
            Escrever(b);
            return Convert.ToHexStringLower(b);
        }
    }

    public int CompareTo(Hash256 other)
    {
        var c = A.CompareTo(other.A);
        if (c != 0)
        {
            return c;
        }

        c = B.CompareTo(other.B);
        if (c != 0)
        {
            return c;
        }

        c = C.CompareTo(other.C);
        return c != 0 ? c : D.CompareTo(other.D);
    }

    public static bool operator <(Hash256 l, Hash256 r) => l.CompareTo(r) < 0;

    public static bool operator >(Hash256 l, Hash256 r) => l.CompareTo(r) > 0;

    public static bool operator <=(Hash256 l, Hash256 r) => l.CompareTo(r) <= 0;

    public static bool operator >=(Hash256 l, Hash256 r) => l.CompareTo(r) >= 0;

    public override string ToString() => Hex;
}

public sealed class FormatoBaseException(string mensagem) : Exception(mensagem)
{
    public FormatoBaseException()
        : this("Base de hashes inválida.")
    {
    }

    public FormatoBaseException(string mensagem, Exception interna)
        : this(mensagem + " " + interna?.Message)
    {
    }
}

/// <summary>
/// Formato local <c>.ccb</c> (nosso): cabeçalho de 64 bytes + hashes SHA-256 ordenados e sem repetição.
/// magia "CCH1" | versão u16 | algoritmo u8 (1 = SHA-256) | bytes por hash u8 | n i64 | data da fonte i64 | importação i64 | SHA-256 do corpo.
/// </summary>
public static class FormatoCcb
{
    public const int TamanhoCabecalho = 64;
    public const ushort Versao = 1;

    public static ReadOnlySpan<byte> Magia => "CCH1"u8;

    /// <summary>Grava de forma atômica (arquivo .new + troca). <paramref name="ordenados"/> precisa estar ordenado e sem repetição.</summary>
    public static void Gravar(string caminho, ReadOnlySpan<Hash256> ordenados, DateTimeOffset dataFonte, DateTimeOffset importacao)
    {
        for (var i = 1; i < ordenados.Length; i++)
        {
            if (ordenados[i - 1] >= ordenados[i])
            {
                throw new ArgumentException("Hashes fora de ordem ou repetidos.", nameof(ordenados));
            }
        }

        var temp = caminho + ".new";
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(caminho))!);
        using (var fs = new FileStream(temp, FileMode.Create, FileAccess.ReadWrite, FileShare.None, 1 << 16))
        {
            Span<byte> cab = stackalloc byte[TamanhoCabecalho];
            cab.Clear();
            fs.Write(cab);
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buf = new byte[32 * 4096];
            var n = 0;
            foreach (var h in ordenados)
            {
                h.Escrever(buf.AsSpan(n * 32, 32));
                if (++n == 4096)
                {
                    fs.Write(buf);
                    sha.AppendData(buf);
                    n = 0;
                }
            }

            fs.Write(buf, 0, n * 32);
            sha.AppendData(buf, 0, n * 32);
            Magia.CopyTo(cab);
            BinaryPrimitives.WriteUInt16LittleEndian(cab[4..], Versao);
            cab[6] = 1;
            cab[7] = 32;
            BinaryPrimitives.WriteInt64LittleEndian(cab[8..], ordenados.Length);
            BinaryPrimitives.WriteInt64LittleEndian(cab[16..], dataFonte.ToUnixTimeSeconds());
            BinaryPrimitives.WriteInt64LittleEndian(cab[24..], importacao.ToUnixTimeSeconds());
            sha.GetHashAndReset(cab[32..]);
            fs.Position = 0;
            fs.Write(cab);
            fs.Flush(flushToDisk: true);
        }

        File.Move(temp, caminho, overwrite: true);
    }

    /// <summary>Lê todos os hashes (para mesclar). Confere o SHA-256 do corpo.</summary>
    public static Hash256[] LerTudo(string caminho, out DateTimeOffset dataFonte)
    {
        using var fs = new FileStream(caminho, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.SequentialScan);
        Span<byte> cab = stackalloc byte[TamanhoCabecalho];
        fs.ReadExactly(cab);
        var n = ValidarCabecalho(cab, fs.Length);
        dataFonte = DateTimeOffset.FromUnixTimeSeconds(BinaryPrimitives.ReadInt64LittleEndian(cab[16..]));
        var r = new Hash256[n];
        var buf = new byte[32 * 4096];
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        long i = 0;
        while (i < n)
        {
            var lote = (int)Math.Min(4096, n - i);
            fs.ReadExactly(buf, 0, lote * 32);
            sha.AppendData(buf, 0, lote * 32);
            for (var j = 0; j < lote; j++)
            {
                r[i + j] = Hash256.De(buf.AsSpan(j * 32, 32));
            }

            i += lote;
        }

        Span<byte> calc = stackalloc byte[32];
        sha.GetHashAndReset(calc);
        if (!calc.SequenceEqual(cab.Slice(32, 32)))
        {
            throw new FormatoBaseException("Base de hashes corrompida (soma de verificação não confere).");
        }

        return r;
    }

    internal static long ValidarCabecalho(ReadOnlySpan<byte> cab, long tamanhoArquivo)
    {
        if (!cab[..4].SequenceEqual(Magia) || BinaryPrimitives.ReadUInt16LittleEndian(cab[4..]) != Versao || cab[6] != 1 || cab[7] != 32)
        {
            throw new FormatoBaseException("Arquivo não é uma base de hashes do CataCarniça (versão 1, SHA-256).");
        }

        var n = BinaryPrimitives.ReadInt64LittleEndian(cab[8..]);
        if (n < 0 || TamanhoCabecalho + (n * 32) != tamanhoArquivo)
        {
            throw new FormatoBaseException("Tamanho da base de hashes não confere com o cabeçalho (arquivo truncado?).");
        }

        return n;
    }
}

/// <summary>Base aberta por mapeamento de memória; busca binária O(log n). Thread-safe para leitura.</summary>
public sealed unsafe class LeitorBaseHashes : IDisposable
{
    private readonly MemoryMappedFile? _mmf;
    private readonly MemoryMappedViewAccessor? _vista;
    private readonly byte* _dados;

    private LeitorBaseHashes(string fonte, string caminho)
    {
        Fonte = fonte;
        Caminho = caminho;
        var tamanho = new FileInfo(caminho).Length;
        if (tamanho < FormatoCcb.TamanhoCabecalho)
        {
            throw new FormatoBaseException("Base de hashes vazia ou truncada.");
        }

        _mmf = MemoryMappedFile.CreateFromFile(caminho, FileMode.Open, null, 0, MemoryMappedFileAccess.Read);
        _vista = _mmf.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
        byte* p = null;
        _vista.SafeMemoryMappedViewHandle.AcquirePointer(ref p);
        _dados = p + _vista.PointerOffset;
        var cab = new ReadOnlySpan<byte>(_dados, FormatoCcb.TamanhoCabecalho);
        Quantidade = FormatoCcb.ValidarCabecalho(cab, tamanho);
        DataFonte = DateTimeOffset.FromUnixTimeSeconds(BinaryPrimitives.ReadInt64LittleEndian(cab[16..]));
        DataImportacao = DateTimeOffset.FromUnixTimeSeconds(BinaryPrimitives.ReadInt64LittleEndian(cab[24..]));
    }

    public string Fonte { get; }

    public string Caminho { get; }

    public long Quantidade { get; }

    public DateTimeOffset DataFonte { get; }

    public DateTimeOffset DataImportacao { get; }

    public static LeitorBaseHashes Abrir(string fonte, string caminho)
    {
        try
        {
            return new LeitorBaseHashes(fonte, caminho);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            throw new FormatoBaseException("Não foi possível abrir a base de hashes.", ex);
        }
    }

    public bool Contem(Hash256 alvo)
    {
        Span<byte> a = stackalloc byte[32];
        alvo.Escrever(a);
        var corpo = _dados + FormatoCcb.TamanhoCabecalho;
        long lo = 0, hi = Quantidade - 1;
        while (lo <= hi)
        {
            var meio = (lo + hi) >>> 1;
            var c = new ReadOnlySpan<byte>(corpo + (meio * 32), 32).SequenceCompareTo(a);
            if (c == 0)
            {
                return true;
            }

            if (c < 0)
            {
                lo = meio + 1;
            }
            else
            {
                hi = meio - 1;
            }
        }

        return false;
    }

    public void Dispose()
    {
        if (_vista is not null)
        {
            _vista.SafeMemoryMappedViewHandle.ReleasePointer();
            _vista.Dispose();
        }

        _mmf?.Dispose();
    }
}

public sealed record ListaHashesLida(IReadOnlyList<Hash256> Hashes, int LinhasValidas, int LinhasInvalidas, int Comentarios)
{
    /// <summary>Rejeita página de erro, arquivo truncado ou formato errado: mais de 1% de linhas inválidas ou nenhuma válida.</summary>
    public string? Problema => LinhasValidas == 0
        ? "Nenhum SHA-256 válido no arquivo (página de erro, chave inválida ou formato inesperado)."
        : LinhasInvalidas * 100L > LinhasValidas + LinhasInvalidas
            ? $"{LinhasInvalidas} de {LinhasValidas + LinhasInvalidas} linhas não são SHA-256 válidos (mais de 1%): arquivo recusado."
            : null;
}

/// <summary>Lê listas de SHA-256 em texto (uma por linha), CSV do MalwareBazaar/ThreatFox ou ZIP com um desses dentro.</summary>
public static class LeitorListaHashes
{
    public const long TamanhoMaximoTexto = 2L * 1024 * 1024 * 1024;

    public static ListaHashesLida Ler(TextReader leitor)
    {
        ArgumentNullException.ThrowIfNull(leitor);
        var lista = new List<Hash256>();
        int validas = 0, invalidas = 0, comentarios = 0;
        string? linha;
        var primeira = true;
        while ((linha = leitor.ReadLine()) is not null)
        {
            var t = linha.AsSpan().Trim();
            if (t.IsEmpty)
            {
                continue;
            }

            if (t[0] == '#')
            {
                comentarios++;
                continue;
            }

            if (Extrair(t, out var h))
            {
                lista.Add(h);
                validas++;
            }
            else if (primeira && t.Contains("sha256", StringComparison.OrdinalIgnoreCase))
            {
                comentarios++; // linha de cabeçalho de CSV
            }
            else
            {
                invalidas++;
            }

            primeira = false;
        }

        return new ListaHashesLida(lista, validas, invalidas, comentarios);
    }

    public static ListaHashesLida LerArquivo(string caminho)
    {
        using var fs = new FileStream(caminho, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.SequentialScan);
        Span<byte> magia = stackalloc byte[4];
        var lidos = fs.ReadAtLeast(magia, 4, throwOnEndOfStream: false);
        fs.Position = 0;
        if (lidos == 4 && magia.SequenceEqual("PK\x03\x04"u8))
        {
            using var zip = new ZipArchive(fs, ZipArchiveMode.Read);
            var entrada = zip.Entries
                .Where(e => e.Name.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) || e.Name.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
                .MaxBy(e => e.Length) ?? throw new FormatoBaseException("O ZIP não tem arquivo .txt ou .csv.");
            if (entrada.Length > TamanhoMaximoTexto)
            {
                throw new FormatoBaseException("Lista grande demais.");
            }

            using var r = new StreamReader(entrada.Open());
            return Ler(r);
        }

        using var sr = new StreamReader(fs);
        return Ler(sr);
    }

    /// <summary>Primeiro campo (separado por vírgula, aspas removidas) que seja um SHA-256 em hexadecimal.</summary>
    private static bool Extrair(ReadOnlySpan<char> linha, out Hash256 h)
    {
        foreach (var r in linha.Split(','))
        {
            var campo = linha[r].Trim().Trim('"').Trim();
            if (Hash256.TentarHex(campo, out h))
            {
                return true;
            }
        }

        h = default;
        return false;
    }
}

public static class MesclaHashes
{
    /// <summary>Ordena e remove repetidos no lugar; devolve o tamanho útil.</summary>
    public static Hash256[] OrdenarUnicos(IEnumerable<Hash256> hashes)
    {
        var a = hashes.ToArray();
        Array.Sort(a);
        var n = 0;
        for (var i = 0; i < a.Length; i++)
        {
            if (n == 0 || a[n - 1] != a[i])
            {
                a[n++] = a[i];
            }
        }

        Array.Resize(ref a, n);
        return a;
    }

    /// <summary>Une duas listas ordenadas e sem repetição, retirando as revogadas.</summary>
    public static Hash256[] Unir(ReadOnlySpan<Hash256> atual, ReadOnlySpan<Hash256> novos, IReadOnlySet<Hash256>? revogados = null)
    {
        var r = new List<Hash256>(atual.Length + novos.Length);
        int i = 0, j = 0;
        while (i < atual.Length || j < novos.Length)
        {
            Hash256 h;
            if (j >= novos.Length || (i < atual.Length && atual[i] < novos[j]))
            {
                h = atual[i++];
            }
            else if (i >= atual.Length || novos[j] < atual[i])
            {
                h = novos[j++];
            }
            else
            {
                h = atual[i++];
                j++;
            }

            if (revogados is null || !revogados.Contains(h))
            {
                r.Add(h);
            }
        }

        return [.. r];
    }
}

public sealed record EstadoBaseHashes(string Fonte, bool Existe, long Quantidade, DateTimeOffset? DataFonte, DateTimeOffset? DataImportacao, EstadoBase Estado, string Mensagem);

/// <summary>Bases locais de hashes por fonte (arquivos .ccb na pasta do app). Nada é baixado sem ação do usuário.</summary>
public sealed class ColecaoBasesHashes : IDisposable
{
    public const string FonteMalwareBazaar = "MalwareBazaar";
    public const string FonteUsuario = "Lista pessoal";
    public const string FonteThreatFox = "ThreatFox";
    public static readonly TimeSpan IdadeDesatualizada = TimeSpan.FromDays(7);

    private readonly string _pasta;
    private readonly Lock _trava = new();
    private List<LeitorBaseHashes> _abertas = [];

    public ColecaoBasesHashes(string pasta)
    {
        _pasta = pasta;
    }

    public static string Arquivo(string fonte) => fonte switch
    {
        FonteMalwareBazaar => "mb-sha256.ccb",
        FonteUsuario => "usuario-sha256.ccb",
        FonteThreatFox => "tf-sha256.ccb",
        _ => throw new ArgumentOutOfRangeException(nameof(fonte)),
    };

    public string Caminho(string fonte) => Path.Combine(_pasta, Arquivo(fonte));

    /// <summary>Reabre as bases do disco. Devolve problemas encontrados (base corrompida é ignorada, nunca usada pela metade).</summary>
    public IReadOnlyList<string> Recarregar()
    {
        var problemas = new List<string>();
        var novas = new List<LeitorBaseHashes>();
        foreach (var f in new[] { FonteMalwareBazaar, FonteThreatFox, FonteUsuario })
        {
            var c = Caminho(f);
            if (!File.Exists(c))
            {
                continue;
            }

            try
            {
                novas.Add(LeitorBaseHashes.Abrir(f, c));
            }
            catch (FormatoBaseException ex)
            {
                problemas.Add($"{f}: {ex.Message}");
            }
        }

        List<LeitorBaseHashes> antigas;
        lock (_trava)
        {
            antigas = _abertas;
            _abertas = novas;
        }

        foreach (var a in antigas)
        {
            a.Dispose();
        }

        return problemas;
    }

    /// <summary>Fonte que contém o hash, ou nulo.</summary>
    public (string Fonte, DateTimeOffset Data)? Procurar(Hash256 h)
    {
        lock (_trava)
        {
            foreach (var b in _abertas)
            {
                if (b.Contem(h))
                {
                    return (b.Fonte, b.DataFonte);
                }
            }
        }

        return null;
    }

    public IReadOnlyList<EstadoBaseHashes> Estados(DateTimeOffset agora)
    {
        lock (_trava)
        {
            return new[] { FonteMalwareBazaar, FonteThreatFox, FonteUsuario }.Select(f =>
            {
                var b = _abertas.FirstOrDefault(x => x.Fonte == f);
                if (b is null)
                {
                    return new EstadoBaseHashes(f, false, 0, null, null, EstadoBase.Ausente, "Não baixada/importada.");
                }

                var idade = agora - b.DataFonte;
                var estado = f == FonteUsuario ? EstadoBase.Atualizada : idade > IdadeDesatualizada ? EstadoBase.Desatualizada : idade > TimeSpan.FromDays(2) ? EstadoBase.Aviso : EstadoBase.Atualizada;
                return new EstadoBaseHashes(f, true, b.Quantidade, b.DataFonte, b.DataImportacao, estado,
                    $"{b.Quantidade.ToString("N0", CultureInfo.GetCultureInfo("pt-BR"))} hashes, fonte de {b.DataFonte.ToLocalTime():dd/MM/yyyy HH:mm}");
            }).ToList();
        }
    }

    /// <summary>
    /// Importa uma lista. <paramref name="substituir"/> = lista completa (troca a base, com proteção contra queda &gt; 20%);
    /// senão, mescla com a base existente.
    /// </summary>
    public string Importar(string fonte, ListaHashesLida lista, DateTimeOffset dataFonte, DateTimeOffset agora, bool substituir, IReadOnlySet<Hash256>? revogados = null)
    {
        ArgumentNullException.ThrowIfNull(lista);
        if (lista.Problema is { } p)
        {
            throw new FormatoBaseException(p);
        }

        var caminho = Caminho(fonte);
        Hash256[] atual = [];
        if (File.Exists(caminho))
        {
            try
            {
                atual = FormatoCcb.LerTudo(caminho, out _);
            }
            catch (FormatoBaseException)
            {
                atual = []; // base corrompida: reconstruída com a lista nova
            }
        }

        var novos = MesclaHashes.OrdenarUnicos(lista.Hashes);
        Hash256[] final;
        if (substituir)
        {
            if (atual.Length > 0 && novos.Length < atual.Length * 0.8)
            {
                throw new FormatoBaseException(
                    $"A lista completa tem {novos.Length} hashes, mais de 20% abaixo da base atual ({atual.Length}). Download truncado? Base anterior mantida.");
            }

            final = MesclaHashes.Unir([], novos, revogados);
        }
        else
        {
            final = MesclaHashes.Unir(atual, novos, revogados);
        }

        lock (_trava)
        {
            var aberta = _abertas.FirstOrDefault(b => b.Fonte == fonte);
            if (aberta is not null)
            {
                _abertas.Remove(aberta);
                aberta.Dispose(); // libera o mapeamento antes da troca do arquivo
            }
        }

        FormatoCcb.Gravar(caminho, final, dataFonte, agora);
        Recarregar();
        return $"{fonte}: {final.Length:N0} hashes na base ({novos.Length:N0} lidos, {lista.LinhasInvalidas} linhas inválidas ignoradas).";
    }

    /// <summary>Troca a base de uma fonte por um arquivo .ccb já pronto (confere a soma antes; se falhar, nada muda).</summary>
    public void Substituir(string fonte, string arquivoCcb)
    {
        _ = FormatoCcb.LerTudo(arquivoCcb, out _); // lança se estiver corrompido
        lock (_trava)
        {
            var aberta = _abertas.FirstOrDefault(b => b.Fonte == fonte);
            if (aberta is not null)
            {
                _abertas.Remove(aberta);
                aberta.Dispose();
            }
        }

        File.Move(arquivoCcb, Caminho(fonte), overwrite: true);
        Recarregar();
    }

    public void Dispose()
    {
        lock (_trava)
        {
            foreach (var b in _abertas)
            {
                b.Dispose();
            }

            _abertas = [];
        }
    }
}
