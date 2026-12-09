using System.Diagnostics;
using System.Runtime.Versioning;
using CataCarnica.Core.Jogos;
using CataCarnica.Core.Scanning.Programas;
using CataCarnica.Windows.Jogos;
using CataCarnica.Windows.Seguranca.Programas;

namespace CataCarnica.Windows.Armazenamento;

/// <summary>Um jogo ou programa na lista "Jogos e programas" do Espaço em disco.</summary>
public sealed record ItemInstalado(string Nome, string Origem, string Pasta, string? Exe, DateTime? UltimoUsoUtc, ProgramaInstalado? Desinstalador)
{
    public long Tamanho { get; init; }
}

/// <summary>Jogos (das lojas) e programas instalados, com a pasta de cada um e o último uso (pelo Prefetch do Windows).</summary>
[SupportedOSPlatform("windows")]
public static class JogosEProgramas
{
    public static async Task<IReadOnlyList<ItemInstalado>> ListarAsync(CancellationToken ct)
    {
        var jogos = await DetectorJogos.ProcurarAsync([], ct).ConfigureAwait(false);
        return await Task.Run(() =>
        {
            var programas = ColetorProgramas.Instalados();
            var usos = UltimosUsos();
            var steam = JogadasSteam();
            var saida = new List<ItemInstalado>();
            foreach (var j in jogos.Where(j => j.Pasta is { Length: > 3 }))
            {
                var desinst = programas.FirstOrDefault(p => p.Pasta is { Length: > 3 } pp && Mesma(pp, j.Pasta!));
                var daLoja = j.Loja == Loja.Steam && j.IdLoja is { } id && steam.TryGetValue(id, out var d) ? d : (DateTime?)null;
                var uso = LeitoresLojas.UltimoUso(ExesDaPasta(j.Pasta!).Append(j.Exe is null ? string.Empty : Path.GetFileName(j.Exe)), usos, daLoja);
                saida.Add(new ItemInstalado(j.Nome, NomeLoja(j.Loja), j.Pasta!, j.Exe, uso, desinst));
            }

            var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            foreach (var p in programas.Where(p => p.Pasta is { Length: > 3 } && !string.IsNullOrWhiteSpace(p.Desinstalar)))
            {
                if (saida.Any(s => Mesma(s.Pasta, p.Pasta!) || p.Pasta!.StartsWith(s.Pasta + "\\", StringComparison.OrdinalIgnoreCase))
                    || p.Pasta!.StartsWith(windows, StringComparison.OrdinalIgnoreCase) || !Directory.Exists(p.Pasta))
                {
                    continue;
                }

                saida.Add(new ItemInstalado(p.Nome, "programa", p.Pasta!.TrimEnd('\\'), p.Exe, Uso(usos, p.Exe), p));
            }

            return (IReadOnlyList<ItemInstalado>)saida;
        }, ct).ConfigureAwait(false);
    }

    private static bool Mesma(string a, string b) => string.Equals(a.TrimEnd('\\'), b.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    private static string NomeLoja(Loja l) => l switch
    {
        Loja.BattleNet => "Battle.net",
        Loja.Windows => "Microsoft Store",
        Loja.Manual => "adicionado por você",
        _ => l.ToString(),
    };

    private static DateTime? Uso(Dictionary<string, DateTime> usos, string? exe) =>
        exe is not null && usos.TryGetValue(Path.GetFileName(exe).ToUpperInvariant(), out var d) ? d : null;

    /// <summary>
    /// Nomes dos .exe da pasta do jogo (até 5 níveis, no máximo 300): o jogo de verdade costuma estar fundo, como
    /// ShooterGame\Binaries\Win64, e o detector nem sempre sabe qual é.
    /// </summary>
    private static IEnumerable<string> ExesDaPasta(string pasta)
    {
        try
        {
            var op = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 5, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
            return [.. Directory.EnumerateFiles(pasta, "*.exe", op).Take(300).Select(Path.GetFileName).OfType<string>()];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>"LastPlayed" de todas as contas do Steam neste PC (userdata\*\config\localconfig.vdf).</summary>
    private static Dictionary<string, DateTime> JogadasSteam()
    {
        var r = new Dictionary<string, DateTime>(StringComparer.Ordinal);
        try
        {
            using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            if (k?.GetValue("SteamPath") is not string raiz || !Directory.Exists(Path.Combine(raiz, "userdata")))
            {
                return r;
            }

            foreach (var conta in Directory.EnumerateDirectories(Path.Combine(raiz.Replace('/', '\\'), "userdata")))
            {
                var arq = Path.Combine(conta, "config", "localconfig.vdf");
                if (!File.Exists(arq))
                {
                    continue;
                }

                foreach (var (id, d) in LeitoresLojas.UltimasJogadasSteam(File.ReadAllText(arq)))
                {
                    if (!r.TryGetValue(id, out var antes) || d > antes)
                    {
                        r[id] = d;
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
        }

        return r;
    }

    /// <summary>O Windows grava C:\Windows\Prefetch\PROGRAMA.EXE-XXXX.pf cada vez que um programa abre.</summary>
    private static Dictionary<string, DateTime> UltimosUsos()
    {
        var r = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var f in new DirectoryInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Prefetch")).EnumerateFiles("*.pf"))
            {
                var traco = f.Name.LastIndexOf('-');
                if (traco <= 0)
                {
                    continue;
                }

                var exe = f.Name[..traco].ToUpperInvariant();
                if (!r.TryGetValue(exe, out var d) || f.LastWriteTimeUtc > d)
                {
                    r[exe] = f.LastWriteTimeUtc;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        return r;
    }

    /// <summary>
    /// Abre o desinstalador da loja ou do programa e espera ele terminar. Verdadeiro = saiu; falso = ainda instalado;
    /// nulo = não há desinstalador (abre a loja).
    /// </summary>
    public static async Task<bool?> DesinstalarAsync(ItemInstalado item, CancellationToken ct)
    {
        if (item.Desinstalador is not { } p || string.IsNullOrWhiteSpace(p.Desinstalar))
        {
            AbrirLoja(item.Origem);
            return null;
        }

        var steam = p.Desinstalar.IndexOf("steam://", StringComparison.OrdinalIgnoreCase);
        if (steam >= 0 || (p.Desinstalar.Contains("://", StringComparison.Ordinal) && !p.Desinstalar.Contains('\\', StringComparison.Ordinal)))
        {
            // Steam e outras lojas registram o desinstalador como endereço (steam://uninstall/730): a loja pergunta e apaga.
            var uri = steam >= 0 ? p.Desinstalar[steam..].Trim('"', ' ') : p.Desinstalar.Trim('"');
            Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true })?.Dispose();
            for (var i = 0; i < 600 && ColetorProgramas.AindaInstalado(p); i++)
            {
                await Task.Delay(1000, ct).ConfigureAwait(false);
            }

            return !ColetorProgramas.AindaInstalado(p);
        }

        var r = await AcoesProgramas.DesinstalarAsync(p, ct).ConfigureAwait(false);
        return r is null ? null : !r.Value;
    }

    private static void AbrirLoja(string origem)
    {
        var uri = origem switch
        {
            "Steam" => "steam://nav/games",
            "Epic" => "com.epicgames.launcher://store",
            "Battle.net" => "battlenet://",
            _ => "ms-settings:appsfeatures",
        };
        try
        {
            Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true })?.Dispose();
        }
        catch (System.ComponentModel.Win32Exception)
        {
            Process.Start(new ProcessStartInfo("ms-settings:appsfeatures") { UseShellExecute = true })?.Dispose();
        }
    }
}
