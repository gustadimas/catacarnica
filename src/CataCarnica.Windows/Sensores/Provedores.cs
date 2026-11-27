using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using CataCarnica.Core.Sensors;
using CataCarnica.Windows.Sensores.Interop;

namespace CataCarnica.Windows.Sensores;

/// <summary>
/// Carrega DLLs de fabricante só por caminho absoluto (System32 / pasta da NVIDIA), nunca pelo nome solto (evita DLL hijack).
/// As DLLs são as instaladas pelos drivers do PC; nada é redistribuído.
/// </summary>
[SupportedOSPlatform("windows")]
public static class CarregadorNativo
{
    private static int _registrado;

    public static void Registrar()
    {
        if (Interlocked.Exchange(ref _registrado, 1) == 1)
        {
            return;
        }

        NativeLibrary.SetDllImportResolver(typeof(CarregadorNativo).Assembly, Resolver);
    }

    private static nint Resolver(string nome, Assembly assembly, DllImportSearchPath? caminho)
    {
        IEnumerable<string> candidatos = nome.ToUpperInvariant() switch
        {
            "NVML.DLL" =>
            [
                Path.Combine(Environment.SystemDirectory, "nvml.dll"),
                Path.Combine(Environment.GetEnvironmentVariable("ProgramW6432") ?? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "NVIDIA Corporation", "NVSMI", "nvml.dll"),
            ],
            "CONTROLLIB.DLL" => [Path.Combine(Environment.SystemDirectory, "ControlLib.dll")],
            _ => [],
        };
        foreach (var c in candidatos)
        {
            if (File.Exists(c) && NativeLibrary.TryLoad(c, out var h))
            {
                return h;
            }
        }

        return 0;
    }

    public static bool Existe(string dll) => dll.ToUpperInvariant() switch
    {
        "NVML.DLL" => File.Exists(Path.Combine(Environment.SystemDirectory, "nvml.dll"))
            || File.Exists(Path.Combine(Environment.GetEnvironmentVariable("ProgramW6432") ?? string.Empty, "NVIDIA Corporation", "NVSMI", "nvml.dll")),
        _ => File.Exists(Path.Combine(Environment.SystemDirectory, dll)),
    };
}

/// <summary>Base com dicionário de sensores por chave estável.</summary>
public abstract class ProvedorBase : IProvedorSensores
{
    private readonly List<SensorVivo> _lista = [];
    private readonly Dictionary<string, SensorVivo> _porId = new(StringComparer.Ordinal);

    public abstract string Nome { get; }

    public virtual TimeSpan Intervalo => TimeSpan.FromSeconds(1);

    public IReadOnlyList<SensorVivo> Sensores => _lista;

    public abstract void Inicializar();

    public abstract void Atualizar();

    protected SensorVivo Sensor(string id, string grupo, string nome, TipoSensor tipo, string unidade, string origem, string? nota = null)
    {
        if (!_porId.TryGetValue(id, out var s))
        {
            s = new SensorVivo(id, grupo, nome, tipo, unidade, origem) { Nota = nota };
            _porId[id] = s;
            _lista.Add(s);
        }

        return s;
    }

    protected virtual void Dispose(bool disposing)
    {
    }

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }
}

/// <summary>Contadores de desempenho (PDH, nomes em inglês independentes do idioma): CPU, GPU genérica, disco, rede, zona térmica.</summary>
[SupportedOSPlatform("windows")]
public sealed unsafe class ProvedorPdh : ProvedorBase
{
    private const string Origem = "PDH";
    private nint _consulta;
    private readonly Dictionary<string, nint> _contadores = new(StringComparer.Ordinal);
    private Dictionary<long, string> _gpus = [];

    public override string Nome => "Contadores do Windows (PDH)";

    private static readonly string[] Caminhos =
    [
        @"\Processor Information(_Total)\% Processor Utility",
        @"\Processor Information(*)\% Processor Utility",
        @"\Processor Information(*)\Processor Frequency",
        @"\Processor Information(*)\% Processor Performance",
        @"\GPU Engine(*)\Utilization Percentage",
        @"\GPU Adapter Memory(*)\Dedicated Usage",
        @"\GPU Adapter Memory(*)\Shared Usage",
        @"\PhysicalDisk(*)\% Idle Time",
        @"\PhysicalDisk(*)\Disk Read Bytes/sec",
        @"\PhysicalDisk(*)\Disk Write Bytes/sec",
        @"\Network Interface(*)\Bytes Received/sec",
        @"\Network Interface(*)\Bytes Sent/sec",
        @"\Thermal Zone Information(*)\High Precision Temperature",
    ];

    public override void Inicializar()
    {
        var st = Pdh.PdhOpenQueryW(null, 0, out _consulta);
        if (st != 0)
        {
            throw new InvalidOperationException($"PdhOpenQuery falhou (0x{st:X8}).");
        }

        foreach (var c in Caminhos)
        {
            if (Pdh.PdhAddEnglishCounterW(_consulta, c, 0, out var h) == 0)
            {
                _contadores[c] = h;
            }
        }

        var avisos = new List<string>();
        _gpus = Hardware.Dxgi.Listar(avisos).Where(a => !a.Software).GroupBy(a => a.Luid).ToDictionary(g => g.Key, g => g.First().Descricao);
        Pdh.PdhCollectQueryData(_consulta);
        Sensor("cpu/total", "CPU", "Uso total", TipoSensor.Carga, "%", Origem + " % Processor Utility");
    }

