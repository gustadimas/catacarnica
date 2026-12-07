using System.Diagnostics;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace CataCarnica.Windows.Sistema;

public sealed record OpcoesInstalacao(bool IniciarComWindows, bool AtalhoAreaDeTrabalho);

public enum SituacaoInstalador
{
    /// <summary>Nenhuma cópia em Arquivos de Programas.</summary>
    Instalar,

    /// <summary>Tem uma cópia mais velha: o instalador atualiza.</summary>
    Atualizar,

    MesmaVersao,

    VersaoMaisNova,
}

/// <summary>
/// Instalador próprio (DESIGN.md 07/12, estados.md §7): o mesmo .exe, aberto fora de Arquivos de Programas, mostra o
/// instalador; aberto com <see cref="ArgumentoDesinstalar"/>, desinstala. Quem já tem o app atualiza por dentro dele,
/// e o app se registra sozinho em "Aplicativos instalados" (<see cref="Registrar"/>). Sem código de terceiros.
/// </summary>
[SupportedOSPlatform("windows")]
public static class Instalador
{
    public const string ArgumentoDesinstalar = "--desinstalar";
    public const string ChaveDesinstalar = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\CataCarnica";
    private const long Folga = 20L << 20;

    public static (SituacaoInstalador Situacao, Version? Instalada) Situacao(Version atual)
    {
        ArgumentNullException.ThrowIfNull(atual);
        var instalada = File.Exists(Instalacao.Exe) ? Instalacao.VersaoDo(Instalacao.Exe) : null;
        return instalada switch
        {
            null => (SituacaoInstalador.Instalar, null),
            _ when instalada < atual => (SituacaoInstalador.Atualizar, instalada),
            _ when instalada == atual => (SituacaoInstalador.MesmaVersao, instalada),
            _ => (SituacaoInstalador.VersaoMaisNova, instalada),
        };
    }

