using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace CataCarnica.Windows.Seguranca.Proprio;

/// <summary>
/// Leitura de arquivos que a conta não tem permissão de abrir (pastas de outros usuários, System Volume Information,
/// WindowsApps...). Usa o mesmo caminho dos programas de backup: privilégio SeBackupPrivilege do administrador,
/// ativado só durante a verificação do PC inteiro e desligado no fim. Somente leitura: nunca usa SeRestorePrivilege.
/// Arquivos travados com exclusividade (registro em uso, pagefile) continuam ilegíveis.
/// </summary>
[SupportedOSPlatform("windows")]
public static partial class LeituraProtegida
{
    private const uint TokenAdjustPrivileges = 0x20;
    private const uint TokenQuery = 0x8;
    private const uint SePrivilegeEnabled = 0x2;
    private const int ErrorNotAllAssigned = 1300;
    private const uint GenericRead = 0x8000_0000;
    private const uint FileShareTudo = 0x7;
    private const uint OpenExisting = 3;
    private const uint FlagBackupSemantics = 0x0200_0000;
    private const uint FlagSequentialScan = 0x0800_0000;

    [StructLayout(LayoutKind.Sequential)]
    private struct TokenPrivileges
    {
        public uint Count;
        public long Luid;
        public uint Attributes;
    }

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool OpenProcessToken(nint processHandle, uint desiredAccess, out nint tokenHandle);

    [LibraryImport("advapi32.dll", EntryPoint = "LookupPrivilegeValueW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool LookupPrivilegeValue(string? systemName, string name, out long luid);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AdjustTokenPrivileges(nint token, [MarshalAs(UnmanagedType.Bool)] bool disableAll, ref TokenPrivileges newState, uint bufferLength, nint previousState, nint returnLength);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(nint handle);

    [LibraryImport("kernel32.dll")]
    private static partial nint GetCurrentProcess();

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial SafeFileHandle CreateFile(string name, uint access, uint share, nint security, uint disposition, uint flags, nint template);

    private static volatile bool _ativa;

    /// <summary>O privilégio de leitura de backup está ligado agora.</summary>
    public static bool Ativa => _ativa;

    /// <summary>Liga o privilégio (só funciona como administrador). Devolve falso se o Windows não concedeu.</summary>
    public static bool Ativar() => _ativa = Ajustar(true);

    public static void Desativar()
    {
        if (_ativa)
        {
            Ajustar(false);
            _ativa = false;
        }
    }

    private static bool Ajustar(bool ligar)
    {
        if (!OpenProcessToken(GetCurrentProcess(), TokenAdjustPrivileges | TokenQuery, out var token))
        {
            return false;
        }

        try
        {
            if (!LookupPrivilegeValue(null, "SeBackupPrivilege", out var luid))
            {
                return false;
            }

            var tp = new TokenPrivileges { Count = 1, Luid = luid, Attributes = ligar ? SePrivilegeEnabled : 0 };
            return AdjustTokenPrivileges(token, false, ref tp, 0, 0, 0) && Marshal.GetLastPInvokeError() != ErrorNotAllAssigned;
        }
        finally
        {
            CloseHandle(token);
        }
    }

    /// <summary>Abre para leitura; se a conta não tiver permissão e o privilégio estiver ligado, abre como um programa de backup.</summary>
    public static SafeFileHandle Abrir(string caminho)
    {
        try
        {
            return File.OpenHandle(caminho, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, FileOptions.SequentialScan);
        }
        catch (UnauthorizedAccessException) when (_ativa)
        {
            var nome = caminho.Length >= 248 && !caminho.StartsWith(@"\\?\", StringComparison.Ordinal) ? @"\\?\" + caminho : caminho;
            var h = CreateFile(nome, GenericRead, FileShareTudo, 0, OpenExisting, FlagBackupSemantics | FlagSequentialScan, 0);
            if (h.IsInvalid)
            {
                var erro = Marshal.GetLastPInvokeError();
                h.Dispose();
                throw Marshal.GetExceptionForHR(unchecked((int)(0x8007_0000 | (uint)erro))) ?? new IOException($"Erro {erro} ao abrir o arquivo.");
            }

            return h;
        }
    }
}