    public override void Atualizar()
    {
        var st = Pdh.PdhCollectQueryData(_consulta);
        if (st != 0)
        {
            throw new InvalidOperationException($"PdhCollectQueryData 0x{st:X8}");
        }

        if (Unico(@"\Processor Information(_Total)\% Processor Utility") is { } total)
        {
            Sensor("cpu/total", "CPU", "Uso total", TipoSensor.Carga, "%", Origem + " % Processor Utility").Registrar(Math.Min(100, total));
        }

        var freq = Mapa(@"\Processor Information(*)\Processor Frequency");
        var perf = Mapa(@"\Processor Information(*)\% Processor Performance");
        foreach (var (inst, uso) in Vetor(@"\Processor Information(*)\% Processor Utility"))
        {
            if (InstanciasPdh.Nucleo(inst) is not { } n)
            {
                continue;
            }

            var rotulo = n.Grupo == 0 ? $"Núcleo lógico {n.Nucleo}" : $"Núcleo lógico {n.Grupo}:{n.Nucleo}";
            Sensor($"cpu/{inst}/uso", "CPU", rotulo + " — uso", TipoSensor.Carga, "%", Origem).Registrar(Math.Min(100, uso));
            if (freq.TryGetValue(inst, out var f) && perf.TryGetValue(inst, out var p) && f > 0)
            {
                Sensor($"cpu/{inst}/clock", "CPU", rotulo + " — clock efetivo", TipoSensor.Clock, "MHz", Origem + " Frequency × % Performance").Registrar(f * p / 100);
            }
        }

        if (freq.TryGetValue("_Total", out var ft) && perf.TryGetValue("_Total", out var pt) && ft > 0)
        {
            Sensor("cpu/clock", "CPU", "Clock efetivo médio", TipoSensor.Clock, "MHz", Origem + " Frequency × % Performance").Registrar(ft * pt / 100);
        }

        foreach (var (luid, uso) in InstanciasPdh.UsoGpu(Vetor(@"\GPU Engine(*)\Utilization Percentage")))
        {
            if (Grupo(luid) is { } g)
            {
                Sensor($"gpu/{luid:X}/uso", g, "Uso (como no Gerenciador de Tarefas)", TipoSensor.Carga, "%", Origem + " GPU Engine").Registrar(uso.Total);
            }
        }

        foreach (var (inst, v) in Vetor(@"\GPU Adapter Memory(*)\Dedicated Usage"))
        {
            if (InstanciasPdh.Luid(inst) is { } luid && Grupo(luid) is { } g)
            {
                Sensor($"gpu/{luid:X}/vram", g, "Memória dedicada em uso", TipoSensor.Memoria, "B", Origem + " GPU Adapter Memory").Registrar(v);
            }
        }

        foreach (var (inst, v) in Vetor(@"\GPU Adapter Memory(*)\Shared Usage"))
        {
            if (InstanciasPdh.Luid(inst) is { } luid && Grupo(luid) is { } g)
            {
                Sensor($"gpu/{luid:X}/comp", g, "Memória compartilhada em uso", TipoSensor.Memoria, "B", Origem + " GPU Adapter Memory").Registrar(v);
            }
        }

        var leitura = Mapa(@"\PhysicalDisk(*)\Disk Read Bytes/sec");
        var escrita = Mapa(@"\PhysicalDisk(*)\Disk Write Bytes/sec");
        foreach (var (inst, ocioso) in Vetor(@"\PhysicalDisk(*)\% Idle Time"))
        {
            if (inst == "_Total")
            {
                continue;
            }

            var g = "Disco " + inst;
            Sensor($"disco/{inst}/ativo", g, "Atividade", TipoSensor.Carga, "%", Origem + " PhysicalDisk").Registrar(Math.Clamp(100 - ocioso, 0, 100));
            if (leitura.TryGetValue(inst, out var r))
            {
                Sensor($"disco/{inst}/leitura", g, "Leitura", TipoSensor.Taxa, "B/s", Origem).Registrar(r);
            }

            if (escrita.TryGetValue(inst, out var w))
            {
                Sensor($"disco/{inst}/escrita", g, "Escrita", TipoSensor.Taxa, "B/s", Origem).Registrar(w);
            }
        }

        var enviado = Mapa(@"\Network Interface(*)\Bytes Sent/sec");
        foreach (var (inst, rec) in Vetor(@"\Network Interface(*)\Bytes Received/sec"))
        {
            Sensor($"rede/{inst}/rx", "Rede", inst + " — recebendo", TipoSensor.Taxa, "B/s", Origem).Registrar(rec);
            if (enviado.TryGetValue(inst, out var tx))
            {
                Sensor($"rede/{inst}/tx", "Rede", inst + " — enviando", TipoSensor.Taxa, "B/s", Origem).Registrar(tx);
            }
        }

        foreach (var (inst, decimosK) in Vetor(@"\Thermal Zone Information(*)\High Precision Temperature"))
        {
            if (decimosK > 0)
            {
                Sensor($"acpi/{inst}", "Zonas térmicas ACPI", inst, TipoSensor.Temperatura, "°C", Origem + " Thermal Zone",
                    "Zona térmica ACPI do firmware — não é a temperatura do processador").Registrar(Math.Round((decimosK / 10.0) - 273.15, 1));
            }
        }
    }

