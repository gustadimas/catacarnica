using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace CataCarnica.Windows.Sistema;

/// <summary>Impede a suspensão automática enquanto uma verificação longa roda (a tela pode apagar normalmente).</summary>
[SupportedOSPlatform("windows")]
public static partial class EnergiaWindows
{
    private const uint EsContinuous = 0x8000_0000;
    private const uint EsSystemRequired = 0x0000_0001;

    [LibraryImport("kernel32.dll")]
    private static partial uint SetThreadExecutionState(uint esFlags);

    /// <summary>Chamar sempre da mesma thread (a da interface) para ligar e desligar.</summary>
    /// <returns>Falso se o Windows recusou o pedido.</returns>
    public static bool ManterAcordado(bool ligar) => SetThreadExecutionState(ligar ? EsContinuous | EsSystemRequired : EsContinuous) != 0;

    /// <summary>Reinicia o Windows (só depois de a pessoa confirmar na tela).</summary>
    public static bool Reiniciar()
    {
        try
        {
            using var _ = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "shutdown.exe"), "/r /t 5")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
            });
            return true;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }
}
