using System.Security.Cryptography;

namespace CataCarnica.Core.Hashing;

public enum EstadoHash
{
    Calculado,
    AlteradoDuranteLeitura,
    AcessoNegado,
    EmUso,
    NaoEncontrado,
    Cancelado,
    Falha,
}

public sealed record ResultadoHash(
    string Caminho,
    EstadoHash Estado,
    string? Sha256Hex,
    long BytesLidos,
    DateTimeOffset Em,
    string? Motivo = null)
{
    public bool Valido => Estado == EstadoHash.Calculado && Sha256Hex is not null;
}

/// <summary>SHA-256 por leitura em streaming, com progresso, cancelamento e detecção de alteração.</summary>
public static class CalculadoraSha256
{
    private const int TamanhoBuffer = 1024 * 1024;

    public static async Task<ResultadoHash> CalcularAsync(
        string caminho,
        IProgress<long>? progressoBytes,
        CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(caminho);
        try
        {
            var antes = new FileInfo(caminho);
            if (!antes.Exists)
            {
                return new ResultadoHash(caminho, EstadoHash.NaoEncontrado, null, 0, DateTimeOffset.Now, "Arquivo não encontrado.");
            }

            var tamanhoAntes = antes.Length;
            var escritaAntes = antes.LastWriteTimeUtc;

            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long total = 0;
            var buffer = new byte[TamanhoBuffer];
            await using (var fs = new FileStream(caminho, new FileStreamOptions
            {
                Mode = FileMode.Open,
                Access = FileAccess.Read,
                Share = FileShare.ReadWrite | FileShare.Delete,
                Options = FileOptions.SequentialScan | FileOptions.Asynchronous,
                BufferSize = 0,
            }))
            {
                int lidos;
                while ((lidos = await fs.ReadAsync(buffer, ct)) > 0)
                {
                    sha.AppendData(buffer, 0, lidos);
                    total += lidos;
                    progressoBytes?.Report(total);
                }
            }

            var depois = new FileInfo(caminho);
            if (!depois.Exists || depois.Length != tamanhoAntes || depois.LastWriteTimeUtc != escritaAntes || total != tamanhoAntes)
            {
                return new ResultadoHash(caminho, EstadoHash.AlteradoDuranteLeitura, null, total, DateTimeOffset.Now,
                    "O arquivo mudou enquanto era lido. Verifique de novo quando ele parar de mudar.");
            }

            return new ResultadoHash(caminho, EstadoHash.Calculado, Convert.ToHexStringLower(sha.GetHashAndReset()), total, DateTimeOffset.Now);
        }
        catch (OperationCanceledException)
        {
            return new ResultadoHash(caminho, EstadoHash.Cancelado, null, 0, DateTimeOffset.Now, "Cancelado pelo usuário.");
        }
        catch (UnauthorizedAccessException ex)
        {
            return new ResultadoHash(caminho, EstadoHash.AcessoNegado, null, 0, DateTimeOffset.Now, ex.Message);
        }
        catch (FileNotFoundException ex)
        {
            return new ResultadoHash(caminho, EstadoHash.NaoEncontrado, null, 0, DateTimeOffset.Now, ex.Message);
        }
        catch (DirectoryNotFoundException ex)
        {
            return new ResultadoHash(caminho, EstadoHash.NaoEncontrado, null, 0, DateTimeOffset.Now, ex.Message);
        }
        catch (IOException ex)
        {
            return new ResultadoHash(caminho, EstadoHash.EmUso, null, 0, DateTimeOffset.Now, ex.Message);
        }
    }

    public static bool EhSha256Hex(string? valor) =>
        valor is { Length: 64 } && valor.All(char.IsAsciiHexDigit);
}
