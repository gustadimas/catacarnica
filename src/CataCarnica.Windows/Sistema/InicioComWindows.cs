using Microsoft.Win32;

namespace CataCarnica.Windows.Sistema;

/// <summary>Entrada "CataCarniça" em HKCU\...\Run (só desta conta, sem administrador), abrindo escondido na bandeja.</summary>
public static class InicioComWindows
{
    public const string Argumento = "--bandeja";
    private const string Chave = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Nome = "CataCarnica";

    /// <summary>Liga ou desliga. O caminho é regravado toda vez: se o .exe mudar de pasta, continua certo.</summary>
    public static void Aplicar(bool ligar, string exe)
    {
        try
        {
            using var k = Registry.CurrentUser.CreateSubKey(Chave, writable: true);
            if (ligar)
            {
                var valor = $"\"{exe}\" {Argumento}";
                if (k.GetValue(Nome) as string != valor)
                {
                    k.SetValue(Nome, valor, RegistryValueKind.String);
                }
            }
            else
            {
                k.DeleteValue(Nome, throwOnMissingValue: false);
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
        }
    }
}
