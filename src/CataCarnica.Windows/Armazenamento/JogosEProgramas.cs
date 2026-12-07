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
            var saida = new List<ItemInstalado>();
            foreach (var j in jogos.Where(j => j.Pasta is { Length: > 3 }))
            {
                var desinst = programas.FirstOrDefault(p => p.Pasta is { Length: > 3 } pp && Mesma(pp, j.Pasta!));
                saida.Add(new ItemInstalado(j.Nome, NomeLoja(j.Loja), j.Pasta!, j.Exe, Uso(usos, j.Exe), desinst));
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
