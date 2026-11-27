using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Threading;
using CataCarnica.Core.Common;
using CataCarnica.Core.Games;
using CataCarnica.Core.History;
using CataCarnica.Core.Sensors;
using CataCarnica.Core.Simples;
using CataCarnica.Windows.Jogos;
using CataCarnica.Windows.Sensores;
using CataCarnica.Windows.Sistema;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CataCarnica.App.ViewModels;

/// <summary>Um medidor: número, palavra que explica o número e um gráfico pequeno.</summary>
public sealed partial class MedidorVM(string rotulo) : ObservableObject
{
    [ObservableProperty] public partial string Rotulo { get; set; } = rotulo;
    [ObservableProperty] public partial string Valor { get; set; } = "—";
    [ObservableProperty] public partial string Palavra { get; set; } = "Lendo…";
    [ObservableProperty] public partial Tom Tom { get; set; } = Tom.Neutro;
    [ObservableProperty] public partial double[] Historico { get; set; } = [];

    public void Indisponivel()
    {
        Valor = "—";
        Palavra = "Não disponível";
        Tom = Tom.Neutro;
    }
}

/// <summary>Processo que está desenhando quadros (para escolher o jogo quando há mais de um).</summary>
public sealed partial class ProcessoAoVivoVM(ApresentadorAtivo a) : ObservableObject
{
    public uint Pid { get; } = a.Pid;

    public string Aplicacao { get; } = a.Aplicacao;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Descricao))]
    public partial double Fps { get; set; } = a.FpsAproximado;

    public string Descricao => $"{Aplicacao} · {Formatos.Numero(Fps, 0)} FPS";

    public override string ToString() => Descricao;
}

public enum EstadoFps
{
    Desligado,
    SemPermissao,
    Erro,
    NenhumJogo,
    Medindo,
}

/// <summary>
/// Desempenho: 4 medidores com palavras simples e o FPS do jogo num painel escuro (toque gamer do DESIGN.md).
/// Tudo para ao sair da tela; nada fica rodando em segundo plano.
/// </summary>
public sealed partial class DesempenhoVM : PaginaVM
{
    public const int SegundosGravacao = 60;

    private readonly MainViewModel _main;
    private readonly DispatcherTimer _timer;
    private ServicoSensores? _sensores;
    private CapturaJogoAoVivo? _captura;
    private DateTime _fimGravacao;
    private string? _arquivoGravacao;
    private int _tique;

