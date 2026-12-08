using System.Collections.Concurrent;
using System.Threading.Channels;

namespace CataCarnica.Core.Scanning.Proprio;

public sealed record PastaMonitorada(string Caminho, bool Subpastas);

/// <summary>
/// Vigia pastas só enquanto o app está aberto (docs/research/v2/V §10). Espera o arquivo parar de crescer
/// (tamanho e data estáveis, sem abrir com exclusividade) e então entrega o caminho para varredura.
/// Nada de serviço residente: <see cref="Dispose"/> encerra tudo.
/// </summary>
public sealed class MonitorPastas : IDisposable
{
    public static readonly string[] ExtensoesTemporarias = [".crdownload", ".part", ".partial", ".download", ".tmp", ".opdownload"];

    private readonly List<FileSystemWatcher> _vigias = [];
    private readonly Channel<string> _fila = Channel.CreateBounded<string>(new BoundedChannelOptions(1000) { FullMode = BoundedChannelFullMode.DropOldest });
    private readonly ConcurrentDictionary<string, DateTime> _pendentes = new(StringComparer.OrdinalIgnoreCase);
    private readonly Func<string, CancellationToken, Task> _aoPronto;
    private readonly CancellationTokenSource _cts = new();
    private readonly TimeSpan _debounce;
    private readonly TimeSpan _esperaMaxima;
    private Task? _consumidor;

    public MonitorPastas(IEnumerable<PastaMonitorada> pastas, Func<string, CancellationToken, Task> aoPronto, TimeSpan? debounce = null, TimeSpan? esperaMaxima = null)
    {
        ArgumentNullException.ThrowIfNull(pastas);
        _aoPronto = aoPronto;
        _debounce = debounce ?? TimeSpan.FromSeconds(2);
        _esperaMaxima = esperaMaxima ?? TimeSpan.FromSeconds(60);
        foreach (var p in pastas.Where(p => Directory.Exists(p.Caminho)))
        {
            var w = new FileSystemWatcher(p.Caminho)
            {
                IncludeSubdirectories = p.Subpastas,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size,
                InternalBufferSize = 64 * 1024,
            };
            w.Created += (_, e) => Enfileirar(e.FullPath);
            w.Changed += (_, e) => Enfileirar(e.FullPath);
            w.Renamed += (_, e) => Enfileirar(e.FullPath);
            w.Error += (_, e) => Aviso?.Invoke($"O Windows perdeu eventos de {p.Caminho} ({e.GetException().Message}). Varra a pasta manualmente para garantir.");
            _vigias.Add(w);
        }
    }

    public IReadOnlyList<string> Pastas => _vigias.Select(v => v.Path).ToList();

    public event Action<string>? Aviso;

    public static bool Temporario(string caminho)
    {
        var nome = Path.GetFileName(caminho);
        return nome.StartsWith("~$", StringComparison.Ordinal) || ExtensoesTemporarias.Contains(Path.GetExtension(nome), StringComparer.OrdinalIgnoreCase);
    }

    private void Enfileirar(string caminho)
    {
        if (!Temporario(caminho))
        {
            _fila.Writer.TryWrite(caminho);
        }
    }

    public void Iniciar()
    {
        foreach (var w in _vigias)
        {
            w.EnableRaisingEvents = true;
        }

        _consumidor ??= Task.Run(() => ConsumirAsync(_cts.Token));
    }

    private async Task ConsumirAsync(CancellationToken ct)
    {
        var leitor = _fila.Reader;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var espera = CancellationTokenSource.CreateLinkedTokenSource(ct);
                espera.CancelAfter(TimeSpan.FromMilliseconds(500));
                while (await leitor.WaitToReadAsync(espera.Token).ConfigureAwait(false))
                {
                    while (leitor.TryRead(out var c))
                    {
                        _pendentes[c] = DateTime.UtcNow;
                    }
                }
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                // fim da janela de 500 ms
            }
            catch (OperationCanceledException)
            {
                return;
            }

            foreach (var (caminho, quando) in _pendentes.ToArray())
            {
                if (DateTime.UtcNow - quando < _debounce)
                {
                    continue;
                }

                _pendentes.TryRemove(caminho, out _);
                if (Directory.Exists(caminho) || !File.Exists(caminho))
                {
                    continue;
                }

                if (await EsperarEstavelAsync(caminho, ct).ConfigureAwait(false))
                {
                    try
                    {
                        await _aoPronto(caminho, ct).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        return;
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
                    {
                        Aviso?.Invoke($"Não deu para verificar {Path.GetFileName(caminho)}: {ex.Message}");
                    }
                }
                else if (File.Exists(caminho))
                {
                    Aviso?.Invoke($"{Path.GetFileName(caminho)} ainda estava sendo gravado depois de {_esperaMaxima.TotalSeconds:0} s. Verifique depois.");
                }
            }
        }
    }

    /// <summary>Tamanho e data iguais em duas leituras espaçadas (0,5 → 1 → 2 → 4 → 8 s), até a espera máxima.</summary>
    private async Task<bool> EsperarEstavelAsync(string caminho, CancellationToken ct)
    {
        var inicio = DateTime.UtcNow;
        var intervalo = TimeSpan.FromMilliseconds(500);
        var antes = Ler(caminho);
        while (DateTime.UtcNow - inicio < _esperaMaxima)
        {
            await Task.Delay(intervalo, ct).ConfigureAwait(false);
            var agora = Ler(caminho);
            if (agora is null)
            {
                return false;
            }

            if (agora == antes)
            {
                return true;
            }

            antes = agora;
            intervalo = TimeSpan.FromMilliseconds(Math.Min(intervalo.TotalMilliseconds * 2, 8000));
        }

        return false;

        static (long, DateTime)? Ler(string c)
        {
            var fi = new FileInfo(c);
            return fi.Exists ? (fi.Length, fi.LastWriteTimeUtc) : null;
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        foreach (var w in _vigias)
        {
            w.EnableRaisingEvents = false;
            w.Dispose();
        }

        try
        {
            _consumidor?.Wait(TimeSpan.FromSeconds(2));
        }
        catch (AggregateException)
        {
        }

        _cts.Dispose();
    }
}
