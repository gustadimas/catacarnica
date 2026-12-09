using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.RegularExpressions;
using CataCarnica.Core.Common;
using CataCarnica.Core.Ferramentas;
using CataCarnica.Core.Otimizacao;
using CataCarnica.Windows.Hardware;
using Microsoft.Win32;

namespace CataCarnica.Windows.Sistema;

/// <summary>Opção do plano de energia atual pelo powercfg (lê "/q" e grava "/setacvalueindex" e "/setdcvalueindex").</summary>
[SupportedOSPlatform("windows")]
public sealed partial class OpcaoEnergiaPowercfg(IExecutorProcesso? executor = null) : IOpcaoEnergia
{
    private readonly IExecutorProcesso _exec = executor ?? new ExecutorProcesso();

    private static string Powercfg => Path.Combine(Environment.SystemDirectory, "powercfg.exe");

    [GeneratedRegex(@":\s*0x([0-9a-fA-F]{8})\s*$")]
    private static partial Regex ValorHex();

    public async Task<(int Ac, int Dc)?> LerAsync(string subgrupo, string opcao, CancellationToken ct)
    {
        var r = await _exec.ExecutarAsync(new PedidoProcesso(Powercfg, ["/q", "SCHEME_CURRENT", subgrupo, opcao], TimeSpan.FromSeconds(20)), ct).ConfigureAwait(false);
        if (r.Fim != FimProcesso.Encerrou || r.CodigoSaida != 0)
        {
            return null;
        }

        // As duas últimas linhas com ": 0x…" são o valor na tomada e na bateria (o texto muda com o idioma, o formato não).
        var valores = r.LinhasSaida.Select(l => ValorHex().Match(l)).Where(m => m.Success)
            .Select(m => int.Parse(m.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture)).ToList();
        return valores.Count >= 2 ? (valores[^2], valores[^1]) : null;
    }

    public async Task<bool> GravarAsync(string subgrupo, string opcao, int ac, int dc, CancellationToken ct)
    {
        foreach (var (verbo, v) in new[] { ("/setacvalueindex", ac), ("/setdcvalueindex", dc) })
        {
            var r = await _exec.ExecutarAsync(new PedidoProcesso(Powercfg,
                [verbo, "SCHEME_CURRENT", subgrupo, opcao, v.ToString(CultureInfo.InvariantCulture)], TimeSpan.FromSeconds(20)), ct).ConfigureAwait(false);
            if (r.Fim != FimProcesso.Encerrou || r.CodigoSaida != 0)
            {
                return false;
            }
        }

        var ativo = await _exec.ExecutarAsync(new PedidoProcesso(Powercfg, ["/setactive", "SCHEME_CURRENT"], TimeSpan.FromSeconds(20)), ct).ConfigureAwait(false);
        return ativo.Fim == FimProcesso.Encerrou && ativo.CodigoSaida == 0;
    }
}

/// <summary>"Mostrar extensões de arquivo" no Explorer (o mesmo valor que a opção de Pastas grava).</summary>
[SupportedOSPlatform("windows")]
public static partial class ExtensoesArquivo
{
    private const string Chave = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";

    [LibraryImport("shell32.dll")]
    private static partial void SHChangeNotify(int evento, uint flags, nint item1, nint item2);

    public static bool Mostrando()
    {
        using var k = Registry.CurrentUser.OpenSubKey(Chave);
        return k?.GetValue("HideFileExt") is int v && v == 0;
    }

    public static void Definir(bool mostrar)
    {
        using var k = Registry.CurrentUser.CreateSubKey(Chave, writable: true);
        k.SetValue("HideFileExt", mostrar ? 0 : 1, RegistryValueKind.DWord);
        SHChangeNotify(0x08000000, 0, 0, 0); // SHCNE_ASSOCCHANGED: o Explorer atualiza as janelas abertas
    }
}

/// <summary>Roda os consertos de <see cref="CatalogoConsertos"/>. Só comandos do próprio Windows.</summary>
[SupportedOSPlatform("windows")]
public static partial class ExecutorConsertos
{
    [LibraryImport("user32.dll")]
    private static partial void keybd_event(byte tecla, byte scan, uint flags, nint extra);

