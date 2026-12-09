using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using CataCarnica.Core.Otimizacao;
using CataCarnica.Windows.Hardware;
using Microsoft.Win32;

namespace CataCarnica.Windows.Jogos;

/// <summary>Registro do Windows (visão de 64 bits). Só as chaves que a otimização de jogos usa.</summary>
[SupportedOSPlatform("windows")]
public sealed class RegistroWindows : IRegistroAjustes
{
    private static RegistryKey Base(Colmeia c) =>
        RegistryKey.OpenBaseKey(c == Colmeia.Usuario ? RegistryHive.CurrentUser : RegistryHive.LocalMachine, RegistryView.Registry64);

    public ValorRegistro? Ler(Colmeia colmeia, string chave, string nome)
    {
        using var b = Base(colmeia);
        using var k = b.OpenSubKey(chave, writable: false);
        if (k?.GetValue(nome, null, RegistryValueOptions.DoNotExpandEnvironmentNames) is not { } v)
        {
            return null;
        }

        return k.GetValueKind(nome) switch
        {
            RegistryValueKind.DWord => ValorRegistro.DeDword((int)v),
            RegistryValueKind.String or RegistryValueKind.ExpandString => ValorRegistro.DeTexto((string)v),
            _ => null,
        };
    }

    public void Gravar(Colmeia colmeia, string chave, string nome, ValorRegistro valor)
    {
        ArgumentNullException.ThrowIfNull(valor);
        using var b = Base(colmeia);
        using var k = b.CreateSubKey(chave, writable: true) ?? throw new UnauthorizedAccessException(chave);
        if (valor.Tipo == TipoValor.Dword)
        {
            k.SetValue(nome, valor.ComoDword ?? 0, RegistryValueKind.DWord);
        }
        else
        {
            k.SetValue(nome, valor.Dados, RegistryValueKind.String);
        }
    }

    public void Apagar(Colmeia colmeia, string chave, string nome)
    {
        using var b = Base(colmeia);
        using var k = b.OpenSubKey(chave, writable: true);
        k?.DeleteValue(nome, throwOnMissingValue: false);
    }
}

/// <summary>Monitores ligados à área de trabalho: taxa atual, maior taxa na resolução atual e troca de taxa.</summary>
[SupportedOSPlatform("windows")]
public sealed unsafe partial class MonitoresWindows : IMonitores
{
    private const int EnumAtual = -1;
    private const uint AnexadoAreaTrabalho = 0x1;
    private const uint Principal = 0x4;
    private const uint DmFrequencia = 0x400000;
    private const uint DmLargura = 0x80000;
    private const uint DmAltura = 0x100000;
    private const uint CdsAtualizarRegistro = 0x1;
    private const uint CdsTestar = 0x2;

    [StructLayout(LayoutKind.Sequential)]
    private struct DisplayDevice
    {
        public uint Cb;
        public fixed char DeviceName[32];
        public fixed char DeviceString[128];
        public uint StateFlags;
        public fixed char DeviceId[128];
        public fixed char DeviceKey[128];
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DevMode
    {
        public fixed char DeviceName[32];
        public ushort SpecVersion;
        public ushort DriverVersion;
        public ushort Size;
        public ushort DriverExtra;
        public uint Fields;
        public int PositionX;
        public int PositionY;
        public uint DisplayOrientation;
        public uint DisplayFixedOutput;
        public short Color;
        public short Duplex;
        public short YResolution;
        public short TtOption;
        public short Collate;
        public fixed char FormName[32];
        public ushort LogPixels;
        public uint BitsPerPel;
        public uint PelsWidth;
        public uint PelsHeight;
        public uint DisplayFlags;
        public uint DisplayFrequency;
        public uint IcmMethod;
        public uint IcmIntent;
        public uint MediaType;
        public uint DitherType;
        public uint Reserved1;
        public uint Reserved2;
        public uint PanningWidth;
        public uint PanningHeight;
    }

