namespace CataCarnica.Core.Common;

/// <summary>
/// Pastas locais do aplicativo. Tudo fica sob %LocalAppData%\CataCarnica; nada vai para o Git.
/// </summary>
public sealed class CaminhosApp
{
    public CaminhosApp(string raiz)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(raiz);
        Raiz = Path.GetFullPath(raiz);
    }

    public static CaminhosApp Padrao() => new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create),
        "CataCarnica"));

    public string Raiz { get; }
    public string Configuracoes => Path.Combine(Raiz, "configuracoes.json");
    public string Historico => Path.Combine(Raiz, "historico");
    public string Temporarios => Path.Combine(Raiz, "tmp");
    public string Capturas => Path.Combine(Raiz, "capturas");
    public string ClamAvBase => Path.Combine(Raiz, "clamav", "db");
    public string ClamAvConfig => Path.Combine(Raiz, "clamav", "freshclam.conf");
    public string CacheReputacao => Path.Combine(Raiz, "reputacao-cache.json");
    public string OrcamentoReputacao => Path.Combine(Raiz, "reputacao-orcamento.json");
    public string ChaveVirusTotal => Path.Combine(Raiz, "virustotal.key.dpapi");

    public void GarantirPastas()
    {
        Directory.CreateDirectory(Raiz);
        Directory.CreateDirectory(Historico);
        Directory.CreateDirectory(Temporarios);
    }

    /// <summary>Remove arquivos temporários deixados por execuções anteriores.</summary>
    public void LimparTemporarios()
    {
        if (!Directory.Exists(Temporarios))
        {
            return;
        }

        foreach (var arquivo in Directory.EnumerateFiles(Temporarios))
        {
            try
            {
                File.Delete(arquivo);
            }
            catch (IOException)
            {
                // Em uso por outra instância: fica para a próxima.
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