    private string? Grupo(long luid) => _gpus.TryGetValue(luid, out var nome) ? "GPU — " + nome : null;

    private double? Unico(string caminho)
    {
        if (!_contadores.TryGetValue(caminho, out var c))
        {
            return null;
        }

        return Pdh.PdhGetFormattedCounterValue(c, Pdh.FMT_DOUBLE | Pdh.FMT_NOCAP100, out _, out var v) == 0 && v.CStatus is 0 or 1 ? v.doubleValue : null;
    }

    private Dictionary<string, double> Mapa(string caminho)
    {
        var d = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        foreach (var (k, v) in Vetor(caminho))
        {
            d[k] = v;
        }

        return d;
    }

    private List<(string Instancia, double Valor)> Vetor(string caminho)
    {
        var lista = new List<(string, double)>();
        if (!_contadores.TryGetValue(caminho, out var c))
        {
            return lista;
        }

        uint tam = 0;
        var st = Pdh.PdhGetFormattedCounterArrayW(c, Pdh.FMT_DOUBLE | Pdh.FMT_NOCAP100, ref tam, out _, null);
        if (st != Pdh.MORE_DATA || tam == 0)
        {
            return lista;
        }

        var buffer = new byte[tam];
        fixed (byte* p = buffer)
        {
            st = Pdh.PdhGetFormattedCounterArrayW(c, Pdh.FMT_DOUBLE | Pdh.FMT_NOCAP100, ref tam, out var n, p);
            if (st != 0)
            {
                return lista;
            }

            var itens = (Pdh.FmtCounterValueItemW*)p;
            for (var i = 0; i < n; i++)
            {
                if (itens[i].FmtValue.CStatus is 0 or 1 && itens[i].szName is not null)
                {
                    lista.Add((new string(itens[i].szName), itens[i].FmtValue.doubleValue));
                }
            }
        }

        return lista;
    }

    protected override void Dispose(bool disposing)
    {
        if (_consulta != 0)
        {
            Pdh.PdhCloseQuery(_consulta);
            _consulta = 0;
        }
    }
}

/// <summary>Memória física (GlobalMemoryStatusEx) e bateria (GetSystemPowerStatus).</summary>
[SupportedOSPlatform("windows")]
public sealed class ProvedorSistema : ProvedorBase
{
    public override string Nome => "Memória e energia";

    public override void Inicializar()
    {
    }

    public override void Atualizar()
    {
        var m = new Win.MEMORYSTATUSEX { dwLength = 64 };
        if (Win.GlobalMemoryStatusEx(ref m))
        {
            Sensor("ram/uso", "Memória", "Em uso", TipoSensor.Memoria, "B", "GlobalMemoryStatusEx").Registrar(m.ullTotalPhys - m.ullAvailPhys);
            Sensor("ram/carga", "Memória", "Carga", TipoSensor.Carga, "%", "GlobalMemoryStatusEx").Registrar(m.dwMemoryLoad);
            Sensor("ram/total", "Memória", "Total visível", TipoSensor.Memoria, "B", "GlobalMemoryStatusEx").Registrar(m.ullTotalPhys);
            Sensor("ram/commit", "Memória", "Confirmada (commit)", TipoSensor.Memoria, "B", "GlobalMemoryStatusEx").Registrar(m.ullTotalPageFile - m.ullAvailPageFile);
        }

        if (Win.GetSystemPowerStatus(out var p) && (p.BatteryFlag & 128) == 0 && p.BatteryFlag != 255)
        {
            if (p.BatteryLifePercent != 255)
            {
                Sensor("bat/nivel", "Bateria", "Carga", TipoSensor.Nivel, "%", "GetSystemPowerStatus").Registrar(p.BatteryLifePercent);
            }

            Sensor("bat/tomada", "Bateria", "Na tomada", TipoSensor.Nivel, "", "GetSystemPowerStatus").Registrar(p.ACLineStatus == 1 ? 1 : 0);
        }
    }
}

/// <summary>GPUs NVIDIA pela NVML do driver (temperatura, hotspot, clocks, potência, ventoinhas, uso, VRAM).</summary>
[SupportedOSPlatform("windows")]
public sealed unsafe class ProvedorNvml : ProvedorBase
{
    private readonly List<(nint Handle, string Grupo, uint Fans)> _gpus = [];
    private bool _iniciado;

    public override string Nome => "NVIDIA (NVML)";

