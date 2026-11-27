using System.Collections.Concurrent;
using System.Diagnostics;
using CataCarnica.Core.Games;

namespace CataCarnica.Windows.Jogos;

/// <summary>
/// Captura de FPS/frametime ao vivo com consumidor ETW próprio (fase 1: cadência de Present do DXGI e do Direct3D 9).
/// Sessão em tempo real só enquanto a tela está aberta; nada é instalado e nada fica rodando depois.
/// Exige administrador ou o grupo "Usuários de log de desempenho" (regra do Windows para sessões ETW).
/// </summary>
public sealed class CapturaJogoAoVivo : IDisposable
{
    public const string NomeSessao = "CataCarnica-JogoAoVivo";

    private static readonly uint ProprioPid = (uint)Environment.ProcessId; // a própria janela WPF também apresenta (D3D9Ex)

    private readonly RastreadorPresent _rastreador;
    private readonly ConcurrentDictionary<uint, string> _nomes = new();
    private RealtimeSession? _sessao;
    private GravadorCsvPresentMon? _gravador;
    private long _alvo = -1;

    public CapturaJogoAoVivo()
    {
        // Com ClientContext = 1 e RAW_TIMESTAMP, os carimbos são QPC brutos; o Stopwatch usa QPC no Windows.
        _rastreador = new RastreadorPresent(Stopwatch.Frequency, Stopwatch.GetTimestamp());
    }

    public MetricasAoVivo Metricas { get; } = new();

    public ApresentadoresAtivos Apresentadores { get; } = new();

    public bool Ativa => _sessao is not null;

    public string? Aviso { get; private set; }

    public long EventosIgnorados { get; private set; }

    public long StopsOrfaos => _rastreador.StopsOrfaos;

    public double AgoraMs => _rastreador.MsDesdeInicio(Stopwatch.GetTimestamp());

    public uint? PidAlvo
    {
        get
        {
            var v = Interlocked.Read(ref _alvo);
            return v < 0 ? null : (uint)v;
        }

        set
        {
            var novo = value is { } p ? p : -1L;
            if (Interlocked.Exchange(ref _alvo, novo) != novo)
            {
                Metricas.Limpar();
            }
        }
    }

    public bool Gravando => Volatile.Read(ref _gravador) is not null;

    public long LinhasGravadas => Volatile.Read(ref _gravador)?.Linhas ?? 0;

    /// <summary>Inicia a sessão ETW. Devolve 0 ou o código Win32 (use <see cref="ExplicarErro"/>).</summary>
    public int Iniciar()
    {
        if (_sessao is not null)
        {
            return 0;
        }

        var s = new RealtimeSession(NomeSessao) { OnEvent = AoEvento };
        int st;
        try
        {
            st = s.Start();
        }
        catch (InvalidOperationException ex)
        {
            Aviso = "Layout interno de estrutura do ETW não confere: " + ex.Message;
            s.Dispose();
            return -1;
        }
        catch (DllNotFoundException)
        {
            s.Dispose();
            return -2;
        }

        if (st != 0)
        {
            s.Dispose();
            return st;
        }

        if (s.PerfFreq != Stopwatch.Frequency)
        {
            Aviso = $"A sessão ETW não está usando o relógio QPC (frequência {s.PerfFreq}); os tempos podem sair errados.";
        }

        _sessao = s;
        return 0;
    }

    public static string ExplicarErro(int status) => status switch
    {
        5 => "O Windows só permite ler eventos de apresentação de quadros como administrador ou para membros do grupo \"Usuários de log de desempenho\". " +
             "Reabra o CataCarniça como administrador ou adicione sua conta a esse grupo (e entre de novo no Windows).",
        183 => "Já existe uma sessão de captura com o mesmo nome e não foi possível encerrá-la.",
        1450 or 1453 => "Recursos do sistema insuficientes para abrir a sessão de captura. Feche outras ferramentas de captura (PresentMon, Xbox Game Bar) e tente de novo.",
        -1 => "Estruturas do ETW incompatíveis com este Windows; a captura foi bloqueada por segurança.",
        -2 => "Bibliotecas de rastreamento do Windows (advapi32/tdh) indisponíveis.",
        _ => $"Falha ao iniciar a captura (código {status}).",
    };

