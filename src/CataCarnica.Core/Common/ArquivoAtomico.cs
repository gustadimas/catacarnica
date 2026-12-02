using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace CataCarnica.Core.Common;

/// <summary>
/// Escrita segura: grava em .tmp no mesmo diretório e substitui com backup (.bak).
/// Na leitura, se o principal estiver corrompido, tenta o .bak e depois o padrão.
/// </summary>
public static class ArquivoAtomico
{
    public static async Task SalvarJsonAsync<T>(string destino, T valor, JsonTypeInfo<T> tipo, CancellationToken ct = default)
    {
        var pasta = Path.GetDirectoryName(Path.GetFullPath(destino))!;
        Directory.CreateDirectory(pasta);
        // Nome único por gravação: duas gravações do mesmo arquivo não disputam o mesmo .tmp.
        var tmp = $"{destino}.{Guid.NewGuid():N}.tmp";
        try
        {
            await using (var fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            {
                await JsonSerializer.SerializeAsync(fs, valor, tipo, ct);
            }

            if (File.Exists(destino))
            {
                File.Replace(tmp, destino, destino + ".bak", ignoreMetadataErrors: true);
            }
            else
            {
                File.Move(tmp, destino, overwrite: true);
            }
        }
        finally
        {
            try
            {
                File.Delete(tmp);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    public static async Task<T?> CarregarJsonAsync<T>(string origem, JsonTypeInfo<T> tipo, CancellationToken ct = default)
    {
        foreach (var candidato in new[] { origem, origem + ".bak" })
        {
            if (!File.Exists(candidato))
            {
                continue;
            }

            try
            {
                await using var fs = new FileStream(candidato, FileMode.Open, FileAccess.Read, FileShare.Read);
                return await JsonSerializer.DeserializeAsync(fs, tipo, ct);
            }
            catch (JsonException)
            {
            }
            catch (IOException)
            {
            }
        }

        return default;
    }
}
