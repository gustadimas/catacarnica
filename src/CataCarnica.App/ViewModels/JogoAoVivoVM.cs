using System.Collections.ObjectModel;
using System.Windows.Threading;
using CataCarnica.Core.Common;
using CataCarnica.Core.Games;
using CataCarnica.Core.History;
using CataCarnica.Windows.Jogos;
using CataCarnica.Windows.Sistema;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CataCarnica.App.ViewModels;

/// <summary>FPS e frametime do jogo ao vivo, com captura ETW própria (docs/research/v2/J). Só roda com esta tela aberta.</summary>
public sealed partial class JogoAoVivoVM : PaginaVM
{
    private readonly JogosVM _jogos;
    private readonly DispatcherTimer _timer;
    private CapturaJogoAoVivo? _captura;
    private DateTime _fimGravacao = DateTime.MaxValue;
    private int _tique;

    public JogoAoVivoVM(Servicos s, JogosVM jogos)
        : base(s, "Jogo ao vivo (FPS)", "")
    {
        _jogos = jogos;
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(250) };
        _timer.Tick += (_, _) => Atualizar();
        Administrador = AbridorWindows.EhAdministrador();
    }

    public bool Administrador { get; }

    public static string Explicacao =>
        "Mede a cadência de apresentação (quantos quadros o jogo entrega ao Windows) lendo eventos do DXGI e do Direct3D 9 com código próprio. " +
        "Vulkan e OpenGL puros ainda não aparecem. Não mede o que chega à tela (VRR, MPO e DWM ficam para uma etapa futura). " +
        "Com geração de quadros pelo jogo (ex.: DLSS Frame Generation) os quadros gerados entram na contagem; geração no driver (AFMF) não. " +
        FotoAoVivo.Descricao;

    public ObservableCollection<ProcessoAoVivoVM> Processos { get; } = [];

    public IReadOnlyList<string> Duracoes { get; } = ["Até eu parar", "30 s", "60 s", "120 s", "300 s"];

    [ObservableProperty]
    public partial string DuracaoEscolhida { get; set; } = "60 s";

    [ObservableProperty]
    public partial ProcessoAoVivoVM? ProcessoEscolhido { get; set; }

    partial void OnProcessoEscolhidoChanged(ProcessoAoVivoVM? value)
    {
        if (value is not null && _captura is not null)
        {
            _captura.PidAlvo = value.Pid;
            SerieGrafico = null;
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PodeIniciar))]
    public partial bool Capturando { get; set; }

    public bool PodeIniciar => !Capturando && !Demo;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TextoGravar))]
    public partial bool Gravando { get; set; }

    public string TextoGravar => Gravando ? "Parar gravação" : "Gravar CSV";

    [ObservableProperty] public partial string Fps { get; set; } = "—";
    [ObservableProperty] public partial string Frametime { get; set; } = "—";
    [ObservableProperty] public partial string FrametimeDetalhe { get; set; } = string.Empty;
    [ObservableProperty] public partial string Low1 { get; set; } = "—";
    [ObservableProperty] public partial string Low1Detalhe { get; set; } = string.Empty;
    [ObservableProperty] public partial string StatusCaptura { get; set; } = string.Empty;
    [ObservableProperty] public partial IReadOnlyList<double>? SerieGrafico { get; set; }
    [ObservableProperty] public partial string? UltimoArquivo { get; set; }

    public override Task AoEntrarAsync()
    {
        if (S.Demo)
        {
            Estado = EstadoAcao.Indisponivel;
            Mensagem = "Modo de demonstração: a captura ao vivo usa só dados reais e fica desativada.";
        }
        else if (!Capturando)
        {
            Estado = EstadoAcao.Ociosa;
            Mensagem = "Abra o jogo, volte aqui e clique em Iniciar captura. A captura para quando você sai desta aba.";
        }

        return Task.CompletedTask;
    }

    public override Task AoSairAsync()
    {
        Parar();
        return Task.CompletedTask;
    }

    [RelayCommand]
    private void Iniciar()
    {
        if (S.Demo || Capturando)
        {
            return;
        }

        var c = new CapturaJogoAoVivo();
        var st = c.Iniciar();
        if (st != 0)
        {
            c.Dispose();
            Estado = EstadoAcao.Erro;
            Mensagem = CapturaJogoAoVivo.ExplicarErro(st);
            if (st == 5 && !Administrador)
            {
                ReabrirElevado(Mensagem + "\n\nReabrir agora como administrador?");
            }

            return;
        }

        _captura = c;
        Capturando = true;
        Estado = EstadoAcao.EmAndamento;
        Mensagem = c.Aviso ?? "Capturando. Coloque o jogo em primeiro plano; esta tela atualiza 4 vezes por segundo.";
        Processos.Clear();
        ProcessoEscolhido = null;
        _tique = 0;
        _timer.Start();
    }

    [RelayCommand]
    private void Parar()
    {
        _timer.Stop();
        if (Gravando)
        {
            PararGravacao();
        }

        _captura?.Dispose();
        _captura = null;
        if (Capturando)
        {
            Capturando = false;
            Estado = EstadoAcao.Ociosa;
            Mensagem = "Captura encerrada. Nenhuma sessão de rastreamento ficou aberta.";
        }
    }

    [RelayCommand]
    private async Task Gravar()
    {
        if (_captura is null || ProcessoEscolhido is null)
        {
            Informar("Inicie a captura e escolha o processo do jogo primeiro.");
            return;
        }

        if (Gravando)
        {
            PararGravacao();
            return;
        }

        Directory.CreateDirectory(S.Caminhos.Capturas);
        var nome = Path.GetFileNameWithoutExtension(ProcessoEscolhido.Aplicacao);
        foreach (var ch in Path.GetInvalidFileNameChars())
        {
            nome = nome.Replace(ch, '_');
        }

        var caminho = Path.Combine(S.Caminhos.Capturas, $"{nome}-{DateTime.Now:yyyyMMdd-HHmmss}.csv");
        try
        {
            _captura.IniciarGravacao(caminho);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Informar("Não foi possível criar o arquivo: " + ex.Message, System.Windows.MessageBoxImage.Warning);
            return;
        }

        UltimoArquivo = caminho;
        var segundos = DuracaoEscolhida.Split(' ')[0];
        _fimGravacao = int.TryParse(segundos, out var s) ? DateTime.UtcNow.AddSeconds(s) : DateTime.MaxValue;
        Gravando = true;
        await S.RegistrarAsync(TipoRegistro.Jogo, "Gravação ao vivo iniciada", $"{ProcessoEscolhido.Aplicacao} → {Path.GetFileName(caminho)}", "Em andamento");
    }

    private void PararGravacao()
    {
        var n = _captura?.PararGravacao() ?? 0;
        Gravando = false;
        _fimGravacao = DateTime.MaxValue;
        Mensagem = $"Gravação encerrada: {n} quadros em {UltimoArquivo}. Use \"Enviar para A\" ou \"Enviar para B\" para comparar na aba Jogos.";
    }

    [RelayCommand]
    private void EnviarParaA() => Enviar(_jogos.CapturasA);

    [RelayCommand]
    private void EnviarParaB() => Enviar(_jogos.CapturasB);

    private void Enviar(ObservableCollection<CapturaVM> destino)
    {
        if (UltimoArquivo is null || Gravando)
        {
            Informar("Grave uma captura (e pare a gravação) antes de enviar.");
            return;
        }

        try
        {
            destino.Add(new CapturaVM(ImportadorPresentMon.ImportarArquivo(UltimoArquivo)));
            Mensagem = $"{Path.GetFileName(UltimoArquivo)} enviado para a comparação ({(ReferenceEquals(destino, _jogos.CapturasA) ? "A" : "B")}).";
        }
        catch (Exception ex) when (ex is FormatoCapturaException or IOException or UnauthorizedAccessException)
        {
            Informar(ex.Message, System.Windows.MessageBoxImage.Warning);
        }
    }

    [RelayCommand]
    private void AbrirPastaCapturas()
    {
        Directory.CreateDirectory(S.Caminhos.Capturas);
        AbridorWindows.MostrarNoExplorador(UltimoArquivo is { } u && File.Exists(u) ? u : S.Caminhos.Capturas);
    }

    [RelayCommand]
    private void ReiniciarComoAdministrador()
    {
        if (!Administrador)
        {
            ReabrirElevado("Reabrir o CataCarniça como administrador? O Windows só entrega eventos de apresentação de quadros a administradores ou ao grupo \"Usuários de log de desempenho\".");
        }
    }

    private void Atualizar()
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
            StatusCaptura = $"Processos apresentando: {Processos.Count}" +
                (ev + buf > 0 ? $" · eventos perdidos pelo Windows: {ev} (buffers: {buf}) — os números podem estar incompletos" : string.Empty) +
                (Gravando ? $" · gravando: {c.LinhasGravadas} quadros" : string.Empty);
        }

        if (Gravando && DateTime.UtcNow >= _fimGravacao)
        {
            PararGravacao();
        }

        if (ProcessoEscolhido is null)
        {
            Fps = Frametime = Low1 = "—";
            FrametimeDetalhe = Low1Detalhe = string.Empty;
            return;
        }

        var f = c.Metricas.Foto(agora);
        Fps = f.Quadros10s > 0 ? Formatos.Numero(f.FpsUltimoSegundo, 0) : "—";
        Frametime = f.FrametimeAtualMs > 0 ? Formatos.Numero(f.FrametimeAtualMs, 2) + " ms" : "—";
        FrametimeDetalhe = f.MedianaMeioSegundoMs > 0 ? $"mediana 0,5 s: {Formatos.Numero(f.MedianaMeioSegundoMs, 2)} ms" : string.Empty;
        Low1 = f.Quadros10s > 0 ? Formatos.Numero(f.Low1Pct10s, 0) : "—";
        Low1Detalhe = $"{f.Quadros10s} quadros nos últimos 10 s" + (f.Quadros10s < 1000 ? " (menos de 1.000: valor instável)" : string.Empty);
        SerieGrafico = c.Metricas.Serie(agora, 10_000);
    }

    private void AtualizarProcessos(IReadOnlyList<ApresentadorAtivo> lista)
    {
        var escolhido = ProcessoEscolhido?.Pid;
        var porPid = lista.ToDictionary(a => a.Pid);
        for (var i = Processos.Count - 1; i >= 0; i--)
        {
            var p = Processos[i];
            if (porPid.Remove(p.Pid, out var a))
            {
                p.Atualizar(a);
            }
            else if (p.Pid == escolhido)
            {
                p.Inativo(); // o jogo pode parar de apresentar em telas de carregamento: a seleção fica
            }
            else
            {
                Processos.RemoveAt(i);
            }
        }

        foreach (var a in porPid.Values.OrderByDescending(a => a.FpsAproximado))
        {
            Processos.Add(new ProcessoAoVivoVM(a));
        }

        if (ProcessoEscolhido is null && Processos.Count > 0)
        {
            ProcessoEscolhido = Processos.MaxBy(p => p.Fps);
        }
    }
}

/// <summary>Item da lista de processos, atualizado no lugar para não perder a seleção da ComboBox.</summary>
public sealed partial class ProcessoAoVivoVM(ApresentadorAtivo a) : ObservableObject
{
    public uint Pid { get; } = a.Pid;

    public string Aplicacao { get; } = a.Aplicacao;

    public string Runtime { get; } = a.Runtime == RuntimePresent.Dxgi ? "DXGI" : "Direct3D 9";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Descricao))]
    public partial double Fps { get; set; } = a.FpsAproximado;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Descricao))]
    public partial bool Parado { get; set; }

    public string Descricao => $"{Aplicacao} (PID {Pid}) — {Runtime}, " + (Parado ? "sem quadros agora" : $"~{Formatos.Numero(Fps, 0)} FPS");

    public void Atualizar(ApresentadorAtivo a)
    {
        ArgumentNullException.ThrowIfNull(a);
        Fps = a.FpsAproximado;
        Parado = false;
    }

    public void Inativo() => Parado = true;

    public override string ToString() => Descricao;
}
