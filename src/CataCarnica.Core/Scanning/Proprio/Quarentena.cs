using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;
using CataCarnica.Core.Common;

namespace CataCarnica.Core.Scanning.Proprio;

/// <summary>Protege a chave da quarentena (no Windows: DPAPI do usuário atual).</summary>
public interface IProtetorChave
{
    byte[] Proteger(byte[] claro);

    byte[] Desproteger(byte[] protegido);
}

public sealed record ItemQuarentena(
    Guid Id,
    string CaminhoOriginal,
    long Tamanho,
    string Sha256,
    DateTimeOffset Em,
    string Motor,
    string Motivo,
    string? ZonaIdentificador)
{
    public string Nome => Path.GetFileName(CaminhoOriginal);
}

public sealed record ResultadoQuarentena(bool Sucesso, string Mensagem, string? Caminho = null);

/// <summary>
/// Quarentena só por clique do usuário (docs/research/v2/V §11): conteúdo cifrado em blocos AES-GCM de 1 MiB
/// com chave aleatória protegida por DPAPI; nonce = 4 bytes aleatórios + contador; AAD = id + índice + "último bloco".
/// Restaurar confere o SHA-256. Nada é feito automaticamente.
/// </summary>
public sealed class Quarentena
{
    public const int TamanhoBloco = 1 << 20;
    private static readonly byte[] Magia = "CCQ1"u8.ToArray();
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private readonly string _pasta;
    private readonly IProtetorChave _protetor;
    private readonly IRelogio _relogio;

    public Quarentena(string pasta, IProtetorChave protetor, IRelogio? relogio = null)
    {
        _pasta = pasta;
        _protetor = protetor;
        _relogio = relogio ?? RelogioSistema.Instancia;
    }

    private string ArquivoChave => Path.Combine(_pasta, "chave.dpapi");

    public IReadOnlyList<ItemQuarentena> Listar()
    {
        if (!Directory.Exists(_pasta))
        {
            return [];
        }

        var r = new List<ItemQuarentena>();
        foreach (var d in Directory.EnumerateDirectories(_pasta))
        {
            var meta = Path.Combine(d, "meta.json");
            try
            {
                if (File.Exists(meta) && JsonSerializer.Deserialize<ItemQuarentena>(File.ReadAllText(meta)) is { } i && File.Exists(Path.Combine(d, "dados.ccq")))
                {
                    r.Add(i);
                }
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                // item ilegível: fica na pasta, não aparece na lista
            }
        }

        return r.OrderByDescending(i => i.Em).ToList();
    }

    private byte[] Chave(bool criar)
    {
        if (File.Exists(ArquivoChave))
        {
            var k = _protetor.Desproteger(File.ReadAllBytes(ArquivoChave));
            return k.Length == 32 ? k : throw new CryptographicException("Chave da quarentena inválida.");
        }

        if (!criar)
        {
            throw new CryptographicException("Chave da quarentena ausente (perfil do Windows recriado?). Itens antigos não podem ser restaurados.");
        }

        Directory.CreateDirectory(_pasta);
        var nova = RandomNumberGenerator.GetBytes(32);
        File.WriteAllBytes(ArquivoChave, _protetor.Proteger(nova));
        return nova;
    }

