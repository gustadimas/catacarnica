using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using CataCarnica.Core.Actions;
using CataCarnica.Core.Common;
using CataCarnica.Core.Games;
using CataCarnica.Core.History;
using CataCarnica.Core.Jogos;
using CataCarnica.Core.Otimizacao;
using CataCarnica.Core.Rede;
using CataCarnica.Windows.Jogos;
using CataCarnica.Windows.Rede;
using CataCarnica.Windows.Sistema;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;

namespace CataCarnica.App.ViewModels;

/// <summary>Uma linha da lista "Seus jogos": o jogo, a caixa, o estado e (aberta) os ajustes dele.</summary>
public sealed partial class JogoVM : ObservableObject
{
    private readonly Action<JogoVM>? _aoMarcar;

    public JogoVM(JogoInstalado jogo, bool marcado, Action<JogoVM> aoMarcar)
    {
        // Marca primeiro e só depois liga o aviso: marcar no construtor salvava as configurações uma vez por jogo,
        // todas ao mesmo tempo (erro "Unable to find the specified file" ao abrir a 0.1.16).
        Jogo = jogo;
        Marcado = marcado && jogo.Exe is not null;
        _aoMarcar = aoMarcar;
    }

    public JogoInstalado Jogo { get; }

    public string Nome => Jogo.Nome;

    public string Loja => JogoInstalado.RotuloLoja(Jogo.Loja);

    public bool SemExe => Jogo.Exe is null;

    public bool PodeMarcar => Jogo.Exe is not null;

    public bool Manual => Jogo.Loja == CataCarnica.Core.Jogos.Loja.Manual;

    public bool EhValorant => Jogo.NomeExe?.StartsWith("VALORANT", StringComparison.OrdinalIgnoreCase) == true;

    [ObservableProperty]
    public partial bool Marcado { get; set; }

    partial void OnMarcadoChanged(bool value) => _aoMarcar?.Invoke(this);

    [ObservableProperty]
    public partial bool Aberto { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TemAjustes))]
    public partial string? Estado { get; set; }

    [ObservableProperty]
    public partial CataCarnica.Core.Simples.Tom EstadoTom { get; set; } = CataCarnica.Core.Simples.Tom.Neutro;

    [ObservableProperty]
    public partial bool Expandido { get; set; }

    [ObservableProperty]
    public partial string? Resultado { get; set; }

    [ObservableProperty]
    public partial bool TemDesfazer { get; set; }

    /// <summary>Linha "FPS antes e depois" (estados.md §6c).</summary>
    [ObservableProperty]
    public partial string? Fps { get; set; }

    /// <summary>Nome do processo do jogo (sem .exe), a chave das partidas medidas.</summary>
    public string? Processo => Jogo.Exe is null ? null : Path.GetFileNameWithoutExtension(Jogo.Exe);

    public bool TemAjustes => Itens.Count > 0;

    public ObservableCollection<ItemOtimizarVM> Itens { get; } = [];

    public void Notificar() => OnPropertyChanged(nameof(TemAjustes));

    public string TextoVer => Expandido ? "Fechar" : "Ver ajustes";

    partial void OnExpandidoChanged(bool value) => OnPropertyChanged(nameof(TextoVer));
}

/// <summary>Um bloco do cartão de conexão.</summary>
public sealed record MedidorVM(Medidor M)
{
    public string Titulo => M.Titulo;

    public string Valor => M.Valor;

    public double Fracao => M.Fracao;

    public CataCarnica.Core.Simples.Tom Tom => M.Tom;

    public string Frase => M.Frase;
}

/// <summary>
/// "Otimizar jogos" (DESIGN.md 2026-12-02): por jogo, só o que o PC e o driver fazem por ele
/// (placa de vídeo, otimizações em janela, perfil NVIDIA). Nunca mexe nos arquivos nem no processo do jogo.
/// </summary>
public sealed partial class OtimizarJogosVM : PaginaVM
{
    public const string Argumento = "--otimizar-jogos=";

    private readonly MainViewModel _main;
    private readonly MonitoresWindows _monitores = new();
    private OtimizadorJogos? _otimizador;
    private FotoJogo? _foto;
    private DiarioOtimizacao _diario = new([]);
    private Task? _procura;

