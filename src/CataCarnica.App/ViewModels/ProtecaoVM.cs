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
    private DateTime _inicio;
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

    public double Percentual => Total == 0 ? 0 : 100.0 * Feitos / Total;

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

    private async Task VerificarAsync(IReadOnlyList<string> raizes, string nomeEscopo)
    {
        if (Fase == FaseProtecao.Verificando)
        {
            return;
        }

        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        LimparResultado();
        Fase = FaseProtecao.Verificando;
        Feitos = Total = 0;
        ArquivoAtual = null;
        var enumeracao = await Task.Run(() => EnumeradorAlvos.Enumerar(raizes, new LimitesEnumeracao(), false, ct), CancellationToken.None);
        if (enumeracao.Cancelado)
        {
            Fase = FaseProtecao.Pronta;
            return;
        }

        if (enumeracao.Arquivos.Count == 0)
        {
            ResumoTitulo = "Não há arquivos para verificar";
            ResumoTexto = $"As pastas escolhidas ({nomeEscopo}) estão vazias ou não deu para abrir.";
            Fase = FaseProtecao.Resultado;
            AtualizarLista();
            return;
        }

        _restantes = [.. enumeracao.Arquivos];
        _inicio = DateTime.UtcNow;
        _escopo = nomeEscopo;
        await VerificarListaAsync(enumeracao.Arquivos.Count);
    }

    private string _escopo = PastasPadrao;

    private async Task VerificarListaAsync(int total)
    {
        _cts ??= new CancellationTokenSource();
        var ct = _cts.Token;
        Fase = FaseProtecao.Verificando;
        Total = total;
        Feitos = total - _restantes.Count;
        Demorando = false;
        _relogioDemora.Start();
        var prog = new Progress<ResultadoItem>(r =>
        {
            Feitos++;
            ArquivoAtual = r.Caminho;
        });
        var lista = _restantes.ToList();
        var r = await Task.Run(() => S.MotorProprio.VarrerAsync(lista, prog, ct), CancellationToken.None);
        _relogioDemora.Stop();
        Demorando = false;
        var feitosAgora = new HashSet<string>(r.Itens.Select(i => i.Caminho), StringComparer.OrdinalIgnoreCase);
        _restantes = lista.Where(c => !feitosAgora.Contains(c)).ToList();
        foreach (var item in r.Itens)
        {
            Registrar(item);
        }

        Feitos = total - _restantes.Count;
        _cts.Dispose();
        _cts = null;
        if (r.Cancelado && _restantes.Count > 0)
        {
            ParadaTexto = $"{ExplicacaoVerificacao.Numero(Feitos)} de {ExplicacaoVerificacao.Numero(total)} arquivos verificados, "
                + (Achados.Count == 0 ? "nada encontrado neles." : $"{Achados.Count} precisam de atenção.");
            Fase = FaseProtecao.Parada;
            AtualizarLista();
            return;
        }

        var segundos = (int)Math.Round((DateTime.UtcNow - _inicio).TotalSeconds);
        FecharResultado(total, segundos);
        await S.SalvarConfiguracoesAsync(S.Configuracoes with
        {
            UltimaVerificacaoEm = DateTimeOffset.Now,
            UltimaVerificacaoArquivos = total,
            UltimaVerificacaoAchados = Achados.Count,
        });
        AtualizarUltima();
        await S.RegistrarAsync(TipoRegistro.Varredura, $"Procura por vírus ({_escopo})", ResumoTitulo ?? string.Empty, Achados.Count == 0 ? "Concluída" : "Com achados",
            new() { ["arquivos"] = total.ToString(Formatos.PtBr), ["achados"] = Achados.Count.ToString(Formatos.PtBr) });
    }

    private void LimparResultado()
    {
        Achados.Clear();
        AchadosVisiveis.Clear();
        NaoLidos.Clear();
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
                NaoLidos.Add($"{Path.GetFileName(r.Caminho)}: {r.Motivo}");
                break;
        }
    }

    private IReadOnlyDictionary<string, string> FamiliasDasRegras =>
        _familias ??= S.Regras.Regras.Where(r => r.Efeito == EfeitoRegra.Pontos).ToDictionary(r => r.Id, r => r.Familia);

    private IReadOnlyDictionary<string, string>? _familias;

    private void FecharResultado(int total, int segundos)
    {
        var n = ExplicacaoVerificacao.Numero(total);
        if (Achados.Count == 0)
        {
            ResumoTitulo = $"Nada encontrado em {n} arquivos";
            ResumoTexto = $"Levou {segundos} segundos. Nenhum vírus conhecido apareceu, o que não garante um PC 100% limpo.";
        }
        else
        {
            ResumoTitulo = Achados.Count == 1 ? "1 arquivo precisa da sua atenção" : $"{Achados.Count} arquivos precisam da sua atenção";
            ResumoTexto = $"Verificamos {n} arquivos em {segundos} segundos. O CataCarniça não apagou nada.";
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
        NaoLidosTexto = NaoLidos.Count == 0 ? null
            : NaoLidos.Count == 1 ? "1 arquivo não pôde ser lido (em uso ou sem permissão)."
            : $"{NaoLidos.Count} arquivos não puderam ser lidos (em uso ou sem permissão).";
    }

    [RelayCommand]
    private void Parar() => _cts?.Cancel();

    [RelayCommand]
    private Task ContinuarDeOndeParou() => VerificarListaAsync(Total);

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

            _main.AvisoGlobal = $"Download suspeito: {Path.GetFileName(caminho)}";
            await S.RegistrarAsync(TipoRegistro.Varredura, "Vigiar novos downloads", $"{Path.GetFileName(caminho)}: {ExplicacaoVerificacao.Etiqueta(r.Estado)}", r.Estado.ToString());
        });
    }
}
