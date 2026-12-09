using System.Diagnostics;
using System.Globalization;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using CataCarnica.Core.Common;
using CataCarnica.Core.Otimizacao;
using CataCarnica.Core.Scanning.Programas;
using CataCarnica.Windows.Hardware;
using Microsoft.Win32;

namespace CataCarnica.Windows.Jogos;

/// <summary>Leituras do Windows para os itens novos (processador, chipset AMD, placas de rede com cabo).</summary>
[SupportedOSPlatform("windows")]
public static class ColetorExtras
{
    private const string ClasseRede = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e972-e325-11ce-bfc1-08002be10318}";

    public static bool ProcessadorAmd()
    {
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            return (k?.GetValue("VendorIdentifier") as string)?.Contains("AMD", StringComparison.OrdinalIgnoreCase) == true;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }

    /// <summary>"AMD Chipset Software" em Aplicativos instalados (versão e data de instalação).</summary>
    public static DriverInstalado? ChipsetAmd()
    {
        foreach (var raiz in new[] { @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall" })
        {
            try
            {
                using var b = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
                using var k = b.OpenSubKey(raiz);
                if (k is null)
                {
                    continue;
                }

                foreach (var nome in k.GetSubKeyNames())
                {
                    using var s = k.OpenSubKey(nome);
                    if (s?.GetValue("DisplayName") is string dn && dn.Contains("AMD Chipset Software", StringComparison.OrdinalIgnoreCase))
                    {
                        DateTime? em = s.GetValue("InstallDate") is string d
                            && DateTime.TryParseExact(d, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt) ? dt : null;
                        return new DriverInstalado(s.GetValue("DisplayVersion") as string ?? "?", em);
                    }
                }
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
            {
            }
        }

        return null;
    }

    /// <summary>Placas de rede com cabo, ligadas agora, com a chave delas no registro.</summary>
    public static IReadOnlyList<PlacaRede> PlacasRede()
    {
        var lista = new List<PlacaRede>();
        try
        {
            var ativas = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet
                    && !n.Description.Contains("Virtual", StringComparison.OrdinalIgnoreCase) && !n.Description.Contains("Hyper-V", StringComparison.OrdinalIgnoreCase)
                    && !n.Description.Contains("VPN", StringComparison.OrdinalIgnoreCase) && !n.Description.Contains("TAP", StringComparison.Ordinal))
                .ToDictionary(n => n.Id, n => n.Description, StringComparer.OrdinalIgnoreCase);
            if (ativas.Count == 0)
            {
                return lista;
            }

            using var b = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var classe = b.OpenSubKey(ClasseRede);
            foreach (var sub in classe?.GetSubKeyNames() ?? [])
            {
                if (sub.Length != 4 || !sub.All(char.IsAsciiDigit))
                {
                    continue;
                }

                using var k = classe!.OpenSubKey(sub);
                if (k?.GetValue("NetCfgInstanceId") is string id && ativas.TryGetValue(id, out var nome))
                {
                    lista.Add(new PlacaRede(nome, ClasseRede + "\\" + sub, k.GetValue("DeviceInstanceID") as string));
                }
            }
        }
        catch (Exception ex) when (ex is NetworkInformationException or System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
        }

        return lista;
    }

    /// <summary>
    /// Drivers opcionais que o Windows Update oferece (só pergunta; não baixa nem instala). Null se não respondeu a tempo.
    /// </summary>
    public static async Task<IReadOnlyList<string>?> DriversOpcionaisAsync(TimeSpan limite, CancellationToken ct)
    {
        var tarefa = Task.Run(() =>
        {
            var tipo = Type.GetTypeFromProgID("Microsoft.Update.Session");
            if (tipo is null)
            {
                return (IReadOnlyList<string>?)null;
            }

            dynamic sessao = Activator.CreateInstance(tipo)!;
            sessao.ClientApplicationID = "CataCarniça";
            dynamic buscador = sessao.CreateUpdateSearcher();
            buscador.Online = true;
            dynamic r = buscador.Search("IsInstalled=0 and Type='Driver' and IsHidden=0");
            var nomes = new List<string>();
            int n = r.Updates.Count;
            for (var i = 0; i < n; i++)
            {
                nomes.Add((string)r.Updates.Item(i).Title);
            }

            return nomes;
        }, ct);
        try
        {
            return await tarefa.WaitAsync(limite, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is TimeoutException or COMException or InvalidCastException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
        {
            RegistroApp.Aviso("Drivers opcionais: o Windows Update não respondeu · " + ex.Message);
            return null;
        }
    }
}

/// <summary>Faz valer na hora: aceleração do mouse (avisa o Windows) e placa de rede (reinicia a peça).</summary>
[SupportedOSPlatform("windows")]
public sealed partial class AoVivoWindows : ISistemaAoVivo
{
    private const uint SpiSetMouse = 0x0004;
    private const uint SpifAtualizar = 0x01 | 0x02;

    [LibraryImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SystemParametersInfo(uint acao, uint param, [In] int[] valores, uint flags);

    private const uint SpiSetStickyKeys = 0x003B;

    public void Atualizar(string itemId)
    {
        ArgumentNullException.ThrowIfNull(itemId);
        try
        {
            if (itemId == "mouse")
            {
                using var k = Registry.CurrentUser.OpenSubKey(@"Control Panel\Mouse");
                int Ler(string nome) => int.TryParse(k?.GetValue(nome) as string, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : 0;
                SystemParametersInfo(SpiSetMouse, 0, [Ler("MouseThreshold1"), Ler("MouseThreshold2"), Ler("MouseSpeed")], SpifAtualizar);
            }
            else if (itemId == "teclas")
            {
                // STICKYKEYS { cbSize, dwFlags } com as flags que ficaram no registro.
                using var k = Registry.CurrentUser.OpenSubKey(@"Control Panel\Accessibility\StickyKeys");
                var flags = int.TryParse(k?.GetValue("Flags") as string, NumberStyles.Integer, CultureInfo.InvariantCulture, out var f) ? f : 510;
                SystemParametersInfo(SpiSetStickyKeys, 8, [8, flags], SpifAtualizar);
            }
            else if (itemId.StartsWith("rede:", StringComparison.Ordinal))
            {
                using var b = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
                using var k = b.OpenSubKey(itemId["rede:".Length..]);
                if (k?.GetValue("DeviceInstanceID") is string inst)
                {
                    using var p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "pnputil.exe"))
                    {
                        ArgumentList = { "/restart-device", inst },
                        UseShellExecute = false,
                        CreateNoWindow = true,
                    });
                    if (p is not null && !p.WaitForExit(30_000))
                    {
                        RegistroApp.Aviso("Placa de rede: o reinício demorou; vale de vez depois de reiniciar o PC");
                    }
                }
            }
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            RegistroApp.Aviso($"Não deu para aplicar na hora ({itemId}) · {ex.Message}");
        }
    }
}

/// <summary>Segurança que os antitrapaças pedem (TPM, Secure Boot, UEFI, VBS, IOMMU) e quais plataformas estão instaladas.</summary>
[SupportedOSPlatform("windows")]
public static partial class LeitorSeguranca
{
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetFirmwareType(out int tipo);

    public static Task<EstadoSeguranca> LerAsync(CancellationToken ct) => Task.Run(Ler, ct);

    private static EstadoSeguranca Ler()
    {
        int? build = null;
        bool? sb = null, uefi = null, tpm = null, vbs = null, iommu = null;
        try
        {
            using var v = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            build = int.TryParse(v?.GetValue("CurrentBuildNumber") as string, NumberStyles.Integer, CultureInfo.InvariantCulture, out var b) ? b : null;
            using var s = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\SecureBoot\State");
            sb = s?.GetValue("UEFISecureBootEnabled") is int e ? e == 1 : null;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
        }

        try
        {
            uefi = GetFirmwareType(out var f) ? f == 2 : null;
        }
        catch (EntryPointNotFoundException)
        {
        }

        if (uefi == false)
        {
            sb ??= false;
        }

        var t = ColetorHardware.Consultar(@"root\CIMV2\Security\MicrosoftTpm", "SELECT IsEnabled_InitialValue, SpecVersion FROM Win32_Tpm", null);
        if (t.Disponibilidade == Disponibilidade.Disponivel)
        {
            var o = t.Itens.FirstOrDefault();
            tpm = o is not null && ColetorHardware.Prop(o, "IsEnabled_InitialValue") is true
                && (ColetorHardware.Prop(o, "SpecVersion")?.ToString() ?? string.Empty).TrimStart().StartsWith("2.", StringComparison.Ordinal);
        }

        var dg = ColetorHardware.Consultar(@"root\Microsoft\Windows\DeviceGuard",
            "SELECT VirtualizationBasedSecurityStatus, AvailableSecurityProperties FROM Win32_DeviceGuard", null);
        if (dg.Itens.FirstOrDefault() is { } d)
        {
            vbs = ColetorHardware.Prop(d, "VirtualizationBasedSecurityStatus") is uint st ? st == 2 : null;
            iommu = ColetorHardware.Prop(d, "AvailableSecurityProperties") is uint[] props ? props.Contains(3u) : null;
        }

        var placa = ColetorHardware.Consultar(@"root\cimv2", "SELECT Manufacturer FROM Win32_BaseBoard", null).Itens.FirstOrDefault();
        return new EstadoSeguranca(build, tpm, sb, uefi, vbs, iommu, ColetorHardware.Prop(placa, "Manufacturer")?.ToString(), ColetorExtras.ProcessadorAmd());
    }

    /// <summary>FACEIT, Gamers Club e Vanguard instalados (pela pasta do antitrapaça).</summary>
    public static IReadOnlyList<PlataformaAntitrapaca> Instaladas()
    {
        string[] raizes =
        [
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs"),
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        ];
        var lista = new List<PlataformaAntitrapaca>();
        foreach (var (p, nome) in new[]
        {
            (PlataformaAntitrapaca.Faceit, "FACEIT"), (PlataformaAntitrapaca.GamersClub, "Gamers Club"), (PlataformaAntitrapaca.Vanguard, "Riot Vanguard"),
        })
        {
            var a = Antitrapacas.Conhecidos.First(x => x.Nome == nome);
            if (a.Pastas.Any(pasta => raizes.Any(r => r.Length > 0 && Directory.Exists(Path.Combine(r, pasta.Trim('\\'))))))
            {
                lista.Add(p);
            }
        }

        return lista;
    }
}
