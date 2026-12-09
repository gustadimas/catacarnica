using System.Diagnostics;
using System.Runtime.Versioning;
using CataCarnica.Core.Jogos;
using Microsoft.Win32;

namespace CataCarnica.Windows.Jogos;

/// <summary>
/// Acha os jogos instalados lendo só o que as lojas e o Windows deixam no disco e no registro
/// (Steam, Epic, Riot, EA, Ubisoft, Battle.net, GOG e jogos que o Xbox Game Bar já reconheceu). Nada é executado.
/// </summary>
[SupportedOSPlatform("windows")]
public static class DetectorJogos
{
    private const int MaxExes = 400;

    private static readonly string[] IgnorarNome =
    [
        "Redistributable", "Dedicated Server", "SDK", "Steamworks", "SteamVR", "Wallpaper Engine", "Proton", "Unreal Engine",
        "Battle.net", "EA app", "Ubisoft Connect", "GOG GALAXY", "Riot Client", "Soundtrack", "Benchmark",
    ];

    public static Task<IReadOnlyList<JogoInstalado>> ProcurarAsync(IEnumerable<string> adicionadosAMao, CancellationToken ct)
    {
        var manuais = adicionadosAMao.ToList();
        return Task.Run(() => Procurar(manuais), ct);
    }

    private static IReadOnlyList<JogoInstalado> Procurar(List<string> manuais)
    {
        var achados = new List<JogoInstalado>();
        Seguro(() => achados.AddRange(Steam()));
        Seguro(() => achados.AddRange(Epic()));
        Seguro(() => achados.AddRange(Riot()));
        Seguro(() => achados.AddRange(Desinstalacao()));
        Seguro(() => achados.AddRange(GameBar()));
        foreach (var exe in manuais.Where(File.Exists))
        {
            achados.Add(new JogoInstalado(NomeDoExe(exe), Loja.Manual, exe, Path.GetDirectoryName(exe)));
        }

        return MesclaJogos.Juntar(achados.Where(j => !IgnorarNome.Any(i => j.Nome.Contains(i, StringComparison.OrdinalIgnoreCase))));
    }

    private static void Seguro(Action a)
    {
        try
        {
            a();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException)
        {
            // Uma fonte que falha não derruba as outras.
        }
    }

