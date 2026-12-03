using System.Runtime.InteropServices;

namespace CataCarnica.Windows.Sistema;

/// <summary>Se o PC está parado e se há algo em tela cheia (jogo, apresentação, vídeo): a verificação semanal só roda sem atrapalhar.</summary>
public static partial class Ociosidade
{
    [StructLayout(LayoutKind.Sequential)]
    private struct UltimaEntrada
    {
        public uint Tamanho;
        public uint Tempo;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetLastInputInfo(ref UltimaEntrada info);

    [LibraryImport("shell32.dll")]
    private static partial int SHQueryUserNotificationState(out int estado);

    /// <summary>Tempo desde o último toque no teclado ou mouse.</summary>
    public static TimeSpan Parado()
    {
        var u = new UltimaEntrada { Tamanho = (uint)Marshal.SizeOf<UltimaEntrada>() };
        return GetLastInputInfo(ref u) ? TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - u.Tempo)) : TimeSpan.Zero;
    }

    /// <summary>Jogo em tela cheia (D3D), apresentação ou app em tela cheia na frente.</summary>
    public static bool TelaCheia()
    {
        // 2 = QUNS_BUSY (tela cheia), 3 = QUNS_RUNNING_D3D_FULL_SCREEN, 4 = QUNS_PRESENTATION_MODE
        return SHQueryUserNotificationState(out var e) == 0 && e is 2 or 3 or 4;
    }
}
