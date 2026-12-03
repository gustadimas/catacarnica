using System.Runtime.InteropServices;

namespace CataCarnica.Windows.Sistema;

/// <summary>
/// Modo de fundo do Windows durante a verificação: processador, disco e memória com prioridade baixa,
/// para jogos e programas abertos terem a preferência.
/// </summary>
public static partial class PrioridadeBaixa
{
    private const uint ModoFundoInicio = 0x00100000;
    private const uint ModoFundoFim = 0x00200000;

    [LibraryImport("kernel32.dll")]
    private static partial nint GetCurrentProcess();

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetPriorityClass(nint processo, uint classe);

    public static bool Entrar() => OperatingSystem.IsWindows() && SetPriorityClass(GetCurrentProcess(), ModoFundoInicio);

    public static void Sair()
    {
        if (OperatingSystem.IsWindows())
        {
            _ = SetPriorityClass(GetCurrentProcess(), ModoFundoFim);
        }
    }
}
