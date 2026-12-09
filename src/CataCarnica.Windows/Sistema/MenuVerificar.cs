using System.Runtime.Versioning;
using System.Security;
using CataCarnica.Core.Common;
using Microsoft.Win32;

namespace CataCarnica.Windows.Sistema;

/// <summary>
/// Item "Verificar com o CataCarniça" no botão direito de arquivos, pastas e discos (feedback de 09/12). Fica na conta
/// do usuário (HKCU), como a tarefa que abre o app. No Windows 11 aparece em "Mostrar mais opções".
/// </summary>
[SupportedOSPlatform("windows")]
public static class MenuVerificar
{
    private static readonly string[] Chaves =
    [
        @"Software\Classes\*\shell\CataCarnica",
        @"Software\Classes\Directory\shell\CataCarnica",
        @"Software\Classes\Drive\shell\CataCarnica",
    ];

    /// <summary>Grava (ou regrava, se o .exe mudou de lugar) o item do menu.</summary>
    public static void Aplicar(string exe)
    {
        var comando = PedidosVerificar.Comando(InicioComWindows.TarefaAbrir);
        try
        {
            foreach (var c in Chaves)
            {
                using var k = Registry.CurrentUser.CreateSubKey(c, writable: true);
                k.SetValue("MUIVerb", PedidosVerificar.Texto, RegistryValueKind.String);
                k.SetValue("Icon", $"\"{exe}\",0", RegistryValueKind.String);
                using var cmd = k.CreateSubKey("command", writable: true);
                if (cmd.GetValue(null, null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string != comando)
                {
                    cmd.SetValue(null, comando, RegistryValueKind.ExpandString);
                }
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or SecurityException)
        {
            RegistroApp.Aviso("Botão direito: não deu para criar o item do menu · " + ex.Message);
        }
    }

    public static void Remover()
    {
        foreach (var c in Chaves)
        {
            try
            {
                Registry.CurrentUser.DeleteSubKeyTree(c, throwOnMissingSubKey: false);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or SecurityException)
            {
            }
        }
    }

    /// <summary>
    /// Pega os pedidos anotados pelo menu e esvazia a lista. Renomeia antes de ler: um clique que chegue no meio
    /// começa um arquivo novo e não se perde. O echo do cmd grava na página de código do console (OEM).
    /// </summary>
    public static IReadOnlyList<string> PegarPedidos(string pastaDados)
    {
        var arquivo = Path.Combine(pastaDados, PedidosVerificar.NomeArquivo);
        var lendo = arquivo + ".lendo";
        try
        {
            if (!File.Exists(arquivo))
            {
                return [];
            }

            File.Move(arquivo, lendo, overwrite: true);
            var bytes = File.ReadAllBytes(lendo);
            File.Delete(lendo);
            var dec = new DecodificadorLinhas();
            var texto = string.Join('\n', SepararLinhas(bytes).Select(l => dec.Decodificar(l)));
            return PedidosVerificar.Ler(texto);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            RegistroApp.Aviso("Botão direito: não deu para ler os pedidos · " + ex.Message);
            return [];
        }
    }

    private static IEnumerable<byte[]> SepararLinhas(byte[] b)
    {
        var inicio = 0;
        for (var i = 0; i <= b.Length; i++)
        {
            if (i == b.Length || b[i] == (byte)'\n')
            {
                if (i > inicio)
                {
                    yield return b[inicio..i];
                }

                inicio = i + 1;
            }
        }
    }
}
