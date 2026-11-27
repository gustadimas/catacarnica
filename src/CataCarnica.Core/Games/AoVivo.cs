using System.Globalization;
using System.Text;

namespace CataCarnica.Core.Games;

/// <summary>Runtime gráfico que emitiu o evento de Present (fase 1: só DXGI e Direct3D 9).</summary>
public enum RuntimePresent
{
    Dxgi,
    D3D9,
}

/// <summary>
/// Evento de Present já decodificado do ETW (sem nenhum tipo do Windows), para o rastreador ser testável fora do Windows.
/// <see cref="Qpc"/> é o carimbo bruto (QueryPerformanceCounter) do evento.
/// </summary>
public readonly record struct EventoPresent(bool Inicio, RuntimePresent Runtime, uint Pid, uint Tid, ulong SwapChain, uint Flags, int SyncInterval, long Qpc)
{
    public const uint DxgiPresentTest = 0x1;
    public const uint DxgiDoNotSequence = 0x2;
    public const uint DxgiRestart = 0x4;
    public const uint DxgiDoNotWait = 0x8;

    private const uint D3dDoNotWait = 0x1;
    private const uint D3dDoNotFlip = 0x4;
    private const uint D3dFlipRestart = 0x8;
    private const uint D3dForceImmediate = 0x100;

    /// <summary>Traduz flags D3DPRESENT_* para os equivalentes DXGI_PRESENT_* (mesma convenção do PresentMon).</summary>
    public static uint FlagsD3D9ParaDxgi(uint f9)
    {
        uint flags = 0;
        if ((f9 & D3dDoNotFlip) != 0)
        {
            flags |= DxgiDoNotSequence;
        }

        if ((f9 & D3dDoNotWait) != 0)
        {
            flags |= DxgiDoNotWait;
        }

        if ((f9 & D3dFlipRestart) != 0)
        {
            flags |= DxgiRestart;
        }

        return flags;
    }

    /// <summary>D3D9 não informa SyncInterval; FORCEIMMEDIATE equivale a 0, senão "desconhecido" (−1).</summary>
    public static int SyncD3D9(uint f9) => (f9 & D3dForceImmediate) != 0 ? 0 : -1;
}

/// <summary>Um quadro medido ao vivo. Campos e significado seguem o CSV do PresentMon 2.6.0 (fase 1, sem rastreio de exibição).</summary>
public sealed record QuadroAoVivo(
    uint Pid,
    ulong SwapChain,
    RuntimePresent Runtime,
    int SyncInterval,
    uint PresentFlags,
    double TempoMs,
    double MsEntrePresents,
    double MsNaApiPresent,
    double InicioCpuMs,
    double MsEntreInicioApp,
    double MsCpuOcupada,
    double MsCpuEspera);

/// <summary>
/// Pareia Present_Start/Present_Stop por thread e mede a cadência por (PID, swap chain), como a fase 1 de docs/research/v2/J §2.1.
/// Não é thread-safe: deve ser chamado só pela thread que consome o ETW.
/// </summary>
public sealed class RastreadorPresent
{
    private const int LimitePendentes = 4096;

    private readonly Dictionary<uint, EventoPresent> _porThread = [];
    private readonly Dictionary<(uint Pid, ulong SwapChain), (long Inicio, long Fim)> _ultimo = [];
    private readonly double _msPorTick;
    private readonly long _t0;

    public RastreadorPresent(long frequencia, long qpcInicial)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(frequencia);
        _msPorTick = 1000.0 / frequencia;
        _t0 = qpcInicial;
    }

    /// <summary>Present_Stop sem Start correspondente (ex.: começou antes da sessão).</summary>
    public long StopsOrfaos { get; private set; }

    public double MsDesdeInicio(long qpc) => (qpc - _t0) * _msPorTick;

    private double Ms(long de, long ate) => ate <= de ? 0 : (ate - de) * _msPorTick;

    /// <summary>Processa um evento; devolve um quadro quando um Present termina e já existe um anterior na mesma swap chain.</summary>
    public QuadroAoVivo? Processar(in EventoPresent e)
    {
        if (e.Inicio)
        {
            if (e.Runtime == RuntimePresent.Dxgi && (e.Flags & EventoPresent.DxgiPresentTest) != 0)
            {
                return null; // DXGI_PRESENT_TEST não apresenta nada
            }

            if (_porThread.Count >= LimitePendentes)
            {
                _porThread.Clear(); // proteção contra Starts sem Stop acumulando
            }

            _porThread[e.Tid] = e;
            return null;
        }

        if (!_porThread.Remove(e.Tid, out var ini) || ini.Runtime != e.Runtime)
        {
            StopsOrfaos++;
            return null;
        }

        var chave = (ini.Pid, ini.SwapChain);
        var temAnterior = _ultimo.TryGetValue(chave, out var ant);
        _ultimo[chave] = (ini.Qpc, e.Qpc);
        if (!temAnterior)
        {
            return null; // o primeiro quadro de cada swap chain não tem intervalo
        }

        return new QuadroAoVivo(
            ini.Pid,
            ini.SwapChain,
            ini.Runtime,
            ini.SyncInterval,
            ini.Flags,
            TempoMs: MsDesdeInicio(ini.Qpc),
            MsEntrePresents: Ms(ant.Inicio, ini.Qpc),
            MsNaApiPresent: Ms(ini.Qpc, e.Qpc),
            InicioCpuMs: MsDesdeInicio(ant.Fim),
            MsEntreInicioApp: Ms(ant.Fim, e.Qpc),
            MsCpuOcupada: Ms(ant.Fim, ini.Qpc),
            MsCpuEspera: Ms(ini.Qpc, e.Qpc));
    }

    /// <summary>Esquece swap chains de um processo encerrado.</summary>
    public void Esquecer(uint pid)
    {
        foreach (var k in _ultimo.Keys.Where(k => k.Pid == pid).ToList())
        {
            _ultimo.Remove(k);
        }
    }
}

