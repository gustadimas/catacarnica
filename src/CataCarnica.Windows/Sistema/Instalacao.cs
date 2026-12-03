using System.Diagnostics;
using System.Runtime.Versioning;

namespace CataCarnica.Windows.Sistema;

public enum ResultadoInstalacao
{
    /// <summary>Já está rodando da pasta instalada (ou não dá para instalar): segue normalmente.</summary>
    Seguir,

    /// <summary>Abriu a cópia instalada; este processo deve fechar.</summary>
    AbriuInstalado,
}

/// <summary>
/// O app abre como administrador sem perguntar (tarefa agendada). Por isso o .exe tem de ficar numa pasta onde só
/// administrador grava: senão um programa comum troca o .exe e ganha administrador no próximo login (revisão de
/// segurança, 03/12). Na primeira vez, o app se copia para Arquivos de Programas e passa a abrir dali; a cópia
/// original fica onde está (nada é apagado nem movido) e, se for aberta, só abre a instalada.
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

    /// <summary>
    /// Chamado no começo do app (só no .exe único e como administrador). Instala ou atualiza a cópia de Arquivos de
    /// Programas quando a atual é mais nova e repassa os argumentos para ela.
    /// </summary>
    public static ResultadoInstalacao Garantir(string exeAtual, Version versaoAtual, IReadOnlyList<string> args, Action<string> registrar)
    {
        ArgumentNullException.ThrowIfNull(versaoAtual);
        ArgumentNullException.ThrowIfNull(registrar);
        if (RodandoInstalado(exeAtual) || !AbridorWindows.EhAdministrador())
        {
            return ResultadoInstalacao.Seguir;
        }

        try
        {
            var instalada = File.Exists(Exe) ? VersaoDo(Exe) : null;
            if (instalada is null || instalada < versaoAtual)
            {
                Directory.CreateDirectory(Pasta); // herda as permissões de Arquivos de Programas (só administrador grava)
                var temp = Exe + ".novo";
                File.Copy(exeAtual, temp, overwrite: true);
                File.Move(temp, Exe, overwrite: true);
                registrar($"Instalado em Arquivos de Programas (versão {versaoAtual.ToString(3)}; antes: {instalada?.ToString(3) ?? "nenhuma"})");
            }

            using var p = Process.Start(new ProcessStartInfo(Exe)
            {
                UseShellExecute = false,
                WorkingDirectory = Pasta,
                Arguments = string.Join(' ', args.Select(a => a.Contains(' ', StringComparison.Ordinal) ? $"\"{a}\"" : a)),
            });
            registrar("Aberta a cópia de Arquivos de Programas; esta cópia fecha");
            return ResultadoInstalacao.AbriuInstalado;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            // Em uso (a instalada está aberta) ou sem permissão: segue desta pasta e tenta de novo na próxima vez.
            registrar("Não deu para instalar em Arquivos de Programas agora: " + ex.Message);
            return ResultadoInstalacao.Seguir;
        }
    }
}