    /// <param name="progresso">Texto do passo e porcentagem (quando o comando informa).</param>
    /// <returns>Null se deu tudo certo; senão, a frase do problema.</returns>
    public static async Task<string?> RodarAsync(Conserto c, IProgress<(string Texto, double? Pct)> progresso, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(progresso);
        switch (c.Tipo)
        {
            case TipoConserto.DriverVideo:
                // Win + Ctrl + Shift + B: o próprio Windows reinicia o driver de vídeo.
                byte[] teclas = [0x5B, 0x11, 0x10, 0x42];
                foreach (var t in teclas)
                {
                    keybd_event(t, 0, 0, 0);
                }

                foreach (var t in teclas.Reverse())
                {
                    keybd_event(t, 0, 0x2, 0);
                }

                await Task.Delay(2000, ct).ConfigureAwait(false);
                return null;

            case TipoConserto.Explorer:
                progresso.Report(("Reiniciando o Explorer…", null));
                foreach (var p in Process.GetProcessesByName("explorer"))
                {
                    using (p)
                    {
                        try
                        {
                            p.Kill();
                        }
                        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
                        {
                        }
                    }
                }

                // O Windows reabre o Explorer sozinho; se não reabrir em 5 s, abrimos.
                for (var i = 0; i < 10; i++)
                {
                    await Task.Delay(500, ct).ConfigureAwait(false);
                    if (Process.GetProcessesByName("explorer").Length > 0)
                    {
                        return null;
                    }
                }

                using (Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe")) { UseShellExecute = true }))
                {
                }

                return null;
        }

        var exec = new ExecutorProcesso();
        foreach (var passo in c.Passos)
        {
            progresso.Report((passo.Texto, null));
            var r = await exec.ExecutarAsync(new PedidoProcesso(passo.Executavel, passo.Argumentos, passo.Limite)
            {
                AoLerLinhaSaida = l =>
                {
                    if (CatalogoConsertos.Porcentagem(l) is { } pct)
                    {
                        progresso.Report((passo.Texto, pct));
                    }
                },
            }, ct).ConfigureAwait(false);
            RegistroApp.Info($"Consertar o Windows · {c.Titulo} · {Path.GetFileName(passo.Executavel)} {string.Join(' ', passo.Argumentos)} · fim {r.Fim} · código {r.CodigoSaida}");
            if (r.Fim != FimProcesso.Encerrou)
            {
                return r.Fim == FimProcesso.TempoEsgotado ? "Demorou demais e foi interrompido. Tente de novo." : "Não deu para rodar o comando do Windows.";
            }

            if (CatalogoConsertos.Problema(passo, r.CodigoSaida) is { } problema)
            {
                return problema;
            }
        }

        return null;
    }
}

/// <summary>Drivers instalados (WMI Win32_PnPSignedDriver) e pontos de restauração (WMI SystemRestore).</summary>
[SupportedOSPlatform("windows")]
public static class LeitorFerramentas
{
    public static Task<IReadOnlyList<DriverLido>> DriversAsync(CancellationToken ct) => Task.Run<IReadOnlyList<DriverLido>>(() =>
    {
        var r = ColetorHardware.Consultar(@"root\cimv2",
            "SELECT DeviceClass, DeviceName, Manufacturer, DriverProviderName, DriverVersion, DriverDate FROM Win32_PnPSignedDriver", null);
        return [.. r.Itens.Select(o => new DriverLido(
            ColetorHardware.Prop(o, "DeviceClass")?.ToString() ?? string.Empty,
            ColetorHardware.Prop(o, "DeviceName")?.ToString() ?? string.Empty,
            ColetorHardware.Prop(o, "Manufacturer")?.ToString(),
            ColetorHardware.Prop(o, "DriverProviderName")?.ToString(),
            ColetorHardware.Prop(o, "DriverVersion")?.ToString(),
            ColetorHardware.Prop(o, "DriverDate") is string d ? ColetorHardware.DataCim(d) : null))];
    }, ct);

    public static Task<IReadOnlyList<PontoLido>> PontosAsync(CancellationToken ct) => Task.Run<IReadOnlyList<PontoLido>>(() =>
    {
        var r = ColetorHardware.Consultar(@"root\default", "SELECT SequenceNumber, Description, CreationTime FROM SystemRestore", null);
        return [.. r.Itens.Select(o => new PontoLido(
            Convert.ToInt32(ColetorHardware.Prop(o, "SequenceNumber") ?? 0, CultureInfo.InvariantCulture),
            ColetorHardware.Prop(o, "Description")?.ToString() ?? "(sem nome)",
            ColetorHardware.Prop(o, "CreationTime") is string d ? ColetorHardware.DataCim(d) : null))
            .OrderByDescending(p => p.Numero)];
    }, ct);
}
