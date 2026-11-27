// Interfaces nativas (fatos de interface conferidos nos headers oficiais; ver docs/research/v2/S-sensores-proprios.md §4).
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
#pragma warning disable CS0649, IDE1006
namespace CataCarnica.Windows.Sensores.Interop;

// ---------- NVML (nvml.h 13.5.37) ----------
internal static unsafe partial class Nvml
{
    const string Lib = "nvml.dll";
    public const int SUCCESS = 0, ERROR_UNINITIALIZED = 1, ERROR_INVALID_ARGUMENT = 2, ERROR_NOT_SUPPORTED = 3,
        ERROR_NO_PERMISSION = 4, ERROR_NOT_FOUND = 6, ERROR_INSUFFICIENT_SIZE = 7, ERROR_DRIVER_NOT_LOADED = 9,
        ERROR_LIBRARY_NOT_FOUND = 12, ERROR_GPU_IS_LOST = 15, ERROR_ARGUMENT_VERSION_MISMATCH = 25;
    public const int TEMPERATURE_GPU = 0, TEMPERATURE_GPU_MAX = 1;
    public const int CLOCK_GRAPHICS = 0, CLOCK_SM = 1, CLOCK_MEM = 2, CLOCK_VIDEO = 3;
    public const int DEVICE_NAME_V2_BUFFER_SIZE = 96;
    public const uint FI_DEV_MEMORY_TEMP = 82, FI_DEV_POWER_INSTANT = 186, FI_DEV_GPU_TEMP = 308;

    [StructLayout(LayoutKind.Sequential)] public struct Temperature { public uint version; public int sensorType; public int temperature; }   // 12 B
    public static readonly uint Temperature_v1 = (uint)sizeof(Temperature) | (1u << 24);
    [StructLayout(LayoutKind.Sequential)] public struct Memory { public ulong total, free, used; }                                         // 24 B
    [StructLayout(LayoutKind.Sequential)] public struct Memory_v2 { public uint version; public ulong total, reserved, free, used; }       // 40 B
    public static readonly uint Memory_v2_ver = (uint)sizeof(Memory_v2) | (2u << 24);
    [StructLayout(LayoutKind.Sequential)] public struct Utilization { public uint gpu, memory; }
    [StructLayout(LayoutKind.Explicit, Size = 8)] public struct Value { [FieldOffset(0)] public double dVal; [FieldOffset(0)] public int siVal; [FieldOffset(0)] public uint uiVal; [FieldOffset(0)] public ulong ullVal; }
    [StructLayout(LayoutKind.Sequential)] public struct FieldValue { public uint fieldId, scopeId; public long timestamp, latencyUsec; public int valueType, nvmlReturn; public Value value; } // 40 B

    [LibraryImport(Lib)] public static partial int nvmlInit_v2();
    [LibraryImport(Lib)] public static partial int nvmlShutdown();
    [LibraryImport(Lib)] public static partial int nvmlDeviceGetCount_v2(out uint count);
    [LibraryImport(Lib)] public static partial int nvmlDeviceGetHandleByIndex_v2(uint index, out nint device);
    [LibraryImport(Lib)] public static partial int nvmlDeviceGetName(nint device, byte* name, uint length);
    [LibraryImport(Lib)] public static partial int nvmlDeviceGetTemperature(nint device, int sensorType, out uint temp); // DEPRECATED(13.0)
    [LibraryImport(Lib)] public static partial int nvmlDeviceGetTemperatureV(nint device, Temperature* temperature);
    [LibraryImport(Lib)] public static partial int nvmlDeviceGetFieldValues(nint device, int valuesCount, FieldValue* values);
    [LibraryImport(Lib)] public static partial int nvmlDeviceGetClockInfo(nint device, int type, out uint clockMHz);
    [LibraryImport(Lib)] public static partial int nvmlDeviceGetPowerUsage(nint device, out uint milliwatts);
    [LibraryImport(Lib)] public static partial int nvmlDeviceGetNumFans(nint device, out uint numFans);
    [LibraryImport(Lib)] public static partial int nvmlDeviceGetFanSpeed_v2(nint device, uint fan, out uint percent);
    [LibraryImport(Lib)] public static partial int nvmlDeviceGetUtilizationRates(nint device, out Utilization u);
    [LibraryImport(Lib)] public static partial int nvmlDeviceGetMemoryInfo(nint device, out Memory m);
    [LibraryImport(Lib)] public static partial int nvmlDeviceGetMemoryInfo_v2(nint device, Memory_v2* m);
    [LibraryImport(Lib)] public static partial nint nvmlErrorString(int result);
}

