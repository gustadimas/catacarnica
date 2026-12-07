using System.Diagnostics;
using System.Runtime.Versioning;

namespace CataCarnica.Windows.Sistema;

/// <summary>
/// O app abre como administrador sem perguntar (tarefa agendada). Por isso o .exe tem de ficar numa pasta onde só
/// administrador grava: senão um programa comum troca o .exe e ganha administrador no próximo login (revisão de
/// segurança, 03/12). Desde 07/12 o próprio .exe, aberto fora dessa pasta, é o instalador (<see cref="Instalador"/>).
/// </summary>
[SupportedOSPlatform("windows")]
public static class Instalacao
{
    public static string Pasta => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "CataCarniça");

    public static string Exe => Path.Combine(Pasta, "CataCarnica.exe");

    public static bool RodandoInstalado(string? exeAtual) =>
        exeAtual is not null && string.Equals(Path.GetFullPath(exeAtual), Path.GetFullPath(Exe), StringComparison.OrdinalIgnoreCase);

    /// <summary>Versão de um .exe (0.1.N), pelo cabeçalho do arquivo.</summary>
    public static Version? VersaoDo(string exe)
    {
        try
        {
            var v = FileVersionInfo.GetVersionInfo(exe);
            return new Version(v.FileMajorPart, v.FileMinorPart, v.FileBuildPart);
        }
        catch (Exception ex) when (ex is FileNotFoundException or ArgumentException)
        {
            return null;
        }
    }
}