    public override void Inicializar()
    {
        CarregadorNativo.Registrar();
        if (!CarregadorNativo.Existe("nvml.dll"))
        {
            throw new InvalidOperationException("driver NVIDIA não encontrado");
        }

        Checar(Nvml.nvmlInit_v2(), "nvmlInit");
        _iniciado = true;
        Checar(Nvml.nvmlDeviceGetCount_v2(out var n), "nvmlDeviceGetCount");
        for (uint i = 0; i < n; i++)
        {
            if (Nvml.nvmlDeviceGetHandleByIndex_v2(i, out var h) != 0)
            {
                continue;
            }

            var nome = new byte[Nvml.DEVICE_NAME_V2_BUFFER_SIZE];
            fixed (byte* p = nome)
            {
                Nvml.nvmlDeviceGetName(h, p, (uint)nome.Length);
            }

            var texto = Encoding.UTF8.GetString(nome).TrimEnd('\0');
            uint fans = Nvml.nvmlDeviceGetNumFans(h, out var f) == 0 ? f : 0;
            _gpus.Add((h, $"GPU — {texto} (NVML)", fans));
        }
    }

    public override void Atualizar()
    {
        for (var i = 0; i < _gpus.Count; i++)
        {
            var (h, g, fans) = _gpus[i];
            var o = "NVML";
            Temperatura(h, Nvml.TEMPERATURE_GPU, Sensor($"nv/{i}/temp", g, "Temperatura", TipoSensor.Temperatura, "°C", o));
            Temperatura(h, Nvml.TEMPERATURE_GPU_MAX, Sensor($"nv/{i}/hotspot", g, "Hotspot (ponto mais quente)", TipoSensor.Temperatura, "°C", o));
            Campo(h, Nvml.FI_DEV_MEMORY_TEMP, Sensor($"nv/{i}/memtemp", g, "Temperatura da memória", TipoSensor.Temperatura, "°C", o));
            Aplicar(Nvml.nvmlDeviceGetClockInfo(h, Nvml.CLOCK_GRAPHICS, out var cg), cg, Sensor($"nv/{i}/clock", g, "Clock do núcleo", TipoSensor.Clock, "MHz", o));
            Aplicar(Nvml.nvmlDeviceGetClockInfo(h, Nvml.CLOCK_MEM, out var cm), cm, Sensor($"nv/{i}/memclock", g, "Clock da memória", TipoSensor.Clock, "MHz", o));
            Aplicar(Nvml.nvmlDeviceGetPowerUsage(h, out var mw), mw / 1000.0, Sensor($"nv/{i}/power", g, "Consumo", TipoSensor.Potencia, "W", o));
            var r = Nvml.nvmlDeviceGetUtilizationRates(h, out var u);
            Aplicar(r, u.gpu, Sensor($"nv/{i}/uso", g, "Uso do núcleo", TipoSensor.Carga, "%", o));
            Aplicar(r, u.memory, Sensor($"nv/{i}/usomem", g, "Uso do controlador de memória", TipoSensor.Carga, "%", o));
            var mem = new Nvml.Memory_v2 { version = Nvml.Memory_v2_ver };
            r = Nvml.nvmlDeviceGetMemoryInfo_v2(h, &mem);
            Aplicar(r, mem.used, Sensor($"nv/{i}/vram", g, "VRAM em uso", TipoSensor.Memoria, "B", o));
            Aplicar(r, mem.total, Sensor($"nv/{i}/vramtotal", g, "VRAM total", TipoSensor.Memoria, "B", o));
            for (uint f = 0; f < fans; f++)
            {
                Aplicar(Nvml.nvmlDeviceGetFanSpeed_v2(h, f, out var pct), pct, Sensor($"nv/{i}/fan{f}", g, $"Ventoinha {f + 1}", TipoSensor.Ventoinha, "%", o));
            }
        }
    }

    private static void Temperatura(nint h, int tipo, SensorVivo s)
    {
        var t = new Nvml.Temperature { version = Nvml.Temperature_v1, sensorType = tipo };
        var r = Nvml.nvmlDeviceGetTemperatureV(h, &t);
        if (r == 0)
        {
            s.Registrar(t.temperature);
        }
        else if (tipo == Nvml.TEMPERATURE_GPU && Nvml.nvmlDeviceGetTemperature(h, tipo, out var c) == 0)
        {
            s.Registrar(c);
        }
        else
        {
            Marcar(r, s, tipo == Nvml.TEMPERATURE_GPU_MAX ? "atualize o driver NVIDIA para ler o hotspot" : null);
        }
    }

    private static void Campo(nint h, uint id, SensorVivo s)
    {
        var fv = new Nvml.FieldValue { fieldId = id };
        var r = Nvml.nvmlDeviceGetFieldValues(h, 1, &fv);
        if (r != 0 || fv.nvmlReturn != 0)
        {
            Marcar(r != 0 ? r : fv.nvmlReturn, s, null);
            return;
        }

        double v = fv.valueType switch
        {
            0 => fv.value.dVal,
            1 => fv.value.uiVal,
            2 or 3 => fv.value.ullVal,
            5 => fv.value.siVal,
            _ => (long)fv.value.ullVal,
        };
        if (v > 0)
        {
            s.Registrar(v);
        }
        else
        {
            s.Marcar(EstadoSensor.NaoSuportado, "não informado pela GPU");
        }
    }

