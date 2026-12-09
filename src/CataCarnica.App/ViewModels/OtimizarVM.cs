using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Threading;
using CataCarnica.Core.Actions;
using CataCarnica.Core.Common;
using CataCarnica.Core.History;
using CataCarnica.Core.Otimizacao;
using CataCarnica.Windows.Jogos;
using CataCarnica.Windows.Sistema;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CataCarnica.App.ViewModels;

public enum FaseOtimizar
{
    Pronta,
    Verificando,
    Resultado,
    Aplicando,
    Aplicado,
}

/// <summary>Uma linha da tela: o item verificado, a caixa marcada e o aviso que aparece depois de aplicar.</summary>
public sealed partial class ItemOtimizarVM : ObservableObject
{
    public ItemOtimizarVM(ItemJogo item, Action? aoMudar)
    {
        // A ação vem antes da caixa: marcar dispara OnMarcadoChanged (erro de 02/12: NullReference ao verificar).
        _aoMudar = aoMudar;
        Item = item;
        Marcado = item.MarcadoPorPadrao;
    }

    private readonly Action? _aoMudar;

    public ItemJogo Item { get; }

    public string Titulo => Item.Titulo;

    public string Frase => Item.Frase;

    public bool GanhoPequeno => Item.GanhoPequeno;

    public bool ReduzProtecao => Item.ReduzProtecao;

    public bool PedeReiniciar => Item.PedeReiniciar;

    public bool SemDesfazer => Item.SemDesfazer;

    public bool NaoDeuParaVer => Item.Grupo == GrupoItem.NaoDeuParaVer;

    public string? Rota => Item.Rota;

    public string? TextoRota => Item.TextoRota;

    public IReadOnlyList<string> Passos => Item.Passos ?? [];

    public bool TemPassos => Passos.Count > 0;

    [ObservableProperty]
    public partial bool Marcado { get; set; }

    partial void OnMarcadoChanged(bool value) => _aoMudar?.Invoke();

    /// <summary>Depois de aplicar: "Feito.", "Vale depois de reiniciar o PC." ou o motivo de não ter dado.</summary>
    [ObservableProperty]
    public partial string? Resultado { get; set; }

    [ObservableProperty]
    public partial bool ResultadoRuim { get; set; }
}

public sealed record GrupoOtimizarVM(string Nome, IReadOnlyList<ItemOtimizarVM> Itens);

/// <summary>
/// "Otimizar para jogos" (DESIGN.md 2026-12-01, docs/design/estados.md §6): verifica só lendo, aplica o que estiver marcado,
/// cria ponto de restauração antes e guarda tudo num diário para "Desfazer tudo".
/// </summary>
public sealed partial class OtimizarVM : PaginaVM
{
    public const string ArgumentoOtimizar = "--otimizar=";
    public const string ArgumentoDesfazer = "desfazer";

    private readonly MainViewModel _main;
    private readonly MonitoresWindows _monitores = new();
    private readonly DispatcherTimer _relogioDemora;
    private OtimizadorJogos? _otimizador;
    private FotoJogo? _foto;
    private DiarioOtimizacao _diario = new([]);

    public OtimizarVM(Servicos s, MainViewModel main)
        : base(s, "Otimizar PC", "\uE9F5")
    {
        _main = main;
        _relogioDemora = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _relogioDemora.Tick += (_, _) =>
        {
            _relogioDemora.Stop();
            Demorando = Fase == FaseOtimizar.Verificando;
        };
    }