    /// <summary>Quanto falta no disco para instalar (null: cabe).</summary>
    public static long? Falta(string exeAtual)
    {
        try
        {
            var precisa = new FileInfo(exeAtual).Length + Folga;
            var livre = new DriveInfo(Path.GetPathRoot(Instalacao.Pasta)!).AvailableFreeSpace;
            return livre >= precisa ? null : precisa - livre;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Copia o .exe (com progresso), registra em "Aplicativos instalados" e cria tarefas e atalhos. Falhou: desfaz a cópia.</summary>
    public static void Instalar(string exeAtual, Version versao, OpcoesInstalacao op, IProgress<(int Pct, string Passo)>? progresso, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(op);
        var criouPasta = !Directory.Exists(Instalacao.Pasta);
        var temp = Instalacao.Exe + ".novo";
        try
        {
            Directory.CreateDirectory(Instalacao.Pasta); // herda as permissões de Arquivos de Programas (só administrador grava)
            using (var de = new FileStream(exeAtual, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var para = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                var buf = new byte[1 << 20];
                long feito = 0;
                int n;
                while ((n = de.Read(buf, 0, buf.Length)) > 0)
                {
                    ct.ThrowIfCancellationRequested();
                    para.Write(buf, 0, n);
                    feito += n;
                    progresso?.Report(((int)(feito * 90 / Math.Max(1, de.Length)), "Copiando arquivos…"));
                }
            }

            File.Move(temp, Instalacao.Exe, overwrite: true);
        }
        catch
        {
            TentarApagar(temp);
            if (criouPasta)
            {
                try
                {
                    Directory.Delete(Instalacao.Pasta, recursive: true);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
            }

            throw;
        }

        progresso?.Report((94, "Criando atalhos…"));
        Registrar(versao);
        InicioComWindows.Aplicar(op.IniciarComWindows, Instalacao.Exe);
        if (op.AtalhoAreaDeTrabalho)
        {
            InicioComWindows.CriarAtalhoAreaDeTrabalho(Instalacao.Exe);
        }

        progresso?.Report((100, "Pronto"));
    }

    /// <summary>Entrada em "Aplicativos instalados" (Configurações do Windows). Idempotente; atualiza a versão.</summary>
    public static bool Registrar(Version versao)
    {
        ArgumentNullException.ThrowIfNull(versao);
        try
        {
            using var k = Registry.LocalMachine.CreateSubKey(ChaveDesinstalar, writable: true);
            k.SetValue("DisplayName", "CataCarniça");
            k.SetValue("DisplayVersion", versao.ToString(3));
            k.SetValue("Publisher", "CataCarniça");
            k.SetValue("DisplayIcon", Instalacao.Exe + ",0");
            k.SetValue("InstallLocation", Instalacao.Pasta);
            k.SetValue("UninstallString", $"\"{Instalacao.Exe}\" {ArgumentoDesinstalar}");
            k.SetValue("NoModify", 1, RegistryValueKind.DWord);
            k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            if (File.Exists(Instalacao.Exe))
            {
                k.SetValue("EstimatedSize", (int)(new FileInfo(Instalacao.Exe).Length / 1024), RegistryValueKind.DWord);
            }

            if (k.GetValue("InstallDate") is null)
            {
                k.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture));
            }

            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            return false;
        }
    }

    /// <summary>Abre a cópia instalada (este processo já é administrador; a filha herda).</summary>
    public static void Abrir()
    {
        using var p = Process.Start(new ProcessStartInfo(Instalacao.Exe) { UseShellExecute = false, WorkingDirectory = Instalacao.Pasta });
    }

    // ───────── Desinstalar ─────────

    private static IEnumerable<Process> OutrosAbertos()
    {
        var eu = Environment.ProcessId;
        return Process.GetProcessesByName("CataCarnica").Where(p => p.Id != eu);
    }

    /// <summary>O app está aberto em outra conta do Windows (aí não dá para fechar daqui).</summary>
    public static bool AbertoEmOutraConta()
    {
        var sessao = Process.GetCurrentProcess().SessionId;
        var outros = OutrosAbertos().ToList();
        var r = outros.Any(p => p.SessionId != sessao);
        outros.ForEach(p => p.Dispose());
        return r;
    }

    /// <summary>Fecha o app aberto nesta conta (atualizar pelo instalador ou desinstalar: o .exe não pode estar em uso).</summary>
    public static void FecharAbertos()
    {
        foreach (var p in OutrosAbertos())
        {
            using (p)
            {
                try
                {
                    p.Kill();
                    p.WaitForExit(5000);
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                }
            }
        }
    }

    /// <summary>Desinstala: fecha o app, tira tarefas, atalhos e a entrada do Windows, apaga os dados se pedido e a pasta do programa.</summary>
    public static void Desinstalar(bool manterDados, string pastaDados, IProgress<(int Pct, string Passo)>? progresso)
    {
        progresso?.Report((10, "Fechando o CataCarniça…"));
        FecharAbertos();
        progresso?.Report((40, "Tirando atalhos e o início com o Windows…"));
        InicioComWindows.RemoverTudo();
        try
        {
            Registry.LocalMachine.DeleteSubKeyTree(ChaveDesinstalar, throwOnMissingSubKey: false);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
        }

        if (!manterDados)
        {
            progresso?.Report((70, "Apagando histórico e arquivos postos de lado…"));
            try
            {
                Directory.Delete(pastaDados, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // o registro do app pode estar aberto por este processo: o resto já foi
            }
        }

        // Este processo roda de uma cópia temporária (ver CopiaParaDesinstalar), então a pasta do programa já está livre.
        progresso?.Report((90, "Removendo o programa…"));
        for (var i = 0; i < 5 && Directory.Exists(Instalacao.Pasta); i++)
        {
            try
            {
                Directory.Delete(Instalacao.Pasta, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(600); // o app recém-fechado ainda solta o .exe
            }
        }

        if (Directory.Exists(Instalacao.Pasta))
        {
            ApagarAoReiniciar(Instalacao.Exe);
            ApagarAoReiniciar(Instalacao.Pasta);
        }

        if (Environment.ProcessPath is { } eu && eu.StartsWith(Path.GetTempPath(), StringComparison.OrdinalIgnoreCase))
        {
            ApagarAoReiniciar(eu); // a cópia temporária some no próximo reinício
        }

        progresso?.Report((100, "Pronto"));
    }

    /// <summary>
    /// O .exe de Arquivos de Programas não se apaga enquanto roda: o desinstalador se copia para a pasta temporária e
    /// continua de lá. Devolve o caminho da cópia, ou null se já está rodando de fora da pasta do programa.
    /// </summary>
    public static string? CopiaParaDesinstalar(string exeAtual)
    {
        if (!Instalacao.RodandoInstalado(exeAtual))
        {
            return null;
        }

        var temp = Path.Combine(Path.GetTempPath(), $"CataCarnica-desinstalar-{Guid.NewGuid():N}.exe");
        File.Copy(exeAtual, temp);
        return temp;
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, EntryPoint = "MoveFileExW", SetLastError = true)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool MoveFileEx(string origem, string? destino, uint flags);

    private static void ApagarAoReiniciar(string caminho) => MoveFileEx(caminho, null, 0x4 /* MOVEFILE_DELAY_UNTIL_REBOOT */);

    // ───────── Cópias antigas ─────────

    /// <summary>
    /// Cópias do app fora de Arquivos de Programas (ex.: E:\Misc Projects\catacarnica\CataCarnica.exe) e instaladores
    /// esquecidos em Downloads/Área de Trabalho. Só procura em lugares prováveis; nada é apagado sem o clique da pessoa.
    /// </summary>
    public static IReadOnlyList<string> CopiasAntigas()
    {
        var achados = new List<string>();
        void Olhar(string pasta)
        {
            try
            {
                achados.AddRange(Directory.EnumerateFiles(pasta, "CataCarnica*.exe")
                    .Where(f => !string.Equals(Path.GetFullPath(f), Path.GetFullPath(Instalacao.Exe), StringComparison.OrdinalIgnoreCase)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
            }
        }

        var perfil = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        Olhar(Path.Combine(perfil, "Downloads"));
        Olhar(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
        Olhar(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
        var opcoes = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 1, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System };
        foreach (var d in DriveInfo.GetDrives().Where(d => d is { DriveType: DriveType.Fixed, IsReady: true }))
        {
            try
            {
                foreach (var pasta in Directory.EnumerateDirectories(d.RootDirectory.FullName, "*", opcoes)
                    .Where(p => Path.GetFileName(p).Contains("catacarnica", StringComparison.OrdinalIgnoreCase)
                                && !p.StartsWith(Instalacao.Pasta, StringComparison.OrdinalIgnoreCase)))
                {
                    Olhar(pasta);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }

        return [.. achados.Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    private static void TentarApagar(string arquivo)
    {
        try
        {
            File.Delete(arquivo);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
