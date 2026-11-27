// Sessão ETW em tempo real — código próprio (fatos de GUID/ID extraídos do PresentMon v2.6.0, MIT, apenas como referência).
using System.Runtime.InteropServices;

namespace CataCarnica.Windows.Jogos;

internal static class Providers
{
    public static readonly Guid Dxgi = new("CA11C036-0102-4A2D-A6AD-F03CFED5D3C9");
    public static readonly Guid D3D9 = new("783ACA0A-790E-4D7F-8451-AA850511C6B9");
    public static readonly Guid DxgKrnl = new("802EC45A-1E99-4B83-9920-87C98277BA9D");
    public static readonly Guid Win32k = new("8C416C79-D49B-4F01-A467-E56D3AA8234C");
    public static readonly Guid DwmCore = new("9E9BBA3C-2E38-40CB-99F4-9E8281425164");
    public static readonly Guid KernelProcess = new("22FB2CD6-0E7B-422B-A0C7-2FAD1FD0E716");

    // IDs de evento
    public const ushort DxgiPresentStart = 0x2A, DxgiPresentStop = 0x2B, DxgiMpoStart = 0x37, DxgiMpoStop = 0x38;
    public const ushort D3D9PresentStart = 0x01, D3D9PresentStop = 0x02;
    public const ushort ProcStart = 1, ProcStop = 2, ProcRundown = 15;
}

internal sealed unsafe class RealtimeSession : IDisposable
{
    private readonly string _name;
    private ulong _session;
    private ulong _trace = Etw.INVALID_PROCESSTRACE_HANDLE;
    private Thread? _thread;
    private GCHandle _self;

    public long PerfFreq { get; private set; }
    public long StartQpc { get; private set; }
    public Action<IntPtr>? OnEvent { get; set; } // recebe EVENT_RECORD*
    public int ProcessTraceResult { get; private set; }

    public RealtimeSession(string name) => _name = name;

    public int Start()
    {
        LayoutCheck.Assert();
        var status = StartSession();
        if (status == Etw.ERROR_ALREADY_EXISTS)
        {
            StopByName(_name); // sessão órfã de execução anterior (crash)
            status = StartSession();
        }

        if (status != Etw.ERROR_SUCCESS)
        {
            return status;
        }

        // Ordem do PresentMon: backend (kernel/DxgKrnl) antes dos runtimes.
        var kp = EnableWithEventIds(Providers.KernelProcess, Etw.TRACE_LEVEL_INFORMATION, 0x10, 0x10,
            Providers.ProcStart, Providers.ProcStop, Providers.ProcRundown);
        if (kp != Etw.ERROR_SUCCESS && kp != Etw.ERROR_ACCESS_DENIED)
        {
            Stop();
            return kp;
        }

        foreach (var (guid, ids) in new[]
                 {
                     (Providers.Dxgi, new[] { Providers.DxgiPresentStart, Providers.DxgiPresentStop, Providers.DxgiMpoStart, Providers.DxgiMpoStop }),
                     (Providers.D3D9, new[] { Providers.D3D9PresentStart, Providers.D3D9PresentStop }),
                 })
        {
            status = EnableWithEventIds(guid, Etw.TRACE_LEVEL_INFORMATION, 0x8000_0000_0000_0002, 0x8000_0000_0000_0002, ids);
            if (status != Etw.ERROR_SUCCESS)
            {
                Stop();
                return status;
            }
        }

        return Open();
    }

    private int StartSession()
    {
        var p = EVENT_TRACE_PROPERTIES_EX.Create();
        p.Props.Wnode.ClientContext = 1; // QPC
        p.Props.Wnode.Flags = Etw.WNODE_FLAG_TRACED_GUID;
        p.Props.LogFileMode = Etw.EVENT_TRACE_REAL_TIME_MODE;
        p.Props.BufferSize = 64;      // KB (valores do PresentMon)
        p.Props.MinimumBuffers = 32;  // PresentMon usa 256; fase 1 tem volume baixo
        p.Props.MaximumBuffers = 256;
        p.Props.FlushTimer = 1;       // s — latência máxima de entrega
        var status = Etw.StartTraceW(out _session, _name, &p);
        if (status != Etw.ERROR_SUCCESS)
        {
            _session = 0;
        }

        return status;
    }