    public override string Descricao => "Vê o que no Windows atrapalha os jogos e corrige com um clique.";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EmPronta), nameof(EmVerificando), nameof(EmResultado), nameof(EmAplicado), nameof(MostrarLista), nameof(TextoAplicar), nameof(PodeAplicar))]
    public partial FaseOtimizar Fase { get; set; } = FaseOtimizar.Pronta;

    public bool EmPronta => Fase == FaseOtimizar.Pronta;

    public bool EmVerificando => Fase == FaseOtimizar.Verificando;

    public bool EmResultado => Fase is FaseOtimizar.Resultado or FaseOtimizar.Aplicando;

    public bool EmAplicado => Fase == FaseOtimizar.Aplicado;

    public bool MostrarLista => Fase is FaseOtimizar.Resultado or FaseOtimizar.Aplicando;

    [ObservableProperty]
    public partial bool Demorando { get; set; }

    [ObservableProperty]
    public partial string? PassoTexto { get; set; }

    [ObservableProperty]
    public partial string? VerificadoEm { get; set; }

    [ObservableProperty]
    public partial string? LimiteTitulo { get; set; }

    [ObservableProperty]
    public partial string? LimiteFrase { get; set; }

    [ObservableProperty]
    public partial bool TudoCerto { get; set; }

    [ObservableProperty]
    public partial string? TudoCertoTexto { get; set; }

    public ObservableCollection<GrupoOtimizarVM> GruposCorrigir { get; } = [];

    public ObservableCollection<ItemOtimizarVM> VoceFaz { get; } = [];

    public ObservableCollection<ItemOtimizarVM> NaoDeuParaVer { get; } = [];

    public ObservableCollection<ItemOtimizarVM> Certos { get; } = [];

    public ObservableCollection<ItemOtimizarVM> Aplicados { get; } = [];

    [ObservableProperty]
    public partial string? TituloCorrigir { get; set; }

    [ObservableProperty]
    public partial string? TituloVoceFaz { get; set; }

    [ObservableProperty]
    public partial string? TituloNaoDeuParaVer { get; set; }

    [ObservableProperty]
    public partial string? TituloCertos { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TextoMostrarCertos))]
    public partial bool MostrarCertos { get; set; }

    public string TextoMostrarCertos => MostrarCertos ? "Ocultar" : "Mostrar";

    public bool TemCorrigir => GruposCorrigir.Count > 0;

    public bool TemVoceFaz => VoceFaz.Count > 0;

    public bool TemNaoDeuParaVer => NaoDeuParaVer.Count > 0;

    public bool PodeAplicar => Marcados > 0 && Fase == FaseOtimizar.Resultado;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TextoAplicar), nameof(PodeAplicar))]
    public partial int Marcados { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TextoAplicar))]
    public partial int AplicandoN { get; set; }

    public string TextoAplicar => Fase == FaseOtimizar.Aplicando
        ? $"Aplicando… {AplicandoN} de {Marcados}"
        : Marcados == 1 ? "Aplicar 1 correção" : $"Aplicar {Marcados} correções";

    [ObservableProperty]
    public partial string? AplicadoTitulo { get; set; }

    [ObservableProperty]
    public partial string? AplicadoTexto { get; set; }

    [ObservableProperty]
    public partial bool PedeReiniciar { get; set; }

    [ObservableProperty]
    public partial string? DesfazerTexto { get; set; }

    [ObservableProperty]
    public partial bool TemDesfazer { get; set; }

    [ObservableProperty]
    public partial string? DesfeitoTexto { get; set; }

    private OtimizadorJogos Otimizador() => _otimizador ??= new OtimizadorJogos(
        new RegistroWindows(), _monitores, new PlanosPowercfg(S.PlanoEnergia), RelogioSistema.Instancia, new DriverNvidiaWindows(), new ProgramasWindows(),
        new AoVivoWindows(), new OpcaoEnergiaPowercfg());

    private string CaminhoDiario => OtimizadorJogos.CaminhoDiario(S.Caminhos);

    public override async Task AoEntrarAsync()
    {
        _diario = await OtimizadorJogos.CarregarDiarioAsync(CaminhoDiario);
        AtualizarDesfazer();
        AtualizarResumoTravamentos();
    }

    // ───────── Pé da tela: junta "Problemas do Windows" e "Ajustes rápidos" (DESIGN.md 03/12) ─────────
    public DiagnosticoVM Diagnostico => _main.Diagnostico;

    public AcoesVM Acoes => _main.Acoes;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TextoTravamentos))]
    public partial bool TravamentosAbertos { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TextoAtalhos))]
    public partial bool AtalhosAbertos { get; set; }

    public string TextoTravamentos => TravamentosAbertos ? "Esconder" : "Ver";

    public string TextoAtalhos => AtalhosAbertos ? "Esconder" : "Ver";

    [ObservableProperty]
    public partial string ResumoTravamentos { get; set; } = "Telas azuis, desligamentos inesperados e programas que fecharam sozinhos nos últimos 7 dias.";

    private void AtualizarResumoTravamentos()
    {
        if (S.UltimosEventos is not { } ev)
        {
            return;
        }

        var t = CataCarnica.Core.Diagnostics.AgrupadorEventos.Travamentos(ev.Eventos);
        ResumoTravamentos = t.Count == 0
            ? "Nenhum travamento do Windows nos últimos 7 dias."
            : $"{t.Count} nesta semana: " + string.Join(", ", t.TakeLast(3).Select(e =>
                  $"{NomeTravamento(CataCarnica.Core.Diagnostics.AgrupadorEventos.Grupo(e))} em {e.Em.ToLocalTime():dd/MM}")) + ".";
    }

    private static string NomeTravamento(string grupo) => grupo switch
    {
        "Tela azul" => "tela azul",
        "Desligamento inesperado" => "desligou sozinho",
        _ => "o driver de vídeo reiniciou",
    };

    [RelayCommand]
    private async Task AlternarTravamentos()
    {
        TravamentosAbertos = !TravamentosAbertos;
        if (TravamentosAbertos && Diagnostico.Achados.Count == 0 && !Diagnostico.Ocupado)
        {
            await Diagnostico.ExecutarCommand.ExecuteAsync(null);
            AtualizarResumoTravamentos();
        }
    }

    /// <summary>"Ver" na linha de travamentos do Início.</summary>
    public async Task AbrirTravamentosAsync()
    {
        TravamentosAbertos = false;
        await AlternarTravamentos();
    }

    [RelayCommand]
    private async Task AlternarAtalhos()
    {
        AtalhosAbertos = !AtalhosAbertos;
        if (AtalhosAbertos)
        {
            await Acoes.AoEntrarAsync();
        }
    }

    private void AtualizarDesfazer()
    {
        TemDesfazer = _diario.Mudancas.Count > 0;
        DesfazerTexto = TemDesfazer
            ? $"Mudou algo que você não queria? Dá para voltar {_diario.Mudancas.Count} {(_diario.Mudancas.Count == 1 ? "ajuste" : "ajustes")} feitos em {Formatos.DataHora(_diario.Mudancas[0].Em)}."
            : null;
    }

    [RelayCommand]
    private async Task VerificarAgora()
    {
        if (S.Demo)
        {
            Informar("No modo de demonstração a otimização não lê nem muda o PC.");
            return;
        }

        DesfeitoTexto = null;
        Fase = FaseOtimizar.Verificando;
        Demorando = false;
        _relogioDemora.Start();
        try
        {
            PassoTexto = "Lendo placa de vídeo, monitor, memória e programas abertos…";
            var opcionais = _opcionaisEm is { } em && DateTime.UtcNow - em < TimeSpan.FromHours(6)
                ? Task.FromResult(_opcionais)
                : ColetorExtras.DriversOpcionaisAsync(TimeSpan.FromSeconds(25), CancellationToken.None);
            _foto = (await ColetorJogo.ColetarAsync(_monitores, CancellationToken.None)) with { NvidiaMaisNovo = S.NvidiaMaisNovo };
            PassoTexto = "Perguntando ao Windows Update se há drivers…";
            var lista = await opcionais;
            if (lista is not null)
            {
                (_opcionais, _opcionaisEm) = (lista, DateTime.UtcNow);
            }

            _foto = _foto with { DriversOpcionais = lista, DriversOpcionaisFalhou = lista is null };
            PassoTexto = "Lendo ajustes do Windows e da NVIDIA…";
            var v = await Task.Run(() => Otimizador().VerificarAsync(_foto, CancellationToken.None));
            Mostrar(v);
            Fase = FaseOtimizar.Resultado;
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            Fase = FaseOtimizar.Pronta;
            Mensagem = "Não deu para terminar a verificação: " + ex.Message;
        }
        finally
        {
            _relogioDemora.Stop();
            Demorando = false;
        }
    }

    private static string NomeCategoria(CategoriaItem c) => c switch
    {
        CategoriaItem.Monitor => "Monitor",
        CategoriaItem.PlacaVideo => "Placa de vídeo",
        CategoriaItem.Energia => "Energia",
        CategoriaItem.Sistema => "Sistema",
        _ => "Windows",
    };

    private void Mostrar(VerificacaoJogo v)
    {
        GruposCorrigir.Clear();
        VoceFaz.Clear();
        NaoDeuParaVer.Clear();
        Certos.Clear();
        foreach (var g in v.Grupo(GrupoItem.Corrigir).GroupBy(i => i.Categoria).OrderBy(g => g.Key))
        {
            GruposCorrigir.Add(new GrupoOtimizarVM(NomeCategoria(g.Key), g.Select(i => new ItemOtimizarVM(i, ContarMarcados)).ToList()));
        }

        foreach (var i in v.Grupo(GrupoItem.VoceFaz))
        {
            VoceFaz.Add(new ItemOtimizarVM(i, ContarMarcados));
        }

        foreach (var i in v.Grupo(GrupoItem.NaoDeuParaVer))
        {
            NaoDeuParaVer.Add(new ItemOtimizarVM(i, ContarMarcados));
        }

        foreach (var i in v.Grupo(GrupoItem.Certo))
        {
            Certos.Add(new ItemOtimizarVM(i, ContarMarcados));
        }

        var nCorrigir = v.Corrigiveis;
        TituloCorrigir = $"Dá para corrigir ({nCorrigir})";
        TituloVoceFaz = $"Você faz ({VoceFaz.Count})";
        TituloNaoDeuParaVer = $"Não deu para ver ({NaoDeuParaVer.Count})";
        TituloCertos = $"Já está certo ({Certos.Count})";
        LimiteTitulo = v.Limite.Titulo;
        LimiteFrase = v.Limite.Frase;
        VerificadoEm = "Verificado " + Formatos.DataHora(v.Em) + ".";
        TudoCerto = v.TudoCerto;
        TudoCertoTexto = $"Nada para corrigir em {v.Itens.Count} itens verificados.";
        MostrarCertos = false;
        OnPropertyChanged(nameof(TemCorrigir));
        OnPropertyChanged(nameof(TemVoceFaz));
        OnPropertyChanged(nameof(TemNaoDeuParaVer));
        ContarMarcados();
    }

    private void ContarMarcados() => Marcados = GruposCorrigir.SelectMany(g => g.Itens).Count(i => i.Marcado);

    [RelayCommand]
    private void AlternarCertos() => MostrarCertos = !MostrarCertos;

    [RelayCommand]
    private async Task Aplicar()
    {
        var marcados = GruposCorrigir.SelectMany(g => g.Itens).Where(i => i.Marcado).ToList();
        if (marcados.Count == 0 || _foto is null)
        {
            return;
        }

        if (marcados.Any(i => i.Item.PedeAdmin) && !AbridorWindows.EhAdministrador())
        {
            var escolha = MessageBox.Show(Application.Current?.MainWindow!,
                "Alguns ajustes (placa de vídeo NVIDIA e ajustes do sistema) precisam do CataCarniça como administrador.\n\n" +
                "Sim: reabrir como administrador e aplicar tudo o que está marcado.\nNão: aplicar só o que der sem administrador.",
                "CataCarniça", MessageBoxButton.YesNoCancel, MessageBoxImage.Question, MessageBoxResult.Yes);
            if (escolha == MessageBoxResult.Cancel)
            {
                return;
            }

            if (escolha == MessageBoxResult.Yes)
            {
                ReabrirElevado(null, ArgumentoOtimizar + string.Join(",", marcados.Select(i => i.Item.Id)));
                return;
            }

            marcados = marcados.Where(i => !i.Item.PedeAdmin).ToList();
        }

        await AplicarAsync(marcados.Select(i => i.Item.Id).ToList());
    }

    /// <summary>Volta do "reabrir como administrador": verifica de novo e aplica o que estava marcado.</summary>
    public async Task VerificarEAplicarAsync(IReadOnlyList<string> ids)
    {
        await VerificarAgoraCommand.ExecuteAsync(null);
        if (Fase != FaseOtimizar.Resultado)
        {
            return;
        }

        foreach (var i in GruposCorrigir.SelectMany(g => g.Itens))
        {
            i.Marcado = ids.Contains(i.Item.Id);
        }

        await AplicarAsync(GruposCorrigir.SelectMany(g => g.Itens).Where(i => i.Marcado).Select(i => i.Item.Id).ToList());
    }

    private IReadOnlyList<string>? _opcionais;
    private DateTime? _opcionaisEm;

    private async Task AplicarAsync(List<string> ids)
    {
        if (ids.Count == 0 || _foto is null)
        {
            return;
        }

        // A placa de rede reinicia ao aplicar (a internet cai uns segundos): nunca com um jogo aberto.
        var comJogo = S.VigiaFps?.JogoAberto == true
            ? GruposCorrigir.SelectMany(g => g.Itens).Where(i => i.Item.SoSemJogo && ids.Contains(i.Item.Id)).ToList()
            : [];
        foreach (var i in comJogo)
        {
            ids.Remove(i.Item.Id);
            i.Resultado = "Feche o jogo para aplicar: a internet cai por uns segundos.";
            i.ResultadoRuim = true;
        }

        if (ids.Count == 0)
        {
            Informar("Feche o jogo para aplicar: a placa de rede reinicia e a internet cai por uns segundos.");
            return;
        }

        Fase = FaseOtimizar.Aplicando;
        Marcados = ids.Count;
        AplicandoN = 0;

        var ponto = await PontoRestauracao.CriarAsync("CataCarniça: otimizar para jogos", CancellationToken.None);
        var notaPonto = ponto switch
        {
            ResultadoPontoRestauracao.Criado => "Criei um ponto de restauração do Windows antes.",
            ResultadoPontoRestauracao.ProtecaoDesligada => "Não deu para criar ponto de restauração: a Proteção do Sistema está desligada. O \"Desfazer tudo\" continua valendo.",
            ResultadoPontoRestauracao.PrecisaAdmin => "Sem administrador não dá para criar um ponto de restauração, mas o \"Desfazer tudo\" continua valendo.",
            _ => "Não deu para criar um ponto de restauração, mas o \"Desfazer tudo\" continua valendo.",
        };

        var progresso = new Progress<int>(n => AplicandoN = n);
        var resultados = await Task.Run(() => Otimizador().AplicarAsync(ids, _foto, _diario, progresso, CancellationToken.None));
        await OtimizadorJogos.SalvarDiarioAsync(CaminhoDiario, _diario);

        var todos = GruposCorrigir.SelectMany(g => g.Itens).ToDictionary(i => i.Item.Id);
        Aplicados.Clear();
        foreach (var r in resultados)
        {
            if (todos.TryGetValue(r.ItemId, out var vm))
            {
                vm.Resultado = r.Frase;
                vm.ResultadoRuim = r.Resultado != ResultadoAplicar.Aplicado;
                Aplicados.Add(vm);
            }
        }

        var ok = resultados.Where(r => r.Resultado == ResultadoAplicar.Aplicado).ToList();
        PedeReiniciar = ok.Any(r => todos.TryGetValue(r.ItemId, out var vm) && vm.PedeReiniciar);
        AplicadoTitulo = ok.Count == 1 ? "1 correção aplicada" : $"{ok.Count} correções aplicadas";
        if (ok.Count == 0)
        {
            AplicadoTitulo = "Nada foi aplicado";
        }

        AplicadoTexto = (PedeReiniciar ? "Uma parte só vale depois de reiniciar o PC. " : string.Empty) + notaPonto;
        AtualizarDesfazer();
        Fase = FaseOtimizar.Aplicado;
        await S.RegistrarAsync(TipoRegistro.Acao, "Otimizar para jogos", $"{AplicadoTitulo}. {notaPonto}", ok.Count == resultados.Count ? "Concluída" : "Parcial");

        // O cartão do limite e a lista refletem o PC depois da mudança.
        var v = await Task.Run(() => Otimizador().VerificarAsync(_foto with { Monitores = _monitores.Listar() }, CancellationToken.None));
        LimiteTitulo = v.Limite.Titulo;
        LimiteFrase = v.Limite.Frase;
    }

    // ── Teste do mouse (quantas vezes por segundo ele manda a posição) ──

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PodeTestarMouse))]
    public partial bool TestandoMouse { get; set; }

    public bool PodeTestarMouse => !TestandoMouse;

    [ObservableProperty]
    public partial string? TesteMouseTexto { get; set; }

    [ObservableProperty]
    public partial bool TesteMouseBaixo { get; set; }

    [RelayCommand]
    private async Task TestarMouse()
    {
        if (TestandoMouse || Application.Current?.MainWindow is not { } janela)
        {
            return;
        }

        TestandoMouse = true;
        TesteMouseBaixo = false;
        TesteMouseTexto = "Mexa o mouse em círculos, sem parar, por 3 segundos…";
        try
        {
            var marcas = await Controls.MedidorMouse.MedirAsync(janela, TimeSpan.FromSeconds(3));
            var r = TaxaMouse.Calcular(marcas, System.Diagnostics.Stopwatch.Frequency);
            TesteMouseTexto = r.Frase;
            TesteMouseBaixo = r.Baixo || r.Hz is null;
            RegistroApp.Info("Teste do mouse: " + r.Frase);
        }
        catch (InvalidOperationException ex)
        {
            TesteMouseTexto = "Não deu para medir: " + ex.Message;
            TesteMouseBaixo = true;
        }
        finally
        {
            TestandoMouse = false;
        }
    }

    [RelayCommand]
    private void ReiniciarAgora()
    {
        if (Confirmar("Reiniciar o PC agora? Salve o que estiver aberto antes."))
        {
            _ = EnergiaWindows.Reiniciar();
        }
    }

    [RelayCommand]
    private async Task DesfazerTudo()
    {
        if (_diario.Mudancas.Count == 0)
        {
            return;
        }

        if (_diario.Mudancas.Any(m => m.ItemId is "hags" or "hvci" || m.Tipo == TipoMudanca.Nvidia) && !AbridorWindows.EhAdministrador())
        {
            _ = ReabrirElevado("Desfazer alguns ajustes precisa do CataCarniça como administrador. Reabrir como administrador?", ArgumentoOtimizar + ArgumentoDesfazer);
            return;
        }

        var quando = Formatos.DataHora(_diario.Mudancas[0].Em);
        var r = await Task.Run(() => Otimizador().DesfazerTudoAsync(_diario, CancellationToken.None));
        await OtimizadorJogos.SalvarDiarioAsync(CaminhoDiario, _diario);
        var voltaram = r.Count(x => x.Resultado == ResultadoDesfazer.Voltou);
        var mantidos = r.Count(x => x.Resultado == ResultadoDesfazer.MudouDepois);
        var falhas = r.Count(x => x.Resultado is ResultadoDesfazer.Falhou or ResultadoDesfazer.PrecisaAdmin);
        DesfeitoTexto = falhas == 0
            ? $"Tudo voltou como estava em {quando}." + (mantidos > 0 ? $" {mantidos} {(mantidos == 1 ? "ajuste você mudou depois e ficou" : "ajustes você mudou depois e ficaram")} como você deixou." : string.Empty)
            : $"{voltaram} ajustes voltaram, mas {falhas} não deu para voltar agora. Tente de novo como administrador.";
        AtualizarDesfazer();
        await S.RegistrarAsync(TipoRegistro.Acao, "Desfazer otimização", DesfeitoTexto, falhas == 0 ? "Concluída" : "Parcial");
        Fase = FaseOtimizar.Pronta;
        if (voltaram > 0 && r.Any(x => x.Mudanca.ItemId is "hags" or "hvci" && x.Resultado == ResultadoDesfazer.Voltou))
        {
            DesfeitoTexto += " Alguns só voltam de vez depois de reiniciar o PC.";
        }
    }
}
