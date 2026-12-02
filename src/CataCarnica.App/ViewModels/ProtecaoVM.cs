using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Threading;
using CataCarnica.Core.Common;
using CataCarnica.Core.History;
using CataCarnica.Core.Scanning;
using CataCarnica.Core.Scanning.Proprio;
using CataCarnica.Core.Simples;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;

namespace CataCarnica.App.ViewModels;

public enum FaseProtecao
{
    Pronta,
    Verificando,
    Resultado,
    Parada,
    PostosDeLado,
}

/// <summary>Um arquivo que precisa de atenção, em palavras simples (detalhes técnicos só sob clique).</summary>
public sealed partial class ArquivoAchadoVM : ObservableObject
{
    public ArquivoAchadoVM(ResultadoItem r, string explicacao)
    {
        Resultado = r;
        Explicacao = explicacao;
        Pasta = Path.GetFileName(Path.GetDirectoryName(r.Caminho)) ?? string.Empty;
        Detalhes = string.Join(Environment.NewLine, (r.PorMotor ?? []).Select(a => "• " + a)) + Environment.NewLine + "SHA-256: " + r.Sha256;
    }

    public ResultadoItem Resultado { get; }

    public string Caminho => Resultado.Caminho;

    public string Nome => Path.GetFileName(Caminho);

    public string Pasta { get; }

    public string Etiqueta => ExplicacaoVerificacao.Etiqueta(Resultado.Estado);

    public bool VirusConhecido => Resultado.Estado == EstadoItem.DeteccaoLocal;

    public string Explicacao { get; }

    public string Detalhes { get; }

    [ObservableProperty]
    public partial bool Destaque { get; set; }

    [ObservableProperty]
    public partial bool PorqueAberto { get; set; }

    [ObservableProperty]
    public partial bool DetalhesAbertos { get; set; }

    /// <summary>Mensagem na própria linha (arquivo em uso, já removido...).</summary>
    [ObservableProperty]
    public partial string? Aviso { get; set; }

    [ObservableProperty]
    public partial bool AvisoErro { get; set; }
}

public sealed partial class ItemPostoDeLadoVM(ItemQuarentena i) : ObservableObject
{
    public ItemQuarentena Item { get; } = i;

    public string Nome => Item.Nome;

    public string Detalhe =>
        $"Posto de lado em {Item.Em.ToLocalTime():dd/MM, HH}h{Item.Em.ToLocalTime():mm} · era de {Path.GetFileName(Path.GetDirectoryName(Item.CaminhoOriginal))}";
}

/// <summary>
/// Proteção: procurar vírus em Downloads e Área de Trabalho com o motor próprio, ver só o que precisa de atenção,
/// pôr de lado (quarentena) com desfazer, e "Vigiar novos downloads" (ligado por padrão, só com o app aberto).
/// </summary>
public sealed partial class ProtecaoVM : PaginaVM
{
    public const int LimiteVisiveis = 10;

    private readonly MainViewModel _main;
    private readonly DispatcherTimer _relogioDemora;
    private CancellationTokenSource? _cts;
    private List<string> _restantes = [];
    private bool _carregando;

    public ProtecaoVM(Servicos s, MainViewModel main)
        : base(s, "Proteção", "")
    {
        _main = main;
        _relogioDemora = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        _relogioDemora.Tick += (_, _) =>
        {
            _relogioDemora.Stop();
            Demorando = Fase == FaseProtecao.Verificando;
        };
        _carregando = true;
        VigiarDownloads = s.Configuracoes.VigiarDownloads;
        _carregando = false;
    }

    public static string PastasPadrao => "Downloads e Área de Trabalho";

    /// <summary>Argumento usado ao reabrir como administrador para já começar a verificação do PC inteiro.</summary>
    public const string ArgumentoVerificarPc = "--verificar-pc";

