using System.Diagnostics;
using System.Runtime.Versioning;
using System.Text;

namespace CataCarnica.Windows.Sistema;

/// <summary>
/// Troca os arquivos do app pela versão baixada: um .cmd temporário espera o CataCarniça fechar, copia a pasta nova
/// por cima da atual (robocopy, sem apagar nada que já estava lá), abre o app de novo e se apaga.
/// Configurações e histórico ficam em %LocalAppData% e não são tocados.
/// </summary>
[SupportedOSPlatform("windows")]
public static class InstaladorAtualizacao
{
    public static string PastaDoApp => AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);

    /// <summary>Verdadeiro se dá para gravar na pasta do app sem administrador.</summary>
    public static bool PastaGravavel()
    {
        try
        {
            var teste = Path.Combine(PastaDoApp, ".cc-teste-gravacao");
            File.WriteAllText(teste, "ok");
            File.Delete(teste);
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }

    internal static string Script(string pastaNova, string pastaApp, int pid, string exe) =>
        new StringBuilder()
            .AppendLine("@echo off")
            .AppendLine("chcp 65001 >nul")
            .AppendLine(":espera")
            .AppendLine($"tasklist /FI \"PID eq {pid}\" | find \"{pid}\" >nul && (timeout /t 1 /nobreak >nul & goto espera)")
            .AppendLine($"robocopy \"{pastaNova}\" \"{pastaApp}\" /E /R:5 /W:1 /NFL /NDL /NJH /NJS /NP >nul")
            .AppendLine("if %ERRORLEVEL% GEQ 8 goto fim")
            .AppendLine($"rd /s /q \"{pastaNova}\"")
            .AppendLine(":fim")
            .AppendLine($"start \"\" \"{Path.Combine(pastaApp, exe)}\"")
            .AppendLine("(goto) 2>nul & del \"%~f0\"")
            .ToString();

    /// <summary>Deixa a troca agendada; o app deve fechar logo depois.</summary>
    public static void Agendar(string pastaNova)
    {
        var exe = Path.GetFileName(Environment.ProcessPath) ?? "CataCarnica.exe";
        var cmd = Path.Combine(Path.GetTempPath(), $"cc-atualizar-{Environment.ProcessId}.cmd");
        File.WriteAllText(cmd, Script(pastaNova, PastaDoApp, Environment.ProcessId, exe), new UTF8Encoding(false));
        using var _ = Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "cmd.exe"), $"/c \"{cmd}\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetTempPath(),
        });
    }
}
