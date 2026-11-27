// Protótipo de interop ETW (CataCarniça) — código próprio; layouts x64 conferidos contra evntrace.h/evntcons.h/tdh.h do Windows SDK.
using System.Runtime.InteropServices;

namespace CataCarnica.Windows.Jogos;

internal static class Etw
{
    public const uint WNODE_FLAG_TRACED_GUID = 0x0002_0000;
    public const uint EVENT_TRACE_REAL_TIME_MODE = 0x0000_0100;
    public const uint PROCESS_TRACE_MODE_REAL_TIME = 0x0000_0100;
    public const uint PROCESS_TRACE_MODE_RAW_TIMESTAMP = 0x0000_1000;
    public const uint PROCESS_TRACE_MODE_EVENT_RECORD = 0x1000_0000;
    public const uint EVENT_CONTROL_CODE_DISABLE_PROVIDER = 0;
    public const uint EVENT_CONTROL_CODE_ENABLE_PROVIDER = 1;
    public const uint EVENT_CONTROL_CODE_CAPTURE_STATE = 2;
    public const uint EVENT_TRACE_CONTROL_QUERY = 0;
    public const uint EVENT_TRACE_CONTROL_STOP = 1;
    public const byte TRACE_LEVEL_INFORMATION = 4;
    public const byte TRACE_LEVEL_VERBOSE = 5;
    public const uint ENABLE_TRACE_PARAMETERS_VERSION_2 = 2;
    public const uint EVENT_ENABLE_PROPERTY_IGNORE_KEYWORD_0 = 0x10;
    public const uint EVENT_FILTER_TYPE_EVENT_ID = 0x8000_0200;
    public const ushort EVENT_HEADER_FLAG_32_BIT_HEADER = 0x0020;
    public const int ERROR_SUCCESS = 0;
    public const int ERROR_ACCESS_DENIED = 5;
    public const int ERROR_ALREADY_EXISTS = 183;
    public const int ERROR_INSUFFICIENT_BUFFER = 122;
    public const int ERROR_CANCELLED = 1223;
    public const ulong INVALID_PROCESSTRACE_HANDLE = ulong.MaxValue;
    public const int MaxSessionNameChars = 260;

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    public static extern unsafe int StartTraceW(out ulong sessionHandle, string sessionName, EVENT_TRACE_PROPERTIES_EX* properties);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    public static extern unsafe int ControlTraceW(ulong sessionHandle, string? sessionName, EVENT_TRACE_PROPERTIES_EX* properties, uint controlCode);

    [DllImport("advapi32.dll", ExactSpelling = true)]
    public static extern unsafe int EnableTraceEx2(ulong sessionHandle, Guid* providerId, uint controlCode, byte level,
        ulong matchAnyKeyword, ulong matchAllKeyword, uint timeoutMs, ENABLE_TRACE_PARAMETERS* enableParameters);

    [DllImport("advapi32.dll", ExactSpelling = true, SetLastError = true)]
    public static extern unsafe ulong OpenTraceW(EVENT_TRACE_LOGFILEW* logfile);

    [DllImport("advapi32.dll", ExactSpelling = true)]
    public static extern unsafe int ProcessTrace(ulong* handleArray, uint handleCount, long* startTime, long* endTime);

    [DllImport("advapi32.dll", ExactSpelling = true)]
    public static extern int CloseTrace(ulong traceHandle);

    [DllImport("tdh.dll", ExactSpelling = true)]
    public static extern unsafe int TdhGetEventInformation(EVENT_RECORD* evt, uint tdhContextCount, void* tdhContext,
        byte* buffer, uint* bufferSize);
}

[StructLayout(LayoutKind.Sequential)]
internal struct WNODE_HEADER // 48 bytes
{
    public uint BufferSize;
    public uint ProviderId;
    public ulong HistoricalContext;
    public long TimeStamp;
    public Guid Guid;
    public uint ClientContext; // 1 = QPC, 2 = system time, 3 = CPU cycle counter
    public uint Flags;
}

[StructLayout(LayoutKind.Sequential)]
internal struct EVENT_TRACE_PROPERTIES // 120 bytes on x64
{
    public WNODE_HEADER Wnode;
    public uint BufferSize;       // KB
    public uint MinimumBuffers;
    public uint MaximumBuffers;
    public uint MaximumFileSize;
    public uint LogFileMode;
    public uint FlushTimer;       // seconds
    public uint EnableFlags;
    public int AgeLimit;
    public uint NumberOfBuffers;
    public uint FreeBuffers;
    public uint EventsLost;
    public uint BuffersWritten;
    public uint LogBuffersLost;
    public uint RealTimeBuffersLost;
    public nint LoggerThreadId;
    public uint LogFileNameOffset;
    public uint LoggerNameOffset;
}

/// <summary>EVENT_TRACE_PROPERTIES seguido do espaço do nome da sessão (StartTrace copia o nome para lá).</summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct EVENT_TRACE_PROPERTIES_EX
{
    public EVENT_TRACE_PROPERTIES Props;
    public fixed char SessionName[Etw.MaxSessionNameChars];

    public static EVENT_TRACE_PROPERTIES_EX Create()
    {
        var p = new EVENT_TRACE_PROPERTIES_EX();
        p.Props.Wnode.BufferSize = (uint)sizeof(EVENT_TRACE_PROPERTIES_EX);
        p.Props.LoggerNameOffset = (uint)sizeof(EVENT_TRACE_PROPERTIES);
        return p;
    }
}