    public (uint Eventos, uint Buffers) Perdidos() => _sessao?.Query() ?? (0u, 0u);

    public void IniciarGravacao(string caminho)
    {
        var novo = GravadorCsvPresentMon.CriarArquivo(caminho);
        Interlocked.Exchange(ref _gravador, novo)?.Dispose();
    }

    /// <summary>Encerra a gravação e devolve o número de quadros gravados.</summary>
    public long PararGravacao()
    {
        var g = Interlocked.Exchange(ref _gravador, null);
        if (g is null)
        {
            return 0;
        }

        var n = g.Linhas;
        g.Dispose();
        return n;
    }

    public void Parar()
    {
        PararGravacao();
        _sessao?.Dispose();
        _sessao = null;
    }

    public void Dispose() => Parar();

    private string Nome(uint pid) => _nomes.GetOrAdd(pid, static id =>
    {
        try
        {
            using var p = Process.GetProcessById((int)id);
            return p.ProcessName + ".exe";
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return "<encerrado>";
        }
    });

    // Chamado na thread do ProcessTrace; exceções já são contidas pela sessão.
    private unsafe void AoEvento(IntPtr p)
    {
        var rec = (EVENT_RECORD*)p;
        ref var h = ref rec->EventHeader;
        var id = h.EventDescriptor.Id;
        var ud = (IntPtr)rec->UserData;
        int len = rec->UserDataLength;

        if (h.ProviderId == Providers.KernelProcess)
        {
            if (id == Providers.ProcStop && TdhCache.Get(rec).TryRead(ud, len, "ProcessID", out uint morto))
            {
                _rastreador.Esquecer(morto);
                Apresentadores.Remover(morto);
                _nomes.TryRemove(morto, out _);
            }

            return;
        }

        EventoPresent e;
        if (h.ProviderId == Providers.Dxgi)
        {
            if (id is Providers.DxgiPresentStart or Providers.DxgiMpoStart)
            {
                var layout = TdhCache.Get(rec);
                if (!layout.TryRead(ud, len, "pIDXGISwapChain", out ulong sc))
                {
                    EventosIgnorados++;
                    return;
                }

                layout.TryRead(ud, len, "Flags", out uint flags);
                layout.TryRead(ud, len, "SyncInterval", out int sync);
                e = new EventoPresent(true, RuntimePresent.Dxgi, h.ProcessId, h.ThreadId, sc, flags, sync, h.TimeStamp);
            }
            else if (id is Providers.DxgiPresentStop or Providers.DxgiMpoStop)
            {
                e = new EventoPresent(false, RuntimePresent.Dxgi, h.ProcessId, h.ThreadId, 0, 0, 0, h.TimeStamp);
            }
            else
            {
                return;
            }
        }
        else if (h.ProviderId == Providers.D3D9)
        {
            if (id == Providers.D3D9PresentStart)
            {
                var layout = TdhCache.Get(rec);
                if (!layout.TryRead(ud, len, "pSwapchain", out ulong sc))
                {
                    EventosIgnorados++;
                    return;
                }

                layout.TryRead(ud, len, "Flags", out uint f9);
                e = new EventoPresent(true, RuntimePresent.D3D9, h.ProcessId, h.ThreadId, sc,
                    EventoPresent.FlagsD3D9ParaDxgi(f9), EventoPresent.SyncD3D9(f9), h.TimeStamp);
            }
            else if (id == Providers.D3D9PresentStop)
            {
                e = new EventoPresent(false, RuntimePresent.D3D9, h.ProcessId, h.ThreadId, 0, 0, 0, h.TimeStamp);
            }
            else
            {
                return;
            }
        }
        else
        {
            return;
        }

        var q = _rastreador.Processar(e);
        if (q is null || q.Pid == ProprioPid)
        {
            return;
        }

        var nome = Nome(q.Pid);
        Apresentadores.Registrar(q, nome);
        if (q.Pid == Interlocked.Read(ref _alvo))
        {
            Metricas.Adicionar(q.TempoMs, q.MsEntrePresents);
            Volatile.Read(ref _gravador)?.Escrever(q, nome);
        }
    }
}