    private static string? LerTexto(string caminho)
    {
        try
        {
            return File.Exists(caminho) ? File.ReadAllText(caminho) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Executável do jogo numa pasta: tabela de conhecidos, depois o mais parecido com o nome.</summary>
    public static string? ExeDaPasta(string pasta, string nome)
    {
        if (EscolhaExe.Conhecido(pasta) is { } c && File.Exists(c))
        {
            return c;
        }

        if (!Directory.Exists(pasta))
        {
            return null;
        }

        var exes = new List<(string, long)>();
        try
        {
            var opcoes = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 4, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
            foreach (var f in Directory.EnumerateFiles(pasta, "*.exe", opcoes))
            {
                exes.Add((f, new FileInfo(f).Length));
                if (exes.Count >= MaxExes)
                {
                    break;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        return EscolhaExe.Escolher(nome, exes);
    }

    private static IEnumerable<JogoInstalado> Steam()
    {
        using var k = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
        if (k?.GetValue("SteamPath") is not string raiz)
        {
            yield break;
        }

        raiz = raiz.Replace('/', '\\');
        var vdf = LerTexto(Path.Combine(raiz, "steamapps", "libraryfolders.vdf")) ?? string.Empty;
        var bibliotecas = LeitoresLojas.BibliotecasSteam(vdf).Append(raiz).Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (var bib in bibliotecas)
        {
            var apps = Path.Combine(bib, "steamapps");
            if (!Directory.Exists(apps))
            {
                continue;
            }

            foreach (var acf in Directory.EnumerateFiles(apps, "appmanifest_*.acf"))
            {
                if (LerTexto(acf) is not { } texto || LeitoresLojas.ManifestoSteam(texto) is not var (nome, dir))
                {
                    continue;
                }

                var pasta = Path.Combine(apps, "common", dir);
                if (Directory.Exists(pasta))
                {
                    var id = Path.GetFileNameWithoutExtension(acf)["appmanifest_".Length..];
                    yield return new JogoInstalado(nome, Loja.Steam, ExeDaPasta(pasta, nome), pasta) { IdLoja = id };
                }
            }
        }
    }

    private static IEnumerable<JogoInstalado> Epic()
    {
        var pasta = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Epic\EpicGamesLauncher\Data\Manifests");
        if (!Directory.Exists(pasta))
        {
            yield break;
        }

        foreach (var item in Directory.EnumerateFiles(pasta, "*.item"))
        {
            if (LerTexto(item) is not { } json || LeitoresLojas.ManifestoEpic(json) is not var (nome, dir, exeRel) || !Directory.Exists(dir))
            {
                continue;
            }

            var exe = EscolhaExe.Conhecido(dir) is { } c && File.Exists(c) ? c
                : exeRel is not null && File.Exists(Path.Combine(dir, exeRel.Replace('/', '\\'))) ? Path.Combine(dir, exeRel.Replace('/', '\\'))
                : ExeDaPasta(dir, nome);
            yield return new JogoInstalado(nome, Loja.Epic, exe, dir);
        }
    }

    private static IEnumerable<JogoInstalado> Riot()
    {
        var meta = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Riot Games\Metadata");
        var achados = new List<(string Nome, string Pasta)>();
        if (Directory.Exists(meta))
        {
            foreach (var yaml in Directory.EnumerateFiles(meta, "*.product_settings.yaml", SearchOption.AllDirectories))
            {
                var produto = Path.GetFileName(yaml);
                var nome = produto.StartsWith("valorant", StringComparison.OrdinalIgnoreCase) ? "VALORANT"
                    : produto.StartsWith("league_of_legends", StringComparison.OrdinalIgnoreCase) ? "League of Legends"
                    : null;
                if (nome is not null && LerTexto(yaml) is { } t && LeitoresLojas.PastaRiot(t) is { } p && Directory.Exists(p))
                {
                    achados.Add((nome, p));
                }
            }
        }

        foreach (var d in DriveInfo.GetDrives().Where(d => d is { DriveType: DriveType.Fixed, IsReady: true }))
        {
            var v = Path.Combine(d.RootDirectory.FullName, @"Riot Games\VALORANT\live");
            if (Directory.Exists(v))
            {
                achados.Add(("VALORANT", v));
            }

            var l = Path.Combine(d.RootDirectory.FullName, @"Riot Games\League of Legends");
            if (Directory.Exists(l))
            {
                achados.Add(("League of Legends", l));
            }
        }

        foreach (var (nome, pasta) in achados.DistinctBy(a => a.Pasta, StringComparer.OrdinalIgnoreCase))
        {
            yield return new JogoInstalado(nome, Loja.Riot, EscolhaExe.Conhecido(pasta) is { } c && File.Exists(c) ? c : null, pasta);
        }
    }

    private static readonly (string Editora, Loja Loja)[] Editoras =
    [
        ("Electronic Arts", Loja.EA), ("Ubisoft", Loja.Ubisoft), ("Blizzard", Loja.BattleNet), ("GOG.com", Loja.GOG),
    ];

    private static IEnumerable<JogoInstalado> Desinstalacao()
    {
        var bases = new[]
        {
            (RegistryHive.LocalMachine, RegistryView.Registry64), (RegistryHive.LocalMachine, RegistryView.Registry32), (RegistryHive.CurrentUser, RegistryView.Default),
        };
        foreach (var (hive, view) in bases)
        {
            using var raiz = RegistryKey.OpenBaseKey(hive, view);
            using var lista = raiz.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
            if (lista is null)
            {
                continue;
            }

            foreach (var sub in lista.GetSubKeyNames())
            {
                using var k = lista.OpenSubKey(sub);
                if (k?.GetValue("DisplayName") is not string nome || k.GetValue("Publisher") is not string editora)
                {
                    continue;
                }

                var loja = Editoras.FirstOrDefault(e => editora.Contains(e.Editora, StringComparison.OrdinalIgnoreCase));
                if (loja.Editora is null)
                {
                    continue;
                }

                var pasta = (k.GetValue("InstallLocation") as string)?.Trim().Trim('"');
                var icone = LeitoresLojas.ExeDoIcone(k.GetValue("DisplayIcon") as string);
                var exe = icone is not null && File.Exists(icone) && !Path.GetFileName(icone).Contains("unins", StringComparison.OrdinalIgnoreCase)
                    ? icone
                    : pasta is { Length: > 0 } ? ExeDaPasta(pasta, nome) : null;
                if (exe is not null || pasta is { Length: > 0 })
                {
                    yield return new JogoInstalado(nome, loja.Loja, exe, pasta);
                }
            }
        }
    }

    /// <summary>Jogos que o Windows (Xbox Game Bar) já reconheceu ao abrir: HKCU\System\GameConfigStore\Children.</summary>
    private static IEnumerable<JogoInstalado> GameBar()
    {
        using var filhos = Registry.CurrentUser.OpenSubKey(@"System\GameConfigStore\Children");
        if (filhos is null)
        {
            yield break;
        }

        foreach (var sub in filhos.GetSubKeyNames())
        {
            using var k = filhos.OpenSubKey(sub);
            if (k?.GetValue("MatchedExeFullPath") is string exe && exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(exe)
                && !exe.Contains(@"\Windows\", StringComparison.OrdinalIgnoreCase))
            {
                yield return new JogoInstalado(NomeDoExe(exe), Loja.Windows, exe, Path.GetDirectoryName(exe));
            }
        }
    }

    private static string NomeDoExe(string exe)
    {
        try
        {
            var info = FileVersionInfo.GetVersionInfo(exe);
            if (!string.IsNullOrWhiteSpace(info.ProductName) && info.ProductName.Length <= 80)
            {
                return info.ProductName.Trim();
            }
        }
        catch (FileNotFoundException)
        {
        }

        return Path.GetFileNameWithoutExtension(exe);
    }

    /// <summary>Jogos com processo aberto agora (só lê a lista de processos).</summary>
    public static HashSet<string> Abertos(IEnumerable<JogoInstalado> jogos)
    {
        var nomes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                nomes.Add(p.ProcessName);
            }
        }

        return jogos.Where(j => j.Exe is not null && nomes.Contains(Path.GetFileNameWithoutExtension(j.Exe)))
            .Select(j => j.Chave).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }
}