    private static void Aplicar(int r, double valor, SensorVivo s)
    {
        if (r == 0)
        {
            s.Registrar(valor);
        }
        else
        {
            Marcar(r, s, null);
        }
    }

    private static void Marcar(int r, SensorVivo s, string? dica)
    {
        var (estado, motivo) = r switch
        {
            Nvml.ERROR_NOT_SUPPORTED => (EstadoSensor.NaoSuportado, dica ?? "não suportado por esta GPU"),
            Nvml.ERROR_NO_PERMISSION => (EstadoSensor.ExigeAdmin, "sem permissão"),
            Nvml.ERROR_GPU_IS_LOST => (EstadoSensor.Falhou, "GPU perdida"),
            Nvml.ERROR_DRIVER_NOT_LOADED or Nvml.ERROR_LIBRARY_NOT_FOUND => (EstadoSensor.DriverAusente, "driver não carregado"),
            _ => (EstadoSensor.Falhou, $"NVML {r}"),
        };
        s.Marcar(estado, motivo);
    }

    private static void Checar(int r, string op)
    {
        if (r != 0)
        {
            throw new InvalidOperationException($"{op} devolveu {r}");
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (_iniciado)
        {
            Nvml.nvmlShutdown();
            _iniciado = false;
        }
    }
}

/// <summary>GPUs AMD pelo ADLX do driver (interfaces C por vtable; slots conferidos no header ADLX 2.0.0.125).</summary>
[SupportedOSPlatform("windows")]
public sealed unsafe class ProvedorAdlx : ProvedorBase
{
    private nint _lib;
    private nint _sistema;
    private nint _monitor;
    private readonly List<(nint Gpu, string Grupo, bool[] Suporte)> _gpus = [];

    public override string Nome => "AMD (ADLX)";

    public override void Inicializar()
    {
        var caminho = Path.Combine(Environment.SystemDirectory, "amdadlx64.dll");
        if (!File.Exists(caminho) || !NativeLibrary.TryLoad(caminho, out _lib))
        {
            throw new InvalidOperationException("driver AMD (ADLX) não encontrado");
        }

        var init = (delegate* unmanaged[Cdecl]<ulong, nint*, int>)NativeLibrary.GetExport(_lib, "ADLXInitialize");
        nint sys;
        var r = init(Adlx.FULL_VERSION, &sys);
        if (r is not (Adlx.OK or Adlx.ALREADY_INITIALIZED) || sys == 0)
        {
            throw new InvalidOperationException($"ADLXInitialize devolveu {r}");
        }

        _sistema = sys;
        if (Adlx.GetPerfServices(_sistema, out _monitor) != 0 || _monitor == 0)
        {
            throw new InvalidOperationException("ADLX sem serviço de monitoramento");
        }

        nint lista;
        var getGpus = (delegate* unmanaged[Stdcall]<nint, nint*, int>)(*(nint**)_sistema)[1];
        if (getGpus(_sistema, &lista) != 0 || lista == 0)
        {
            return;
        }

        var tamanho = ((delegate* unmanaged[Stdcall]<nint, uint>)(*(nint**)lista)[3])(lista);
        var at = (delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)(*(nint**)lista)[7];
        fixed (char* iid = "IADLXGPU")
        {
            for (uint i = 0; i < tamanho; i++)
            {
                nint item;
                if (at(lista, i, &item) != 0 || item == 0)
                {
                    continue;
                }

                nint gpu;
                var qi = (delegate* unmanaged[Stdcall]<nint, char*, nint*, int>)(*(nint**)item)[2];
                var ok = qi(item, iid, &gpu) == 0 && gpu != 0;
                Adlx.Release(item);
                if (!ok)
                {
                    continue;
                }

                byte* nomePtr;
                var nome = ((delegate* unmanaged[Stdcall]<nint, byte**, int>)(*(nint**)gpu)[7])(gpu, &nomePtr) == 0 && nomePtr != null
                    ? Marshal.PtrToStringUTF8((nint)nomePtr) ?? $"AMD {i}"
                    : $"AMD {i}";
                _gpus.Add((gpu, $"GPU — {nome} (ADLX)", Suporte(gpu)));
            }
        }

        Adlx.Release(lista);
    }

    /// <summary>Índices: 0 uso, 1 clock, 2 temperatura, 3 hotspot, 4 potência, 5 placa, 6 ventoinha, 7 VRAM.</summary>
    private bool[] Suporte(nint gpu)
    {
        var s = new bool[8];
        nint sup;
        var getSup = (delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)(*(nint**)_monitor)[21];
        if (getSup(_monitor, gpu, &sup) != 0 || sup == 0)
        {
            return s;
        }

        int[] slots = [3, 4, 6, 7, 8, 9, 10, 11];
        for (var i = 0; i < slots.Length; i++)
        {
            byte b = 0;
            var f = (delegate* unmanaged[Stdcall]<nint, byte*, int>)(*(nint**)sup)[slots[i]];
            s[i] = f(sup, &b) == 0 && b != 0;
        }

        Adlx.Release(sup);
        return s;
    }