    /// <summary>Cifra o arquivo para a quarentena e, só depois de conferir o hash, apaga o original.</summary>
    public ResultadoQuarentena Mover(string caminho, string sha256Esperado, string motor, string motivo)
    {
        ArgumentNullException.ThrowIfNull(caminho);
        ArgumentNullException.ThrowIfNull(sha256Esperado);
        var id = Guid.NewGuid();
        var dir = Path.Combine(_pasta, id.ToString("N"));
        var temp = Path.Combine(dir, "dados.ccq.tmp");
        byte[] chave;
        try
        {
            chave = Chave(criar: true);
        }
        catch (CryptographicException ex)
        {
            return new(false, "Não deu para preparar a pasta dos arquivos postos de lado: " + ex.Message);
        }

        FileStream origem;
        try
        {
            origem = new FileStream(caminho, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.SequentialScan);
        }
        catch (FileNotFoundException)
        {
            return new(false, "O arquivo não existe mais.");
        }
        catch (UnauthorizedAccessException)
        {
            return new(false, "Sem permissão para ler o arquivo. Se ele estiver em Arquivos de Programas, pôr de lado exige administrador, e o CataCarniça não pede isso sozinho.");
        }
        catch (IOException)
        {
            return new(false, "O arquivo está em uso por outro programa. Feche o programa e tente de novo (o CataCarniça não fecha programas por conta própria).");
        }

        string sha;
        long tamanho;
        string? zona = LerZona(caminho);
        using (origem)
        {
            Directory.CreateDirectory(dir);
            try
            {
                (sha, tamanho) = Cifrar(origem, temp, chave, id);
            }
            catch (IOException ex)
            {
                TentarApagarPasta(dir);
                return new(false, "Não deu para guardar a cópia trancada: " + ex.Message);
            }
        }

        if (!sha.Equals(sha256Esperado, StringComparison.OrdinalIgnoreCase))
        {
            TentarApagarPasta(dir);
            return new(false, "O arquivo mudou desde a verificação. Nada foi feito, então verifique de novo.");
        }

        File.Move(temp, Path.Combine(dir, "dados.ccq"));
        var item = new ItemQuarentena(id, Path.GetFullPath(caminho), tamanho, sha, _relogio.Agora, motor, motivo, zona);
        File.WriteAllText(Path.Combine(dir, "meta.json"), JsonSerializer.Serialize(item, Json));
        try
        {
            File.Delete(caminho);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new(true, "Cópia cifrada criada na quarentena, mas o original não pôde ser removido: " + ex.Message, caminho);
        }

        return new(true, $"\"{item.Nome}\" foi para a quarentena (cifrado). Dá para restaurar quando quiser.", caminho);
    }

