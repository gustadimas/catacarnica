using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Runtime.InteropServices;
using CataCarnica.Core.Jogos;
using CataCarnica.Core.Scanning.Programas;
using CataCarnica.Core.Scanning.Proprio;
using Microsoft.Win32;

namespace CataCarnica.Windows.Seguranca.Programas;

/// <summary>Programas abertos lidos agora: os que deu para ver e quantos não deu (sem permissão).</summary>
public sealed record LeituraProcessos(IReadOnlyList<ProcessoAberto> Processos, int NaoDeuParaVer)
{
    /// <summary>Processos protegidos do Windows (System, csrss...): contam na linha "programas do Windows".</summary>
    public int DoSistema { get; init; }
}

/// <summary>
/// Lê programas abertos (caminho, janela, uso do processador, conexões TCP), programas instalados e o que abre com o Windows.
/// Só lê; nada é mudado aqui.
/// </summary>
public static partial class ColetorProgramas
{
    // Processos protegidos do próprio Windows: nunca dá para ler sem ser o sistema, e isso não é sinal de nada.
    private static readonly HashSet<string> Protegidos = new(StringComparer.OrdinalIgnoreCase)
    {
        "Idle", "System", "Registry", "smss", "csrss", "wininit", "services", "lsass", "LsaIso", "MemCompression", "Secure System", "vmmem", "vmmemWSL",
        "MsMpEng", "NisSrv", "SecurityHealthService", "audiodg", "sgrmbroker", "MpDefenderCoreService",
    };

    private const uint ProcessQueryLimitedInformation = 0x1000;

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial nint OpenProcess(uint acesso, [MarshalAs(UnmanagedType.Bool)] bool herdar, int pid);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(nint h);

    [LibraryImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool QueryFullProcessImageName(nint h, uint flags, char* nome, ref int tamanho);

    [LibraryImport("iphlpapi.dll")]
    private static partial uint GetExtendedTcpTable(nint tabela, ref int tamanho, [MarshalAs(UnmanagedType.Bool)] bool ordenar, int familia, int classe, uint reservado);

    private delegate bool EnumJanelas(nint janela, nint param);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumJanelas cb, nint param);

    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(nint janela, out int pid);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindowVisible(nint janela);

    /// <summary>Caminho do .exe de um processo (funciona sem administrador para quase todos), ou nulo.</summary>
    public static unsafe string? CaminhoDoProcesso(int pid)
    {
        var h = OpenProcess(ProcessQueryLimitedInformation, false, pid);
        if (h == 0)
        {
            return null;
        }

        try
        {
            var buf = stackalloc char[1024];
            var n = 1024;
            return QueryFullProcessImageName(h, 0, buf, ref n) ? new string(buf, 0, n) : null;
        }
        finally
        {
            CloseHandle(h);
        }
    }

    /// <summary>Lê os processos; mede o processador por 1 segundo para achar quem gasta muito escondido.</summary>
    public static async Task<LeituraProcessos> ProcessosAsync(CancellationToken ct)
    {
        var lista = Process.GetProcesses();
        try
        {
            var antes = new Dictionary<int, TimeSpan>();
            foreach (var p in lista)
            {
                try
                {
                    antes[p.Id] = p.TotalProcessorTime;
                }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException)
                {
                }
            }

            var relogio = Stopwatch.StartNew();
            await Task.Delay(1000, ct).ConfigureAwait(false);
            var parede = relogio.Elapsed.TotalMilliseconds * Environment.ProcessorCount;
            var janelas = PidsComJanela();
            var conexoes = Conexoes();
            var saida = new List<ProcessoAberto>();
            var naoDeu = 0;
            var doSistema = 0;
            foreach (var p in lista)
            {
                ct.ThrowIfCancellationRequested();
                if (p.Id is 0 or 4 || p.Id == Environment.ProcessId)
                {
                    continue;
                }

                string nome;
                try
                {
                    nome = p.ProcessName;
                }
                catch (InvalidOperationException)
                {
                    continue; // fechou durante a leitura
                }

                var caminho = CaminhoDoProcesso(p.Id);
                if (caminho is null)
                {
                    if (!Protegidos.Contains(nome))
                    {
                        naoDeu++;
                    }
                    else
                    {
                        doSistema++;
                    }

                    continue;
                }

                double cpu = 0;
                try
                {
                    if (antes.TryGetValue(p.Id, out var t0))
                    {
                        cpu = Math.Clamp((p.TotalProcessorTime - t0).TotalMilliseconds / parede * 100, 0, 100);
                    }
                }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException)
                {
                }

                long memoria = 0;
                try
                {
                    memoria = p.WorkingSet64;
                }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException)
                {
                }

