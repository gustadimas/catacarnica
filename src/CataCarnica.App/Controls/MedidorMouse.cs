using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace CataCarnica.App.Controls;

/// <summary>
/// Teste da taxa do mouse: por alguns segundos, recebe cada movimento direto do mouse (Raw Input) na janela do app e anota
/// o instante. Só conta movimentos; não grava posição nem cliques e não fica ligado depois do teste.
/// </summary>
internal static partial class MedidorMouse
{
    private const int WmInput = 0x00FF;
    private const uint RidevInputSink = 0x00000100;
    private const uint RidevRemove = 0x00000001;
    private const uint RidInput = 0x10000003;
    private const uint RimTypeMouse = 0;

    [StructLayout(LayoutKind.Sequential)]
    private struct RawInputDevice
    {
        public ushort UsagePage;
        public ushort Usage;
        public uint Flags;
        public nint Alvo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RawInputHeader
    {
        public uint Tipo;
        public uint Tamanho;
        public nint Dispositivo;
        public nint WParam;
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool RegisterRawInputDevices([In] RawInputDevice[] dispositivos, uint quantos, uint tamanho);

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial uint GetRawInputData(nint raw, uint comando, nint dados, ref uint tamanho, uint tamanhoCabecalho);

    /// <summary>Mede por <paramref name="duracao"/> e devolve os instantes (Stopwatch) de cada movimento.</summary>
    public static async Task<IReadOnlyList<long>> MedirAsync(Window janela, TimeSpan duracao)
    {
        var fonte = HwndSource.FromHwnd(new WindowInteropHelper(janela).EnsureHandle()) ?? throw new InvalidOperationException("Janela sem identificador.");
        var marcas = new List<long>(16_384);
        var cabecalho = (uint)Marshal.SizeOf<RawInputHeader>();
        var buffer = Marshal.AllocHGlobal(256);
        nint Gancho(nint hwnd, int msg, nint wParam, nint lParam, ref bool tratado)
        {
            if (msg == WmInput)
            {
                var tam = 256u;
                if (GetRawInputData(lParam, RidInput, buffer, ref tam, cabecalho) != uint.MaxValue
                    && Marshal.PtrToStructure<RawInputHeader>(buffer).Tipo == RimTypeMouse)
                {
                    // RAWMOUSE: flags (2) + botões (4) + raw buttons (4) + lLastX + lLastY.
                    var x = Marshal.ReadInt32(buffer, (int)cabecalho + 12);
                    var y = Marshal.ReadInt32(buffer, (int)cabecalho + 16);
                    if (x != 0 || y != 0)
                    {
                        marcas.Add(Stopwatch.GetTimestamp());
                    }
                }
            }

            return 0;
        }

        var hook = new HwndSourceHook(Gancho);
        var registro = new[] { new RawInputDevice { UsagePage = 0x01, Usage = 0x02, Flags = RidevInputSink, Alvo = fonte.Handle } };
        try
        {
            fonte.AddHook(hook);
            if (!RegisterRawInputDevices(registro, 1, (uint)Marshal.SizeOf<RawInputDevice>()))
            {
                throw new InvalidOperationException("O Windows não deixou ler o mouse.");
            }

            await Task.Delay(duracao);
        }
        finally
        {
            registro[0].Flags = RidevRemove;
            registro[0].Alvo = 0;
            RegisterRawInputDevices(registro, 1, (uint)Marshal.SizeOf<RawInputDevice>());
            fonte.RemoveHook(hook);
            Marshal.FreeHGlobal(buffer);
        }

        return marcas;
    }
}
