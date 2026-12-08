using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using CataCarnica.Core.Common;

namespace CataCarnica.App.Themes;

/// <summary>
/// Põe as cores do tema claro ou escuro (Cores.Claro.xaml / Cores.Escuro.xaml) conforme o Windows, e troca quando o
/// Windows muda de tema com o app aberto. O dicionário vai sempre para o fim dos recursos do app, depois do Fluent,
/// para os pincéis de destaque (botões, interruptores, caixas de seleção) ficarem dourados.
/// </summary>
internal static class TemaCores
{
    private const string Prefixo = "Themes/Cores.";
    private static bool? _claroAtual;

    public static void Iniciar(Application app)
    {
        Aplicar(app);
        SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color or UserPreferenceCategory.VisualStyle)
            {
                // Espera o Fluent trocar o dicionário dele antes de pôr o nosso por cima.
                app.Dispatcher.BeginInvoke(() => Aplicar(app, forcar: true), DispatcherPriority.ContextIdle);
            }
        };
    }

    public static bool WindowsClaro()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return k?.GetValue("AppsUseLightTheme") is not int v || v != 0;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return true;
        }
    }

    private static void Aplicar(Application app, bool forcar = false)
    {
        var claro = WindowsClaro();
        if (!forcar && _claroAtual == claro)
        {
            return;
        }

        var dicionarios = app.Resources.MergedDictionaries;
        foreach (var antigo in dicionarios.Where(d => d.Source?.OriginalString.Contains(Prefixo, StringComparison.Ordinal) == true).ToList())
        {
            dicionarios.Remove(antigo);
        }

        dicionarios.Add(new ResourceDictionary { Source = new Uri($"/CataCarnica;component/{Prefixo}{(claro ? "Claro" : "Escuro")}.xaml", UriKind.Relative) });
        if (_claroAtual is not null && _claroAtual != claro)
        {
            RegistroApp.Info("Tema do Windows mudou: cores do tema " + (claro ? "claro" : "escuro"));
        }

        _claroAtual = claro;
    }
}