                saida.Add(new ProcessoAberto(p.Id, nome, caminho, janelas.Contains(p.Id), cpu,
                    conexoes.TryGetValue(p.Id, out var r) ? r : []) { Memoria = memoria });
            }

            return new LeituraProcessos(saida, naoDeu) { DoSistema = doSistema };
        }
        finally
        {
            foreach (var p in lista)
            {
                p.Dispose();
            }
        }
    }

    private static HashSet<int> PidsComJanela()
    {
        var pids = new HashSet<int>();
        EnumWindows((j, _) =>
        {
            if (IsWindowVisible(j) && GetWindowThreadProcessId(j, out var pid) != 0)
            {
                pids.Add(pid);
            }

            return true;
        }, 0);
        return pids;
    }

    /// <summary>Conexões TCP (estabelecidas ou tentando) por processo, como "ip:porta" remoto.</summary>
    public static Dictionary<int, List<string>> Conexoes()
    {
        var mapa = new Dictionary<int, List<string>>();
        void Add(int pid, string remoto)
        {
            if (!mapa.TryGetValue(pid, out var l))
            {
                mapa[pid] = l = [];
            }

            if (!l.Contains(remoto))
            {
                l.Add(remoto);
            }
        }

        foreach (var (familia, tamanhoLinha) in new[] { (2, 24), (23, 56) })
        {
            var tamanho = 0;
            _ = GetExtendedTcpTable(0, ref tamanho, false, familia, 5, 0);
            if (tamanho <= 0)
            {
                continue;
            }

            var buf = Marshal.AllocHGlobal(tamanho);
            try
            {
                if (GetExtendedTcpTable(buf, ref tamanho, false, familia, 5, 0) != 0)
                {
                    continue;
                }

                var n = Marshal.ReadInt32(buf);
                for (var i = 0; i < n; i++)
                {
                    var linha = buf + 4 + (i * tamanhoLinha);
                    if (familia == 2)
                    {
                        var estado = Marshal.ReadInt32(linha);
                        if (estado is not (3 or 5))
                        {
                            continue;
                        }

                        var ip = new IPAddress((uint)Marshal.ReadInt32(linha + 12));
                        var porta = Porta(Marshal.ReadInt32(linha + 16));
                        Add(Marshal.ReadInt32(linha + 20), $"{ip}:{porta}");
                    }
                    else
                    {
                        var estado = Marshal.ReadInt32(linha + 48);
                        if (estado is not (3 or 5))
                        {
                            continue;
                        }

                        var bytes = new byte[16];
                        Marshal.Copy(linha + 24, bytes, 0, 16);
                        var ip = new IPAddress(bytes);
                        var porta = Porta(Marshal.ReadInt32(linha + 44));
                        Add(Marshal.ReadInt32(linha + 52), ip.IsIPv4MappedToIPv6 ? $"{ip.MapToIPv4()}:{porta}" : $"[{ip}]:{porta}");
                    }
                }
            }
            finally
            {
                Marshal.FreeHGlobal(buf);
            }
        }

        return mapa;
    }

    private static int Porta(int bruto) => ((bruto & 0xFF) << 8) | ((bruto >> 8) & 0xFF);

    // ---------------- Instalados ----------------

    private const string Desinstalar = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";

    public static IReadOnlyList<ProgramaInstalado> Instalados()
    {
        var saida = new List<ProgramaInstalado>();
        var vistos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (hive, view, rotulo) in new[] { (RegistryHive.LocalMachine, RegistryView.Registry64, "HKLM64"), (RegistryHive.LocalMachine, RegistryView.Registry32, "HKLM32"), (RegistryHive.CurrentUser, RegistryView.Default, "HKCU") })
        {
            try
            {
                using var raiz = RegistryKey.OpenBaseKey(hive, view);
                using var k = raiz.OpenSubKey(Desinstalar);
                if (k is null)
                {
                    continue;
                }

                foreach (var nome in k.GetSubKeyNames())
                {
                    using var s = k.OpenSubKey(nome);
                    if (s?.GetValue("DisplayName") is not string exibido || string.IsNullOrWhiteSpace(exibido)
                        || s.GetValue("SystemComponent") is int sc && sc == 1 || s.GetValue("ParentKeyName") is string)
                    {
                        continue;
                    }

                    var editor = s.GetValue("Publisher") as string;
                    if (!vistos.Add(exibido + "|" + editor))
                    {
                        continue;
                    }

                    var icone = (s.GetValue("DisplayIcon") as string)?.Split(',')[0].Trim('"');
                    saida.Add(new ProgramaInstalado($"{rotulo}|{nome}", exibido.Trim(), editor?.Trim(), (s.GetValue("InstallLocation") as string)?.Trim('"', ' '),
                        s.GetValue("UninstallString") as string, hive == RegistryHive.CurrentUser, icone));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
            }
        }

        return saida;
    }

    /// <summary>A chave de desinstalação ainda existe? (depois do desinstalador)</summary>
    public static bool AindaInstalado(ProgramaInstalado p)
    {
        var partes = p.Id.Split('|', 2);
        var (hive, view) = partes[0] switch
        {
            "HKLM64" => (RegistryHive.LocalMachine, RegistryView.Registry64),
            "HKLM32" => (RegistryHive.LocalMachine, RegistryView.Registry32),
            _ => (RegistryHive.CurrentUser, RegistryView.Default),
        };
        try
        {
            using var raiz = RegistryKey.OpenBaseKey(hive, view);
            using var k = raiz.OpenSubKey(Desinstalar + "\\" + partes[1]);
            return k is not null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return true;
        }
    }

    // ---------------- Inicialização ----------------

    internal const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
    internal const string RunOnce = @"Software\Microsoft\Windows\CurrentVersion\RunOnce";
    private const string Aprovados = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved";

    public static IReadOnlyList<ItemInicializacao> Inicializacao()
    {
        var saida = new List<ItemInicializacao>();
        Registro(saida);
        Pastas(saida);
        Tarefas(saida);
        Servicos(saida);
        return saida;
    }

    internal static (RegistryHive Hive, RegistryView View) Hive(string rotulo) => rotulo switch
    {
        "HKLM64" => (RegistryHive.LocalMachine, RegistryView.Registry64),
        "HKLM32" => (RegistryHive.LocalMachine, RegistryView.Registry32),
        _ => (RegistryHive.CurrentUser, RegistryView.Default),
    };

    private static void Registro(List<ItemInicializacao> saida)
    {
        foreach (var rotulo in new[] { "HKCU", "HKLM64", "HKLM32" })
        {
            var (hive, view) = Hive(rotulo);
            foreach (var chave in new[] { Run, RunOnce })
            {
                try
                {
                    using var raiz = RegistryKey.OpenBaseKey(hive, view);
                    using var k = raiz.OpenSubKey(chave);
                    if (k is null)
                    {
                        continue;
                    }

                    var desligados = Desligados(raiz, rotulo == "HKLM32" ? "Run32" : "Run");
                    foreach (var nome in k.GetValueNames())
                    {
                        if (k.GetValue(nome) is not string cmd || string.IsNullOrWhiteSpace(cmd) || desligados.Contains(nome))
                        {
                            continue;
                        }

                        saida.Add(new ItemInicializacao($"reg|{rotulo}|{chave}|{nome}", TipoInicializacao.Registro, nome.Length == 0 ? "(padrão)" : nome, cmd,
                            Exe(cmd), $@"{(hive == RegistryHive.CurrentUser ? "HKCU" : "HKLM")}\{chave}", nome, hive == RegistryHive.LocalMachine));
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
                {
                }
            }
        }
    }

    /// <summary>Itens desligados pelo Gerenciador de Tarefas (StartupApproved: primeiro byte ímpar = desligado).</summary>
    private static HashSet<string> Desligados(RegistryKey raiz, string sub)
    {
        var s = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using var k = raiz.OpenSubKey(Aprovados + "\\" + sub);
        if (k is null)
        {
            return s;
        }

        foreach (var n in k.GetValueNames())
        {
            if (k.GetValue(n) is byte[] { Length: > 0 } b && (b[0] & 1) == 1)
            {
                s.Add(n);
            }
        }

        return s;
    }

    private static void Pastas(List<ItemInicializacao> saida)
    {
        foreach (var (pasta, maquina) in new[] { (Environment.GetFolderPath(Environment.SpecialFolder.Startup), false), (Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), true) })
        {
            if (string.IsNullOrEmpty(pasta) || !Directory.Exists(pasta))
            {
                continue;
            }

            try
            {
                foreach (var f in Directory.EnumerateFiles(pasta))
                {
                    var nome = Path.GetFileName(f);
                    if (nome.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    string comando = f;
                    string? exe = f;
                    if (f.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
                    {
                        try
                        {
                            var info = new FileInfo(f).Length <= 1 << 20 ? HeuristicaLnk.Ler(File.ReadAllBytes(f)) : null;
                            if (info?.Alvo is { } alvo)
                            {
                                comando = (alvo.Contains(' ', StringComparison.Ordinal) ? $"\"{alvo}\"" : alvo) + (info.Argumentos is { Length: > 0 } a ? " " + a : string.Empty);
                                exe = Exe(comando);
                            }
                        }
                        catch (IOException)
                        {
                        }
                    }

                    saida.Add(new ItemInicializacao("pasta|" + f, TipoInicializacao.PastaInicializar, Path.GetFileNameWithoutExtension(f), comando, exe, f, null, maquina));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    private static void Tarefas(List<ItemInicializacao> saida)
    {
        try
        {
            if (Type.GetTypeFromProgID("Schedule.Service") is not { } tipo)
            {
                return;
            }

            dynamic servico = Activator.CreateInstance(tipo)!;
            servico.Connect();
            Pasta(servico.GetFolder("\\"), saida, 0);
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException or InvalidCastException)
        {
        }
    }

    private static void Pasta(dynamic pasta, List<ItemInicializacao> saida, int nivel)
    {
        string caminho = pasta.Path;
        if (caminho.StartsWith(@"\Microsoft", StringComparison.OrdinalIgnoreCase) || nivel > 6)
        {
            return;
        }

        try
        {
            foreach (dynamic t in pasta.GetTasks(1))
            {
                try
                {
                    if (!(bool)t.Enabled)
                    {
                        continue;
                    }

                    foreach (dynamic a in t.Definition.Actions)
                    {
                        if ((int)a.Type != 0)
                        {
                            continue;
                        }

                        string cmd = a.Path ?? string.Empty;
                        string args = a.Arguments ?? string.Empty;
                        var linha = (cmd.Contains(' ', StringComparison.Ordinal) && !cmd.StartsWith('"') ? $"\"{cmd}\"" : cmd) + (args.Length > 0 ? " " + args : string.Empty);
                        string nome = t.Name;
                        string id = t.Path;
                        saida.Add(new ItemInicializacao("tarefa|" + id, TipoInicializacao.Tarefa, nome, linha, Exe(linha), id));
                        break;
                    }
                }
                catch (Exception ex) when (ex is COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException or InvalidCastException)
                {
                }
            }

            foreach (dynamic f in pasta.GetFolders(0))
            {
                Pasta(f, saida, nivel + 1);
            }
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
        {
        }
    }

    private static void Servicos(List<ItemInicializacao> saida)
    {
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services");
            if (k is null)
            {
                return;
            }

            foreach (var nome in k.GetSubKeyNames())
            {
                try
                {
                    using var s = k.OpenSubKey(nome);
                    if (s is null || s.GetValue("Start") is not int inicio || inicio != 2 || s.GetValue("Type") is not int tipo || (tipo & 0x30) == 0
                        || s.GetValue("ImagePath") is not string imagem || string.IsNullOrWhiteSpace(imagem))
                    {
                        continue;
                    }

                    var cmd = Normalizar(imagem, windows);
                    var exe = Exe(cmd);
                    if (exe is not null && CaminhoWin.Arquivo(exe).Equals("svchost.exe", StringComparison.OrdinalIgnoreCase))
                    {
                        using var p = s.OpenSubKey("Parameters");
                        exe = p?.GetValue("ServiceDll") is string dll ? Normalizar(dll, windows) : exe;
                    }

                    if (exe is null || AmbientePastas.Dentro(exe, windows))
                    {
                        continue; // programas do próprio Windows ficam de fora (vírus na pasta do Windows aparece nos programas abertos)
                    }

                    var exibido = s.GetValue("DisplayName") as string;
                    saida.Add(new ItemInicializacao("servico|" + nome, TipoInicializacao.Servico, exibido is { Length: > 0 } && !exibido.StartsWith('@') ? exibido : nome, cmd, exe, nome, null, true));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
                {
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
        }
    }

    private static string Normalizar(string imagem, string windows)
    {
        var s = Environment.ExpandEnvironmentVariables(imagem.Trim());
        if (s.StartsWith(@"\??\", StringComparison.Ordinal))
        {
            s = s[4..];
        }

        if (s.StartsWith(@"\SystemRoot\", StringComparison.OrdinalIgnoreCase))
        {
            s = windows + s[11..];
        }
        else if (s.StartsWith(@"system32\", StringComparison.OrdinalIgnoreCase))
        {
            s = Path.Combine(windows, s);
        }

        return s;
    }

    /// <summary>O arquivo que tem o código (o .exe, a DLL do rundll32 ou o script), com variáveis expandidas.</summary>
    public static string? Exe(string comando)
    {
        var l = ComandoWin.Ler(comando, Environment.ExpandEnvironmentVariables, File.Exists);
        var alvo = l.Alvo ?? l.Exe;
        if (string.IsNullOrWhiteSpace(alvo))
        {
            return null;
        }

        if (!Path.IsPathRooted(alvo))
        {
            var sys = Path.Combine(Environment.SystemDirectory, alvo);
            alvo = File.Exists(sys) ? sys : File.Exists(sys + ".exe") ? sys + ".exe" : alvo;
        }

        return File.Exists(alvo) ? Path.GetFullPath(alvo) : null;
    }
}