// ---------- AMD ADLX (ADLX 2.0.0.125, C vtables) ----------
internal static unsafe class Adlx
{
    public const int OK = 0, ALREADY_ENABLED = 1, ALREADY_INITIALIZED = 2, FAIL = 3, NOT_SUPPORTED = 12, GPU_INACTIVE = 14;
    public const ulong FULL_VERSION = (2UL << 48) | (0UL << 32) | (0UL << 16) | 125UL;
    // IADLXSystem vtbl (sem IADLXInterface): 0 GetHybridGraphicsType,1 GetGPUs,2 QueryInterface,3 GetDisplaysServices,4 GetDesktopsServices,
    // 5 GetGPUsChangedHandling,6 EnableLog,7 GetGPUTuningServices,8 GetPerformanceMonitoringServices,9 TotalSystemRAM
    public static int GetPerfServices(nint sys, out nint pms)
    { nint r; var vt = *(nint**)sys; var f = (delegate* unmanaged[Stdcall]<nint, nint*, int>)vt[8]; int hr = f(sys, &r); pms = r; return hr; }
    // IADLXGPUMetrics: 0 Acquire,1 Release,2 QI,3 TimeStamp,4 GPUUsage(double),5 GPUClockSpeed(int),6 GPUVRAMClockSpeed(int),
    // 7 GPUTemperature(double),8 GPUHotspotTemperature(double),9 GPUPower(double),10 GPUTotalBoardPower(double),11 GPUFanSpeed(int),12 GPUVRAM(int),13 GPUVoltage(int),14 GPUIntakeTemperature(double)
    public static int GetDouble(nint obj, int slot, out double v)
    { double r; var vt = *(nint**)obj; var f = (delegate* unmanaged[Stdcall]<nint, double*, int>)vt[slot]; int hr = f(obj, &r); v = r; return hr; }
    public static long Release(nint obj) { var vt = *(nint**)obj; return ((delegate* unmanaged[Stdcall]<nint, long>)vt[1])(obj); }
}

// ---------- Intel IGCL (igcl_api.h, commit 1db55c3) ----------
internal static unsafe partial class Igcl
{
    const string Lib = "ControlLib.dll";
    public const uint RESULT_SUCCESS = 0, ERROR_NOT_INITIALIZED = 0x40000001, ERROR_INSUFFICIENT_PERMISSIONS = 0x40000006,
        ERROR_UNSUPPORTED_VERSION = 0x40000009, ERROR_UNSUPPORTED_FEATURE = 0x4000000a, ERROR_ZE_LOADER = 0x40000019, ERROR_LOAD = 0x40000026;
    public const uint INIT_FLAG_USE_LEVEL_ZERO = 1;
    public const uint IMPL_VERSION = (1u << 16) | 1u;
    public const int FREQ_DOMAIN_GPU = 0, FREQ_DOMAIN_MEMORY = 1, TEMP_SENSORS_GLOBAL = 0, TEMP_SENSORS_GPU = 1, TEMP_SENSORS_MEMORY = 2;
    public const int FAN_SPEED_UNITS_RPM = 0, FAN_SPEED_UNITS_PERCENT = 1;

    [StructLayout(LayoutKind.Sequential)] public struct ApplicationId { public uint Data1; public ushort Data2, Data3; public fixed byte Data4[8]; }
    [StructLayout(LayoutKind.Sequential)] public struct InitArgs { public uint Size; public byte Version; public uint AppVersion, flags, SupportedVersion; public ApplicationId ApplicationUID; } // 36 B
    [StructLayout(LayoutKind.Sequential)] public struct TempProperties { public uint Size; public byte Version; public int type; public double maxTemperature; } // 24 B
    [StructLayout(LayoutKind.Sequential)] public struct FreqProperties { public uint Size; public byte Version; public int type; public byte canControl; public double min, max; } // 32 B
    [StructLayout(LayoutKind.Sequential)] public struct FreqState { public uint Size; public byte Version; public double currentVoltage, request, tdp, efficient, actual; public uint throttleReasons; } // 56 B
    [StructLayout(LayoutKind.Sequential)] public struct EnergyCounter { public uint Size; public byte Version; public ulong energy, timestamp; } // 24 B
    [StructLayout(LayoutKind.Sequential)] public struct PciSpeed { public uint Size; public byte Version; public int gen, width; public long maxBandwidth; } // 24 B
    [StructLayout(LayoutKind.Sequential)] public struct PciState { public uint Size; public byte Version; public PciSpeed speed; } // 32 B

