using System.Globalization;
using System.Management;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using CataCarnica.Core.Common;
using CataCarnica.Core.Hardware;
using Microsoft.Win32;

namespace CataCarnica.Windows.Hardware;

/// <summary>
/// Inventário sob demanda, sem elevação: WMI cimv2, DXGI (VRAM), registro e Storage (MSFT_*).
/// Cada consulta é isolada; uma falha nunca derruba o inventário (docs/research/C §4).
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class ColetorHardware : IColetorHardware
{
    private static readonly System.Management.EnumerationOptions Opcoes = new() { Timeout = TimeSpan.FromSeconds(10), ReturnImmediately = false };

    public Task<InventarioHardware> ColetarAsync(CancellationToken ct) => Task.Run(Coletar, ct);

    private static InventarioHardware Coletar()
    {
        var agora = DateTimeOffset.Now;
        var avisos = new List<string>();
        var secoes = new List<SecaoHardware>();

        // Sistema
        var so = Consultar(@"root\cimv2", "SELECT Caption, Version, BuildNumber, OSArchitecture, TotalVisibleMemorySize, LastBootUpTime FROM Win32_OperatingSystem", avisos);
        var win = LerVersaoWindows(so.Itens.FirstOrDefault());
        var (sup, _) = SuporteWindows.Avaliar(win.Build, win.Edicao, DateOnly.FromDateTime(agora.Date));
        secoes.Add(new SecaoHardware("Sistema",
        [
            Campo("Windows", win.Nome, "WMI Win32_OperatingSystem", so),
            Campo("Versão", win.DisplayVersion is null ? null : $"{win.DisplayVersion} (build {win.Build}.{win.Ubr})", "Registro CurrentVersion", null),
            Campo("Edição", win.Edicao, "Registro CurrentVersion", null),
            Campo("Arquitetura", win.Arquitetura, "WMI Win32_OperatingSystem", so),
            Campo("Suporte", sup, "Tabela embutida (" + SuporteWindows.DataFonte + ")", null),
            Campo("Memória visível", so.Itens.FirstOrDefault() is { } os && Prop(os, "TotalVisibleMemorySize") is ulong kib ? Formatos.Bytes((long)kib * 1024) : null, "WMI Win32_OperatingSystem", so),
        ]));

        // CPU
        var cpu = Consultar(@"root\cimv2", "SELECT Name, NumberOfCores, NumberOfLogicalProcessors, MaxClockSpeed, L2CacheSize, L3CacheSize FROM Win32_Processor", avisos);
        var camposCpu = new List<CampoHardware>();
        var i = 0;
        foreach (var c in cpu.Itens)
        {
            var pre = cpu.Itens.Count > 1 ? $"Soquete {i++} · " : string.Empty;
            camposCpu.Add(Campo(pre + "Modelo", Prop(c, "Name")?.ToString()?.Trim(), "WMI Win32_Processor", cpu));
            camposCpu.Add(Campo(pre + "Núcleos / threads", $"{Prop(c, "NumberOfCores")} / {Prop(c, "NumberOfLogicalProcessors")}", "WMI Win32_Processor", cpu));
            // O Windows chama de MaxClockSpeed, mas nos processadores atuais é a frequência base: o turbo (e o PBO) passam dela.
            camposCpu.Add(Campo(pre + "Frequência base (sem turbo)",
                Prop(c, "MaxClockSpeed") is uint mhz ? (mhz / 1000.0).ToString("0.0#", System.Globalization.CultureInfo.GetCultureInfo("pt-BR")) + " GHz" : null,
                "WMI Win32_Processor (SMBIOS)", cpu));
            camposCpu.Add(Campo(pre + "Cache L2 / L3", $"{Prop(c, "L2CacheSize")} KiB / {Prop(c, "L3CacheSize")} KiB", "WMI Win32_Processor", cpu));
        }

        camposCpu.Add(new CampoHardware("Temperatura e frequência instantânea", null, "—", agora, Disponibilidade.NaoSuportado,
            "o Windows não informa isso"));
        secoes.Add(new SecaoHardware("CPU", camposCpu.Count > 1 ? camposCpu : [Indisponivel("CPU", cpu)]));

        // Identificação estilo CPU-Z (CPUID + topologia), sem driver
        try
        {
            if (IdentificacaoNativa.Cpu() is { } id)
            {
                var hibrida = id.NucleosEficiencia > 0 ? $" ({id.Nucleos - id.NucleosEficiencia} de desempenho + {id.NucleosEficiencia} de eficiência)" : string.Empty;
                secoes.Add(new SecaoHardware("Processador (CPUID)",
                [
                    new CampoHardware("Modelo", id.Modelo, "Instrução CPUID", agora),
                    new CampoHardware("Fabricante", id.Fabricante, "Instrução CPUID", agora),
                    new CampoHardware("Família / modelo / stepping", $"{id.Familia:X} / {id.ModeloNumero:X} / {id.Stepping:X} (hex)", "Instrução CPUID", agora),
                    new CampoHardware("Núcleos / threads", $"{id.Nucleos} / {id.Threads}{hibrida}", "GetLogicalProcessorInformationEx", agora),
                ]));
            }
        }
        catch (PlatformNotSupportedException)
        {
        }

        var modulos = IdentificacaoNativa.Memoria();
        if (modulos.Count > 0)
        {
            secoes.Add(new SecaoHardware("Módulos de memória (SMBIOS)", [.. modulos.Select(m => new CampoHardware(
                $"Slot {m.Slot}",
                m.TamanhoBytes is null ? "vazio" : $"{Formatos.Bytes(m.TamanhoBytes)} {m.Tipo} {m.Formato}"
                    + (m.VelocidadeMaxima is { } vm ? $" · máx. {vm} MT/s" : string.Empty)
                    + (m.VelocidadeConfigurada is { } vc ? $" · configurada {vc} MT/s" : string.Empty)
                    + (m.TensaoMv is { } mv ? $" · {mv} mV" : string.Empty)
                    + (m.Fabricante is { } f ? $" · {f}" : string.Empty)
                    + (m.PartNumber is { } pn ? $" {pn}" : string.Empty),
                "SMBIOS tipo 17", agora))]));
        }

        // Placa-mãe e BIOS
        var placa = Consultar(@"root\cimv2", "SELECT Manufacturer, Product, Version FROM Win32_BaseBoard", avisos);
        var bios = Consultar(@"root\cimv2", "SELECT Manufacturer, SMBIOSBIOSVersion, ReleaseDate FROM Win32_BIOS", avisos);
        var p0 = placa.Itens.FirstOrDefault();
        var b0 = bios.Itens.FirstOrDefault();
        secoes.Add(new SecaoHardware("Placa-mãe",
        [
            Campo("Fabricante", Limpo(p0, "Manufacturer"), "WMI Win32_BaseBoard (firmware)", placa),
            Campo("Modelo", Limpo(p0, "Product"), "WMI Win32_BaseBoard (firmware)", placa),
            Campo("BIOS", b0 is null ? null : $"{Limpo(b0, "Manufacturer")} {Limpo(b0, "SMBIOSBIOSVersion")}".Trim(), "WMI Win32_BIOS", bios),
            Campo("Data do BIOS", Prop(b0, "ReleaseDate") is string rd ? DataCim(rd)?.ToString("dd/MM/yyyy", Formatos.PtBr) : null, "WMI Win32_BIOS", bios),
        ]));

        // RAM
        var ram = Consultar(@"root\cimv2", "SELECT Capacity, Speed, ConfiguredClockSpeed, SMBIOSMemoryType, DeviceLocator, Manufacturer, PartNumber FROM Win32_PhysicalMemory", avisos);
        var camposRam = new List<CampoHardware>();
        long total = 0;
        foreach (var m in ram.Itens)
        {
            var cap = Prop(m, "Capacity") is ulong u ? (long)u : 0;
            total += cap;
            var vel = Prop(m, "Speed") is uint s && s > 0 ? $"{s} MT/s (informado)" : "velocidade não informada";
            var conf = Prop(m, "ConfiguredClockSpeed") is uint cc && cc > 0 ? $"; configurada {cc}" : string.Empty;
            camposRam.Add(Campo($"Slot {Limpo(m, "DeviceLocator") ?? "?"}",
                $"{Formatos.Bytes(cap)} {MapeamentoHardware.TipoMemoriaSmbios(Prop(m, "SMBIOSMemoryType") as uint?)} · {vel}{conf} · {Limpo(m, "Manufacturer")} {Limpo(m, "PartNumber")}".Trim(),
                "WMI Win32_PhysicalMemory (firmware)", ram));
        }

        camposRam.Insert(0, Campo("Total instalado", total > 0 ? Formatos.Bytes(total) : null, "WMI Win32_PhysicalMemory", ram));
        camposRam.Add(new CampoHardware("Taxa SPD / timings", null, "—", agora, Disponibilidade.NaoSuportado, "o Windows não informa isso"));
        secoes.Add(new SecaoHardware("Memória RAM", camposRam));

        // GPU
        var gpus = ColetarGpus(avisos);
        var camposGpu = gpus.SelectMany((g, idx) => new[]
        {
            new CampoHardware($"GPU {idx} · Nome", g.Nome + (g.AdaptadorSoftware ? " (adaptador de software)" : string.Empty), "WMI/DXGI", agora),
            new CampoHardware($"GPU {idx} · Memória dedicada", g.MemoriaDedicada is { } d ? Formatos.Bytes(d) : null, g.OrigemMemoria, agora,
                g.MemoriaDedicada is null ? Disponibilidade.Ausente : Disponibilidade.Disponivel),
            new CampoHardware($"GPU {idx} · Memória compartilhada", g.MemoriaCompartilhada is { } s ? Formatos.Bytes(s) : null, "DXGI", agora,
                g.MemoriaCompartilhada is null ? Disponibilidade.Ausente : Disponibilidade.Disponivel),
            new CampoHardware($"GPU {idx} · Driver", g.Driver is null ? null : $"{g.Driver}" + (g.DataDriver is { } dt ? $" ({dt:dd/MM/yyyy})" : string.Empty), "WMI Win32_VideoController", agora),
        }).ToList();
        secoes.Add(new SecaoHardware("GPU", camposGpu.Count > 0 ? camposGpu : [new CampoHardware("GPU", null, "WMI/DXGI", agora, Disponibilidade.Ausente)]));

        // Armazenamento
        var discos = ColetarDiscos(avisos, out var smartMotivo);
        var camposDisco = discos.SelectMany(d => new[]
        {
            new CampoHardware(d.Nome, $"{d.Midia} · {d.Barramento} · {Formatos.Bytes(d.Tamanho)} · saúde: {d.Saude}", "Storage MSFT_PhysicalDisk", agora),
            new CampoHardware(d.Nome + " · temperatura / desgaste",
                d.TemperaturaC is null && d.DesgastePercentual is null ? null : $"{(d.TemperaturaC is { } tc ? tc + " °C" : "—")} / {(d.DesgastePercentual is { } w ? w + " %" : "—")}",
                "Storage MSFT_StorageReliabilityCounter", agora,
                d.TemperaturaC is null && d.DesgastePercentual is null ? Disponibilidade.Ausente : Disponibilidade.Disponivel, d.MotivoSmartIndisponivel),
        }).ToList();
        secoes.Add(new SecaoHardware("Armazenamento", camposDisco.Count > 0 ? camposDisco
            : [new CampoHardware("Discos físicos", null, "Storage MSFT_PhysicalDisk", agora, Disponibilidade.Ausente, smartMotivo)]));

        secoes.Add(new SecaoHardware("Sensores",
        [
            new CampoHardware("Sensores ao vivo", null, "—", agora, Disponibilidade.NaoSuportado,
                "precisa de um driver que o app não instala"),
        ]));

        return new InventarioHardware(secoes, win, gpus, discos, avisos, agora);
    }

    private static VersaoWindows LerVersaoWindows(ManagementBaseObject? so)
    {
        string? disp = null, edicao = null;
        int? build = null, ubr = null;
        try
        {
            using var k = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64).OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            disp = k?.GetValue("DisplayVersion") as string;
            edicao = k?.GetValue("EditionID") as string;
            build = int.TryParse(k?.GetValue("CurrentBuild") as string, NumberStyles.Integer, CultureInfo.InvariantCulture, out var b) ? b : null;
            ubr = k?.GetValue("UBR") is int u ? u : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
        }

        return new VersaoWindows(Prop(so, "Caption")?.ToString()?.Trim(), disp, build, ubr, edicao, Prop(so, "OSArchitecture")?.ToString());
    }

    private static List<GpuInfo> ColetarGpus(List<string> avisos)
    {
        var wmi = Consultar(@"root\cimv2", "SELECT Name, DriverVersion, DriverDate, AdapterRAM, PNPDeviceID FROM Win32_VideoController", avisos);
        var dxgi = Dxgi.Listar(avisos);
        var registro = VramRegistro();
        var lista = new List<GpuInfo>();
        foreach (var v in wmi.Itens)
        {
            var nome = Prop(v, "Name")?.ToString() ?? "?";
            var d = dxgi.FirstOrDefault(x => string.Equals(x.Descricao, nome, StringComparison.OrdinalIgnoreCase));
            var reg = registro.FirstOrDefault(r => string.Equals(r.Nome, nome, StringComparison.OrdinalIgnoreCase));
            var (bytes, origem) = MapeamentoHardware.EscolherVram(d.Dedicada > 0 ? d.Dedicada : null, reg.Qw, reg.Dw, Prop(v, "AdapterRAM") as uint?);
            lista.Add(new GpuInfo(nome, Prop(v, "DriverVersion")?.ToString(), Prop(v, "DriverDate") is string dd ? DataCim(dd) : null,
                bytes, d.Compartilhada > 0 ? d.Compartilhada : null, d.Software, origem));
        }

        foreach (var d in dxgi.Where(x => lista.All(g => !string.Equals(g.Nome, x.Descricao, StringComparison.OrdinalIgnoreCase))))
        {
            lista.Add(new GpuInfo(d.Descricao, null, null, d.Dedicada, d.Compartilhada, d.Software, "DXGI"));
        }

        return lista;
    }

    private static List<(string Nome, long? Qw, long? Dw)> VramRegistro()
    {
        var lista = new List<(string, long?, long?)>();
        try
        {
            using var classe = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
            foreach (var sub in classe?.GetSubKeyNames() ?? [])
            {
                if (sub.Length != 4 || !sub.All(char.IsAsciiDigit))
                {
                    continue;
                }

                try
                {
                    using var k = classe!.OpenSubKey(sub);
                    var nome = k?.GetValue("DriverDesc") as string;
                    if (nome is null)
                    {
                        continue;
                    }

                    long? qw = k!.GetValue("HardwareInformation.qwMemorySize") switch
                    {
                        long l => l,
                        byte[] b when b.Length >= 8 => BitConverter.ToInt64(b),
                        _ => null,
                    };
                    long? dw = k.GetValue("HardwareInformation.MemorySize") switch
                    {
                        int n => (uint)n,
                        byte[] b when b.Length >= 4 => BitConverter.ToUInt32(b),
                        _ => null,
                    };
                    lista.Add((nome, qw, dw));
                }
                catch (System.Security.SecurityException)
                {
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
        }

        return lista;
    }

    private static List<DiscoFisicoInfo> ColetarDiscos(List<string> avisos, out string? motivo)
    {
        motivo = null;
        var fisicos = Consultar(@"root\Microsoft\Windows\Storage", "SELECT DeviceId, FriendlyName, MediaType, BusType, Size, HealthStatus FROM MSFT_PhysicalDisk", avisos);
        if (fisicos.Disponibilidade != Disponibilidade.Disponivel)
        {
            motivo = fisicos.Motivo;
        }

        var contadores = Consultar(@"root\Microsoft\Windows\Storage", "SELECT DeviceId, Temperature, Wear FROM MSFT_StorageReliabilityCounter", null);
        var semSmart = contadores.Disponibilidade switch
        {
            Disponibilidade.AcessoInsuficiente => "precisa abrir o app como administrador",
            Disponibilidade.Disponivel => null,
            _ => "o controlador ou o driver não expõe esses dados",
        };
        var lista = new List<DiscoFisicoInfo>();
        foreach (var d in fisicos.Itens)
        {
            var id = Prop(d, "DeviceId")?.ToString();
            var bus = Prop(d, "BusType") is ushort b ? (int?)b : null;
            var c = contadores.Itens.FirstOrDefault(x => Prop(x, "DeviceId")?.ToString() == id);
            int? temp = c is not null && Prop(c, "Temperature") is byte t && t > 0 ? t : null;
            int? wear = c is not null && Prop(c, "Wear") is byte w ? w : null;
            var motivoDisco = temp is null && wear is null
                ? semSmart ?? (MapeamentoHardware.BarramentoSemSmartProvavel(bus) ? "barramento USB/RAID/virtual costuma não repassar SMART" : "não informado pelo disco")
                : null;
            lista.Add(new DiscoFisicoInfo(
                Prop(d, "FriendlyName")?.ToString()?.Trim() ?? "Disco " + id,
                MapeamentoHardware.Midia(Prop(d, "MediaType") is ushort mt ? mt : null),
                MapeamentoHardware.Barramento(bus),
                Prop(d, "Size") is ulong sz ? (long)sz : null,
                MapeamentoHardware.Saude(Prop(d, "HealthStatus") is ushort hs ? hs : null),
                temp, wear, motivoDisco));
        }

        return lista;
    }

    internal sealed record Resultado(List<ManagementBaseObject> Itens, Disponibilidade Disponibilidade, string? Motivo);

    internal static Resultado Consultar(string escopo, string wql, List<string>? avisos)
    {
        try
        {
            using var s = new ManagementObjectSearcher(new ManagementScope(@"\\.\" + escopo), new ObjectQuery(wql), Opcoes);
            var lista = s.Get().Cast<ManagementBaseObject>().ToList();
            return new Resultado(lista, Disponibilidade.Disponivel, null);
        }
        catch (ManagementException ex) when (ex.ErrorCode == ManagementStatus.AccessDenied)
        {
            avisos?.Add($"Acesso insuficiente: {escopo}");
            return new Resultado([], Disponibilidade.AcessoInsuficiente, "acesso insuficiente com a conta atual");
        }
        catch (ManagementException ex) when (ex.ErrorCode is ManagementStatus.InvalidNamespace or ManagementStatus.InvalidClass or ManagementStatus.NotFound)
        {
            return new Resultado([], Disponibilidade.NaoSuportado, "não suportado neste Windows");
        }
        catch (ManagementException ex) when (ex.ErrorCode == ManagementStatus.Timedout)
        {
            avisos?.Add($"Demorou demais para responder: {wql}");
            return new Resultado([], Disponibilidade.Erro, "demorou demais para responder");
        }
        catch (Exception ex) when (ex is ManagementException or COMException or UnauthorizedAccessException)
        {
            avisos?.Add($"Falha em {escopo}: {ex.Message}");
            return new Resultado([], ex is UnauthorizedAccessException ? Disponibilidade.AcessoInsuficiente : Disponibilidade.Erro, ex.Message);
        }
    }

    private static CampoHardware Campo(string rotulo, string? valor, string origem, Resultado? r)
    {
        if (r is not null && r.Disponibilidade != Disponibilidade.Disponivel)
        {
            return new CampoHardware(rotulo, null, origem, DateTimeOffset.Now, r.Disponibilidade, r.Motivo);
        }

        return MapeamentoHardware.EhNaoInformado(valor)
            ? new CampoHardware(rotulo, null, origem, DateTimeOffset.Now, Disponibilidade.Ausente, "não informado pelo firmware")
            : new CampoHardware(rotulo, valor, origem, DateTimeOffset.Now);
    }

    private static CampoHardware Indisponivel(string rotulo, Resultado r) =>
        new(rotulo, null, "WMI", DateTimeOffset.Now, r.Disponibilidade == Disponibilidade.Disponivel ? Disponibilidade.Ausente : r.Disponibilidade, r.Motivo);

    private static string? Limpo(ManagementBaseObject? o, string p)
    {
        var s = Prop(o, p)?.ToString()?.Trim();
        return MapeamentoHardware.EhNaoInformado(s) ? null : s;
    }

    internal static object? Prop(ManagementBaseObject? o, string p)
    {
        if (o is null)
        {
            return null;
        }

        try
        {
            return o.Properties[p]?.Value;
        }
        catch (ManagementException)
        {
            return null;
        }
    }

    internal static DateTime? DataCim(string s)
    {
        try
        {
            return ManagementDateTimeConverter.ToDateTime(s);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }
}