    public bool Administrador { get; } = CataCarnica.Windows.Sistema.AbridorWindows.EhAdministrador();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EmPronta), nameof(EmVerificando), nameof(EmResultado), nameof(EmParada), nameof(EmPostosDeLado), nameof(MostrarVigia), nameof(MostrarAvisoLista))]
    public partial FaseProtecao Fase { get; set; } = FaseProtecao.Pronta;

    public bool EmPronta => Fase == FaseProtecao.Pronta;
    public bool EmVerificando => Fase == FaseProtecao.Verificando;
    public bool EmResultado => Fase == FaseProtecao.Resultado;
    public bool EmParada => Fase == FaseProtecao.Parada;
    public bool EmPostosDeLado => Fase == FaseProtecao.PostosDeLado;
    public bool MostrarVigia => Fase is FaseProtecao.Pronta or FaseProtecao.Resultado;

    // ---------- Verificando ----------
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProgressoTexto), nameof(Percentual))]
    public partial int Feitos { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProgressoTexto), nameof(Percentual))]
    public partial int Total { get; set; }

    [ObservableProperty]
    public partial string? ArquivoAtual { get; set; }

    [ObservableProperty]
    public partial bool Demorando { get; set; }

    public string ProgressoTexto => Total == 0 ? "Procurando arquivos…" : $"{ExplicacaoVerificacao.Numero(Feitos)} de {ExplicacaoVerificacao.Numero(Total)} arquivos";

    /// <summary>Na verificação do PC inteiro, a barra anda por partes (pastas); dentro de cada parte, pelos arquivos.</summary>
    public double Percentual => _etapasTotal <= 1
        ? (Total == 0 ? 0 : 100.0 * Feitos / Total)
        : 100.0 * (Math.Max(0, _etapaAtual - 1) + (Total == 0 ? 0 : (double)Feitos / Total)) / _etapasTotal;

    // ---------- Resultado ----------
    public ObservableCollection<ArquivoAchadoVM> Achados { get; } = [];

    public ObservableCollection<ArquivoAchadoVM> AchadosVisiveis { get; } = [];

    public ObservableCollection<string> NaoLidos { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TemAchados), nameof(ContagemTexto), nameof(PodeMostrarTodos), nameof(TextoMostrarTodos), nameof(TextoPorDeLadoTodos))]
    public partial int QuantidadeAchados { get; set; }

    public bool TemAchados => QuantidadeAchados > 0;

    [ObservableProperty]
    public partial string? ResumoTitulo { get; set; }

    [ObservableProperty]
    public partial string? ResumoTexto { get; set; }

    [ObservableProperty]
    public partial string? ContagemTexto { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PodeMostrarTodos))]
    public partial bool MostrandoTodos { get; set; }

    public bool PodeMostrarTodos => !MostrandoTodos && QuantidadeAchados > LimiteVisiveis;

    public string TextoMostrarTodos => $"Mostrar todos ({QuantidadeAchados})";

    public string TextoPorDeLadoTodos => $"Pôr de lado todos os {QuantidadeAchados}…";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TemNaoLidos))]
    public partial string? NaoLidosTexto { get; set; }

    public bool TemNaoLidos => NaoLidosTexto is not null;

    [ObservableProperty]
    public partial bool NaoLidosAbertos { get; set; }

    [ObservableProperty]
    public partial string? ParadaTexto { get; set; }

    // ---------- Desfazer ----------
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TemDesfazer))]
    public partial string? DesfazerTexto { get; set; }

    public bool TemDesfazer => DesfazerTexto is not null;

    private (Guid Id, ArquivoAchadoVM Achado)? _desfazer;

    // ---------- Lista de vírus, vigia, última verificação ----------
    public bool ListaBaixada => S.Bases.Estados(DateTimeOffset.Now).Any(e => e.Existe);

    public bool MostrarAvisoLista => EmPronta && !ListaBaixada;

    public bool SemPostosDeLado => PostosDeLado.Count == 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VigiarTexto))]
    public partial bool VigiarDownloads { get; set; }

    public string VigiarTexto => VigiarDownloads
        ? "Ligado. O CataCarniça verifica cada arquivo baixado assim que o download termina, enquanto estiver aberto."
        : "Desligado. Só verifica quando você mandar.";

    async partial void OnVigiarDownloadsChanged(bool value)
    {
        if (_carregando)
        {
            return;
        }

        await S.SalvarConfiguracoesAsync(S.Configuracoes with { VigiarDownloads = value });
        AplicarVigia();
    }

    [ObservableProperty]
    public partial string? UltimaVerificacaoTexto { get; set; }

    public ObservableCollection<ItemPostoDeLadoVM> PostosDeLado { get; } = [];

    [ObservableProperty]
    public partial string TextoPostosDeLado { get; set; } = "Arquivos postos de lado";

    public override Task AoEntrarAsync()
    {
        OnPropertyChanged(nameof(ListaBaixada));
        OnPropertyChanged(nameof(MostrarAvisoLista));
        AtualizarUltima();
        AtualizarPostosDeLado();
        return Task.CompletedTask;
    }

    private void AtualizarUltima()
    {
        var c = S.Configuracoes;
        UltimaVerificacaoTexto = c.UltimaVerificacaoEm is { } em
            ? $"Última verificação: {em.ToLocalTime():dd/MM, HH}h{em.ToLocalTime():mm} · {ExplicacaoVerificacao.Numero(c.UltimaVerificacaoArquivos)} arquivos · "
              + (c.UltimaVerificacaoAchados == 0 ? "nada encontrado" : $"{c.UltimaVerificacaoAchados} precisavam de atenção")
            : null;
    }

    private void AtualizarPostosDeLado()
    {
        PostosDeLado.Clear();
        foreach (var i in S.Quarentena.Listar())
        {
            PostosDeLado.Add(new ItemPostoDeLadoVM(i));
        }

        TextoPostosDeLado = $"Arquivos postos de lado ({PostosDeLado.Count})";
        OnPropertyChanged(nameof(SemPostosDeLado));
    }

    // ---------- Verificar ----------
    private static IReadOnlyList<string> RaizesPadrao =>
    [
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"),
        Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
    ];

    [RelayCommand]
    private Task VerificarAgora() => VerificarAsync(RaizesPadrao.Where(Directory.Exists).ToList(), PastasPadrao);

    [RelayCommand]
    private async Task EscolherPasta()
    {
        var d = new OpenFolderDialog { Title = "Escolha a pasta para verificar" };
        if (d.ShowDialog() == true)
        {
            await VerificarAsync([d.FolderName], Path.GetFileName(d.FolderName.TrimEnd('\\')));
        }
    }

    /// <summary>Uma parte da verificação: uma pasta (ou lista de arquivos) enumerada só quando chega a vez dela.</summary>
    private sealed record Etapa(string Nome, IReadOnlyList<string> Raizes, bool RaizDeVolume = false);

    private readonly Queue<Etapa> _etapas = new();
    private int _etapasTotal;
    private int _etapaAtual;
    private int _verificados;
    private TimeSpan _tempoAtivo;
    private bool _completa;
    private int _naoLidosTotal;

    [ObservableProperty]
    public partial string? EtapaTexto { get; set; }

    private async Task VerificarAsync(IReadOnlyList<string> raizes, string nomeEscopo)
    {
        if (Fase == FaseProtecao.Verificando)
        {
            return;
        }

        IniciarNova(nomeEscopo, completa: false);
        _etapas.Enqueue(new Etapa(nomeEscopo, raizes));
        _etapasTotal = 1;
        await ExecutarAsync();
    }

    [RelayCommand]
    private async Task VerificarPcInteiro()
    {
        if (Fase == FaseProtecao.Verificando)
        {
            return;
        }

        var discos = VerificacaoCompleta.Discos(S.Volumes.Listar());
        if (discos.Count == 0)
        {
            Informar("Não encontrei nenhum disco interno pronto para verificar.");
            return;
        }

        var nomes = VerificacaoCompleta.Discos(discos);
        if (!Administrador)
        {
            var escolha = MessageBox.Show(Application.Current?.MainWindow!,
                "Para ver todos os arquivos, inclusive os que sua conta não tem permissão de abrir (pastas do Windows, de outros usuários e de programas), " +
                "o CataCarniça precisa ser aberto como administrador.\n\nSim: reabrir como administrador e começar.\nNão: verificar só o que sua conta consegue abrir.",
                "CataCarniça", MessageBoxButton.YesNoCancel, MessageBoxImage.Question, MessageBoxResult.Yes);
            if (escolha == MessageBoxResult.Cancel)
            {
                return;
            }

            if (escolha == MessageBoxResult.Yes)
            {
                ReabrirElevado(null, ArgumentoVerificarPc);
                return;
            }
        }

        if (!Confirmar($"Verificar o PC inteiro?\n\nO CataCarniça vai ler todos os arquivos de {nomes}. Pode levar de 30 minutos a algumas horas, conforme o tamanho dos discos.\n\n" +
            "Dá para usar o PC enquanto isso e parar quando quiser. O PC não entra em suspensão até terminar."))
        {
            return;
        }

        IniciarNova("PC inteiro (" + string.Join(", ", discos.Select(d => d.TrimEnd('\\'))) + ")", completa: true);
        // Uma etapa por pasta do primeiro nível de cada disco: a lista de arquivos fica pequena e dá para mostrar onde está.
        foreach (var disco in discos)
        {
            var soltos = new List<string>();
            IEnumerable<string> filhos;
            try
            {
                filhos = Directory.EnumerateFileSystemEntries(disco).Order(StringComparer.OrdinalIgnoreCase).ToList();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                RegistrarNaoLido($"{disco}: {ex.Message}");
                continue;
            }

            foreach (var f in filhos)
            {
                if (Directory.Exists(f))
                {
                    _etapas.Enqueue(new Etapa(f, [f]));
                }
                else if (!VerificacaoCompleta.Ignorar(f, S.Caminhos.Raiz))
                {
                    soltos.Add(f);
                }
            }

            if (soltos.Count > 0)
            {
                _etapas.Enqueue(new Etapa(disco, soltos));
            }
        }

        _etapasTotal = _etapas.Count;
        await ExecutarAsync();
    }

    private void IniciarNova(string escopo, bool completa)
    {
        LimparResultado();
        _etapas.Clear();
        _restantes = [];
        _etapaAtual = 0;
        _verificados = 0;
        _naoLidosTotal = 0;
        _tempoAtivo = TimeSpan.Zero;
        _completa = completa;
        _escopo = escopo;
        Feitos = Total = 0;
        EtapaTexto = null;
        ArquivoAtual = null;
    }

    private string _escopo = PastasPadrao;

    private async Task ExecutarAsync()
    {
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        Fase = FaseProtecao.Verificando;
        Demorando = false;
        _relogioDemora.Start();
        var inicio = DateTime.UtcNow;
        if (_completa)
        {
            _ = CataCarnica.Windows.Sistema.EnergiaWindows.ManterAcordado(true);
            if (Administrador)
            {
                _ = CataCarnica.Windows.Seguranca.Proprio.LeituraProtegida.Ativar();
            }
        }

        var cancelado = false;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                if (_restantes.Count == 0)
                {
                    if (!_etapas.TryDequeue(out var etapa))
                    {
                        break;
                    }

                    _etapaAtual++;
                    EtapaTexto = _completa ? $"Parte {_etapaAtual} de {_etapasTotal}: {etapa.Nome}" : null;
                    Feitos = Total = 0;
                    var en = await Task.Run(() => EnumeradorAlvos.Enumerar(etapa.Raizes, new LimitesEnumeracao(MaxArquivos: 1_000_000), etapa.RaizDeVolume, ct), CancellationToken.None);
                    if (en.Cancelado)
                    {
                        _etapas.Enqueue(etapa); // volta para a fila: "continuar" refaz esta parte
                        cancelado = true;
                        break;
                    }

                    foreach (var ig in en.Ignorados.Where(i => i.Motivo.StartsWith("Acesso negado", StringComparison.Ordinal)))
                    {
                        RegistrarNaoLido($"{ig.Caminho}: pasta sem permissão de leitura");
                    }

                    _restantes = en.Arquivos.Where(a => !VerificacaoCompleta.Ignorar(a, S.Caminhos.Raiz)).ToList();
                    Total = _restantes.Count;
                    if (_restantes.Count == 0)
                    {
                        continue;
                    }
                }

                var prog = new Progress<ResultadoItem>(r =>
                {
                    Feitos++;
                    ArquivoAtual = r.Caminho;
                });
                var lista = _restantes.ToList();
                var feitosAntes = Total - lista.Count;
                var r = await Task.Run(() => S.MotorProprio.VarrerAsync(lista, prog, ct), CancellationToken.None);
                var feitosAgora = new HashSet<string>(r.Itens.Select(i => i.Caminho), StringComparer.OrdinalIgnoreCase);
                _restantes = lista.Where(c => !feitosAgora.Contains(c)).ToList();
                foreach (var item in r.Itens)
                {
                    Registrar(item);
                }

                _verificados += r.Itens.Count;
                Feitos = feitosAntes + r.Itens.Count;
                if (_completa)
                {
                    AtualizarLista();
                }

                if (r.Cancelado)
                {
                    cancelado = true;
                    break;
                }
            }
        }
        finally
        {
            _relogioDemora.Stop();
            Demorando = false;
            _tempoAtivo += DateTime.UtcNow - inicio;
            if (_completa)
            {
                _ = CataCarnica.Windows.Sistema.EnergiaWindows.ManterAcordado(false);
                CataCarnica.Windows.Seguranca.Proprio.LeituraProtegida.Desativar();
            }

            _cts.Dispose();
            _cts = null;
        }

        if (cancelado || ct.IsCancellationRequested)
        {
            ParadaTexto = $"{ExplicacaoVerificacao.Numero(_verificados)} arquivos verificados até agora, "
                + (Achados.Count == 0 ? "nada encontrado neles." : $"{Achados.Count} precisam de atenção.");
            Fase = FaseProtecao.Parada;
            AtualizarLista();
            return;
        }

        if (_verificados == 0)
        {
            ResumoTitulo = "Não há arquivos para verificar";
            ResumoTexto = $"As pastas escolhidas ({_escopo}) estão vazias ou não deu para abrir.";
            Fase = FaseProtecao.Resultado;
            AtualizarLista();
            return;
        }

        FecharResultado(_verificados, _tempoAtivo);
        await S.SalvarConfiguracoesAsync(S.Configuracoes with
        {
            UltimaVerificacaoEm = DateTimeOffset.Now,
            UltimaVerificacaoArquivos = _verificados,
            UltimaVerificacaoAchados = Achados.Count,
        });
        AtualizarUltima();
        await S.RegistrarAsync(TipoRegistro.Varredura, $"Procura por vírus ({_escopo})", ResumoTitulo ?? string.Empty, Achados.Count == 0 ? "Concluída" : "Com achados",
            new() { ["arquivos"] = _verificados.ToString(Formatos.PtBr), ["achados"] = Achados.Count.ToString(Formatos.PtBr) });
    }

    private void LimparResultado()
    {
        Achados.Clear();
        AchadosVisiveis.Clear();
        NaoLidos.Clear();
        _naoLidosTotal = 0;
        NaoLidosTexto = null;
        NaoLidosAbertos = false;
        MostrandoTodos = false;
        QuantidadeAchados = 0;
        DesfazerTexto = null;
        _desfazer = null;
    }

    private void Registrar(ResultadoItem r)
    {
        switch (r.Estado)
        {
            case EstadoItem.DeteccaoLocal or EstadoItem.Suspeito:
                var a = new ArquivoAchadoVM(r, ExplicacaoVerificacao.Explicar(r, FamiliasDasRegras));
                if (!File.Exists(r.Caminho))
                {
                    a.Aviso = "Este arquivo não está mais lá. O antivírus do Windows pode já ter removido.";
                }

                Achados.Add(a);
                break;
            case EstadoItem.Falha or EstadoItem.Inconclusivo:
                RegistrarNaoLido($"{r.Caminho}: {r.Motivo}");
                break;
        }
    }

    /// <summary>Numa verificação do PC inteiro o Windows protege milhares de arquivos: guarda só os 500 primeiros nomes.</summary>
    private void RegistrarNaoLido(string texto)
    {
        _naoLidosTotal++;
        if (NaoLidos.Count < 500)
        {
            NaoLidos.Add(texto);
        }
    }

    private IReadOnlyDictionary<string, string> FamiliasDasRegras =>
        _familias ??= S.Regras.Regras.Where(r => r.Efeito == EfeitoRegra.Pontos).ToDictionary(r => r.Id, r => r.Familia);

    private IReadOnlyDictionary<string, string>? _familias;

    private void FecharResultado(int total, TimeSpan tempo)
    {
        var duracao = VerificacaoCompleta.Duracao(tempo);
        var n = ExplicacaoVerificacao.Numero(total);
        if (Achados.Count == 0)
        {
            ResumoTitulo = $"Nada encontrado em {n} arquivos";
            ResumoTexto = $"Levou {duracao}. Nenhum vírus conhecido apareceu, o que não garante um PC 100% limpo.";
        }
        else
        {
            ResumoTitulo = Achados.Count == 1 ? "1 arquivo precisa da sua atenção" : $"{Achados.Count} arquivos precisam da sua atenção";
            ResumoTexto = $"Verificamos {n} arquivos em {duracao}. O CataCarniça não apagou nada.";
        }

        Fase = FaseProtecao.Resultado;
        AtualizarLista();
    }

    private void AtualizarLista()
    {
        var ordenados = Achados.OrderByDescending(a => a.VirusConhecido).ToList();
        Achados.Clear();
        foreach (var a in ordenados)
        {
            a.Destaque = false;
            Achados.Add(a);
        }

        if (Achados.Count > 0 && Achados[0].VirusConhecido)
        {
            Achados[0].Destaque = true; // um único botão principal por tela
        }

        AchadosVisiveis.Clear();
        foreach (var a in MostrandoTodos ? Achados : Achados.Take(LimiteVisiveis))
        {
            AchadosVisiveis.Add(a);
        }

        QuantidadeAchados = Achados.Count;
        var conhecidos = Achados.Count(a => a.VirusConhecido);
        var suspeitos = Achados.Count - conhecidos;
        ContagemTexto = string.Join(" · ", new[]
        {
            conhecidos == 0 ? null : conhecidos == 1 ? "1 vírus conhecido" : $"{conhecidos} vírus conhecidos",
            suspeitos == 0 ? null : suspeitos == 1 ? "1 parece suspeito" : $"{suspeitos} parecem suspeitos",
        }.Where(x => x is not null));
        NaoLidosTexto = _naoLidosTotal == 0 ? null
            : _naoLidosTotal == 1 ? "1 arquivo não pôde ser lido (em uso ou sem permissão)."
            : $"{ExplicacaoVerificacao.Numero(_naoLidosTotal)} arquivos não puderam ser lidos (em uso, protegidos pelo Windows ou sem permissão)"
              + (_naoLidosTotal > NaoLidos.Count ? $"; mostrando os {NaoLidos.Count} primeiros." : ".");
    }

    [RelayCommand]
    private void Parar() => _cts?.Cancel();

    [RelayCommand]
    private Task ContinuarDeOndeParou() => ExecutarAsync();

    [RelayCommand]
    private void MostrarTodos()
    {
        MostrandoTodos = true;
        AtualizarLista();
    }

    [RelayCommand]
    private static void AlternarPorque(ArquivoAchadoVM? a)
    {
        if (a is not null)
        {
            a.PorqueAberto = !a.PorqueAberto;
        }
    }

    [RelayCommand]
    private static void AlternarDetalhes(ArquivoAchadoVM? a)
    {
        if (a is not null)
        {
            a.DetalhesAbertos = !a.DetalhesAbertos;
        }
    }

    [RelayCommand]
    private void AlternarNaoLidos() => NaoLidosAbertos = !NaoLidosAbertos;

    // ---------- Pôr de lado ----------
    [RelayCommand]
    private async Task PorDeLado(ArquivoAchadoVM? a)
    {
        if (a is null)
        {
            return;
        }

        if (!File.Exists(a.Caminho))
        {
            a.Aviso = "Este arquivo não está mais lá. O antivírus do Windows pode já ter removido.";
            a.AvisoErro = false;
            return;
        }

        var r = await Task.Run(() => S.Quarentena.Mover(a.Caminho, a.Resultado.Sha256 ?? string.Empty, MotorProprio.NomeMotor, a.Etiqueta + ": " + a.Explicacao));
        if (!r.Sucesso)
        {
            a.Aviso = r.Mensagem.Contains("em uso", StringComparison.Ordinal)
                ? "Outro programa está usando este arquivo. Feche-o e tente de novo."
                : r.Mensagem;
            a.AvisoErro = true;
            return;
        }

        var item = S.Quarentena.Listar().FirstOrDefault(i => string.Equals(i.CaminhoOriginal, Path.GetFullPath(a.Caminho), StringComparison.OrdinalIgnoreCase));
        Achados.Remove(a);
        AtualizarLista();
        AtualizarPostosDeLado();
        _desfazer = item is null ? null : (item.Id, a);
        DesfazerTexto = $"\"{a.Nome}\" foi posto de lado.";
        await S.RegistrarAsync(TipoRegistro.Varredura, "Posto de lado", a.Nome, "Concluída", new() { ["sha256"] = a.Resultado.Sha256 ?? string.Empty });
    }

    [RelayCommand]
    private async Task PorDeLadoTodos()
    {
        if (Achados.Count == 0 || !Confirmar($"Pôr de lado os {Achados.Count} arquivos?\n\nEles vão para uma pasta trancada do CataCarniça e somem de onde estão. Dá para devolver depois."))
        {
            return;
        }

        foreach (var a in Achados.ToList())
        {
            await PorDeLado(a);
        }

        DesfazerTexto = Achados.Count == 0 ? "Todos foram postos de lado." : $"{Achados.Count} não puderam ser postos de lado; veja o motivo em cada um.";
        _desfazer = null;
    }

    [RelayCommand]
    private void Desfazer()
    {
        if (_desfazer is not { } d)
        {
            DesfazerTexto = null;
            return;
        }

        var r = S.Quarentena.Restaurar(d.Id);
        if (r.Sucesso)
        {
            Achados.Add(d.Achado);
            AtualizarLista();
            AtualizarPostosDeLado();
            DesfazerTexto = null;
        }
        else
        {
            DesfazerTexto = r.Mensagem;
        }

        _desfazer = null;
    }

    [RelayCommand]
    private void AbrirPostosDeLado()
    {
        AtualizarPostosDeLado();
        _faseAnterior = Fase;
        Fase = FaseProtecao.PostosDeLado;
    }

    private FaseProtecao _faseAnterior = FaseProtecao.Pronta;

    [RelayCommand]
    private void VoltarDosPostosDeLado() => Fase = _faseAnterior == FaseProtecao.PostosDeLado ? FaseProtecao.Pronta : _faseAnterior;

    [RelayCommand]
    private async Task Devolver(ItemPostoDeLadoVM? i)
    {
        if (i is null || !Confirmar($"Devolver \"{i.Nome}\" para {Path.GetDirectoryName(i.Item.CaminhoOriginal)}?\n\nEle foi posto de lado porque: {i.Item.Motivo}\n\nSó devolva se tiver certeza de que é seguro."))
        {
            return;
        }

        var r = await Task.Run(() => S.Quarentena.Restaurar(i.Item.Id));
        Mensagem = r.Mensagem;
        AtualizarPostosDeLado();
    }

    [RelayCommand]
    private void ApagarDeVez(ItemPostoDeLadoVM? i)
    {
        if (i is null || !Confirmar($"Apagar \"{i.Nome}\" de vez? Depois não dá para devolver.", icone: MessageBoxImage.Warning))
        {
            return;
        }

        Mensagem = S.Quarentena.Excluir(i.Item.Id).Mensagem;
        AtualizarPostosDeLado();
    }

    [RelayCommand]
    private void OpcoesAvancadas() => _main.IrPara(_main.Varredura);

    // ---------- Vigiar novos downloads ----------
    /// <summary>Liga ou desliga o vigia conforme a configuração. Chamado na abertura do app e ao mudar a chave.</summary>
    public void AplicarVigia()
    {
        S.Monitor?.Dispose();
        S.Monitor = null;
        if (S.Demo || !S.Configuracoes.VigiarDownloads)
        {
            return;
        }

        var m = new MonitorPastas(RaizesPadrao.Select(p => new PastaMonitorada(p, false)), AoArquivoNovoAsync);
        m.Iniciar();
        S.Monitor = m;
    }

    private async Task AoArquivoNovoAsync(string caminho, CancellationToken ct)
    {
        var r = await Task.Run(() => S.MotorProprio.Analisar(caminho, ct), ct).ConfigureAwait(false);
        if (r.Estado is not (EstadoItem.DeteccaoLocal or EstadoItem.Suspeito) || Application.Current?.Dispatcher is not { } disp)
        {
            return;
        }

        await disp.InvokeAsync(async () =>
        {
            if (Fase is FaseProtecao.Pronta or FaseProtecao.Resultado)
            {
                if (Fase == FaseProtecao.Pronta)
                {
                    LimparResultado();
                }

                Registrar(r);
                ResumoTitulo = Achados.Count == 1 ? "1 arquivo precisa da sua atenção" : $"{Achados.Count} arquivos precisam da sua atenção";
                ResumoTexto = "O \"Vigiar novos downloads\" encontrou este arquivo. O CataCarniça não apagou nada.";
                Fase = FaseProtecao.Resultado;
                AtualizarLista();
            }

            _main.AvisoTom = CataCarnica.Core.Simples.Tom.Ruim;
            _main.AvisoDestino = null;
            _main.AvisoGlobal = $"Download suspeito: {Path.GetFileName(caminho)}";
            await S.RegistrarAsync(TipoRegistro.Varredura, "Vigiar novos downloads", $"{Path.GetFileName(caminho)}: {ExplicacaoVerificacao.Etiqueta(r.Estado)}", r.Estado.ToString());
        });
    }
}
