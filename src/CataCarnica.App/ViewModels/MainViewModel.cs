using System.IO;
using System.Net.Http;
using System.Collections.ObjectModel;
using CataCarnica.Core.Common;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CataCarnica.App.ViewModels;

/// <summary>
/// Navegação simples (DESIGN.md 2026-11-27): 4 áreas + "Mais ferramentas". As telas antigas continuam, sem sair do app,
/// atrás de "Mais ferramentas" (esconder sem apagar).
/// </summary>
public sealed partial class MainViewModel : ObservableObject
{
    public MainViewModel(Servicos s)
    {
        ArgumentNullException.ThrowIfNull(s);
        Servicos = s;
        Hardware = new HardwareVM(s);
        Diagnostico = new DiagnosticoVM(s, this);
        Acoes = new AcoesVM(s);
        Configuracoes = new ConfiguracoesVM(s, this);

        Inicio = new InicioVM(s, this);
        Protecao = new ProtecaoVM(s, this);
        Otimizar = new OtimizarVM(s, this);
        OtimizarJogos = new OtimizarJogosVM(s, this);
        Espaco = new EspacoVM(s, this);
        ProgramasNoPc = new ProgramasNoPcVM(s, this);
        Registro = new RegistroVM(s);
        MaisFerramentas = new MaisFerramentasVM(s, this) { Separador = true };
        // "Problemas do Windows" e "Ajustes rápidos" foram para o pé de Otimizar PC (03/12).
        Ferramentas = [Hardware, new ConsertarVM(s), new PontosVM(s), new DriversVM(s), Registro, Configuracoes]; // Armazenamento, Sensores e Verificação avançada saíram (07/12); a temperatura está na Ficha do PC
        Paginas = [Inicio, Protecao, Otimizar, OtimizarJogos, Espaco, MaisFerramentas]; // Desempenho saiu do app (pedido do Dev, 04/12)
        PaginaAtual = Inicio;
        Protecao.AplicarVigia();
        Protecao.IniciarListas();
        Protecao.IniciarSemanal();
        OtimizarJogos.AplicarModoPartida();
    }

    public Servicos Servicos { get; }

    public bool Demo => Servicos.Demo;

    /// <summary>Itens do menu lateral.</summary>
    public ObservableCollection<PaginaVM> Paginas { get; }

    /// <summary>Telas que ficam em "Mais ferramentas".</summary>
    public IReadOnlyList<PaginaVM> Ferramentas { get; }