    [LibraryImport("user32.dll", EntryPoint = "EnumDisplayDevicesW", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EnumDisplayDevices(string? dispositivo, uint indice, ref DisplayDevice dd, uint flags);

    [LibraryImport("user32.dll", EntryPoint = "EnumDisplaySettingsW", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EnumDisplaySettings(string dispositivo, int modo, ref DevMode dm);

    [LibraryImport("user32.dll", EntryPoint = "ChangeDisplaySettingsExW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int ChangeDisplaySettingsEx(string dispositivo, ref DevMode dm, nint hwnd, uint flags, nint parametro);

    private static string Texto(char* p, int max) => new string(p, 0, max).TrimEnd('\0').Split('\0')[0];

    public IReadOnlyList<MonitorInfo> Listar()
    {
        var lista = new List<MonitorInfo>();
        for (uint i = 0; i < 32; i++)
        {
            var dd = new DisplayDevice { Cb = (uint)sizeof(DisplayDevice) };
            if (!EnumDisplayDevices(null, i, ref dd, 0))
            {
                break;
            }

            if ((dd.StateFlags & AnexadoAreaTrabalho) == 0)
            {
                continue;
            }

            var disp = Texto(dd.DeviceName, 32);
            var atual = new DevMode { Size = (ushort)sizeof(DevMode) };
            if (!EnumDisplaySettings(disp, EnumAtual, ref atual))
            {
                continue;
            }

            var max = (int)atual.DisplayFrequency;
            var m = new DevMode { Size = (ushort)sizeof(DevMode) };
            for (var modo = 0; modo < 4096 && EnumDisplaySettings(disp, modo, ref m); modo++)
            {
                if (m.PelsWidth == atual.PelsWidth && m.PelsHeight == atual.PelsHeight && m.BitsPerPel == atual.BitsPerPel && m.DisplayFrequency > max)
                {
                    max = (int)m.DisplayFrequency;
                }
            }

            var mon = new DisplayDevice { Cb = (uint)sizeof(DisplayDevice) };
            var nome = EnumDisplayDevices(disp, 0, ref mon, 0) ? Texto(mon.DeviceString, 128) : Texto(dd.DeviceString, 128);
            lista.Add(new MonitorInfo(disp, string.IsNullOrWhiteSpace(nome) ? disp : nome, (int)atual.PelsWidth, (int)atual.PelsHeight,
                (int)atual.DisplayFrequency, max, (dd.StateFlags & Principal) != 0));
        }

        return lista;
    }

    public bool DefinirHz(string dispositivo, int hz)
    {
        var dm = new DevMode { Size = (ushort)sizeof(DevMode) };
        if (!EnumDisplaySettings(dispositivo, EnumAtual, ref dm))
        {
            return false;
        }

        dm.DisplayFrequency = (uint)hz;
        dm.Fields = DmFrequencia | DmLargura | DmAltura;
        return ChangeDisplaySettingsEx(dispositivo, ref dm, 0, CdsTestar, 0) == 0
            && ChangeDisplaySettingsEx(dispositivo, ref dm, 0, CdsAtualizarRegistro, 0) == 0;
    }
}

/// <summary>Lê o que a otimização precisa fora do registro. Só leitura; nunca abre o processo do jogo.</summary>
[SupportedOSPlatform("windows")]
public static class ColetorJogo
{
    private const string RelativoValorant = @"Riot Games\VALORANT\live\ShooterGame\Binaries\Win64\VALORANT-Win64-Shipping.exe";
    private const long LimitePesado = 1536L * 1024 * 1024;

    private static readonly HashSet<string> Ignorar = new(StringComparer.OrdinalIgnoreCase)
    {
        "System", "Idle", "Registry", "Memory Compression", "MemCompression", "svchost", "dwm", "explorer", "csrss", "wininit", "winlogon",
        "lsass", "services", "smss", "MsMpEng", "NisSrv", "SearchIndexer", "CataCarnica", "vgc", "vgtray", "RiotClientServices",
        "RiotClientUx", "RiotClientUxRender", "RiotClientCrashHandler", "VALORANT", "VALORANT-Win64-Shipping",

        // Conversa por voz durante a partida: nunca entram na lista para fechar.
        "Discord", "DiscordPTB", "DiscordCanary", "Teams", "ms-teams", "Zoom", "Skype", "WhatsApp", "TeamSpeak", "ts3client_win64",
    };

    public static Task<FotoJogo> ColetarAsync(IMonitores monitores, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(monitores);
        return Task.Run(() => Coletar(monitores), ct);
    }

    private static FotoJogo Coletar(IMonitores monitores)
    {
        var avisos = new List<string>();
        var wmi = ColetorHardware.Consultar(@"root\cimv2", "SELECT Name, DriverVersion, DriverDate FROM Win32_VideoController", avisos);
        var placas = Dxgi.Listar(avisos)
            .Where(d => !d.Software)
            .Select(d =>
            {
                var w = wmi.Itens.FirstOrDefault(v => string.Equals(ColetorHardware.Prop(v, "Name")?.ToString(), d.Descricao, StringComparison.OrdinalIgnoreCase));
                return new PlacaVideo(d.Descricao, d.Fabricante, d.Dedicada, d.Saidas,
                    ColetorHardware.Prop(w, "DriverDate") is string dd ? ColetorHardware.DataCim(dd) : null,
                    ColetorHardware.Prop(w, "DriverVersion")?.ToString());
            })
            .ToList();

        var ram = ColetorHardware.Consultar(@"root\cimv2", "SELECT ConfiguredClockSpeed, Speed FROM Win32_PhysicalMemory", avisos);
        var velocidades = ram.Itens.Select(m => ColetorHardware.Prop(m, "ConfiguredClockSpeed") is uint v && v > 0 ? (int?)v : null).Where(v => v is not null).ToList();
        var nominais = ram.Itens.Select(m => ColetorHardware.Prop(m, "Speed") is uint v && v > 0 ? (int?)v : null).Where(v => v is not null).ToList();

        IReadOnlyList<MonitorInfo> mons;
        try
        {
            mons = monitores.Listar();
        }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException)
        {
            mons = [];
        }

        return new FotoJogo(placas, mons, velocidades.Count > 0 ? velocidades.Min() : null, ram.Itens.Count > 0 ? ram.Itens.Count : null,
            AcharValorant(), Pesados(), DateTimeOffset.Now)
        {
            RamMtNominal = nominais.Count > 0 ? nominais.Min() : null,
            ProcessadorAmd = ColetorExtras.ProcessadorAmd(),
            ChipsetAmd = ColetorExtras.ChipsetAmd(),
            PlacasRede = ColetorExtras.PlacasRede(),
        };
    }

    /// <summary>Procura o Valorant na pasta padrão da Riot em cada disco fixo.</summary>
    private static string? AcharValorant()
    {
        foreach (var d in DriveInfo.GetDrives())
        {
            try
            {
                if (d.DriveType != DriveType.Fixed || !d.IsReady)
                {
                    continue;
                }

                var p = Path.Combine(d.RootDirectory.FullName, RelativoValorant);
                if (File.Exists(p))
                {
                    return p;
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        return null;
    }

    /// <summary>Programas que, somando todas as janelas/processos, usam mais de 1,5 GB de memória.</summary>
    public static List<ProgramaPesado> Pesados()
    {
        var soma = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                try
                {
                    if (p.SessionId == 0 || Ignorar.Contains(p.ProcessName) || CataCarnica.Core.Scanning.Programas.Antitrapacas.NuncaFechar(p.ProcessName))
                    {
                        continue;
                    }

                    soma[p.ProcessName] = soma.GetValueOrDefault(p.ProcessName) + p.WorkingSet64;
                }
                catch (InvalidOperationException)
                {
                }
                catch (System.ComponentModel.Win32Exception)
                {
                }
            }
        }

        return soma.Where(kv => kv.Value >= LimitePesado)
            .OrderByDescending(kv => kv.Value)
            .Select(kv => new ProgramaPesado(NomeAmigavel(kv.Key), kv.Value, kv.Key))
            .ToList();
    }

    private static string NomeAmigavel(string processo) => processo.ToLowerInvariant() switch
    {
        "chrome" => "Google Chrome",
        "msedge" => "Microsoft Edge",
        "firefox" => "Firefox",
        "opera" or "opera_gx" => "Opera",
        "discord" => "Discord",
        "obs64" => "OBS Studio",
        "steamwebhelper" => "Steam",
        "spotify" => "Spotify",
        _ => processo,
    };
}

/// <summary>Fecha programas como o X da janela (CloseMainWindow). Nunca mata processo.</summary>
[SupportedOSPlatform("windows")]
public sealed class ProgramasWindows : IProgramas
{
    public async Task<int> FecharAsync(IReadOnlyCollection<string> processos, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(processos);
        var pedidos = new List<Process>();
        foreach (var nome in processos)
        {
            foreach (var p in Process.GetProcessesByName(nome))
            {
                try
                {
                    if (p.MainWindowHandle != 0 && p.CloseMainWindow())
                    {
                        pedidos.Add(p);
                        continue;
                    }
                }
                catch (InvalidOperationException)
                {
                }

                p.Dispose();
            }
        }

        var fechados = 0;
        foreach (var p in pedidos)
        {
            using (p)
            {
                using var limite = CancellationTokenSource.CreateLinkedTokenSource(ct);
                limite.CancelAfter(TimeSpan.FromSeconds(8));
                try
                {
                    await p.WaitForExitAsync(limite.Token).ConfigureAwait(false);
                    fechados++;
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    // Pediu para salvar ou demorou: fica aberto, a pessoa decide.
                }
            }
        }

        return fechados;
    }
}