public sealed record FotoAoVivo(double FpsUltimoSegundo, double FrametimeAtualMs, double MedianaMeioSegundoMs, double Low1Pct10s, int Quadros10s)
{
    public static readonly FotoAoVivo Vazia = new(0, 0, 0, 0, 0);

    public const string Descricao =
        "FPS = 1000 × N ÷ Σ intervalos do último segundo; 1% low = mesma regra do pós-processamento (k maiores intervalos dos últimos 10 s).";
}

/// <summary>Anel de (tempo, intervalo) com FPS de 1 s, frametime atual e 1% low móvel de 10 s. Thread-safe.</summary>
public sealed class MetricasAoVivo
{
    private readonly (double T, double Ms)[] _anel;
    private readonly Lock _trava = new();
    private int _cabeca;
    private int _quantidade;

    public MetricasAoVivo(int capacidade = 16_384)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacidade, 2);
        _anel = new (double, double)[capacidade];
    }

    public int Quantidade
    {
        get
        {
            lock (_trava)
            {
                return _quantidade;
            }
        }
    }

    public void Adicionar(double tempoMs, double intervaloMs)
    {
        if (!(intervaloMs > 0) || double.IsInfinity(intervaloMs))
        {
            return;
        }

        lock (_trava)
        {
            _anel[_cabeca] = (tempoMs, intervaloMs);
            _cabeca = (_cabeca + 1) % _anel.Length;
            if (_quantidade < _anel.Length)
            {
                _quantidade++;
            }
        }
    }

    public void Limpar()
    {
        lock (_trava)
        {
            _cabeca = 0;
            _quantidade = 0;
        }
    }

    /// <summary>Intervalos com tempo ≥ agora − janela, do mais antigo ao mais novo.</summary>
    public double[] Serie(double agoraMs, double janelaMs)
    {
        var lista = new List<double>();
        lock (_trava)
        {
            for (var i = 0; i < _quantidade; i++)
            {
                var (t, ms) = _anel[(_cabeca - 1 - i + _anel.Length) % _anel.Length];
                if (t < agoraMs - janelaMs)
                {
                    break;
                }

                lista.Add(ms);
            }
        }

        lista.Reverse();
        return [.. lista];
    }

    public FotoAoVivo Foto(double agoraMs)
    {
        var w10 = new List<double>();
        var meio = new List<double>();
        double soma1 = 0;
        var n1 = 0;
        double ultimo = 0;
        lock (_trava)
        {
            for (var i = 0; i < _quantidade; i++)
            {
                var (t, ms) = _anel[(_cabeca - 1 - i + _anel.Length) % _anel.Length];
                if (i == 0)
                {
                    ultimo = ms;
                }

                if (t < agoraMs - 10_000)
                {
                    break;
                }

                w10.Add(ms);
                if (t >= agoraMs - 1_000)
                {
                    soma1 += ms;
                    n1++;
                }

                if (t >= agoraMs - 500)
                {
                    meio.Add(ms);
                }
            }
        }

        if (w10.Count == 0)
        {
            return FotoAoVivo.Vazia with { FrametimeAtualMs = ultimo };
        }

        w10.Sort();
        var k = CalculadoraMetricas.KLow(w10.Count, 100);
        double somaK = 0;
        for (var i = w10.Count - k; i < w10.Count; i++)
        {
            somaK += w10[i];
        }

        meio.Sort();
        var mediana = meio.Count == 0 ? 0 : CalculadoraMetricas.PercentilR8(meio, 0.5);
        return new FotoAoVivo(n1 > 0 ? 1000.0 * n1 / soma1 : 0, ultimo, mediana, 1000.0 * k / somaK, w10.Count);
    }
}

public sealed record ApresentadorAtivo(uint Pid, string Aplicacao, RuntimePresent Runtime, double FpsAproximado, long Quadros)
{
    public override string ToString() =>
        $"{Aplicacao} (PID {Pid}) — {(Runtime == RuntimePresent.Dxgi ? "DXGI" : "D3D9")}, ~{FpsAproximado.ToString("0", CultureInfo.GetCultureInfo("pt-BR"))} FPS";
}

/// <summary>Quem está apresentando quadros agora (para o usuário escolher o jogo). Thread-safe.</summary>
public sealed class ApresentadoresAtivos
{
    private readonly Dictionary<uint, Estado> _porPid = [];
    private readonly Lock _trava = new();