    public InicioVM Inicio { get; }
    public ProtecaoVM Protecao { get; }
    public OtimizarVM Otimizar { get; }
    public OtimizarJogosVM OtimizarJogos { get; }
    public EspacoVM Espaco { get; }
    public ProgramasNoPcVM ProgramasNoPc { get; }
    public RegistroVM Registro { get; }
    public MaisFerramentasVM MaisFerramentas { get; }
    public HardwareVM Hardware { get; }
    public DiagnosticoVM Diagnostico { get; }
    public AcoesVM Acoes { get; }
    public ConfiguracoesVM Configuracoes { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EmFerramenta))]
    public partial PaginaVM? PaginaAtual { get; set; }

    /// <summary>Página escolhida no menu lateral (as ferramentas não aparecem nele).</summary>
    public PaginaVM? ItemMenu
    {
        get => PaginaAtual is { } p && Paginas.Contains(p) ? p : EmFerramenta ? MaisFerramentas : null;
        set
        {
            if (value is not null && !ReferenceEquals(value, ItemMenu))
            {
                PaginaAtual = value;
            }
        }
    }

    /// <summary>Uma tela de "Mais ferramentas" está aberta: mostra o caminho de volta.</summary>
    public bool EmFerramenta => PaginaAtual is { } p && Ferramentas.Contains(p);

    /// <summary>Aviso que vale para o app todo (ex.: download suspeito achado pelo "Vigiar novos downloads").</summary>
    [ObservableProperty]
    public partial string? AvisoGlobal { get; set; }

    /// <summary>Cor do ponto do aviso (vermelho para download suspeito, cinza para informação).</summary>
    [ObservableProperty]
    public partial CataCarnica.Core.Simples.Tom AvisoTom { get; set; } = CataCarnica.Core.Simples.Tom.Ruim;

    /// <summary>Para onde "Ver" leva; nulo = Proteção.</summary>
    public PaginaVM? AvisoDestino { get; set; }

    partial void OnPaginaAtualChanged(PaginaVM? oldValue, PaginaVM? newValue)
    {
        OnPropertyChanged(nameof(ItemMenu));
        if (oldValue is not null)
        {
            _ = oldValue.AoSairAsync();
        }

        if (newValue is not null)
        {
            RegistroApp.Info("Abriu a tela: " + newValue.Nome);
            _ = newValue.AoEntrarAsync();
        }
    }

    public void IrPara(PaginaVM pagina) => PaginaAtual = pagina;

    [RelayCommand]
    private void VoltarParaFerramentas() => PaginaAtual = MaisFerramentas;

    [RelayCommand]
    private void VerAviso()
    {
        AvisoGlobal = null;
        PaginaAtual = AvisoDestino ?? Protecao;
    }

    [RelayCommand]
    private void FecharAviso() => AvisoGlobal = null;

    public Task EncerrarAsync() => PaginaAtual?.AoSairAsync() ?? Task.CompletedTask;

    // ───────── Bandeja (DESIGN.md 2026-12-02) ─────────

    private Bandeja? _bandeja;
    private System.Windows.Window? _janela;

    /// <summary>Verdadeiro quando a pessoa escolheu "Sair" (ou o app vai se atualizar): aí o X fecha de verdade.</summary>
    public bool Saindo { get; private set; }

    public void IniciarBandeja(System.Windows.Window janela)
    {
        _janela = janela;
        if (!Servicos.Demo && Environment.ProcessPath is { } exe)
        {
            CataCarnica.Windows.Sistema.InicioComWindows.Aplicar(Servicos.Configuracoes.IniciarComWindows, exe);
        }

        _bandeja = new Bandeja(MostrarJanela, () =>
        {
            MostrarJanela();
            IrPara(Protecao);
            _ = Protecao.VerificarAgoraCommand.ExecuteAsync(null);
        }, () =>
        {
            MostrarJanela();
            IrPara(Configuracoes);
            _ = VerificarAtualizacoesCommand.ExecuteAsync(null);
        }, ligar => Protecao.TempoReal = ligar, Sair);
        AtualizarBandeja();
    }

    /// <summary>Dica do ícone perto do relógio; nulo volta ao nome do app.</summary>
    public void DicaBandeja(string? texto)
    {
        if (_bandeja is not null)
        {
            _bandeja.Dica = texto is null ? "CataCarniça" : "CataCarniça · " + texto;
        }
    }

    public void AtualizarBandeja()
    {
        if (_bandeja is not null)
        {
            _bandeja.TempoReal = Servicos.Configuracoes.VigiarDownloads;
        }
    }

    /// <summary>Botão direito › "Verificar com o CataCarniça": pega o que foi anotado e verifica (feedback de 09/12).</summary>
    public async Task VerificarPedidosAsync()
    {
        if (Servicos.Demo)
        {
            return;
        }

        var pedidos = await Task.Run(() => CataCarnica.Windows.Sistema.MenuVerificar.PegarPedidos(Servicos.Caminhos.Raiz));
        var existem = pedidos.Where(p => File.Exists(p) || Directory.Exists(p)).ToList();
        if (existem.Count == 0)
        {
            return;
        }

        MostrarJanela();
        await Protecao.VerificarPedidosAsync(existem);
    }

    public void MostrarJanela()
    {
        if (_janela is null)
        {
            return;
        }

        _janela.Show();
        if (_janela.WindowState == System.Windows.WindowState.Minimized)
        {
            _janela.WindowState = System.Windows.WindowState.Normal;
        }

        _janela.Activate();

        // Voltou da bandeja: aproveita para ver se saiu versão nova (no máximo uma vez por hora).
        if (DateTime.UtcNow - _procurouAtualizacaoEm > TimeSpan.FromHours(1))
        {
            _ = ProcurarAtualizacaoAsync();
        }
    }

    /// <summary>Aviso perto do relógio; o clique leva ao item.</summary>
    public void Alertar(string titulo, string texto, Action aoClicar)
    {
        RegistroApp.Aviso($"Alerta: {titulo} · {texto}");
        _bandeja?.Avisar(titulo, texto, alerta: true, () =>
        {
            MostrarJanela();
            aoClicar();
        });
    }

    /// <summary>Fechou no X: o app fica perto do relógio. Avisa toda vez (pedido do Dev, 07/12).</summary>
    public void AoEsconderJanela() =>
        _bandeja?.Avisar("O CataCarniça ficou minimizado", "Ele continua perto do relógio, protegendo. Para sair de vez: botão direito no ícone › Sair.", alerta: false, null);

    public void Sair()
    {
        Saindo = true;
        _bandeja?.Dispose();
        _bandeja = null;
        _janela?.Close();
        System.Windows.Application.Current.Shutdown();
    }

    // ───────── Atualização dentro do app (DESIGN.md 2026-12-02) ─────────

    private CataCarnica.Core.Atualizacao.VersaoDisponivel? _novaVersao;

    public static Version VersaoAtual { get; } = typeof(MainViewModel).Assembly.GetName().Version ?? new Version(0, 0, 0);

    public string VersaoTexto => "Versão " + VersaoAtual.ToString(3);

    [ObservableProperty]
    public partial string? AtualizacaoTexto { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TextoBotaoAtualizar))]
    public partial bool Atualizando { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TextoBotaoAtualizar))]
    public partial int PercentualAtualizacao { get; set; }

    public string TextoBotaoAtualizar => Atualizando ? $"Baixando… {PercentualAtualizacao}%" : "Atualizar agora";

    private DateTime _procurouAtualizacaoEm = DateTime.MinValue;
    private System.Windows.Threading.DispatcherTimer? _relogioAtualizacao;

    /// <summary>Procura em silêncio ao abrir, a cada 6 horas e ao voltar da bandeja: sem internet ou sem versão nova, nada aparece.</summary>
    public async Task ProcurarAtualizacaoAsync()
    {
        if (Servicos.Demo || Atualizando)
        {
            return;
        }

        _procurouAtualizacaoEm = DateTime.UtcNow;
        if (_relogioAtualizacao is null)
        {
            _relogioAtualizacao = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromHours(6) };
            _relogioAtualizacao.Tick += async (_, _) => await ProcurarAtualizacaoAsync();
            _relogioAtualizacao.Start();
        }

        try
        {
            var s = new CataCarnica.Core.Atualizacao.ServicoAtualizacao(Servicos.Versoes, CataCarnica.Core.Atualizacao.AssinaturaVersao.ChavePadrao);
            _novaVersao = await s.ProcurarAsync(VersaoAtual, CancellationToken.None);
            AtualizacaoTexto = _novaVersao is { } v ? $"Versão {v.Versao.ToString(3)} disponível." : null;
            TemVersaoNova = _novaVersao is not null;
            RegistroApp.Info(_novaVersao is { } n ? $"Atualização: versão {n.Versao.ToString(3)} disponível" : "Atualização: já está na última versão");
            Protecao.AvisarAcesso();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or InvalidOperationException)
        {
            RegistroApp.Aviso("Atualização: não deu para procurar · " + ex.Message);
            AtualizacaoTexto = null;
        }
    }

    [RelayCommand]
    private async Task AtualizarAgora()
    {
        if (_novaVersao is not { } v || Atualizando)
        {
            return;
        }

        if (!CataCarnica.Windows.Sistema.InstaladorAtualizacao.PastaGravavel())
        {
            System.Windows.MessageBox.Show(System.Windows.Application.Current?.MainWindow!,
                "A pasta do CataCarniça não deixa gravar sem administrador. Mova a pasta do app para Documentos (ou outra pasta sua) e tente de novo.",
                "CataCarniça", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Information);
            return;
        }

        Atualizando = true;
        try
        {
            var pasta = CataCarnica.Windows.Sistema.InstaladorAtualizacao.PastaTrabalho(Servicos.Caminhos.Raiz);
            var s = new CataCarnica.Core.Atualizacao.ServicoAtualizacao(Servicos.Versoes, CataCarnica.Core.Atualizacao.AssinaturaVersao.ChavePadrao);
            var nova = await s.BaixarAsync(v, pasta, new Progress<double>(p => PercentualAtualizacao = (int)(p * 100)), CancellationToken.None);
            RegistroApp.Info($"Atualização: versão {v.Versao.ToString(3)} baixada, trocando o .exe e reabrindo");
            await EncerrarAsync();
            CataCarnica.Windows.Sistema.InstaladorAtualizacao.Agendar(nova, pasta);
            Sair();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or InvalidDataException or UnauthorizedAccessException)
        {
            Atualizando = false;
            RegistroApp.Erro("Atualização: falhou", ex);
            AtualizacaoTexto = "Não deu para atualizar agora: " + ex.Message;
        }
    }

    [RelayCommand]
    private void FecharAtualizacao() => AtualizacaoTexto = null;

    // ───────── "Verificar atualizações" (Configurações e menu do ícone, pedido do Dev 07/12) ─────────
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TextoVerificarAtualizacoes), nameof(PodeVerificarAtualizacoes))]
    public partial bool VerificandoAtualizacoes { get; set; }

    public string TextoVerificarAtualizacoes => VerificandoAtualizacoes ? "Verificando…" : "Verificar atualizações";

    public bool PodeVerificarAtualizacoes => !VerificandoAtualizacoes && !Atualizando;

    [ObservableProperty]
    public partial string? ResultadoVerificacao { get; set; }

    [ObservableProperty]
    public partial CataCarnica.Core.Simples.Tom TomVerificacao { get; set; } = CataCarnica.Core.Simples.Tom.Neutro;

    [ObservableProperty]
    public partial bool TemVersaoNova { get; set; }

    [RelayCommand]
    private async Task VerificarAtualizacoes()
    {
        if (VerificandoAtualizacoes || Servicos.Demo)
        {
            return;
        }

        VerificandoAtualizacoes = true;
        ResultadoVerificacao = null;
        try
        {
            var s = new CataCarnica.Core.Atualizacao.ServicoAtualizacao(Servicos.Versoes, CataCarnica.Core.Atualizacao.AssinaturaVersao.ChavePadrao);
            _novaVersao = await s.ProcurarAsync(VersaoAtual, CancellationToken.None);
            _procurouAtualizacaoEm = DateTime.UtcNow;
            TemVersaoNova = _novaVersao is not null;
            if (_novaVersao is { } v)
            {
                ResultadoVerificacao = $"Versão {v.Versao.ToString(3)} disponível.";
                TomVerificacao = CataCarnica.Core.Simples.Tom.Atencao;
                AtualizacaoTexto = $"Versão {v.Versao.ToString(3)} disponível.";
            }
            else
            {
                ResultadoVerificacao = "Você está na versão mais nova.";
                TomVerificacao = CataCarnica.Core.Simples.Tom.Bom;
            }

            RegistroApp.Info("Atualização (pedida por você): " + ResultadoVerificacao);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or InvalidOperationException)
        {
            ResultadoVerificacao = "Sem internet agora. Tento de novo sozinho mais tarde.";
            TomVerificacao = CataCarnica.Core.Simples.Tom.Neutro;
            RegistroApp.Aviso("Atualização (pedida por você): não deu · " + ex.Message);
        }
        finally
        {
            VerificandoAtualizacoes = false;
        }
    }
}

/// <summary>Cartões das ferramentas de uso raro.</summary>
public sealed partial class MaisFerramentasVM(Servicos s, MainViewModel main) : PaginaVM(s, "Mais ferramentas", "")
{
    public IReadOnlyList<PaginaVM> Ferramentas => main.Ferramentas;

    [RelayCommand]
    private void Abrir(PaginaVM? p)
    {
        if (p is not null)
        {
            main.IrPara(p);
        }
    }
}
