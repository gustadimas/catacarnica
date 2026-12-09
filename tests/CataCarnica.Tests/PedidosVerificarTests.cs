using CataCarnica.Core.Common;
using Xunit;

namespace CataCarnica.Tests;

public sealed class PedidosVerificarTests
{
    [Fact]
    public void Comando_anota_e_abre_pela_tarefa_sem_pedir_administrador()
    {
        var c = PedidosVerificar.Comando("CataCarniça (abrir)");
        Assert.StartsWith("\"%SystemRoot%\\System32\\cmd.exe\" /d /c echo \"%1\">>", c, StringComparison.Ordinal);
        Assert.Contains("%LOCALAPPDATA%\\CataCarnica\\pedidos-verificar.txt", c, StringComparison.Ordinal);
        Assert.Contains("schtasks /run /tn \"CataCarniça (abrir)\"", c, StringComparison.Ordinal);
        Assert.DoesNotContain("CataCarnica.exe", c, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Ler_tira_aspas_repetidos_e_barra_do_fim()
    {
        const string texto = "\"C:\\Users\\Dev\\Downloads\\setup (1).exe\"\r\n\"D:\\Jogos & Coisas\\\"\r\n\"C:\\\"\r\n\r\n\"c:\\users\\dev\\downloads\\SETUP (1).exe\"\r\n\"\"\r\n";
        Assert.Equal([@"C:\Users\Dev\Downloads\setup (1).exe", @"D:\Jogos & Coisas", @"C:\"], PedidosVerificar.Ler(texto));
    }
}
