using System.IO.Compression;

namespace CataCarnica.Core.Common;

/// <summary>
/// Extrai ZIPs baixados da internet (atualização e lista de vírus) sem confiar no conteúdo: só os nomes esperados,
/// sem pastas no caminho e com limite de tamanho descompactado (um ZIP adulterado não enche o disco nem grava fora da pasta).
/// </summary>
public static class ZipSeguro
{
    public static IReadOnlyList<string> Extrair(string zip, string destino, IReadOnlyCollection<string> permitidos, long limiteBytes)
    {
        ArgumentNullException.ThrowIfNull(permitidos);
        Directory.CreateDirectory(destino);
        var saida = new List<string>();
        using var arquivo = ZipFile.OpenRead(zip);
        var entradas = arquivo.Entries.Where(e => e.Length > 0 || !e.FullName.EndsWith('/')).ToList();
        if (entradas.Sum(e => e.Length) > limiteBytes)
        {
            throw new InvalidDataException("O pacote baixado é grande demais depois de descompactado.");
        }

        foreach (var e in entradas)
        {
            if (e.FullName.Contains('/') || e.FullName.Contains('\\') || e.FullName.Contains("..", StringComparison.Ordinal)
                || !permitidos.Contains(e.FullName, StringComparer.OrdinalIgnoreCase))
            {
                continue; // nome inesperado: ignora em vez de gravar
            }

            var alvo = Path.Combine(destino, e.FullName);
            using (var origem = e.Open())
            using (var f = new FileStream(alvo, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                // Confere o limite também durante a cópia (o tamanho declarado no ZIP pode mentir).
                var buffer = new byte[81920];
                long total = 0;
                int n;
                while ((n = origem.Read(buffer)) > 0)
                {
                    total += n;
                    if (total > limiteBytes)
                    {
                        throw new InvalidDataException("O pacote baixado é grande demais depois de descompactado.");
                    }

                    f.Write(buffer, 0, n);
                }
            }

            saida.Add(alvo);
        }

        return saida;
    }
}
