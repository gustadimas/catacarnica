using System.Globalization;
using System.Text;

namespace CataCarnica.Core.Sensors;

public enum TipoSensor
{
    Temperatura,
    Clock,
    Carga,
    Potencia,
    Ventoinha,
    Memoria,
    Taxa,
    Tensao,
    Energia,
    Nivel,
}

public enum EstadoSensor
{
    Ok,
    Aguardando,
    NaoSuportado,
    ExigeAdmin,
    DriverAusente,
    Falhou,
}

/// <summary>Histórico circular sem alocação por leitura (300 pontos = 5 min a 1 s).</summary>
public sealed class HistoricoCircular
{
    private readonly double[] _valores;
    private int _inicio;

    public HistoricoCircular(int capacidade = 300)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacidade, 2);
        _valores = new double[capacidade];
    }

    public int Capacidade => _valores.Length;

    public int Quantidade { get; private set; }

    public void Adicionar(double valor)
    {
        var pos = (_inicio + Quantidade) % _valores.Length;
        _valores[pos] = valor;
        if (Quantidade < _valores.Length)
        {
            Quantidade++;
        }
        else
        {
            _inicio = (_inicio + 1) % _valores.Length;
        }
    }

    /// <summary>Cópia em ordem cronológica (a mais antiga primeiro).</summary>
    public double[] Copiar()
    {
        var r = new double[Quantidade];
        for (var i = 0; i < Quantidade; i++)
        {
            r[i] = _valores[(_inicio + i) % _valores.Length];
        }

        return r;
    }

    public void Limpar()
    {
        _inicio = 0;
        Quantidade = 0;
    }
}

/// <summary>
/// Sensor ao vivo mantido pelo provedor. Valor ausente é nulo (nunca 0); mínimo e máximo valem desde o início da sessão.
/// </summary>
public sealed class SensorVivo
{
    public SensorVivo(string id, string grupo, string nome, TipoSensor tipo, string unidade, string origem)
    {
        Id = id;
        Grupo = grupo;
        Nome = nome;
        Tipo = tipo;
        Unidade = unidade;
        Origem = origem;
    }

    public string Id { get; }
    public string Grupo { get; }
    public string Nome { get; }
    public TipoSensor Tipo { get; }
    public string Unidade { get; }
    public string Origem { get; }
    public double? Valor { get; private set; }
    public double? Minimo { get; private set; }
    public double? Maximo { get; private set; }
    public EstadoSensor Estado { get; private set; } = EstadoSensor.Aguardando;
    public string? Motivo { get; private set; }
    public HistoricoCircular Historico { get; } = new();

    /// <summary>Nota exibida ao lado do valor (ex.: "zona térmica ACPI, não é a CPU").</summary>
    public string? Nota { get; init; }

    public void Registrar(double valor)
    {
        if (!double.IsFinite(valor))
        {
            Marcar(EstadoSensor.Falhou, "valor inválido");
            return;
        }

        Valor = valor;
        Estado = EstadoSensor.Ok;
        Motivo = null;
        Minimo = Minimo is { } mi ? Math.Min(mi, valor) : valor;
        Maximo = Maximo is { } ma ? Math.Max(ma, valor) : valor;
        Historico.Adicionar(valor);
    }

    public void Marcar(EstadoSensor estado, string? motivo)
    {
        Valor = null;
        Estado = estado;
        Motivo = motivo;
    }

    public void ZerarMinMax()
    {
        Minimo = Valor;
        Maximo = Valor;
        Historico.Limpar();
    }

    public LeituraSensor Foto() => new(Id, Grupo, Nome, Tipo, Unidade, Valor, Minimo, Maximo, Estado, Motivo, Origem, Nota, Historico.Copiar());
}