    [LibraryImport(Lib)] public static partial uint ctlInit(InitArgs* desc, out nint apiHandle);
    [LibraryImport(Lib)] public static partial uint ctlClose(nint apiHandle);
    [LibraryImport(Lib)] public static partial uint ctlEnumerateDevices(nint apiHandle, ref uint count, nint* devices);
    [LibraryImport(Lib)] public static partial uint ctlEnumTemperatureSensors(nint device, ref uint count, nint* temps);
    [LibraryImport(Lib)] public static partial uint ctlTemperatureGetProperties(nint temp, TempProperties* p);
    [LibraryImport(Lib)] public static partial uint ctlTemperatureGetState(nint temp, out double celsius);
    [LibraryImport(Lib)] public static partial uint ctlEnumFrequencyDomains(nint device, ref uint count, nint* freqs);
    [LibraryImport(Lib)] public static partial uint ctlFrequencyGetProperties(nint freq, FreqProperties* p);
    [LibraryImport(Lib)] public static partial uint ctlFrequencyGetState(nint freq, FreqState* s);
    [LibraryImport(Lib)] public static partial uint ctlEnumPowerDomains(nint device, ref uint count, nint* pwrs);
    [LibraryImport(Lib)] public static partial uint ctlPowerGetEnergyCounter(nint pwr, EnergyCounter* e);
    [LibraryImport(Lib)] public static partial uint ctlEnumFans(nint device, ref uint count, nint* fans);
    [LibraryImport(Lib)] public static partial uint ctlFanGetState(nint fan, int units, out int speed);
    [LibraryImport(Lib)] public static partial uint ctlPciGetState(nint device, PciState* s);
}

// ---------- PDH ----------
internal static unsafe partial class Pdh
{
    public const uint FMT_DOUBLE = 0x200, FMT_LARGE = 0x400, FMT_NOCAP100 = 0x8000;
    public const uint CSTATUS_VALID_DATA = 0, CSTATUS_NEW_DATA = 1, MORE_DATA = 0x800007D2, NO_DATA = 0x800007D5,
        CALC_NEGATIVE_DENOMINATOR = 0x800007D6, CSTATUS_NO_OBJECT = 0xC0000BB8, CSTATUS_NO_COUNTER = 0xC0000BB9,
        CSTATUS_INVALID_DATA = 0xC0000BBA, CSTATUS_BAD_COUNTERNAME = 0xC0000BC0, INVALID_DATA = 0xC0000BC6;
    [StructLayout(LayoutKind.Explicit, Size = 16)] public struct FmtCounterValue { [FieldOffset(0)] public uint CStatus; [FieldOffset(8)] public double doubleValue; [FieldOffset(8)] public long largeValue; }
    [StructLayout(LayoutKind.Sequential)] public struct FmtCounterValueItemW { public char* szName; public FmtCounterValue FmtValue; } // 24 B
    [LibraryImport("pdh.dll", StringMarshalling = StringMarshalling.Utf16)] public static partial uint PdhOpenQueryW(string? source, nint userData, out nint query);
    [LibraryImport("pdh.dll", StringMarshalling = StringMarshalling.Utf16)] public static partial uint PdhAddEnglishCounterW(nint query, string path, nint userData, out nint counter);
    [LibraryImport("pdh.dll")] public static partial uint PdhCollectQueryData(nint query);
    [LibraryImport("pdh.dll")] public static partial uint PdhGetFormattedCounterValue(nint counter, uint fmt, out uint type, out FmtCounterValue value);
    [LibraryImport("pdh.dll")] public static partial uint PdhGetFormattedCounterArrayW(nint counter, uint fmt, ref uint bufferSize, out uint itemCount, byte* items);
    [LibraryImport("pdh.dll")] public static partial uint PdhRemoveCounter(nint counter);
    [LibraryImport("pdh.dll")] public static partial uint PdhCloseQuery(nint query);
}

// ---------- kernel32 / powrprof / storage / battery / SMBIOS ----------
internal static unsafe partial class Win
{
    [StructLayout(LayoutKind.Sequential)] public struct MEMORYSTATUSEX { public uint dwLength, dwMemoryLoad; public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual; } // 64 B
    [LibraryImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);

    [StructLayout(LayoutKind.Sequential)] public struct PROCESSOR_POWER_INFORMATION { public uint Number, MaxMhz, CurrentMhz, MhzLimit, MaxIdleState, CurrentIdleState; } // 24 B
    public const int ProcessorInformation = 11;
    [LibraryImport("powrprof.dll")] public static partial int CallNtPowerInformation(int level, void* inBuf, uint inLen, void* outBuf, uint outLen); // NTSTATUS