    private int EnableWithEventIds(Guid provider, byte level, ulong any, ulong all, params ushort[] ids)
    {
        // EVENT_FILTER_EVENT_ID { BOOLEAN FilterIn; UCHAR Reserved; USHORT Count; USHORT Events[] }
        var size = 4 + (2 * ids.Length);
        var mem = (byte*)NativeMemory.AlignedAlloc((nuint)size, 8);
        try
        {
            mem[0] = 1; // FilterIn = TRUE
            mem[1] = 0;
            *(ushort*)(mem + 2) = (ushort)ids.Length;
            for (var i = 0; i < ids.Length; i++)
            {
                ((ushort*)(mem + 4))[i] = ids[i];
            }

            var filter = new EVENT_FILTER_DESCRIPTOR { Ptr = (ulong)mem, Size = (uint)size, Type = Etw.EVENT_FILTER_TYPE_EVENT_ID };
            var prm = new ENABLE_TRACE_PARAMETERS
            {
                Version = Etw.ENABLE_TRACE_PARAMETERS_VERSION_2,
                EnableProperty = Etw.EVENT_ENABLE_PROPERTY_IGNORE_KEYWORD_0,
                EnableFilterDesc = &filter,
                FilterDescCount = 1,
            };
            var g = provider;
            return Etw.EnableTraceEx2(_session, &g, Etw.EVENT_CONTROL_CODE_ENABLE_PROVIDER, level, any, all, 0, &prm);
        }
        finally
        {
            NativeMemory.AlignedFree(mem);
        }
    }

    private int Open()
    {
        _self = GCHandle.Alloc(this);
        var log = new EVENT_TRACE_LOGFILEW();
        var namePtr = Marshal.StringToHGlobalUni(_name);
        try
        {
            log.LoggerName = (char*)namePtr;
            log.ProcessTraceMode = Etw.PROCESS_TRACE_MODE_REAL_TIME | Etw.PROCESS_TRACE_MODE_EVENT_RECORD | Etw.PROCESS_TRACE_MODE_RAW_TIMESTAMP;
            log.EventRecordCallback = &Callback;
            log.Context = (void*)GCHandle.ToIntPtr(_self);
            _trace = Etw.OpenTraceW(&log);
            if (_trace == Etw.INVALID_PROCESSTRACE_HANDLE)
            {
                var err = Marshal.GetLastPInvokeError();
                Stop();
                return err;
            }

            PerfFreq = log.LogfileHeader.ReservedFlags == 1 && log.LogfileHeader.PerfFreq != 0
                ? log.LogfileHeader.PerfFreq
                : 10_000_000; // fallback: system time (100 ns)
            StartQpc = System.Diagnostics.Stopwatch.GetTimestamp(); // Stopwatch usa QPC no Windows
        }
        finally
        {
            Marshal.FreeHGlobal(namePtr);
        }

        _thread = new Thread(() =>
        {
            var h = _trace;
            ProcessTraceResult = Etw.ProcessTrace(&h, 1, null, null); // bloqueia até CloseTrace/stop
        })
        { IsBackground = true, Name = "ETW ProcessTrace" };
        _thread.Start();
        return Etw.ERROR_SUCCESS;
    }

    [UnmanagedCallersOnly]
    private static void Callback(EVENT_RECORD* rec)
    {
        try
        {
            var self = (RealtimeSession?)GCHandle.FromIntPtr((IntPtr)rec->UserContext).Target;
            self?.OnEvent?.Invoke((IntPtr)rec);
        }
        catch
        {
            // Nunca deixar exceção atravessar a fronteira nativa.
        }
    }

    public (uint EventsLost, uint BuffersLost) Query()
    {
        var p = EVENT_TRACE_PROPERTIES_EX.Create();
        return Etw.ControlTraceW(_session, null, &p, Etw.EVENT_TRACE_CONTROL_QUERY) == 0
            ? (p.Props.EventsLost, p.Props.LogBuffersLost + p.Props.RealTimeBuffersLost)
            : (0u, 0u);
    }

    public static int StopByName(string name)
    {
        var p = EVENT_TRACE_PROPERTIES_EX.Create();
        return Etw.ControlTraceW(0, name, &p, Etw.EVENT_TRACE_CONTROL_STOP);
    }

    public void Stop()
    {
        if (_session != 0)
        {
            var p = EVENT_TRACE_PROPERTIES_EX.Create();
            Etw.ControlTraceW(_session, null, &p, Etw.EVENT_TRACE_CONTROL_STOP);
            _session = 0;
        }

        if (_trace != Etw.INVALID_PROCESSTRACE_HANDLE)
        {
            Etw.CloseTrace(_trace);
            _trace = Etw.INVALID_PROCESSTRACE_HANDLE;
        }

        _thread?.Join(TimeSpan.FromSeconds(5));
        _thread = null;
        if (_self.IsAllocated)
        {
            _self.Free();
        }
    }

    public void Dispose() => Stop();
}