    public override void Atualizar()
    {
        var getMetrics = (delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)(*(nint**)_monitor)[18];
        for (var i = 0; i < _gpus.Count; i++)
        {
            var (gpu, g, sup) = _gpus[i];
            nint m;
            if (getMetrics(_monitor, gpu, &m) != 0 || m == 0)
            {
                throw new InvalidOperationException("ADLX: métricas indisponíveis (GPU inativa?)");
            }

            try
            {
                Double(m, 4, sup[0], Sensor($"amd/{i}/uso", g, "Uso", TipoSensor.Carga, "%", "ADLX"));
                Int(m, 5, sup[1], Sensor($"amd/{i}/clock", g, "Clock do núcleo", TipoSensor.Clock, "MHz", "ADLX"));
                Double(m, 7, sup[2], Sensor($"amd/{i}/temp", g, "Temperatura", TipoSensor.Temperatura, "°C", "ADLX"));
                Double(m, 8, sup[3], Sensor($"amd/{i}/hotspot", g, "Hotspot (junção)", TipoSensor.Temperatura, "°C", "ADLX"));
                Double(m, 9, sup[4], Sensor($"amd/{i}/power", g, "Consumo do chip", TipoSensor.Potencia, "W", "ADLX"));
                Double(m, 10, sup[5], Sensor($"amd/{i}/board", g, "Consumo da placa", TipoSensor.Potencia, "W", "ADLX"));
                Int(m, 11, sup[6], Sensor($"amd/{i}/fan", g, "Ventoinha", TipoSensor.Ventoinha, "RPM", "ADLX"));
                if (sup[7])
                {
                    int mb;
                    if (((delegate* unmanaged[Stdcall]<nint, int*, int>)(*(nint**)m)[12])(m, &mb) == 0)
                    {
                        Sensor($"amd/{i}/vram", g, "VRAM em uso", TipoSensor.Memoria, "B", "ADLX").Registrar(mb * 1024.0 * 1024.0);
                    }
                }
                else
                {
                    Sensor($"amd/{i}/vram", g, "VRAM em uso", TipoSensor.Memoria, "B", "ADLX").Marcar(EstadoSensor.NaoSuportado, "não suportado por esta GPU");
                }
            }
            finally
            {
                Adlx.Release(m);
            }
        }
    }

    private static void Double(nint m, int slot, bool suportado, SensorVivo s)
    {
        if (!suportado)
        {
            s.Marcar(EstadoSensor.NaoSuportado, "não suportado por esta GPU");
            return;
        }

        if (Adlx.GetDouble(m, slot, out var v) == 0)
        {
            s.Registrar(v);
        }
        else
        {
            s.Marcar(EstadoSensor.Falhou, "sem leitura");
        }
    }

    private static void Int(nint m, int slot, bool suportado, SensorVivo s)
    {
        if (!suportado)
        {
            s.Marcar(EstadoSensor.NaoSuportado, "não suportado por esta GPU");
            return;
        }

        int v;
        if (((delegate* unmanaged[Stdcall]<nint, int*, int>)(*(nint**)m)[slot])(m, &v) == 0)
        {
            s.Registrar(v);
        }
        else
        {
            s.Marcar(EstadoSensor.Falhou, "sem leitura");
        }
    }

    protected override void Dispose(bool disposing)
    {
        foreach (var (gpu, _, _) in _gpus)
        {
            Adlx.Release(gpu);
        }

        _gpus.Clear();
        if (_monitor != 0)
        {
            Adlx.Release(_monitor);
            _monitor = 0;
        }

        if (_lib != 0)
        {
            if (_sistema != 0)
            {
                ((delegate* unmanaged[Cdecl]<int>)NativeLibrary.GetExport(_lib, "ADLXTerminate"))();
                _sistema = 0;
            }

            NativeLibrary.Free(_lib);
            _lib = 0;
        }
    }
}

/// <summary>GPUs Intel pela IGCL do driver (ControlLib.dll): temperatura, clocks, consumo por Δenergia, ventoinha.</summary>
[SupportedOSPlatform("windows")]
public sealed unsafe class ProvedorIgcl : ProvedorBase
{
    private static readonly Guid AppId = new("6f1c9a3e-2b7d-4c58-9e21-0a4c7d5b8e13");
    private nint _api;
    private readonly List<Dispositivo> _devs = [];

    public override string Nome => "Intel (IGCL)";

    private sealed class Dispositivo
    {
        public required string Grupo { get; init; }
        public nint? TempGpu { get; set; }
        public nint? FreqGpu { get; set; }
        public nint? FreqMem { get; set; }
        public nint? Energia { get; set; }
        public nint? Fan { get; set; }
        public (ulong E, ulong T)? UltimaEnergia { get; set; }
    }