    public DesempenhoVM(Servicos s, MainViewModel main)
        : base(s, "Desempenho", "\uEC4A")
    {
        _main = main;
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(250) };
        _timer.Tick += (_, _) => AtualizarFps();
        Administrador = AbridorWindows.EhAdministrador();
    }

    public bool Administrador { get; }

    public MedidorVM Processador { get; } = new("Processador");
    public MedidorVM PlacaDeVideo { get; } = new("Placa de vídeo");
    public MedidorVM Memoria { get; } = new("Memória");
    public MedidorVM Disco { get; } = new("Disco C");

    [ObservableProperty] public partial bool PorqueTemperaturaAberto { get; set; }

    public static string PorqueTemperatura =>
        "O Windows só libera a temperatura do processador para programas que instalam um driver especial. O CataCarniça não instala drivers.";

    // ---------- FPS ----------
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FpsSemPermissao), nameof(FpsErro), nameof(FpsNenhumJogo), nameof(FpsMedindo), nameof(FpsParado))]
    public partial EstadoFps EstadoFps { get; set; } = EstadoFps.Desligado;

    public bool FpsSemPermissao => EstadoFps == EstadoFps.SemPermissao;
    public bool FpsErro => EstadoFps == EstadoFps.Erro;
    public bool FpsNenhumJogo => EstadoFps == EstadoFps.NenhumJogo;
    public bool FpsMedindo => EstadoFps == EstadoFps.Medindo;
    public bool FpsParado => EstadoFps == EstadoFps.Desligado && !Demo;

    [ObservableProperty] public partial string? FpsErroTexto { get; set; }
    [ObservableProperty] public partial string Fps { get; set; } = "—";
    [ObservableProperty] public partial string PioresMomentos { get; set; } = "—";
    [ObservableProperty] public partial string? NomeJogo { get; set; }
    [ObservableProperty] public partial IReadOnlyList<double>? SerieGrafico { get; set; }
    [ObservableProperty] public partial string? AvisoPerdidos { get; set; }

    public ObservableCollection<ProcessoAoVivoVM> Processos { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VariosJogos))]
    public partial int QuantidadeProcessos { get; set; }

    public bool VariosJogos => QuantidadeProcessos > 1;

    [ObservableProperty] public partial ProcessoAoVivoVM? JogoEscolhido { get; set; }

    partial void OnJogoEscolhidoChanged(ProcessoAoVivoVM? value)
    {
        if (value is not null && _captura is not null && _captura.PidAlvo != value.Pid)
        {
            _captura.PidAlvo = value.Pid;
            SerieGrafico = null;
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TextoGravar))]
    public partial bool Gravando { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TextoGravar))]
    public partial int SegundosRestantes { get; set; }

    public string TextoGravar => Gravando ? $"Gravando… {SegundosRestantes} s" : $"Gravar {SegundosGravacao} segundos";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TemGravacaoPronta))]
    public partial string? GravacaoPronta { get; set; }

    public bool TemGravacaoPronta => GravacaoPronta is not null;

    public override Task AoEntrarAsync()
    {
        if (S.Demo)
        {
            Mensagem = "Modo de demonstração: as medições ao vivo ficam desligadas.";
            return Task.CompletedTask;
        }

        _sensores ??= new ServicoSensores(
        [
            new ProvedorSistema(), new ProvedorPdh(), new ProvedorNvml(), new ProvedorAdlx(), new ProvedorIgcl(), new ProvedorDiscos(),
        ]);
        _sensores.Atualizado += AoAtualizarSensores;
        _sensores.Iniciar();
        IniciarFps();
        return Task.CompletedTask;
    }

    public override Task AoSairAsync()
    {
        if (_sensores is not null)
        {
            _sensores.Atualizado -= AoAtualizarSensores;
            _sensores.Parar();
        }

        PararFps();
        return Task.CompletedTask;
    }

    // ---------- Sensores ----------
    private void AoAtualizarSensores(IReadOnlyList<LeituraSensor> l) =>
        Application.Current?.Dispatcher.InvokeAsync(() => AplicarSensores(l));

    private void AplicarSensores(IReadOnlyList<LeituraSensor> l)
    {
        LeituraSensor? Id(string id) => l.FirstOrDefault(x => x.Id == id && x.Valor is not null);

        if (Id("cpu/total") is { } cpu)
        {
            Aplicar(Processador, Formatos.Numero(cpu.Valor!.Value, 0) + "%", PalavrasDesempenho.Processador(cpu.Valor.Value), cpu.Historico);
        }

        var gpu = l.Where(x => x.Id.StartsWith("gpu/", StringComparison.Ordinal) && x.Id.EndsWith("/uso", StringComparison.Ordinal) && x.Valor is not null)
            .MaxBy(x => x.Valor);
        if (gpu is not null)
        {
            var temp = l.FirstOrDefault(x => x.Tipo == TipoSensor.Temperatura && x.Valor is not null
                && (x.Id.StartsWith("nv/", StringComparison.Ordinal) || x.Id.StartsWith("amd/", StringComparison.Ordinal) || x.Id.StartsWith("intel/", StringComparison.Ordinal))
                && x.Id.EndsWith("/temp", StringComparison.Ordinal));
            PlacaDeVideo.Rotulo = temp is null ? "Placa de vídeo" : $"Placa de vídeo · {Formatos.Numero(temp.Valor!.Value, 0)} °C";
            Aplicar(PlacaDeVideo, Formatos.Numero(gpu.Valor!.Value, 0) + "%", PalavrasDesempenho.PlacaDeVideo(gpu.Valor.Value, EstadoFps == EstadoFps.Medindo), gpu.Historico);
        }
        else if (l.Count > 0)
        {
            PlacaDeVideo.Indisponivel();
        }

        if (Id("ram/uso") is { } usada && Id("ram/total") is { } total && total.Valor > 0)
        {
            var f = usada.Valor!.Value / total.Valor!.Value;
            Memoria.Rotulo = "Memória";
            Aplicar(Memoria, Formatos.Bytes((long)usada.Valor.Value), PalavrasDesempenho.Memoria(f), Id("ram/carga")?.Historico ?? usada.Historico);
            Memoria.Palavra = $"de {Formatos.Bytes((long)total.Valor.Value)} · {Memoria.Palavra}";
        }

        var letra = (Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\").TrimEnd('\\');
        var disco = l.Where(x => x.Id.StartsWith("disco/", StringComparison.Ordinal) && x.Id.EndsWith("/ativo", StringComparison.Ordinal) && x.Valor is not null)
            .OrderByDescending(x => x.Id.Contains(letra, StringComparison.OrdinalIgnoreCase) || x.Grupo.Contains(letra, StringComparison.OrdinalIgnoreCase))
            .FirstOrDefault();
        if (disco is not null)
        {
            Disco.Rotulo = "Disco " + letra.TrimEnd(':');
            Aplicar(Disco, Formatos.Numero(disco.Valor!.Value, 0) + "%", PalavrasDesempenho.Disco(disco.Valor.Value), disco.Historico);
        }
    }

    private static void Aplicar(MedidorVM m, string valor, Leitura leitura, double[] historico)
    {
        m.Valor = valor;
        m.Palavra = leitura.Palavra;
        m.Tom = leitura.Tom;
        m.Historico = historico;
    }

    [RelayCommand]
    private void AlternarPorqueTemperatura() => PorqueTemperaturaAberto = !PorqueTemperaturaAberto;

    [RelayCommand]
    private void VerTodosSensores() => _main.IrPara(_main.Sensores);

    // ---------- FPS ----------
    private void IniciarFps()
    {
        if (_captura is not null)
        {
            return;
        }

        if (!Administrador)
        {
            EstadoFps = EstadoFps.SemPermissao;
            return;
        }

        var c = new CapturaJogoAoVivo();
        var st = c.Iniciar();
        if (st != 0)
        {
            c.Dispose();
            EstadoFps = st == 5 ? EstadoFps.SemPermissao : EstadoFps.Erro;
            FpsErroTexto = CapturaJogoAoVivo.ExplicarErro(st);
            return;
        }

        _captura = c;
        EstadoFps = EstadoFps.NenhumJogo;
        Processos.Clear();
        QuantidadeProcessos = 0;
        JogoEscolhido = null;
        _tique = 0;
        _timer.Start();
    }

    private void PararFps()
    {
        _timer.Stop();
        if (Gravando)
        {
            TerminarGravacao(cancelar: true);
        }

        _captura?.Dispose();
        _captura = null;
        if (EstadoFps is EstadoFps.Medindo or EstadoFps.NenhumJogo)
        {
            EstadoFps = EstadoFps.Desligado;
        }
    }

    private void AtualizarFps()
    {
        var c = _captura;
        if (c is null)
        {
            return;
        }

        var agora = c.AgoraMs;
        if (_tique++ % 4 == 0)
        {
            AtualizarProcessos(c.Apresentadores.Listar(agora));
            var (ev, buf) = c.Perdidos();
            AvisoPerdidos = ev + buf > 0 ? "Algumas medições se perderam. O número pode estar mais baixo que o real." : null;
        }

        if (Gravando)
        {
            SegundosRestantes = Math.Max(0, (int)Math.Ceiling((_fimGravacao - DateTime.UtcNow).TotalSeconds));
            if (SegundosRestantes == 0)
            {
                TerminarGravacao(cancelar: false);
            }
        }

        if (JogoEscolhido is null)
        {
            EstadoFps = EstadoFps.NenhumJogo;
            return;
        }

        EstadoFps = EstadoFps.Medindo;
        var f = c.Metricas.Foto(agora);
        NomeJogo = JogoEscolhido.Aplicacao;
        Fps = f.Quadros10s > 0 ? Formatos.Numero(f.FpsUltimoSegundo, 0) : "—";
        PioresMomentos = f.Quadros10s > 0 ? Formatos.Numero(f.Low1Pct10s, 0) + " FPS" : "—";
        SerieGrafico = c.Metricas.Serie(agora, 10_000);
    }

    private void AtualizarProcessos(IReadOnlyList<ApresentadorAtivo> lista)
    {
        var porPid = lista.ToDictionary(a => a.Pid);
        for (var i = Processos.Count - 1; i >= 0; i--)
        {
            var p = Processos[i];
            if (porPid.Remove(p.Pid, out var a))
            {
                p.Fps = a.FpsAproximado;
            }
            else if (!ReferenceEquals(p, JogoEscolhido))
            {
                Processos.RemoveAt(i); // o escolhido fica, mesmo parado numa tela de carregamento
            }
        }

        foreach (var a in porPid.Values)
        {
            Processos.Add(new ProcessoAoVivoVM(a));
        }

        QuantidadeProcessos = Processos.Count;
        if (JogoEscolhido is null && Processos.Count > 0)
        {
            JogoEscolhido = Processos.MaxBy(p => p.Fps); // o de maior FPS é quase sempre o jogo
        }
    }

    [RelayCommand]
    private void ReabrirComoAdministrador() =>
        ReabrirElevado("Reabrir o CataCarniça como administrador para medir o FPS? O Windows vai pedir confirmação.");

    [RelayCommand]
    private void PararDeMedir() => PararFps();

    [RelayCommand]
    private void VoltarAMedir() => IniciarFps();

    [RelayCommand]
    private void Gravar()
    {
        if (_captura is null || JogoEscolhido is null)
        {
            return;
        }

        if (Gravando)
        {
            TerminarGravacao(cancelar: true);
            return;
        }

        Directory.CreateDirectory(S.Caminhos.Capturas);
        var nome = Path.GetFileNameWithoutExtension(JogoEscolhido.Aplicacao);
        foreach (var ch in Path.GetInvalidFileNameChars())
        {
            nome = nome.Replace(ch, '_');
        }

        _arquivoGravacao = Path.Combine(S.Caminhos.Capturas, $"{nome}-{DateTime.Now:yyyyMMdd-HHmmss}.csv");
        try
        {
            _captura.IniciarGravacao(_arquivoGravacao);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            GravacaoPronta = "Não deu para criar o arquivo da gravação: " + ex.Message;
            return;
        }

        GravacaoPronta = null;
        _fimGravacao = DateTime.UtcNow.AddSeconds(SegundosGravacao);
        SegundosRestantes = SegundosGravacao;
        Gravando = true;
    }

    [RelayCommand]
    private void CancelarGravacao() => TerminarGravacao(cancelar: true);

    private void TerminarGravacao(bool cancelar)
    {
        var n = _captura?.PararGravacao() ?? 0;
        Gravando = false;
        if (cancelar || _arquivoGravacao is null)
        {
            if (_arquivoGravacao is not null)
            {
                try
                {
                    File.Delete(_arquivoGravacao);
                }
                catch (IOException)
                {
                }
            }

            _arquivoGravacao = null;
            return;
        }

        try
        {
            var cap = ImportadorPresentMon.ImportarArquivo(_arquivoGravacao);
            var m = cap.FluxoPadrao is { } fl ? CalculadoraMetricas.Calcular(fl.Apresentacao.ValoresMs) : null;
            GravacaoPronta = m is null
                ? $"Gravação salva com {n} quadros (poucos para calcular médias)."
                : $"Gravação salva: {SegundosGravacao} s, média de {Formatos.Numero(m.FpsMedio, 0)} FPS, {Formatos.Numero(m.Low1Fps, 0)} nos piores momentos.";
            _ = S.RegistrarAsync(TipoRegistro.Jogo, "Gravação de FPS", GravacaoPronta, "Concluída");
        }
        catch (Exception ex) when (ex is FormatoCapturaException or IOException)
        {
            GravacaoPronta = "A gravação não teve quadros suficientes. Deixe o jogo em primeiro plano e tente de novo.";
        }
    }

    [RelayCommand]
    private void CompararComOutra()
    {
        if (_arquivoGravacao is null || !File.Exists(_arquivoGravacao))
        {
            return;
        }

        try
        {
            var destino = _main.Jogos.CapturasA.Count == 0 ? _main.Jogos.CapturasA : _main.Jogos.CapturasB;
            destino.Add(new CapturaVM(ImportadorPresentMon.ImportarArquivo(_arquivoGravacao)));
            _main.IrPara(_main.Jogos);
        }
        catch (Exception ex) when (ex is FormatoCapturaException or IOException)
        {
            GravacaoPronta = ex.Message;
        }
    }

    [RelayCommand]
    private void AbrirPastaGravacoes()
    {
        Directory.CreateDirectory(S.Caminhos.Capturas);
        AbridorWindows.MostrarNoExplorador(_arquivoGravacao is { } a && File.Exists(a) ? a : S.Caminhos.Capturas);
    }
}