    public OtimizarJogosVM(Servicos s, MainViewModel main)
        : base(s, "Otimizar jogos", "")
    {
        _main = main;
        ModoPartida = s.Configuracoes.ModoPartida;
        _optFechar = s.Configuracoes.PartidaFecharPesados;
        _optEnergia = s.Configuracoes.PartidaEnergia;
        _optWu = s.Configuracoes.PartidaWindowsUpdate;
        PartidaFecharPesados = s.Configuracoes.PartidaFecharPesados;
        PartidaEnergia = s.Configuracoes.PartidaEnergia;
        PartidaWindowsUpdate = s.Configuracoes.PartidaWindowsUpdate;
    }

    public override string Descricao => "Ajustes do PC e da placa de vídeo para cada jogo instalado.";

    public ObservableCollection<JogoVM> Jogos { get; } = [];

    public IEnumerable<JogoVM> JogosVisiveis => MostrarTodos ? Jogos : Jogos.Take(10);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(JogosVisiveis), nameof(TextoMostrarTodos))]
    public partial bool MostrarTodos { get; set; }

    public bool TemMais => Jogos.Count > 10;

    public string TextoMostrarTodos => MostrarTodos ? "Mostrar menos" : $"Mostrar todos ({Jogos.Count})";

    public string TituloJogos => $"Seus jogos ({Jogos.Count})";

    public bool SemJogos => !Procurando && Jogos.Count == 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SemJogos), nameof(PodeOtimizarTodos))]
    public partial bool Procurando { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PodeOtimizarTodos))]
    public partial bool Ocupada { get; set; }

    [ObservableProperty]
    public partial string? PassoTexto { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TextoOtimizarTodos), nameof(PodeOtimizarTodos))]
    public partial int AjustesPendentes { get; set; }

    public string TextoOtimizarTodos => AjustesPendentes switch
    {
        0 => "Tudo certo nos seus jogos",
        1 => "Otimizar meus jogos (1 ajuste)",
        _ => $"Otimizar meus jogos ({AjustesPendentes} ajustes)",
    };

    public bool PodeOtimizarTodos => !Procurando && !Ocupada && AjustesPendentes > 0;

    [ObservableProperty]
    public partial string? AvisoTexto { get; set; }

    public IReadOnlyList<string> DicasValorant => OtimizadorJogos.DicasValorant;

    [ObservableProperty]
    public partial bool ModoPartida { get; set; }

    async partial void OnModoPartidaChanged(bool value)
    {
        if (value != S.Configuracoes.ModoPartida)
        {
            await S.SalvarConfiguracoesAsync(S.Configuracoes with { ModoPartida = value });
        }

        AplicarModoPartida();
    }

    // ---------- Modo partida: o que fazer quando o jogo abre (estados.md §8) ----------

    [ObservableProperty]
    public partial bool PartidaFecharPesados { get; set; }

    [ObservableProperty]
    public partial bool PartidaEnergia { get; set; }

    [ObservableProperty]
    public partial bool PartidaWindowsUpdate { get; set; }

    async partial void OnPartidaFecharPesadosChanged(bool value) => await SalvarPartidaAsync();

    async partial void OnPartidaEnergiaChanged(bool value) => await SalvarPartidaAsync();

    async partial void OnPartidaWindowsUpdateChanged(bool value) => await SalvarPartidaAsync();

    private async Task SalvarPartidaAsync()
    {
        var c = S.Configuracoes;
        if (c.PartidaFecharPesados != PartidaFecharPesados || c.PartidaEnergia != PartidaEnergia || c.PartidaWindowsUpdate != PartidaWindowsUpdate)
        {
            await S.SalvarConfiguracoesAsync(c with
            {
                PartidaFecharPesados = PartidaFecharPesados, PartidaEnergia = PartidaEnergia, PartidaWindowsUpdate = PartidaWindowsUpdate,
            });
        }
    }

    private volatile bool _optFechar = true;
    private volatile bool _optEnergia = true;
    private volatile bool _optWu = true;

    partial void OnPartidaFecharPesadosChanging(bool value) => _optFechar = value;

    partial void OnPartidaEnergiaChanging(bool value) => _optEnergia = value;

    partial void OnPartidaWindowsUpdateChanging(bool value) => _optWu = value;

    /// <summary>Notificações durante o jogo: o Windows não deixa outro programa ligar; a pessoa liga a regra automática.</summary>
    public string RotaNaoPerturbe => Environment.OSVersion.Version.Build >= 22000 ? RotasWindows.Notificacoes : RotasWindows.AssistenteFoco;

    private PartidaTemporaria Temporaria() => new(new PlanosPowercfg(S.PlanoEnergia), new RegistroWindows(), Path.Combine(S.Caminhos.Raiz, "partida-pendente.json"));

    private bool _recuperou;

    /// <summary>O app fechou no meio de uma partida: devolve energia e Windows Update (uma vez por abertura, sem jogo aberto).</summary>
    private async Task RecuperarPartidaAsync()
    {
        if (_recuperou || S.Demo)
        {
            return;
        }

        _recuperou = true;
        var t = Temporaria();
        if (!t.TemPendente || DetectorJogos.Abertos(Jogos.Select(j => j.Jogo).ToList()).Count > 0)
        {
            return;
        }

        if (await t.TerminarAsync(CancellationToken.None) is { } fim)
        {
            _ = S.RegistrarAsync(TipoRegistro.Acao, "Modo partida", "O app tinha fechado durante uma partida. " + fim, "Concluída");
        }
    }

    // ---------- Pronto para FACEIT, Gamers Club e Vanguard (estados.md §8) ----------

    public ObservableCollection<ProntidaoVM> Prontidoes { get; } = [];

    public bool TemProntidoes => Prontidoes.Count > 0;

    private DateTime? _prontidaoEm;

    private async Task ProntidaoAsync()
    {
        if (S.Demo || (_prontidaoEm is { } em && DateTime.UtcNow - em < TimeSpan.FromMinutes(10)))
        {
            return;
        }

        try
        {
            var instaladas = await Task.Run(LeitorSeguranca.Instaladas);
            if (instaladas.Count == 0)
            {
                Prontidoes.Clear();
                OnPropertyChanged(nameof(TemProntidoes));
                return;
            }

            var estado = await LeitorSeguranca.LerAsync(CancellationToken.None);
            var lista = RequisitosAntitrapaca.Avaliar(estado, instaladas, DateTimeOffset.Now);
            Prontidoes.Clear();
            foreach (var p in lista)
            {
                Prontidoes.Add(new ProntidaoVM(p));
            }

            _prontidaoEm = DateTime.UtcNow;
            OnPropertyChanged(nameof(TemProntidoes));
            RegistroApp.Info("Antitrapaças: " + string.Join(" · ", lista.Select(p => p.Resumo)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            RegistroApp.Aviso("Antitrapaças: não deu para ler a segurança do PC · " + ex.Message);
        }
    }

    // ---------- Sua conexão para jogos (estados.md §6c, medidores por jogo) ----------
    public ObservableCollection<MedidorVM> Medidores { get; } = [];

    [ObservableProperty]
    public partial string ConexaoLinha { get; set; } = "Medindo sua conexão…";

    [ObservableProperty]
    public partial string? ConexaoNota { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PodeMedir))]
    public partial bool MedindoConexao { get; set; }

    public bool PodeMedir => !MedindoConexao;

    private DateTime _conexaoEm;

    /// <summary>Uma linha por jogo online instalado; sem nenhum, CS2 e Valorant (os dois caminhos até São Paulo).</summary>
    private List<AlvoPing> AlvosPing()
    {
        var alvos = CatalogoPing.Alvos(Jogos.Select(j => j.Processo).OfType<string>()).Select(a => new AlvoPing(a.Jogo, a.Destino)).ToList();
        return alvos.Count > 0 ? alvos : [new("CS2", DestinoPing.ValveSaoPaulo), new("Valorant", DestinoPing.AwsSaoPaulo)];
    }

    public ObservableCollection<MedidorVM> PingJogos { get; } = [];

    private void MostrarMedindo()
    {
        PingJogos.Clear();
        foreach (var a in AlvosPing())
        {
            var sem = a.Destino == DestinoPing.SemServidor;
            PingJogos.Add(new MedidorVM(new Medidor(a.Jogo, sem ? "—" : "…", 0, CataCarnica.Core.Simples.Tom.Neutro, sem ? "sem servidor para medir" : "medindo")));
        }

        Medidores.Clear();
        Medidores.Add(new MedidorVM(new Medidor("Oscilação", "…", 0, CataCarnica.Core.Simples.Tom.Neutro, "medindo")));
        Medidores.Add(new MedidorVM(new Medidor("Perda", "…", 0, CataCarnica.Core.Simples.Tom.Neutro, "medindo")));
    }

    [RelayCommand]
    private Task MedirConexao() => MedirConexaoAsync(forcar: true);

    private async Task MedirConexaoAsync(bool forcar)
    {
        if (MedindoConexao || S.Demo || (!forcar && DateTime.UtcNow - _conexaoEm < TimeSpan.FromMinutes(10)))
        {
            return;
        }

        if (S.VigiaFps?.JogoAberto == true)
        {
            ConexaoLinha = "Tem um jogo aberto: meço quando ele fechar.";
            ConexaoNota = null;
            return;
        }

        MedindoConexao = true;
        MostrarMedindo();
        ConexaoLinha = "Medindo sua conexão… (uns 15 segundos)";
        ConexaoNota = null;
        try
        {
            var r = await MedidorConexao.MedirAsync(AlvosPing(), S.Listas.Estado.ServidoresSaoPaulo, CancellationToken.None);
            PingJogos.Clear();
            foreach (var j in r.Jogos)
            {
                PingJogos.Add(new MedidorVM(j));
            }

            Medidores.Clear();
            foreach (var m in r.Medidores)
            {
                Medidores.Add(new MedidorVM(m));
            }

            ConexaoLinha = r.Rodape;
            ConexaoNota = r.Nota;
            _conexaoEm = DateTime.UtcNow;
            RegistroApp.Info("Conexão: " + string.Join(" · ", r.Jogos.Concat(r.Medidores).Select(m => $"{m.Titulo} {m.Valor}")) + " · " + r.Rodape);
        }
        catch (Exception ex) when (ex is System.Net.NetworkInformation.PingException or InvalidOperationException or System.Net.Sockets.SocketException)
        {
            Medidores.Clear();
            PingJogos.Clear();
            ConexaoLinha = "Não consegui medir a conexão agora.";
            RegistroApp.Aviso("Conexão: medida falhou (" + ex.Message + ")");
        }
        finally
        {
            MedindoConexao = false;
        }
    }

    // ---------- FPS antes e depois ----------
    private HistoricoFps? _fps;
    private volatile string[] _processosTodos = [];

    private async Task<HistoricoFps> FpsAsync()
    {
        if (_fps is null)
        {
            try
            {
                _fps = await ArquivoAtomico.CarregarJsonAsync(S.ArquivoFps, FpsJsonContext.Default.HistoricoFps, CancellationToken.None) ?? new HistoricoFps();
            }
            catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or UnauthorizedAccessException)
            {
                _fps = new HistoricoFps();
            }
        }

        return _fps;
    }

    private void LigarFps()
    {
        if (S.VigiaFps is not null || S.Demo)
        {
            return;
        }

        S.VigiaFps = new VigiaFps(() => _processosTodos);
        S.VigiaFps.PartidaTerminou += (jogo, medida) => Application.Current?.Dispatcher.BeginInvoke(async () =>
        {
            var h = await FpsAsync();
            if (medida is { Fps: { } f, Low1: { } l })
            {
                h.Adicionar(new PartidaFps(jogo, DateTimeOffset.Now, f, l, medida.Segundos));
                RegistroApp.Info($"FPS: {jogo} {f:0} (1% low {l:0}) em {medida.Segundos / 60:0} min");
            }
            else
            {
                h.Falhou(jogo);
                RegistroApp.Aviso($"FPS: não deu para ler a partida de {jogo}");
            }

            try
            {
                await ArquivoAtomico.SalvarJsonAsync(S.ArquivoFps, h, FpsJsonContext.Default.HistoricoFps, CancellationToken.None);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                RegistroApp.Aviso("FPS: não deu para salvar (" + ex.Message + ")");
            }

            AtualizarFps();
        });
    }

    /// <summary>Quando os ajustes de cada jogo foram aplicados por último (o "depois" começa ali).</summary>
    private DateTimeOffset? OtimizadoEm(JogoVM j) =>
        j.Jogo.Exe is { } e ? _diario.Mudancas.Where(m => IdJogo.DoJogo(m.ItemId, e)).Select(m => (DateTimeOffset?)m.Em).Max() : null;

    private void AtualizarFps()
    {
        if (_fps is null)
        {
            return;
        }

        foreach (var j in Jogos)
        {
            j.Fps = j.Processo is { } p ? ComparacaoFps.Texto(_fps.DoJogo(p), OtimizadoEm(j), _fps.FalhouUltima.Contains(p, StringComparer.OrdinalIgnoreCase)) : null;
        }
    }

    private OtimizadorJogos Otimizador() => _otimizador ??= new OtimizadorJogos(
        new RegistroWindows(), _monitores, new PlanosPowercfg(S.PlanoEnergia), RelogioSistema.Instancia, new DriverNvidiaWindows(), new ProgramasWindows(),
        new AoVivoWindows(), new OpcaoEnergiaPowercfg());

    private string CaminhoDiario => OtimizadorJogos.CaminhoDiario(S.Caminhos);

    /// <summary>Liga a vigia dos jogos marcados (só com o app aberto). Os jogos são procurados em segundo plano ao abrir o app.</summary>
    public void AplicarModoPartida()
    {
        if (S.Demo)
        {
            return;
        }

        _procura ??= ProcurarAsync(verificar: false);
        LigarFps();
        if (!ModoPartida)
        {
            S.Partida?.Dispose();
            S.Partida = null;
            return;
        }

        if (S.Partida is not null)
        {
            return;
        }

        S.Partida = new VigiaPartida(new ProgramasWindows(), ColetorJogo.Pesados, ProcessosMarcados, Temporaria(),
            () => (_optFechar, new OpcoesPartida(_optEnergia, _optWu)));
        S.Partida.Aviso += texto => Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            _main.AvisoTom = CataCarnica.Core.Simples.Tom.Neutro;
            _main.AvisoDestino = this;
            _main.AvisoGlobal = texto;
            _ = S.RegistrarAsync(TipoRegistro.Acao, "Modo partida", texto, "Concluída");
        });
    }

    private volatile string[] _processosMarcados = [];

    private string[] ProcessosMarcados() => _processosMarcados;

    private void AtualizarProcessosMarcados()
    {
        _processosMarcados = [.. Jogos.Where(j => j.Marcado && j.Jogo.Exe is not null).Select(j => Path.GetFileNameWithoutExtension(j.Jogo.Exe!))];
        _processosTodos = [.. Jogos.Select(j => j.Processo).OfType<string>()];
    }

    public override async Task AoEntrarAsync()
    {
        if (S.Demo)
        {
            return;
        }

        _diario = await OtimizadorJogos.CarregarDiarioAsync(CaminhoDiario);
        if (_procura is { IsCompleted: false })
        {
            await _procura;
        }

        _ = MedirConexaoAsync(forcar: false);
        await FpsAsync();
        await ProcurarAsync(verificar: true);
        AtualizarFps();
        await RecuperarPartidaAsync();
        await ProntidaoAsync();
    }

    [RelayCommand]
    private Task ProcurarDeNovo() => ProcurarAsync(verificar: true);

    private async Task ProcurarAsync(bool verificar)
    {
        if (Procurando)
        {
            return;
        }

        Procurando = true;
        PassoTexto = "Procurando jogos no PC…";
        try
        {
            var achados = await DetectorJogos.ProcurarAsync(S.Configuracoes.JogosAdicionados, CancellationToken.None);
            var desmarcados = S.Configuracoes.JogosDesmarcados.ToHashSet(StringComparer.OrdinalIgnoreCase);
            var abertos = await Task.Run(() => DetectorJogos.Abertos(achados));
            Jogos.Clear();
            foreach (var j in achados.OrderByDescending(j => j.Exe is not null).ThenBy(j => j.Nome, StringComparer.CurrentCultureIgnoreCase))
            {
                Jogos.Add(new JogoVM(j, !desmarcados.Contains(j.Chave), AoMarcar) { Aberto = abertos.Contains(j.Chave) });
            }

            AtualizarProcessosMarcados();
            OnPropertyChanged(nameof(JogosVisiveis));
            OnPropertyChanged(nameof(TemMais));
            OnPropertyChanged(nameof(TextoMostrarTodos));
            OnPropertyChanged(nameof(TituloJogos));
        }
        finally
        {
            Procurando = false;
            PassoTexto = null;
        }

        if (verificar)
        {
            await VerificarTodosAsync();
        }
    }

    private async void AoMarcar(JogoVM j)
    {
        AtualizarProcessosMarcados();
        var lista = S.Configuracoes.JogosDesmarcados.Where(c => !string.Equals(c, j.Jogo.Chave, StringComparison.OrdinalIgnoreCase)).ToList();
        if (!j.Marcado)
        {
            lista.Add(j.Jogo.Chave);
        }

        try
        {
            await S.SalvarConfiguracoesAsync(S.Configuracoes with { JogosDesmarcados = lista });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Não salvar a marcação não pode derrubar a tela; na próxima marcação tenta de novo.
        }

        ContarPendentes();
    }

    private void ContarPendentes() =>
        AjustesPendentes = Jogos.Where(j => j.Marcado).Sum(j => j.Itens.Count(i => i.Marcado));

    private async Task VerificarTodosAsync()
    {
        Ocupada = true;
        try
        {
            _foto = (await ColetorJogo.ColetarAsync(_monitores, CancellationToken.None)) with { NvidiaMaisNovo = S.NvidiaMaisNovo };
            var com = Jogos.Where(j => j.Jogo.Exe is not null).ToList();
            var n = 0;
            foreach (var j in com)
            {
                PassoTexto = $"Verificando {j.Nome} ({++n} de {com.Count})…";
                var v = await Task.Run(() => Otimizador().VerificarJogo(j.Jogo, _foto));
                Mostrar(j, v);
            }

            foreach (var j in Jogos.Where(j => j.Jogo.Exe is null))
            {
                j.Estado = "Não achei o executável deste jogo.";
                j.EstadoTom = CataCarnica.Core.Simples.Tom.Neutro;
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            AvisoTexto = "Não deu para terminar a verificação: " + ex.Message;
        }
        finally
        {
            PassoTexto = null;
            Ocupada = false;
            ContarPendentes();
        }
    }

    private void Mostrar(JogoVM j, VerificacaoDoJogo v)
    {
        j.Itens.Clear();
        foreach (var i in v.Itens.Where(i => i.Grupo is GrupoItem.Corrigir))
        {
            j.Itens.Add(new ItemOtimizarVM(i, ContarPendentes));
        }

        var n = v.Corrigiveis;
        j.Estado = v.Itens.Count == 0 ? "Sem ajustes para este jogo." : n == 0 ? "Tudo certo" : n == 1 ? "1 ajuste para fazer" : $"{n} ajustes para fazer";
        j.EstadoTom = n == 0 ? CataCarnica.Core.Simples.Tom.Bom : CataCarnica.Core.Simples.Tom.Atencao;
        j.TemDesfazer = _diario.Mudancas.Any(m => j.Jogo.Exe is { } e && IdJogo.DoJogo(m.ItemId, e));
        if (_fps is not null && j.Processo is { } p)
        {
            j.Fps = ComparacaoFps.Texto(_fps.DoJogo(p), OtimizadoEm(j), _fps.FalhouUltima.Contains(p, StringComparer.OrdinalIgnoreCase));
        }

        j.Notificar();
    }

    [RelayCommand]
    private void AlternarMostrarTodos() => MostrarTodos = !MostrarTodos;

    [RelayCommand]
    private static void Expandir(JogoVM? j)
    {
        if (j is not null)
        {
            j.Expandido = !j.Expandido;
        }
    }

    [RelayCommand]
    private async Task AdicionarJogo()
    {
        var d = new OpenFileDialog { Title = "Escolha o executável (.exe) do jogo", Filter = "Jogo (*.exe)|*.exe" };
        if (d.ShowDialog() != true)
        {
            return;
        }

        var lista = S.Configuracoes.JogosAdicionados.Append(d.FileName).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        await S.SalvarConfiguracoesAsync(S.Configuracoes with { JogosAdicionados = lista });
        await ProcurarAsync(verificar: true);
    }

    [RelayCommand]
    private async Task Tirar(JogoVM? j)
    {
        if (j?.Jogo.Exe is not { } exe)
        {
            return;
        }

        var lista = S.Configuracoes.JogosAdicionados.Where(x => !string.Equals(x, exe, StringComparison.OrdinalIgnoreCase)).ToList();
        await S.SalvarConfiguracoesAsync(S.Configuracoes with { JogosAdicionados = lista });
        await ProcurarAsync(verificar: true);
    }

    private bool PrecisaAdmin(IEnumerable<ItemOtimizarVM> itens, string? argumento)
    {
        if (!itens.Any(i => i.Item.PedeAdmin) || AbridorWindows.EhAdministrador())
        {
            return false;
        }

        var escolha = MessageBox.Show(Application.Current?.MainWindow!,
            "Os ajustes da placa de vídeo NVIDIA precisam do CataCarniça como administrador.\n\n" +
            "Sim: reabrir como administrador e continuar.\nNão: fazer só o que der sem administrador.",
            "CataCarniça", MessageBoxButton.YesNoCancel, MessageBoxImage.Question, MessageBoxResult.Yes);
        if (escolha == MessageBoxResult.Yes)
        {
            ReabrirElevado(null, argumento);
            return true;
        }

        return escolha == MessageBoxResult.Cancel;
    }

    [RelayCommand]
    private async Task OtimizarTodos()
    {
        var alvo = Jogos.Where(j => j.Marcado).ToList();
        var itens = alvo.SelectMany(j => j.Itens.Where(i => i.Marcado)).ToList();
        if (itens.Count == 0 || PrecisaAdmin(itens, $"\"{Argumento}todos\""))
        {
            return;
        }

        await AplicarAsync(alvo, soSemAdmin: !AbridorWindows.EhAdministrador());
    }

    [RelayCommand]
    private async Task AplicarNoJogo(JogoVM? j)
    {
        if (j?.Jogo.Exe is not { } exe)
        {
            return;
        }

        var itens = j.Itens.Where(i => i.Marcado).ToList();
        if (itens.Count == 0 || PrecisaAdmin(itens, $"\"{Argumento}aplicar|{exe}\""))
        {
            return;
        }

        await AplicarAsync([j], soSemAdmin: !AbridorWindows.EhAdministrador());
    }

    private async Task AplicarAsync(List<JogoVM> jogos, bool soSemAdmin)
    {
        if (_foto is null)
        {
            return;
        }

        Ocupada = true;
        try
        {
            var ponto = await PontoRestauracao.CriarAsync("CataCarniça: otimizar jogos", CancellationToken.None);
            var aplicados = 0;
            var falhas = 0;
            foreach (var j in jogos)
            {
                var ids = j.Itens.Where(i => i.Marcado && (!soSemAdmin || !i.Item.PedeAdmin)).Select(i => i.Item.Id).ToList();
                if (ids.Count == 0)
                {
                    continue;
                }

                PassoTexto = $"Ajustando {j.Nome}…";
                var r = await Task.Run(() => Otimizador().AplicarNoJogoAsync(j.Jogo, ids, _foto, _diario, null, CancellationToken.None));
                await OtimizadorJogos.SalvarDiarioAsync(CaminhoDiario, _diario);
                var ok = r.Count(x => x.Resultado == ResultadoAplicar.Aplicado);
                aplicados += ok;
                falhas += r.Count - ok;
                Mostrar(j, await Task.Run(() => Otimizador().VerificarJogo(j.Jogo, _foto)));
                j.Resultado = ok == r.Count
                    ? (j.Aberto ? $"{ok} ajustes feitos. Valem na próxima vez que o jogo abrir." : $"{ok} ajustes feitos.")
                    : $"{ok} de {r.Count} ajustes feitos. " + string.Join(" ", r.Where(x => x.Resultado != ResultadoAplicar.Aplicado).Select(x => x.Frase).Distinct());
            }

            AvisoTexto = (aplicados == 1 ? "1 ajuste feito" : $"{aplicados} ajustes feitos") + (falhas > 0 ? $", mas {falhas} não deu para fazer." : ".")
                + (ponto == ResultadoPontoRestauracao.Criado ? " Criei um ponto de restauração do Windows antes." : string.Empty)
                + (soSemAdmin ? " Os ajustes da NVIDIA ficaram para quando o app estiver como administrador." : string.Empty);
            await S.RegistrarAsync(TipoRegistro.Acao, "Otimizar jogos", AvisoTexto, falhas == 0 ? "Concluída" : "Parcial");
        }
        finally
        {
            PassoTexto = null;
            Ocupada = false;
            ContarPendentes();
        }
    }

    [RelayCommand]
    private async Task DesfazerNoJogo(JogoVM? j)
    {
        if (j?.Jogo.Exe is not { } exe)
        {
            return;
        }

        var doJogo = _diario.Mudancas.Where(m => IdJogo.DoJogo(m.ItemId, exe)).ToList();
        if (doJogo.Count == 0)
        {
            return;
        }

        if (doJogo.Any(m => m.Tipo == TipoMudanca.Nvidia) && !AbridorWindows.EhAdministrador())
        {
            _ = ReabrirElevado("Desfazer os ajustes da NVIDIA precisa do CataCarniça como administrador. Reabrir como administrador?",
                $"\"{Argumento}desfazer|{exe}\"");
            return;
        }

        var r = await Task.Run(() => Otimizador().DesfazerAsync(_diario, m => IdJogo.DoJogo(m.ItemId, exe), CancellationToken.None));
        await OtimizadorJogos.SalvarDiarioAsync(CaminhoDiario, _diario);
        var voltaram = r.Count(x => x.Resultado == ResultadoDesfazer.Voltou);
        var mantidos = r.Count(x => x.Resultado == ResultadoDesfazer.MudouDepois);
        j.Resultado = $"Voltou como estava ({voltaram} {(voltaram == 1 ? "ajuste" : "ajustes")})."
            + (mantidos > 0 ? $" {mantidos} você mudou depois e ficou como você deixou." : string.Empty);
        if (_foto is not null)
        {
            Mostrar(j, await Task.Run(() => Otimizador().VerificarJogo(j.Jogo, _foto)));
        }

        ContarPendentes();
    }

    /// <summary>Volta do "reabrir como administrador".</summary>
    public async Task ContinuarAsync(string valor)
    {
        await AoEntrarAsync();
        if (valor == "todos")
        {
            await AplicarAsync(Jogos.Where(j => j.Marcado).ToList(), soSemAdmin: false);
            return;
        }

        var bar = valor.IndexOf('|', StringComparison.Ordinal);
        if (bar < 0)
        {
            return;
        }

        var acao = valor[..bar];
        var exe = valor[(bar + 1)..];
        var jogo = Jogos.FirstOrDefault(j => string.Equals(j.Jogo.Exe, exe, StringComparison.OrdinalIgnoreCase));
        if (jogo is null)
        {
            return;
        }

        jogo.Expandido = true;
        if (acao == "aplicar")
        {
            await AplicarAsync([jogo], soSemAdmin: false);
        }
        else if (acao == "desfazer")
        {
            await DesfazerNoJogoCommand.ExecuteAsync(jogo);
        }
    }
}

