using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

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
            CataCarnica.Core.Simples.Tom.Atencao => "Atencao",
            CataCarnica.Core.Simples.Tom.Ruim => "Vermelho",
            _ => null,
        };
        return chave is null
            ? System.Windows.Media.Brushes.Gray
            : Application.Current?.TryFindResource(chave) ?? System.Windows.Media.Brushes.Gray;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}