/// <summary>Leitura imutável publicada para a interface.</summary>
public sealed record LeituraSensor(
    string Id,
    string Grupo,
    string Nome,
    TipoSensor Tipo,
    string Unidade,
    double? Valor,
    double? Minimo,
    double? Maximo,
    EstadoSensor Estado,
    string? Motivo,
    string Origem,
    string? Nota,
    double[] Historico)
{
    public string ValorTexto => Valor is { } v ? FormatarValor(v, Unidade) : TextoEstado(Estado, Motivo);

    public string MinTexto => Minimo is { } v ? FormatarValor(v, Unidade) : "—";

    public string MaxTexto => Maximo is { } v ? FormatarValor(v, Unidade) : "—";

    public static string TextoEstado(EstadoSensor e, string? motivo) => e switch
    {
        EstadoSensor.Aguardando => "Aguardando…",
        EstadoSensor.NaoSuportado => "Não suportado",
        EstadoSensor.ExigeAdmin => "Exige administrador",
        EstadoSensor.DriverAusente => "Driver ausente",
        EstadoSensor.Falhou => "Falha" + (motivo is null ? string.Empty : $" ({motivo})"),
        _ => "—",
    };

    public static string FormatarValor(double v, string unidade)
    {
        var pt = CultureInfo.GetCultureInfo("pt-BR");
        return unidade switch
        {
            "B" => Common.Formatos.Bytes((long)v),
            "B/s" => Common.Formatos.Bytes((long)v) + "/s",
            "%" => v.ToString("0.0", pt) + " %",
            "°C" => v.ToString("0.0", pt) + " °C",
            "MHz" => v.ToString("0", pt) + " MHz",
            "W" => v.ToString("0.0", pt) + " W",
            "RPM" => v.ToString("0", pt) + " RPM",
            "mV" => v.ToString("0", pt) + " mV",
            _ => v.ToString("0.##", pt) + (string.IsNullOrEmpty(unidade) ? string.Empty : " " + unidade),
        };
    }
}

/// <summary>Fonte de sensores (PDH, NVML, ADLX, IGCL, IOCTL…). Nunca lança para fora em Atualizar.</summary>
public interface IProvedorSensores : IDisposable
{
    string Nome { get; }

    TimeSpan Intervalo { get; }

    /// <summary>Sensores conhecidos até agora (o provedor pode acrescentar novos, ex.: instâncias PDH).</summary>
    IReadOnlyList<SensorVivo> Sensores { get; }

    void Inicializar();

    void Atualizar();
}

/// <summary>
/// Loop de coleta numa thread dedicada (1 s). Falha de um provedor não afeta os outros; após 5 falhas seguidas,
/// o provedor entra em espera crescente (5 s → 30 s → 120 s). Só roda enquanto o painel está aberto.
/// </summary>
public sealed class ServicoSensores : IDisposable
{
    private readonly List<Estado> _provedores = [];
    private readonly Func<DateTime> _agora;
    private readonly object _trava = new();
    private Thread? _thread;
    private CancellationTokenSource? _cts;

    public ServicoSensores(IEnumerable<IProvedorSensores> provedores, Func<DateTime>? agoraUtc = null)
    {
        ArgumentNullException.ThrowIfNull(provedores);
        _agora = agoraUtc ?? (() => DateTime.UtcNow);
        foreach (var p in provedores)
        {
            _provedores.Add(new Estado(p));
        }
    }

    public event Action<IReadOnlyList<LeituraSensor>>? Atualizado;

    public bool Rodando => _thread is { IsAlive: true };

    public IReadOnlyList<string> Diagnostico
    {
        get
        {
            lock (_trava)
            {
                return [.. _provedores.Select(e => $"{e.Provedor.Nome}: {(e.ErroInicial ?? (e.Provedor.Sensores.Count + " sensores"))}" +
                    (e.Falhas > 0 ? $", {e.Falhas} falhas seguidas" : string.Empty) + (e.UltimoCustoMs is { } ms ? $", {ms:0} ms/leitura" : string.Empty))];
            }
        }
    }

    public void Iniciar(TimeSpan? intervalo = null)
    {
        if (Rodando)
        {
            return;
        }

        foreach (var e in _provedores)
        {
            e.ProximaLeitura = DateTime.MinValue;
        }

        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        var passo = intervalo ?? TimeSpan.FromSeconds(1);
        _thread = new Thread(() => Laco(passo, ct)) { IsBackground = true, Name = "CataCarnica.Sensores" };
        _thread.Start();
    }

    public void Parar()
    {
        _cts?.Cancel();
        _thread?.Join(TimeSpan.FromSeconds(5));
        _thread = null;
        _cts?.Dispose();
        _cts = null;
    }

    public void ZerarMinMax()
    {
        lock (_trava)
        {
            foreach (var s in _provedores.SelectMany(p => p.Provedor.Sensores))
            {
                s.ZerarMinMax();
            }
        }
    }

    public IReadOnlyList<LeituraSensor> Foto()
    {
        lock (_trava)
        {
            return [.. _provedores.Where(p => p.ErroInicial is null).SelectMany(p => p.Provedor.Sensores).Select(s => s.Foto())];
        }
    }

