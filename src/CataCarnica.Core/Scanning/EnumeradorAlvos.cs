namespace CataCarnica.Core.Scanning;

public sealed record LimitesEnumeracao(
    int MaxArquivos = 200_000,
    int MaxProfundidade = 64,
    int MaxBytesCaminhoLista = 1023);

public sealed record AlvoIgnorado(string Caminho, string Motivo);

public sealed record ResultadoEnumeracao(
    IReadOnlyList<string> Arquivos,
    IReadOnlyList<AlvoIgnorado> Ignorados,
    bool LimiteAtingido,
    bool Cancelado);

/// <summary>
/// Enumera arquivos de um escopo sem sair da fronteira: não segue reparse points (junções, links
/// simbólicos, pontos de montagem), não abre placeholders de nuvem e rejeita caminhos de dispositivo.
/// </summary>
public static class EnumeradorAlvos
{
    // Atributos de placeholder de nuvem (valores Win32).
    internal const FileAttributes RecallOnOpen = (FileAttributes)0x0004_0000;
    internal const FileAttributes RecallOnDataAccess = (FileAttributes)0x0040_0000;
    internal const FileAttributes Unpinned = (FileAttributes)0x0010_0000;

    public static bool EhCaminhoDeDispositivo(string caminho) =>
        caminho.StartsWith(@"\\.\", StringComparison.Ordinal)
        || caminho.StartsWith(@"\\?\GLOBALROOT", StringComparison.OrdinalIgnoreCase)
        || caminho.StartsWith(@"\\?\Volume{", StringComparison.OrdinalIgnoreCase);

    public static bool EhRaizDeVolume(string caminho)
    {
        var cheio = Path.GetFullPath(caminho);
        var raiz = Path.GetPathRoot(cheio);
        return raiz is not null && string.Equals(cheio.TrimEnd('\\', '/'), raiz.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
    }

    public static string? MotivoParaIgnorar(FileAttributes atributos)
    {
        if ((atributos & FileAttributes.ReparsePoint) != 0)
        {
            return "Link, junção ou ponto de montagem (não seguido)";
        }

        if ((atributos & (RecallOnOpen | RecallOnDataAccess)) != 0 || (atributos & FileAttributes.Offline) != 0)
        {
            return "Arquivo na nuvem sem conteúdo local (não baixado)";
        }

        return (atributos & FileAttributes.Device) != 0 ? "Dispositivo" : null;
    }

    public static ResultadoEnumeracao Enumerar(
        IEnumerable<string> raizes,
        LimitesEnumeracao limites,
        bool permitirRaizDeVolume,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(raizes);
        ArgumentNullException.ThrowIfNull(limites);
        var arquivos = new List<string>();
        var vistos = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        var ignorados = new List<AlvoIgnorado>();
        var limite = false;

        foreach (var raizOriginal in raizes)
        {
            if (ct.IsCancellationRequested)
            {
                return new(arquivos, ignorados, limite, true);
            }

            if (EhCaminhoDeDispositivo(raizOriginal))
            {
                ignorados.Add(new(raizOriginal, "Caminho de dispositivo não é aceito"));
                continue;
            }

            string raiz;
            try
            {
                raiz = Path.GetFullPath(raizOriginal);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                ignorados.Add(new(raizOriginal, "Caminho inválido: " + ex.Message));
                continue;
            }

            if (File.Exists(raiz))
            {
                AdicionarArquivo(new FileInfo(raiz));
                continue;
            }

            if (!Directory.Exists(raiz))
            {
                ignorados.Add(new(raiz, "Não encontrado"));
                continue;
            }

            if (EhRaizDeVolume(raiz) && !permitirRaizDeVolume)
            {
                ignorados.Add(new(raiz, "Raiz de volume exige habilitar o escopo ampliado"));
                continue;
            }

            var dirRaiz = new DirectoryInfo(raiz);
            if (MotivoParaIgnorar(dirRaiz.Attributes) is { } motivoRaiz)
            {
                ignorados.Add(new(raiz, motivoRaiz));
                continue;
            }

            var pilha = new Stack<(DirectoryInfo Dir, int Nivel)>();
            pilha.Push((dirRaiz, 0));
            while (pilha.Count > 0)
            {
                if (ct.IsCancellationRequested)
                {
                    return new(arquivos, ignorados, limite, true);
                }

                var (dir, nivel) = pilha.Pop();
                IEnumerable<FileSystemInfo> filhos;
                try
                {
                    filhos = dir.EnumerateFileSystemInfos("*", new EnumerationOptions
                    {
                        RecurseSubdirectories = false,
                        IgnoreInaccessible = false,
                        AttributesToSkip = 0,
                        ReturnSpecialDirectories = false,
                    }).ToList();
                }
                catch (UnauthorizedAccessException)
                {
                    ignorados.Add(new(dir.FullName, "Acesso negado"));
                    continue;
                }
                catch (IOException ex)
                {
                    ignorados.Add(new(dir.FullName, "Erro de leitura: " + ex.Message));
                    continue;
                }

                foreach (var filho in filhos)
                {
                    if (filho is DirectoryInfo sub)
                    {
                        if (MotivoParaIgnorar(sub.Attributes) is { } m)
                        {
                            ignorados.Add(new(sub.FullName, m));
                        }
                        else if (nivel + 1 > limites.MaxProfundidade)
                        {
                            ignorados.Add(new(sub.FullName, "Profundidade máxima atingida"));
                            limite = true;
                        }
                        else
                        {
                            pilha.Push((sub, nivel + 1));
                        }
                    }
                    else if (filho is FileInfo arq)
                    {
                        AdicionarArquivo(arq);
                    }

                    if (arquivos.Count >= limites.MaxArquivos)
                    {
                        limite = true;
                        ignorados.Add(new(dir.FullName, $"Limite de {limites.MaxArquivos} arquivos atingido; o restante não foi enumerado"));
                        return new(arquivos, ignorados, limite, false);
                    }
                }
            }
        }

        return new(arquivos, ignorados, limite, false);

        void AdicionarArquivo(FileInfo arq)
        {
            if (MotivoParaIgnorar(arq.Attributes) is { } motivo)
            {
                ignorados.Add(new(arq.FullName, motivo));
                return;
            }

            if (System.Text.Encoding.UTF8.GetByteCount(arq.FullName) > limites.MaxBytesCaminhoLista)
            {
                ignorados.Add(new(arq.FullName, "Caminho longo demais para a lista do motor"));
                return;
            }

            if (arq.FullName.Contains('\n', StringComparison.Ordinal) || arq.FullName.Contains('\r', StringComparison.Ordinal))
            {
                ignorados.Add(new(arq.FullName, "Nome com quebra de linha não é aceito pela lista do motor"));
                return;
            }

            if (vistos.Add(arq.FullName))
            {
                arquivos.Add(arq.FullName);
            }
        }
    }
}
