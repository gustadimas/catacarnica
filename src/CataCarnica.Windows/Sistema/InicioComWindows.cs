using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security;
using System.Security.Principal;
using Microsoft.Win32;

namespace CataCarnica.Windows.Sistema;

/// <summary>
/// O CataCarniça abre como administrador (decisão do Dev, 03/12). Para não aparecer a pergunta do Windows:
/// "Começar com o Windows" é uma tarefa agendada no logon com privilégio máximo, e o atalho do Menu Iniciar roda
/// outra tarefa (sem gatilho) que abre o app. Numa conta comum (sem administrador), usa a chave Run como antes.
/// </summary>
[SupportedOSPlatform("windows")]
public static class InicioComWindows
{
    public const string Argumento = "--bandeja";
    public const string TarefaInicio = "CataCarniça";
    public const string TarefaAbrir = "CataCarniça (abrir)";
    private const string ChaveRun = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string NomeRun = "CataCarnica";

    public static string Atalho => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "CataCarniça.lnk");

    /// <summary>Liga ou desliga. Tudo é regravado com o caminho atual do .exe (se ele mudar de pasta, continua certo).</summary>
    public static void Aplicar(bool ligar, string exe)
    {
        if (!AbridorWindows.EhAdministrador())
        {
            Run(ligar, exe);
            return;
        }

        Run(false, exe); // a chave Run não abre app que pede administrador: troca pela tarefa
        try
        {
            Registrar(TarefaAbrir, exe, string.Empty, logon: false);
            if (ligar)
            {
                Registrar(TarefaInicio, exe, Argumento, logon: true);
            }
            else
            {
                Remover(TarefaInicio);
            }

            CriarAtalho(exe);
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or IOException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
        {
            Run(ligar, exe); // sem o Agendador, ao menos a chave Run
        }
    }

    private static void Run(bool ligar, string exe)
    {
        try
        {
            using var k = Registry.CurrentUser.CreateSubKey(ChaveRun, writable: true);
            if (ligar)
            {
                var valor = $"\"{exe}\" {Argumento}";
                if (k.GetValue(NomeRun) as string != valor)
                {
                    k.SetValue(NomeRun, valor, RegistryValueKind.String);
                }
            }
            else
            {
                k.DeleteValue(NomeRun, throwOnMissingValue: false);
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or SecurityException)
        {
        }
    }

    internal static string Xml(string usuario, string exe, string argumentos, bool logon) =>
        $"""
        <?xml version="1.0" encoding="UTF-16"?>
        <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
          <RegistrationInfo>
            <Author>CataCarniça</Author>
            <Description>{(logon ? "Abre o CataCarniça perto do relógio quando você entra no Windows (proteção em tempo real)." : "Abre o CataCarniça pelo atalho do Menu Iniciar, já como administrador.")}</Description>
          </RegistrationInfo>
          {(logon ? $"<Triggers><LogonTrigger><Enabled>true</Enabled><UserId>{SecurityElement.Escape(usuario)}</UserId><Delay>PT10S</Delay></LogonTrigger></Triggers>" : "<Triggers />")}
          <Principals>
            <Principal id="Author">
              <UserId>{SecurityElement.Escape(usuario)}</UserId>
              <LogonType>InteractiveToken</LogonType>
              <RunLevel>HighestAvailable</RunLevel>
            </Principal>
          </Principals>
          <Settings>
            <MultipleInstancesPolicy>Parallel</MultipleInstancesPolicy>
            <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
            <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
            <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
            <Priority>4</Priority>
            <AllowStartOnDemand>true</AllowStartOnDemand>
            <Enabled>true</Enabled>
          </Settings>
          <Actions Context="Author">
            <Exec>
              <Command>{SecurityElement.Escape(exe)}</Command>
              {(argumentos.Length > 0 ? $"<Arguments>{SecurityElement.Escape(argumentos)}</Arguments>" : string.Empty)}
            </Exec>
          </Actions>
        </Task>
        """;

    private static dynamic Pasta()
    {
        var tipo = Type.GetTypeFromProgID("Schedule.Service") ?? throw new IOException("Agendador de Tarefas indisponível.");
        dynamic servico = Activator.CreateInstance(tipo)!;
        servico.Connect();
        return servico.GetFolder("\\");
    }

    private static void Registrar(string nome, string exe, string argumentos, bool logon)
    {
        var usuario = WindowsIdentity.GetCurrent().Name;
        Pasta().RegisterTask(nome, Xml(usuario, exe, argumentos, logon), 6 /* criar ou atualizar */, null, null, 3 /* token interativo */, null);
    }

    private static void Remover(string nome)
    {
        try
        {
            Pasta().DeleteTask(nome, 0);
        }
        catch (COMException)
        {
            // não existia
        }
    }

    /// <summary>Atalho na Área de Trabalho (instalador), igual ao do Menu Iniciar.</summary>
    public static string AtalhoAreaDeTrabalho => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "CataCarniça.lnk");

    public static void CriarAtalhoAreaDeTrabalho(string exe) => CriarAtalho(exe, AtalhoAreaDeTrabalho);

    /// <summary>Desinstalar: tira as duas tarefas, a chave Run, os dois atalhos e o item do botão direito.</summary>
    public static void RemoverTudo()
    {
        Run(false, string.Empty);
        MenuVerificar.Remover();
        try
        {
            Remover(TarefaInicio);
            Remover(TarefaAbrir);
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or IOException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
        {
            // sem o Agendador: nada para tirar
        }

        foreach (var a in new[] { Atalho, AtalhoAreaDeTrabalho })
        {
            try
            {
                File.Delete(a);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    /// <summary>Atalho no Menu Iniciar que abre pela tarefa (sem a pergunta do Windows).</summary>
    private static void CriarAtalho(string exe) => CriarAtalho(exe, Atalho);

    private static void CriarAtalho(string exe, string onde)
    {
        var tipo = Type.GetTypeFromProgID("WScript.Shell");
        if (tipo is null)
        {
            return;
        }

        dynamic shell = Activator.CreateInstance(tipo)!;
        dynamic a = shell.CreateShortcut(onde);
        a.TargetPath = Path.Combine(Environment.SystemDirectory, "schtasks.exe");
        a.Arguments = $"/run /tn \"{TarefaAbrir}\"";
        a.IconLocation = exe + ",0";
        a.WindowStyle = 7; // minimizado: a janelinha do schtasks não aparece
        a.Description = "CataCarniça";
        a.Save();
    }
}
