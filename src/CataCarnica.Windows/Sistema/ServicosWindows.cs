using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using CataCarnica.Core.Actions;
using CataCarnica.Core.Reputation;
using CataCarnica.Windows.Interop;
using Microsoft.Win32;

namespace CataCarnica.Windows.Sistema;

/// <summary>Chave de API protegida com DPAPI (CurrentUser) em arquivo local. Remoção trivial.</summary>
[SupportedOSPlatform("windows")]
public sealed class ArmazenamentoChaveDpapi(string arquivo, string proposito = "CataCarnica.VirusTotal.v1") : IArmazenamentoChave
{
    private readonly byte[] Entropia = Encoding.UTF8.GetBytes(proposito);

    public bool Existe => File.Exists(arquivo);

    public string? Ler()
    {
        if (!File.Exists(arquivo))
        {
            return null;
        }

        try
        {
            var bytes = ProtectedData.Unprotect(File.ReadAllBytes(arquivo), Entropia, DataProtectionScope.CurrentUser);
            try
            {
                return Encoding.UTF8.GetString(bytes);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(bytes);
            }
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    public void Salvar(string chave)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(chave);
        var bytes = Encoding.UTF8.GetBytes(chave.Trim());
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(arquivo)!);
            File.WriteAllBytes(arquivo, ProtectedData.Protect(bytes, Entropia, DataProtectionScope.CurrentUser));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    public void Remover()
    {
        if (File.Exists(arquivo))
        {
            File.Delete(arquivo);
        }
    }
}

/// <summary>Abre somente rotas fixas e o Explorador com item selecionado. Nada de comandos livres.</summary>
[SupportedOSPlatform("windows")]
public static class AbridorWindows
{
    public static bool AbrirRota(string uri)
    {
        if (!RotasWindows.EhPermitida(uri))
        {
            return false;
        }

        try
        {
            using var _ = Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
            return true;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    public static void MostrarNoExplorador(string caminho)
    {
        if (Nativo.SHParseDisplayName(caminho, 0, out var pidl, 0, out _) == 0 && pidl != 0)
        {
            try
            {
                if (Nativo.SHOpenFolderAndSelectItems(pidl, 0, null, 0) == 0)
                {
                    return;
                }
            }
            finally
            {
                Nativo.CoTaskMemFree(pidl);
            }
        }

        var explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        using var p = Process.Start(new ProcessStartInfo(explorer) { Arguments = "/select,\"" + caminho.Replace("\"", string.Empty, StringComparison.Ordinal) + "\"", UseShellExecute = false });
    }

    public static void AbrirVisualizadorEventos()
    {
        var mmc = Path.Combine(Environment.SystemDirectory, "eventvwr.msc");
        using var p = Process.Start(new ProcessStartInfo(mmc) { UseShellExecute = true });
    }

    public static string CaminhoPowercfg => Path.Combine(Environment.SystemDirectory, "powercfg.exe");

    /// <summary>Caminho curto 8.3 (para a pasta de dados com caracteres não ASCII, ver A §3.3).</summary>
    public static unsafe string? CaminhoCurto(string longo)
    {
        var buffer = stackalloc char[1024];
        var n = Nativo.GetShortPathName(longo, buffer, 1024);
        return n is > 0 and < 1024 ? new string(buffer, 0, (int)n) : null;
    }

    /// <summary>Exclui uma janela da captura de tela (Windows 10 2004+). Defesa em profundidade, sem garantia.</summary>
    public static bool ExcluirDaCaptura(nint hwnd) => Nativo.SetWindowDisplayAffinity(hwnd, 0x11);

    public static bool RestaurarCaptura(nint hwnd) => Nativo.SetWindowDisplayAffinity(hwnd, 0);

    /// <summary>Pastas candidatas para o ClamAV: configurada, registro HKLM\Software\ClamAV, Program Files, C:\ClamAV.</summary>
    public static IEnumerable<string?> CandidatasClamAv(string? configurada)
    {
        yield return configurada;
        string? reg = null;
        try
        {
            using var k = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64).OpenSubKey(@"SOFTWARE\ClamAV");
            reg = k?.GetValue("ConfDir") as string;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
        }

        yield return reg;
        yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "ClamAV");
        yield return @"C:\ClamAV";
    }

    public static bool EhAdministrador()
    {
        using var id = System.Security.Principal.WindowsIdentity.GetCurrent();
        return new System.Security.Principal.WindowsPrincipal(id).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
    }

    public static string DescreverErro(int hr) => Marshal.GetExceptionForHR(hr)?.Message ?? $"0x{hr:X8}";
}