/// <summary>Uma plataforma (FACEIT, Gamers Club, Vanguard): linha com o resumo e, aberta, cada requisito com os passos.</summary>
public sealed partial class ProntidaoVM(ProntidaoPlataforma p) : ObservableObject
{
    public ProntidaoPlataforma P { get; } = p;

    public string Resumo => P.Resumo;

    public bool Pronto => P.Pronto;

    public string? Nota => P.Nota;

    public IReadOnlyList<RequisitoVM> Requisitos { get; } = [.. p.Requisitos.Select(r => new RequisitoVM(r))];

    [ObservableProperty]
    public partial bool Aberto { get; set; }

    [RelayCommand]
    private void Alternar() => Aberto = !Aberto;
}

public sealed record RequisitoVM(Requisito R)
{
    public string Marca => R.Ok switch { true => "✓", false => "✗", _ => "?" };

    public CataCarnica.Core.Simples.Tom Tom => R.Ok switch
    {
        true => CataCarnica.Core.Simples.Tom.Bom,
        false => R.Obrigatorio ? CataCarnica.Core.Simples.Tom.Ruim : CataCarnica.Core.Simples.Tom.Atencao,
        _ => CataCarnica.Core.Simples.Tom.Neutro,
    };

    public string Titulo => R.Nome + (R.Obrigatorio || R.Ok == true ? string.Empty : " (ainda não é obrigatório)");

    public bool TemPassos => R.Passos.Count > 0;

    public IReadOnlyList<string> Passos => [.. R.Passos.Select((p, i) => $"{i + 1}. {p}")];
}