    /// <summary>Decifra na pasta original (ou em <paramref name="pastaDestino"/>), confere o hash e reaplica a marca "veio da internet".</summary>
    public ResultadoQuarentena Restaurar(Guid id, string? pastaDestino = null)
    {
        var item = Listar().FirstOrDefault(i => i.Id == id);
        if (item is null)
        {
            return new(false, "Item não encontrado na quarentena.");
        }

        var dir = Path.Combine(_pasta, id.ToString("N"));
        var pasta = pastaDestino ?? Path.GetDirectoryName(item.CaminhoOriginal)!;
        try
        {
            Directory.CreateDirectory(pasta);
            var chave = Chave(criar: false);
            var temp = Path.Combine(pasta, $".{id:N}.restaurando");
            string sha;
            using (var entrada = new FileStream(Path.Combine(dir, "dados.ccq"), FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var saida = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                sha = Decifrar(entrada, saida, chave, id);
                saida.Flush(flushToDisk: true);
            }

            if (!sha.Equals(item.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(temp);
                return new(false, "A cópia guardada não bate com o arquivo original, então nada foi devolvido.");
            }

            var destino = Path.Combine(pasta, item.Nome);
            if (File.Exists(destino))
            {
                destino = Path.Combine(pasta, $"{Path.GetFileNameWithoutExtension(item.Nome)} (restaurado){Path.GetExtension(item.Nome)}");
            }

            File.Move(temp, destino);
            EscreverZona(destino, item.ZonaIdentificador);
            TentarApagarPasta(dir);
            return new(true, $"Devolvido para {destino}.", destino);
        }
        catch (CryptographicException ex)
        {
            return new(false, "Não deu para destrancar a cópia: " + ex.Message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new(false, "Não deu para devolver: " + ex.Message);
        }
    }

    public ResultadoQuarentena Excluir(Guid id)
    {
        var dir = Path.Combine(_pasta, id.ToString("N"));
        if (!Directory.Exists(dir))
        {
            return new(false, "Item não encontrado.");
        }

        try
        {
            Directory.Delete(dir, recursive: true);
            return new(true, "Item excluído da quarentena.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new(false, "Não deu para apagar: " + ex.Message);
        }
    }

    private static (string Sha, long Tamanho) Cifrar(Stream origem, string destino, byte[] chave, Guid id)
    {
        using var saida = new FileStream(destino, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16);
        using var aes = new AesGcm(chave, 16);
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var prefixo = RandomNumberGenerator.GetBytes(4);
        saida.Write(Magia);
        saida.Write(prefixo);
        var atual = new byte[TamanhoBloco];
        var proximo = new byte[TamanhoBloco];
        var nAtual = origem.ReadAtLeast(atual, TamanhoBloco, throwOnEndOfStream: false);
        long indice = 0, total = 0;
        var cifrado = new byte[TamanhoBloco];
        Span<byte> tag = stackalloc byte[16];
        Span<byte> cab = stackalloc byte[4];
        while (true)
        {
            var nProx = nAtual == TamanhoBloco ? origem.ReadAtLeast(proximo, TamanhoBloco, throwOnEndOfStream: false) : 0;
            var ultimo = nProx == 0;
            sha.AppendData(atual, 0, nAtual);
            total += nAtual;
            aes.Encrypt(Nonce(prefixo, indice), atual.AsSpan(0, nAtual), cifrado.AsSpan(0, nAtual), tag, Aad(id, indice, ultimo));
            BinaryPrimitives.WriteInt32LittleEndian(cab, nAtual);
            saida.Write(cab);
            saida.Write(cifrado, 0, nAtual);
            saida.Write(tag);
            if (ultimo)
            {
                break;
            }

            (atual, proximo) = (proximo, atual);
            nAtual = nProx;
            indice++;
        }

        saida.Flush(flushToDisk: true);
        return (Convert.ToHexStringLower(sha.GetHashAndReset()), total);
    }

    private static string Decifrar(Stream entrada, Stream saida, byte[] chave, Guid id)
    {
        Span<byte> cab = stackalloc byte[8];
        entrada.ReadExactly(cab);
        if (!cab[..4].SequenceEqual(Magia))
        {
            throw new CryptographicException("Arquivo de quarentena com formato desconhecido.");
        }

        var prefixo = cab[4..8].ToArray();
        using var aes = new AesGcm(chave, 16);
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var cifrado = new byte[TamanhoBloco];
        var claro = new byte[TamanhoBloco];
        Span<byte> tag = stackalloc byte[16];
        Span<byte> tam = stackalloc byte[4];
        long indice = 0;
        while (true)
        {
            entrada.ReadExactly(tam);
            var n = BinaryPrimitives.ReadInt32LittleEndian(tam);
            if (n is < 0 or > TamanhoBloco)
            {
                throw new CryptographicException("Bloco corrompido.");
            }

            entrada.ReadExactly(cifrado, 0, n);
            entrada.ReadExactly(tag);
            var ultimo = entrada.Position == entrada.Length;
            aes.Decrypt(Nonce(prefixo, indice), cifrado.AsSpan(0, n), tag, claro.AsSpan(0, n), Aad(id, indice, ultimo));
            saida.Write(claro, 0, n);
            sha.AppendData(claro, 0, n);
            if (ultimo)
            {
                break;
            }

            indice++;
        }

        return Convert.ToHexStringLower(sha.GetHashAndReset());
    }

    private static byte[] Nonce(byte[] prefixo, long indice)
    {
        var n = new byte[12];
        prefixo.CopyTo(n, 0);
        BinaryPrimitives.WriteInt64LittleEndian(n.AsSpan(4), indice);
        return n;
    }

    private static byte[] Aad(Guid id, long indice, bool ultimo)
    {
        var a = new byte[25];
        id.TryWriteBytes(a);
        BinaryPrimitives.WriteInt64LittleEndian(a.AsSpan(16), indice);
        a[24] = ultimo ? (byte)1 : (byte)0;
        return a;
    }

    private static string? LerZona(string caminho)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        try
        {
            return File.ReadAllText(caminho + ":Zone.Identifier");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return null;
        }
    }

    private static void EscreverZona(string caminho, string? zona)
    {
        if (zona is null || !OperatingSystem.IsWindows())
        {
            return;
        }

        try
        {
            File.WriteAllText(caminho + ":Zone.Identifier", zona);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            // volume sem fluxos alternativos (FAT/exFAT): segue sem a marca
        }
    }

    private static void TentarApagarPasta(string dir)
    {
        try
        {
            Directory.Delete(dir, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
