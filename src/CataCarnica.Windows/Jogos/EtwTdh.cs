// Cache de offsets de propriedades via TdhGetEventInformation — código próprio.
using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace CataCarnica.Windows.Jogos;

/// <summary>Offsets das propriedades de tamanho fixo no início do payload, por (provedor, id, versão, ponteiro 32/64).</summary>
internal sealed class PayloadLayout
{
    public Dictionary<string, (int Offset, int Size)> Fields { get; } = new(StringComparer.Ordinal);

    public bool TryRead<T>(IntPtr userData, int userDataLength, string name, out T value) where T : unmanaged
    {
        value = default;
        if (!Fields.TryGetValue(name, out var f) || f.Offset + f.Size > userDataLength)
        {
            return false;
        }

        unsafe
        {
            var p = (byte*)userData + f.Offset;
            if (typeof(T) == typeof(ulong) && f.Size == 4)
            {
                var v = (ulong)*(uint*)p; // ponteiro de processo 32 bits (WOW64)
                value = *(T*)&v;
                return true;
            }

            if (sizeof(T) != f.Size)
            {
                return false;
            }

            value = *(T*)p;
            return true;
        }
    }
}

internal static unsafe class TdhCache
{
    private static readonly ConcurrentDictionary<(Guid, ushort, byte, bool), PayloadLayout> Cache = new();

    // TDH_INTYPE_*
    private const ushort InUnicodeString = 1, InAnsiString = 2, InInt8 = 3, InUInt8 = 4, InInt16 = 5, InUInt16 = 6,
        InInt32 = 7, InUInt32 = 8, InInt64 = 9, InUInt64 = 10, InFloat = 11, InDouble = 12, InBoolean = 13,
        InGuid = 15, InPointer = 16, InFileTime = 17, InSystemTime = 18, InHexInt32 = 20, InHexInt64 = 21;

    // PROPERTY_FLAGS
    private const uint PropertyStruct = 0x1, PropertyParamLength = 0x2, PropertyParamCount = 0x4;

    public static PayloadLayout Get(EVENT_RECORD* rec)
    {
        var h = rec->EventHeader;
        var is32 = (h.Flags & Etw.EVENT_HEADER_FLAG_32_BIT_HEADER) != 0;
        var key = (h.ProviderId, h.EventDescriptor.Id, h.EventDescriptor.Version, is32);
        return Cache.TryGetValue(key, out var hit) ? hit : Cache.GetOrAdd(key, Build(rec, is32));
    }

    private static PayloadLayout Build(EVENT_RECORD* rec, bool is32)
    {
        var layout = new PayloadLayout();
        uint size = 0;
        var st = Etw.TdhGetEventInformation(rec, 0, null, null, &size);
        if (st != Etw.ERROR_INSUFFICIENT_BUFFER || size == 0)
        {
            return layout; // evento sem manifesto/TraceLogging decodificável
        }

        var buf = (byte*)NativeMemory.Alloc(size);
        try
        {
            if (Etw.TdhGetEventInformation(rec, 0, null, buf, &size) != 0)
            {
                return layout;
            }

            // TRACE_EVENT_INFO: TopLevelPropertyCount @104, EventPropertyInfoArray @112, EVENT_PROPERTY_INFO = 24 bytes
            var topLevel = *(uint*)(buf + 104);
            var offset = 0;
            for (var i = 0; i < topLevel; i++)
            {
                var epi = buf + 112 + (i * 24);
                var flags = *(uint*)epi;
                var nameOff = *(uint*)(epi + 4);
                var inType = *(ushort*)(epi + 8);
                var count = *(ushort*)(epi + 16);
                var length = *(ushort*)(epi + 18);
                if ((flags & (PropertyStruct | PropertyParamLength | PropertyParamCount)) != 0)
                {
                    break; // a partir daqui o offset depende do evento; usar TdhGetProperty se necessário
                }

                var sz = inType switch
                {
                    InInt8 or InUInt8 => 1,
                    InInt16 or InUInt16 => 2,
                    InInt32 or InUInt32 or InHexInt32 or InBoolean or InFloat => 4,
                    InInt64 or InUInt64 or InHexInt64 or InDouble or InFileTime => 8,
                    InPointer => is32 ? 4 : 8,
                    InGuid or InSystemTime => 16,
                    InUnicodeString or InAnsiString => -1,
                    _ => length > 0 ? length : -1,
                };
                if (sz < 0)
                {
                    break; // string de tamanho variável
                }

                var name = new string((char*)(buf + nameOff));
                var n = count > 1 ? count : 1;
                layout.Fields[name] = (offset, sz);
                offset += sz * n;
            }
        }
        finally
        {
            NativeMemory.Free(buf);
        }

        return layout;
    }
}