    public void Registrar(QuadroAoVivo q, string aplicacao)
    {
        ArgumentNullException.ThrowIfNull(q);
        lock (_trava)
        {
            if (!_porPid.TryGetValue(q.Pid, out var e))
            {
                e = new Estado { Aplicacao = aplicacao, Runtime = q.Runtime };
                _porPid[q.Pid] = e;
            }

            e.Quadros++;
            e.UltimoMs = q.TempoMs;
            e.Janela.Enqueue((q.TempoMs, q.MsEntrePresents));
            e.SomaJanela += q.MsEntrePresents;
            while (e.Janela.Count > 0 && e.Janela.Peek().T < q.TempoMs - 2_000)
            {
                e.SomaJanela -= e.Janela.Dequeue().Ms;
            }
        }
    }

    public void Remover(uint pid)
    {
        lock (_trava)
        {
            _porPid.Remove(pid);
        }
    }

    /// <summary>Processos com quadro nos últimos <paramref name="validadeMs"/>, do maior FPS para o menor.</summary>
    public IReadOnlyList<ApresentadorAtivo> Listar(double agoraMs, double validadeMs = 3_000)
    {
        lock (_trava)
        {
            return _porPid
                .Where(p => p.Value.UltimoMs >= agoraMs - validadeMs)
                .Select(p => new ApresentadorAtivo(p.Key, p.Value.Aplicacao, p.Value.Runtime,
                    p.Value.SomaJanela > 0 ? 1000.0 * p.Value.Janela.Count / p.Value.SomaJanela : 0, p.Value.Quadros))
                .OrderByDescending(a => a.FpsAproximado)
                .ToList();
        }
    }

    private sealed class Estado
    {
        public string Aplicacao { get; init; } = string.Empty;

        public RuntimePresent Runtime { get; init; }

        public long Quadros { get; set; }

        public double UltimoMs { get; set; }

        public Queue<(double T, double Ms)> Janela { get; } = new();

        public double SomaJanela { get; set; }
    }
}

/// <summary>
/// Grava quadros no formato CSV do PresentMon 2.6.0 com <c>--no_track_display --no_track_gpu --no_track_input</c>,
/// para que o importador (esquema "V2 unificado") e a comparação A/B leiam a gravação ao vivo sem conversão.
/// </summary>
public sealed class GravadorCsvPresentMon : IDisposable
{
    public const string Cabecalho =
        "Application,ProcessID,SwapChainAddress,PresentRuntime,SyncInterval,PresentFlags,TimeInMs,MsBetweenSimulationStart,MsBetweenPresents," +
        "MsInPresentAPI,MsRenderPresentLatency,CPUStartTimeInMs,MsBetweenAppStart,MsCPUBusy,MsCPUWait";

    private readonly TextWriter _saida;
    private readonly bool _dono;
    private readonly Lock _trava = new();
    private bool _encerrado;

    public GravadorCsvPresentMon(TextWriter saida, bool dono = false)
    {
        ArgumentNullException.ThrowIfNull(saida);
        _saida = saida;
        _dono = dono;
        _saida.WriteLine(Cabecalho);
    }

    public static GravadorCsvPresentMon CriarArquivo(string caminho) =>
        new(new StreamWriter(caminho, append: false, new UTF8Encoding(false), bufferSize: 1 << 16), dono: true);

    public long Linhas { get; private set; }

    public void Escrever(QuadroAoVivo q, string aplicacao)
    {
        ArgumentNullException.ThrowIfNull(q);
        ArgumentNullException.ThrowIfNull(aplicacao);
        var c = CultureInfo.InvariantCulture;
        var linha = string.Join(',',
            Sanear(aplicacao),
            q.Pid.ToString(c),
            "0x" + q.SwapChain.ToString("X", c),
            q.Runtime == RuntimePresent.Dxgi ? "DXGI" : "D3D9",
            q.SyncInterval.ToString(c),
            q.PresentFlags.ToString(c),
            q.TempoMs.ToString("F4", c),
            "NA",
            q.MsEntrePresents.ToString("F4", c),
            q.MsNaApiPresent.ToString("F4", c),
            "NA",
            q.InicioCpuMs.ToString("F4", c),
            q.MsEntreInicioApp.ToString("F4", c),
            q.MsCpuOcupada.ToString("F4", c),
            q.MsCpuEspera.ToString("F4", c));
        lock (_trava)
        {
            if (_encerrado)
            {
                return;
            }

            _saida.WriteLine(linha);
            Linhas++;
        }
    }

    private static string Sanear(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var ch in s)
        {
            sb.Append(ch is ',' or '"' or '\r' or '\n' ? '_' : ch);
        }

        return sb.Length == 0 ? "<desconhecido>" : sb.ToString();
    }

    public void Dispose()
    {
        lock (_trava)
        {
            if (_encerrado)
            {
                return;
            }

            _encerrado = true;
            _saida.Flush();
            if (_dono)
            {
                _saida.Dispose();
            }
        }
    }
}
