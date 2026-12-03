using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Interop;
using CataCarnica.App.ViewModels;
using CataCarnica.Windows.Sistema;

namespace CataCarnica.App.Views;

public partial class Paginas : ResourceDictionary
{
    public Paginas()
    {
        InitializeComponent();
    }

    // Registro do app: a linha mais nova fica à vista.
    private void Registro_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (sender is TextBox t)
        {
            t.ScrollToEnd();
        }
    }

    private void SalvarChave_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: ConfiguracoesVM vm } b || b.Parent is not Panel p)
        {
            return;
        }

        var campo = p.Children.OfType<PasswordBox>().FirstOrDefault();
        if (campo is null)
        {
            return;
        }

        vm.SalvarChave(campo.Password);
        campo.Clear();
    }

    // Enquanto o campo da chave tem foco, a janela é excluída da captura de tela (defesa em profundidade).
    private void CampoChave_GotFocus(object sender, RoutedEventArgs e) => Proteger(sender, true);

    private void CampoChave_LostFocus(object sender, RoutedEventArgs e) => Proteger(sender, false);

    private static void Proteger(object sender, bool ligar)
    {
        if (sender is DependencyObject d && Window.GetWindow(d) is { } w)
        {
            var hwnd = new WindowInteropHelper(w).Handle;
            if (ligar)
            {
                AbridorWindows.ExcluirDaCaptura(hwnd);
            }
            else
            {
                AbridorWindows.RestaurarCaptura(hwnd);
            }
        }
    }
}

public sealed class NaoNuloVisivel : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is null || (value is string s && string.IsNullOrWhiteSpace(s)) ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>Visível quando o valor é falso (par do BooleanToVisibilityConverter).</summary>
public sealed class BoolInvisivel : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>Tom (bom, neutro, atenção, ruim) → cor do ponto de estado. O texto ao lado sempre diz o mesmo em palavras.</summary>
public sealed class TomPincel : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var chave = value switch
        {
            CataCarnica.Core.Simples.Tom.Bom => "Verde",
            CataCarnica.Core.Simples.Tom.Atencao => "Ambar",
            CataCarnica.Core.Simples.Tom.Ruim => "Vermelho",
            _ => null,
        };
        return chave is null
            ? System.Windows.Media.Brushes.Gray
            : Application.Current?.TryFindResource(chave) ?? System.Windows.Media.Brushes.Gray;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}
