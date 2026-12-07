using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace CataCarnica.Windows.Interop;

internal static partial class Nativo
{
    public const uint FileListDirectory = 0x1;
    public const uint FileShareAll = 0x7;
    public const uint OpenExisting = 3;
    public const uint FlagBackupSemantics = 0x0200_0000;
    public const uint FlagOpenReparsePoint = 0x0020_0000;
    public const uint FlagOpenNoRecall = 0x0010_0000;

    public const int FileBasicInfo = 0;
    public const int FileStandardInfo = 1;
    public const int FileIdInfo = 18;
    public const int FileIdExtdDirectoryInfo = 19;
    public const int FileIdExtdDirectoryRestartInfo = 20;

    public const int ErrorFileNotFound = 2;
    public const int ErrorPathNotFound = 3;
    public const int ErrorAccessDenied = 5;
    public const int ErrorNoMoreFiles = 18;
    public const int ErrorInvalidParameter = 87;
    public const int ErrorNotSupported = 50;
    public const int ErrorInvalidFunction = 1;

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    public static partial SafeFileHandle CreateFile(string nome, uint acesso, uint compartilhamento, nint seguranca, uint disposicao, uint flags, nint modelo);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static unsafe partial bool GetFileInformationByHandleEx(SafeFileHandle handle, int classe, void* buffer, uint tamanho);

    [LibraryImport("kernel32.dll", EntryPoint = "GetShortPathNameW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    public static unsafe partial uint GetShortPathName(string longo, char* curto, uint tamanho);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetWindowDisplayAffinity(nint hwnd, uint afinidade);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct ShQueryRbInfo
    {
        public int CbSize;
        public long Tamanho;
        public long Itens;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHQueryRecycleBinW")]
    public static extern int SHQueryRecycleBin(string? raiz, ref ShQueryRbInfo info);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    public static extern int SHCreateItemFromParsingName(string caminho, nint contexto, [In] ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IShellItem item);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    public static extern int SHParseDisplayName(string nome, nint contexto, out nint pidl, uint sfgaoIn, out uint sfgaoOut);

    [DllImport("shell32.dll", PreserveSig = true)]
    public static extern int SHOpenFolderAndSelectItems(nint pastaPidl, uint quantidade, nint[]? itens, uint flags);

    [DllImport("ole32.dll")]
    public static extern void CoTaskMemFree(nint ptr);

    /// <summary>Prefixo \\?\ para caminhos longos (local e UNC).</summary>
    public static string Longo(string caminho)
    {
        if (caminho.StartsWith(@"\\?\", StringComparison.Ordinal))
        {
            return caminho;
        }

        return caminho.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + caminho[2..] : @"\\?\" + caminho;
    }

    public static Exception ErroWin32(int codigo, string caminho) => codigo switch
    {
        ErrorAccessDenied => new UnauthorizedAccessException("Acesso negado: " + caminho),
        ErrorPathNotFound or ErrorFileNotFound => new DirectoryNotFoundException("Não encontrado: " + caminho),
        _ => new IOException($"Erro Win32 {codigo} em {caminho}", codigo),
    };
}