    public override void Inicializar()
    {
        CarregadorNativo.Registrar();
        if (!CarregadorNativo.Existe("ControlLib.dll"))
        {
            throw new InvalidOperationException("driver Intel (IGCL) não encontrado");
        }

        var args = new Igcl.InitArgs { Size = (uint)sizeof(Igcl.InitArgs), Version = 0, AppVersion = Igcl.IMPL_VERSION, flags = Igcl.INIT_FLAG_USE_LEVEL_ZERO };
        var g = AppId.ToByteArray();
        args.ApplicationUID.Data1 = BitConverter.ToUInt32(g, 0);
        args.ApplicationUID.Data2 = BitConverter.ToUInt16(g, 4);
        args.ApplicationUID.Data3 = BitConverter.ToUInt16(g, 6);
        for (var i = 0; i < 8; i++)
        {
            args.ApplicationUID.Data4[i] = g[8 + i];
        }

        var r = Igcl.ctlInit(&args, out _api);
        if (r != 0)
        {
            throw new InvalidOperationException($"ctlInit 0x{r:X8}");
        }

        uint n = 0;
        Igcl.ctlEnumerateDevices(_api, ref n, null);
        var devs = new nint[n];
        fixed (nint* p = devs)
        {
            Igcl.ctlEnumerateDevices(_api, ref n, p);
        }

        for (var i = 0; i < n; i++)
        {
            var d = new Dispositivo { Grupo = $"GPU — Intel {i} (IGCL)" };
            foreach (var t in Listar(devs[i], (dev, c, h) => Igcl.ctlEnumTemperatureSensors(dev, ref *c, h)))
            {
                var p = new Igcl.TempProperties { Size = (uint)sizeof(Igcl.TempProperties) };
                if (Igcl.ctlTemperatureGetProperties(t, &p) == 0 && p.type == Igcl.TEMP_SENSORS_GPU)
                {
                    d.TempGpu = t;
                }
            }

            foreach (var f in Listar(devs[i], (dev, c, h) => Igcl.ctlEnumFrequencyDomains(dev, ref *c, h)))
            {
                var p = new Igcl.FreqProperties { Size = (uint)sizeof(Igcl.FreqProperties) };
                if (Igcl.ctlFrequencyGetProperties(f, &p) == 0)
                {
                    if (p.type == Igcl.FREQ_DOMAIN_GPU)
                    {
                        d.FreqGpu = f;
                    }
                    else if (p.type == Igcl.FREQ_DOMAIN_MEMORY)
                    {
                        d.FreqMem = f;
                    }
                }
            }

            d.Energia = Listar(devs[i], (dev, c, h) => Igcl.ctlEnumPowerDomains(dev, ref *c, h)).Cast<nint?>().FirstOrDefault();
            d.Fan = Listar(devs[i], (dev, c, h) => Igcl.ctlEnumFans(dev, ref *c, h)).Cast<nint?>().FirstOrDefault();
            _devs.Add(d);
        }
    }

    private delegate uint Enumerador(nint dev, uint* contagem, nint* handles);

    private static List<nint> Listar(nint dev, Enumerador e)
    {
        uint n = 0;
        if (e(dev, &n, null) != 0 || n == 0)
        {
            return [];
        }

        var h = new nint[n];
        fixed (nint* p = h)
        {
            return e(dev, &n, p) == 0 ? [.. h.Take((int)n)] : [];
        }
    }

    public override void Atualizar()
    {
        for (var i = 0; i < _devs.Count; i++)
        {
            var d = _devs[i];
            var temp = Sensor($"intel/{i}/temp", d.Grupo, "Temperatura", TipoSensor.Temperatura, "°C", "IGCL");
            if (d.TempGpu is { } t && Igcl.ctlTemperatureGetState(t, out var c) == 0 && c > 0)
            {
                temp.Registrar(c);
            }
            else
            {
                temp.Marcar(EstadoSensor.NaoSuportado, "não exposta por esta GPU");
            }

            Freq(d.FreqGpu, Sensor($"intel/{i}/clock", d.Grupo, "Clock do núcleo", TipoSensor.Clock, "MHz", "IGCL"));
            Freq(d.FreqMem, Sensor($"intel/{i}/memclock", d.Grupo, "Clock da memória", TipoSensor.Clock, "MHz", "IGCL"));
            var pw = Sensor($"intel/{i}/power", d.Grupo, "Consumo", TipoSensor.Potencia, "W", "IGCL Δenergia");
            if (d.Energia is { } e)
            {
                var ec = new Igcl.EnergyCounter { Size = (uint)sizeof(Igcl.EnergyCounter) };
                if (Igcl.ctlPowerGetEnergyCounter(e, &ec) == 0)
                {
                    if (d.UltimaEnergia is { } u && ec.timestamp > u.T)
                    {
                        pw.Registrar((ec.energy - u.E) / (double)(ec.timestamp - u.T));
                    }

                    d.UltimaEnergia = (ec.energy, ec.timestamp);
                }
            }
            else
            {
                pw.Marcar(EstadoSensor.NaoSuportado, "não exposto por esta GPU");
            }

            var fan = Sensor($"intel/{i}/fan", d.Grupo, "Ventoinha", TipoSensor.Ventoinha, "RPM", "IGCL");
            if (d.Fan is { } f && Igcl.ctlFanGetState(f, Igcl.FAN_SPEED_UNITS_RPM, out var rpm) == 0 && rpm >= 0)
            {
                fan.Registrar(rpm);
            }
            else
            {
                fan.Marcar(EstadoSensor.NaoSuportado, "não mensurável");
            }
        }
    }