    /// <summary>Um ciclo de leitura (público para teste e para coleta pontual).</summary>
    public void Ciclo()
    {
        var agora = _agora();
        lock (_trava)
        {
            foreach (var e in _provedores)
            {
                if (!e.Inicializado)
                {
                    e.Inicializado = true;
                    try
                    {
                        e.Provedor.Inicializar();
                    }
                    catch (Exception ex) when (ex is not OutOfMemoryException)
                    {
                        e.ErroInicial = "indisponível: " + ex.Message;
                    }
                }

                if (e.ErroInicial is not null || agora < e.ProximaLeitura)
                {
                    continue;
                }

                var inicio = System.Diagnostics.Stopwatch.GetTimestamp();
                try
                {
                    e.Provedor.Atualizar();
                    e.Falhas = 0;
                    e.Espera = TimeSpan.Zero;
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    e.Falhas++;
                    foreach (var s in e.Provedor.Sensores)
                    {
                        s.Marcar(EstadoSensor.Falhou, ex.Message);
                    }

                    if (e.Falhas >= 5)
                    {
                        e.Espera = e.Espera == TimeSpan.Zero ? TimeSpan.FromSeconds(5)
                            : e.Espera < TimeSpan.FromSeconds(30) ? TimeSpan.FromSeconds(30) : TimeSpan.FromSeconds(120);
                    }
                }

                e.UltimoCustoMs = System.Diagnostics.Stopwatch.GetElapsedTime(inicio).TotalMilliseconds;
                var intervalo = e.Provedor.Intervalo;
                if (e.UltimoCustoMs > 250 && intervalo < TimeSpan.FromSeconds(5))
                {
                    intervalo = TimeSpan.FromSeconds(5);
                }

                e.ProximaLeitura = agora + (e.Espera > intervalo ? e.Espera : intervalo) - TimeSpan.FromMilliseconds(50);
            }
        }
    }

    private void Laco(TimeSpan passo, CancellationToken ct)
    {
        using var timer = new PeriodicTimer(passo);
        do
        {
            Ciclo();
            Atualizado?.Invoke(Foto());
        }
        while (!ct.IsCancellationRequested && WaitSeguro(timer, ct));
    }

    private static bool WaitSeguro(PeriodicTimer t, CancellationToken ct)
    {
        try
        {
            return t.WaitForNextTickAsync(ct).AsTask().GetAwaiter().GetResult();
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    public void Dispose()
    {
        Parar();
        foreach (var e in _provedores)
        {
            try
            {
                e.Provedor.Dispose();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
            }
        }
    }

    private sealed class Estado(IProvedorSensores p)
    {
        public IProvedorSensores Provedor { get; } = p;
        public bool Inicializado { get; set; }
        public string? ErroInicial { get; set; }
        public int Falhas { get; set; }
        public TimeSpan Espera { get; set; }
        public DateTime ProximaLeitura { get; set; }
        public double? UltimoCustoMs { get; set; }
    }
}

/// <summary>Exportação local (TXT legível e CSV do histórico). Sem seriais nem identificadores únicos.</summary>
public static class ExportacaoSensores
{
    public static string Texto(IReadOnlyList<LeituraSensor> leituras, DateTimeOffset em)
    {
        ArgumentNullException.ThrowIfNull(leituras);
        var sb = new StringBuilder();
        sb.AppendLine("CataCarniça — Sensores");
        sb.AppendLine("Exportado em " + Common.Formatos.DataHora(em));
        foreach (var g in leituras.GroupBy(l => l.Grupo))
        {
            sb.AppendLine();
            sb.AppendLine(g.Key);
            sb.AppendLine(new string('-', Math.Max(10, g.Key.Length)));
            foreach (var l in g)
            {
                sb.Append('\t').Append(l.Nome).Append('\t').Append(l.ValorTexto).Append("\tmín ").Append(l.MinTexto)
                  .Append("\tmáx ").Append(l.MaxTexto).Append("\t[").Append(l.Origem).AppendLine("]");
            }
        }

        return sb.ToString();
    }

    public static string Csv(IReadOnlyList<LeituraSensor> leituras)
    {
        ArgumentNullException.ThrowIfNull(leituras);
        var sb = new StringBuilder("grupo;sensor;unidade;indice;valor\n");
        foreach (var l in leituras)
        {
            for (var i = 0; i < l.Historico.Length; i++)
            {
                sb.Append(Limpo(l.Grupo)).Append(';').Append(Limpo(l.Nome)).Append(';').Append(l.Unidade).Append(';')
                  .Append(i.ToString(CultureInfo.InvariantCulture)).Append(';')
                  .Append(l.Historico[i].ToString("0.###", CultureInfo.InvariantCulture)).Append('\n');
            }
        }

        return sb.ToString();

        static string Limpo(string s) => s.Replace(';', ',');
    }
}
