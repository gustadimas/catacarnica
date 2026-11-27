using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;

namespace CataCarnica.App.Controls;

/// <summary>DataGrid com cabeçalho de grupo padrão (GroupStyle não pode ser declarado dentro de um DataTemplate).</summary>
public sealed class GradeAgrupada : DataGrid
{
    private const string Cabecalho =
        "<DataTemplate xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\">" +
        "<TextBlock Text=\"{Binding Name}\" FontWeight=\"SemiBold\" FontSize=\"14\" Margin=\"4,10,0,4\" /></DataTemplate>";

    public GradeAgrupada()
    {
        GroupStyle.Add(new GroupStyle { HeaderTemplate = (DataTemplate)XamlReader.Parse(Cabecalho) });
    }
}