[StructLayout(LayoutKind.Sequential)]
internal struct EVENT_DESCRIPTOR // 16 bytes
{
    public ushort Id;
    public byte Version;
    public byte Channel;
    public byte Level;
    public byte Opcode;
    public ushort Task;
    public ulong Keyword;
}

[StructLayout(LayoutKind.Sequential)]
internal struct EVENT_HEADER // 80 bytes
{
    public ushort Size;
    public ushort HeaderType;
    public ushort Flags;
    public ushort EventProperty;
    public uint ThreadId;
    public uint ProcessId;
    public long TimeStamp;        // QPC bruto com ClientContext=1 + PROCESS_TRACE_MODE_RAW_TIMESTAMP
    public Guid ProviderId;
    public EVENT_DESCRIPTOR EventDescriptor;
    public ulong ProcessorTime;
    public Guid ActivityId;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct EVENT_RECORD // 112 bytes
{
    public EVENT_HEADER EventHeader;
    public ushort ProcessorIndex;  // ETW_BUFFER_CONTEXT
    public ushort LoggerId;
    public ushort ExtendedDataCount;
    public ushort UserDataLength;
    public void* ExtendedData;
    public byte* UserData;
    public void* UserContext;
}

/// <summary>EVENT_TRACE_LOGFILEW x64 = 448 bytes. Campos raramente usados ficam como blocos opacos.</summary>
[StructLayout(LayoutKind.Explicit, Size = 448)]
internal unsafe struct EVENT_TRACE_LOGFILEW
{
    [FieldOffset(0)] public char* LogFileName;
    [FieldOffset(8)] public char* LoggerName;
    [FieldOffset(16)] public long CurrentTime;
    [FieldOffset(24)] public uint BuffersRead;
    [FieldOffset(28)] public uint ProcessTraceMode;
    // [32..120) EVENT_TRACE CurrentEvent (88 bytes) — não usado
    [FieldOffset(120)] public TRACE_LOGFILE_HEADER LogfileHeader; // 280 bytes
    [FieldOffset(400)] public void* BufferCallback;
    [FieldOffset(408)] public uint BufferSize;
    [FieldOffset(412)] public uint Filled;
    [FieldOffset(416)] public uint EventsLost;
    [FieldOffset(424)] public delegate* unmanaged<EVENT_RECORD*, void> EventRecordCallback;
    [FieldOffset(432)] public uint IsKernelTrace;
    [FieldOffset(440)] public void* Context;
}

/// <summary>TRACE_LOGFILE_HEADER x64 = 280 bytes; só os campos necessários com offsets explícitos.</summary>
[StructLayout(LayoutKind.Explicit, Size = 280)]
internal struct TRACE_LOGFILE_HEADER
{
    [FieldOffset(0)] public uint BufferSize;
    [FieldOffset(44)] public uint PointerSize;
    [FieldOffset(52)] public uint CpuSpeedInMHz;
    [FieldOffset(248)] public long BootTime;
    [FieldOffset(256)] public long PerfFreq;
    [FieldOffset(264)] public long StartTime;
    [FieldOffset(272)] public uint ReservedFlags; // = ClientContext efetivo (1 = QPC)
    [FieldOffset(276)] public uint BuffersLost;
}

[StructLayout(LayoutKind.Sequential)]
internal struct EVENT_FILTER_DESCRIPTOR // 16 bytes
{
    public ulong Ptr;
    public uint Size;
    public uint Type;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct ENABLE_TRACE_PARAMETERS // 48 bytes
{
    public uint Version;
    public uint EnableProperty;
    public uint ControlFlags;
    public Guid SourceId;
    public EVENT_FILTER_DESCRIPTOR* EnableFilterDesc;
    public uint FilterDescCount;
}

internal static class LayoutCheck
{
    public static unsafe void Assert()
    {
        Check(sizeof(WNODE_HEADER), 48, nameof(WNODE_HEADER));
        Check(sizeof(EVENT_TRACE_PROPERTIES), 120, nameof(EVENT_TRACE_PROPERTIES));
        Check(sizeof(EVENT_HEADER), 80, nameof(EVENT_HEADER));
        Check(sizeof(EVENT_RECORD), 112, nameof(EVENT_RECORD));
        Check(sizeof(EVENT_TRACE_LOGFILEW), 448, nameof(EVENT_TRACE_LOGFILEW));
        Check(sizeof(ENABLE_TRACE_PARAMETERS), 48, nameof(ENABLE_TRACE_PARAMETERS));
        Check(sizeof(EVENT_FILTER_DESCRIPTOR), 16, nameof(EVENT_FILTER_DESCRIPTOR));
    }

    private static void Check(int actual, int expected, string name)
    {
        if (actual != expected)
        {
            throw new InvalidOperationException($"{name}: sizeof={actual}, esperado {expected}");
        }
    }
}