    public const int RelationProcessorCore = 0, RelationAll = 0xFFFF;
    [LibraryImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool GetLogicalProcessorInformationEx(int relationship, byte* buffer, ref uint returnedLength);

    public const uint RSMB = 0x52534D42; // 'RSMB'
    [LibraryImport("kernel32.dll", SetLastError = true)] public static partial uint GetSystemFirmwareTable(uint provider, uint tableId, byte* buffer, uint size);
    [StructLayout(LayoutKind.Sequential)] public struct RawSMBIOSHeader { public byte Used20CallingMethod, SMBIOSMajorVersion, SMBIOSMinorVersion, DmiRevision; public uint Length; } // + dados

    public const uint IOCTL_STORAGE_QUERY_PROPERTY = 0x002D1400;
    public const int StorageDeviceProperty = 0, StorageAdapterProtocolSpecificProperty = 49, StorageDeviceProtocolSpecificProperty = 50,
        StorageAdapterTemperatureProperty = 51, StorageDeviceTemperatureProperty = 52, PropertyStandardQuery = 0;
    public const int ProtocolTypeAta = 2, ProtocolTypeNvme = 3, NVMeDataTypeLogPage = 2, NVME_LOG_PAGE_HEALTH_INFO = 2;
    public const short STORAGE_TEMPERATURE_VALUE_NOT_REPORTED = unchecked((short)0x8000);
    [StructLayout(LayoutKind.Sequential)] public struct STORAGE_PROPERTY_QUERY { public int PropertyId, QueryType; public byte AdditionalParameters; } // 12 B (com padding)
    [StructLayout(LayoutKind.Sequential)] public struct STORAGE_TEMPERATURE_INFO { public ushort Index; public short Temperature, OverThreshold, UnderThreshold; public byte OverThresholdChangable, UnderThresholdChangable, EventGenerated, Reserved0; public uint Reserved1; } // 16 B
    [StructLayout(LayoutKind.Sequential)] public struct STORAGE_TEMPERATURE_DATA_DESCRIPTOR { public uint Version, Size; public short CriticalTemperature, WarningTemperature; public ushort InfoCount; public ushort Reserved0; public ulong Reserved1; /* + STORAGE_TEMPERATURE_INFO[InfoCount] */ } // 24 B
    [StructLayout(LayoutKind.Sequential)] public struct STORAGE_PROTOCOL_SPECIFIC_DATA { public int ProtocolType; public uint DataType, ProtocolDataRequestValue, ProtocolDataRequestSubValue, ProtocolDataOffset, ProtocolDataLength, FixedProtocolReturnData, ProtocolDataRequestSubValue2, ProtocolDataRequestSubValue3, ProtocolDataRequestSubValue4; } // 40 B
    [StructLayout(LayoutKind.Sequential)] public struct STORAGE_PROTOCOL_DATA_DESCRIPTOR { public uint Version, Size; public STORAGE_PROTOCOL_SPECIFIC_DATA ProtocolSpecificData; } // 48 B

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    public static partial Microsoft.Win32.SafeHandles.SafeFileHandle CreateFile(string name, uint access, uint share, nint sa, uint disposition, uint flags, nint template);
    [LibraryImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool DeviceIoControl(Microsoft.Win32.SafeHandles.SafeFileHandle h, uint code, void* inBuf, uint inLen, void* outBuf, uint outLen, out uint returned, nint overlapped);

    [StructLayout(LayoutKind.Sequential)] public struct SYSTEM_POWER_STATUS { public byte ACLineStatus, BatteryFlag, BatteryLifePercent, SystemStatusFlag; public int BatteryLifeTime, BatteryFullLifeTime; } // 12 B
    [LibraryImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS s);

    public const uint IOCTL_BATTERY_QUERY_TAG = 0x00294040, IOCTL_BATTERY_QUERY_INFORMATION = 0x00294044, IOCTL_BATTERY_QUERY_STATUS = 0x0029404C;
    public const uint BATTERY_POWER_ON_LINE = 1, BATTERY_DISCHARGING = 2, BATTERY_CHARGING = 4, BATTERY_UNKNOWN_CAPACITY = 0xFFFFFFFF, BATTERY_UNKNOWN_VOLTAGE = 0xFFFFFFFF;
    public const int BATTERY_UNKNOWN_RATE = unchecked((int)0x80000000);
    [StructLayout(LayoutKind.Sequential)] public struct BATTERY_WAIT_STATUS { public uint BatteryTag, Timeout, PowerState, LowCapacity, HighCapacity; } // 20 B
    [StructLayout(LayoutKind.Sequential)] public struct BATTERY_STATUS { public uint PowerState, Capacity, Voltage; public int Rate; } // 16 B
    public static readonly Guid GUID_DEVICE_BATTERY = new(0x72631e54, 0x78A4, 0x11d0, 0xbc, 0xf7, 0x00, 0xaa, 0x00, 0xb7, 0xb3, 0x2a);
}

