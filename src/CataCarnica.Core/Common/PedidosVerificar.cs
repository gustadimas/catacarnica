namespace CataCarnica.Core.Common;

/// <summary>
/// "Verificar com o CataCarniça" no botão direito do Explorer (feedback de 09/12). O app roda como administrador, então
/// abrir o .exe direto pelo menu mostraria a pergunta do Windows. Em vez disso o menu roda um comando curto que anota o
/// caminho num arquivo de texto e abre o app pela tarefa agendada (a mesma do atalho do Menu Iniciar); o app lê a lista
/// ao abrir ou ao ser chamado de novo, e verifica.
/// </summary>
public static class PedidosVerificar
{
    public const string Texto = "Verificar com o CataCarniça";
    public const string NomeArquivo = "pedidos-verificar.txt";

    /// <summary>Linha de comando do menu. O Explorer chama uma vez por item escolhido, trocando %1 pelo caminho.</summary>
    public static string Comando(string tarefa)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tarefa);
        return $"\"%SystemRoot%\\System32\\cmd.exe\" /d /c echo \"%1\">>\"%LOCALAPPDATA%\\CataCarnica\\{NomeArquivo}\"&schtasks /run /tn \"{tarefa}\">nul 2>nul";
    }

    /// <summary>Caminhos do arquivo de pedidos: um por linha, entre aspas; repetidos e vazios saem.</summary>
    public static IReadOnlyList<string> Ler(string texto)
    {
        ArgumentNullException.ThrowIfNull(texto);
        var vistos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var saida = new List<string>();
        foreach (var linha in texto.Split('\n'))
        {
            var c = linha.Trim().Trim('"').Trim();
            if (c.Length < 3 || c.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
            {
                continue;
            }

            // "C:\" fica como está; pastas e arquivos sem a barra do fim.
            if (c.Length > 3)
            {
                c = c.TrimEnd('\\');
            }

            if (vistos.Add(c))
            {
                saida.Add(c);
            }
        }

        return saida;
    }
}