    private static void Freq(nint? h, SensorVivo s)
    {
        if (h is not { } f)
        {
            s.Marcar(EstadoSensor.NaoSuportado, "domínio não exposto");
            return;
        }

        var st = new Igcl.FreqState { Size = (uint)sizeof(Igcl.FreqState) };
        if (Igcl.ctlFrequencyGetState(f, &st) == 0 && st.actual > 0)
        {
            s.Registrar(st.actual);
        }
        else
        {
            s.Marcar(EstadoSensor.Falhou, "sem leitura");
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (_api != 0)
        {
            Igcl.ctlClose(_api);
            _api = 0;
        }
    }
}

/// <summary>Temperatura dos discos (IOCTL_STORAGE_QUERY_PROPERTY, StorageDeviceTemperatureProperty) a cada 5 s, com handle de acesso 0.</summary>
[SupportedOSPlatform("windows")]
public sealed unsafe class ProvedorDiscos : ProvedorBase
{
    private readonly List<(int Numero, string Grupo)> _discos = [];

    public override string Nome => "Discos (IOCTL)";

    public override TimeSpan Intervalo => TimeSpan.FromSeconds(5);

    public override void Inicializar()
    {
        for (var n = 0; n < 16; n++)
        {
            using var h = Abrir(n);
            if (h.IsInvalid)
            {
                continue;
            }

            _discos.Add((n, $"Disco {n} — {Produto(h) ?? "sem nome"}"));
        }
    }

    private static Microsoft.Win32.SafeHandles.SafeFileHandle Abrir(int n) =>
        Win.CreateFile($@"\\.\PhysicalDrive{n}", 0, 3, 0, 3, 0, 0);

    private static string? Produto(Microsoft.Win32.SafeHandles.SafeFileHandle h)
    {
        var q = new Win.STORAGE_PROPERTY_QUERY { PropertyId = Win.StorageDeviceProperty, QueryType = Win.PropertyStandardQuery };
        var buf = new byte[1024];
        fixed (byte* p = buf)
        {
            if (!Win.DeviceIoControl(h, Win.IOCTL_STORAGE_QUERY_PROPERTY, &q, (uint)sizeof(Win.STORAGE_PROPERTY_QUERY), p, (uint)buf.Length, out var lidos, 0) || lidos < 32)
            {
                return null;
            }

            var off = BitConverter.ToInt32(buf, 16);
            if (off <= 0 || off >= lidos)
            {
                return null;
            }

            var fim = Array.IndexOf(buf, (byte)0, off);
            return Encoding.ASCII.GetString(buf, off, (fim < 0 ? (int)lidos : fim) - off).Trim();
        }
    }

    public override void Atualizar()
    {
        foreach (var (n, g) in _discos)
        {
            var s = Sensor($"disco/{n}/temp", g, "Temperatura", TipoSensor.Temperatura, "°C", "IOCTL StorageDeviceTemperatureProperty");
            using var h = Abrir(n);
            if (h.IsInvalid)
            {
                s.Marcar(EstadoSensor.Falhou, "disco indisponível");
                continue;
            }

            var q = new Win.STORAGE_PROPERTY_QUERY { PropertyId = Win.StorageDeviceTemperatureProperty, QueryType = Win.PropertyStandardQuery };
            var buf = new byte[512];
            fixed (byte* p = buf)
            {
                if (!Win.DeviceIoControl(h, Win.IOCTL_STORAGE_QUERY_PROPERTY, &q, (uint)sizeof(Win.STORAGE_PROPERTY_QUERY), p, (uint)buf.Length, out var lidos, 0))
                {
                    var erro = Marshal.GetLastPInvokeError();
                    s.Marcar(erro == 5 ? EstadoSensor.ExigeAdmin : EstadoSensor.NaoSuportado, erro == 5 ? "acesso negado" : "o disco ou o controlador não informa");
                    continue;
                }

                var desc = (Win.STORAGE_TEMPERATURE_DATA_DESCRIPTOR*)p;
                if (desc->InfoCount == 0 || lidos < 24 + 16)
                {
                    s.Marcar(EstadoSensor.NaoSuportado, "sem sensor");
                    continue;
                }

                var info = (Win.STORAGE_TEMPERATURE_INFO*)(p + 24);
                if (info->Temperature == Win.STORAGE_TEMPERATURE_VALUE_NOT_REPORTED)
                {
                    s.Marcar(EstadoSensor.NaoSuportado, "não informado");
                }
                else
                {
                    s.Registrar(info->Temperature);
                }
            }
        }
    }
}
