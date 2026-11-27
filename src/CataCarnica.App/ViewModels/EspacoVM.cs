using System.Collections.ObjectModel;
using CataCarnica.Core.Common;
using CataCarnica.Core.History;
using CataCarnica.Core.Simples;
using CataCarnica.Core.Storage;
using CataCarnica.Windows.Sistema;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CataCarnica.App.ViewModels;

public sealed record DiscoVM(string Nome, string Detalhe, double Ocupacao, bool QuaseCheio);

public sealed record PastaGrandeVM(string Nome, string Tamanho, string Caminho);

public enum FaseEspaco
{
    Antes,
    Analisando,
    Resultado,
}

/// <summary>
/// Espaço em disco: barras por disco, o que dá para apagar sem risco (vai para a Lixeira) e as pastas que mais pesam.
/// A análise detalhada, com filtros e exclusão definitiva, continua em "Mais ferramentas".
/// </summary>
public sealed partial class EspacoVM : PaginaVM
{
    private readonly MainViewModel _main;
    private CancellationTokenSource? _cts;
    private List<(ItemRanking Item, Recomendacao Rec)> _seguros = [];

    public EspacoVM(Servicos s, MainViewModel main)
        : base(s, "Espaço em disco", "\uEDA2")
    {
        _main = main;
    }

    private static string RaizSistema => Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";

    public static string Letra => RaizSistema.TrimEnd('\\', ':');

    public ObservableCollection<DiscoVM> Discos { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EmAntes), nameof(EmAnalisando), nameof(EmResultado))]
    public partial FaseEspaco Fase { get; set; } = FaseEspaco.Antes;

    public bool EmAntes => Fase == FaseEspaco.Antes;
    public bool EmAnalisando => Fase == FaseEspaco.Analisando;
    public bool EmResultado => Fase == FaseEspaco.Resultado;

    [ObservableProperty] public partial string CartaoTitulo { get; set; } = "Ver o que ocupa o disco";
    [ObservableProperty] public partial string? ProgressoTexto { get; set; }

    // Resultado
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TemSeguro), nameof(NadaSeguro))]
    public partial string? SeguroTexto { get; set; }

    [ObservableProperty] public partial string? SeguroTamanho { get; set; }

    public bool TemSeguro => SeguroTexto is not null;

    public bool NadaSeguro => SeguroTexto is null && Fase == FaseEspaco.Resultado;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TemRevisar))]
    public partial string? RevisarTexto { get; set; }

    [ObservableProperty] public partial string? RevisarTamanho { get; set; }

    public bool TemRevisar => RevisarTexto is not null;

    public ObservableCollection<PastaGrandeVM> Pastas { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TemLixeiraFeita))]
    public partial string? LixeiraTitulo { get; set; }

    [ObservableProperty] public partial string? LixeiraTexto { get; set; }

    public bool TemLixeiraFeita => LixeiraTitulo is not null;

    public ObservableCollection<string> AvisosItens { get; } = [];

    public override Task AoEntrarAsync()
    {
        CarregarDiscos();
        return Task.CompletedTask;
    }

    private void CarregarDiscos()
    {
        Discos.Clear();
        foreach (var v in S.Volumes.Listar().Where(v => v.Pronto && v.Capacidade > 0))
        {
            var cheio = v.FracaoUsada >= 0.9;
            Discos.Add(new DiscoVM(
                (string.IsNullOrWhiteSpace(v.Rotulo) ? "Disco" : v.Rotulo) + " (" + v.Raiz.TrimEnd('\\') + ")",
                $"sobram {Formatos.Bytes(v.LivreParaUsuario)} de {Formatos.Bytes(v.Capacidade)}",
                (v.FracaoUsada ?? 0) * 100,
                cheio));
        }

        var sistema = S.Volumes.Listar().FirstOrDefault(v => string.Equals(v.Raiz, RaizSistema, StringComparison.OrdinalIgnoreCase));
        CartaoTitulo = sistema?.FracaoUsada >= 0.9 ? $"O disco {Letra} está quase cheio" : $"Ver o que ocupa o disco {Letra}";
    }

    [RelayCommand]
    private async Task Analisar()
    {
        if (Fase == FaseEspaco.Analisando)
        {
            return;
        }

        _cts = new CancellationTokenSource();
        Fase = FaseEspaco.Analisando;
        LixeiraTitulo = null;
        AvisosItens.Clear();
        ProgressoTexto = "Começando…";
        var prog = new Progress<ProgressoAnalise>(p => ProgressoTexto = $"{ExplicacaoVerificacao.Numero(p.Pastas)} pastas olhadas");
        var analisador = new AnalisadorDisco(S.Enumerador);
        var r = await Task.Run(() => analisador.Analisar([RaizSistema], prog, _cts.Token));
        _cts.Dispose();
        _cts = null;
        if (r.Cancelada && r.MaioresPastas.Count == 0)
        {
            Fase = FaseEspaco.Antes;
            return;
        }

        var cls = S.Classificador;
        var agora = DateTime.UtcNow;
        var itens = r.MaioresPastas.Concat(r.MaioresArquivos)
            .Select(i => (i, cls.Classificar(i.Caminho, i.EhPasta, i.Atributos, i.UltimaEscritaUtc, agora)))
            .ToList();
        _seguros = [.. ResumoEspaco.SeguroParaApagar(itens)];
        var revisar = ResumoEspaco.RevisarAntes(itens);
        var bytesSeguro = _seguros.Sum(i => i.Item.TamanhoLogico);
        SeguroTexto = _seguros.Count == 0 ? null : $"Arquivos temporários e restos antigos ({ExplicacaoVerificacao.Numero(_seguros.Count)} itens)";
        SeguroTamanho = Formatos.Bytes(bytesSeguro);
        RevisarTexto = revisar.Count == 0 ? null : $"Coisas para revisar antes de apagar ({ExplicacaoVerificacao.Numero(revisar.Count)} itens)";
        RevisarTamanho = Formatos.Bytes(revisar.Sum(i => i.Item.TamanhoLogico));
        var perfil = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        Pastas.Clear();
        foreach (var p in ResumoEspaco.PastasQueMaisOcupam(r.MaioresPastas))
        {
            Pastas.Add(new PastaGrandeVM(ResumoEspaco.Amigavel(p.Caminho, perfil), Formatos.Bytes(p.TamanhoLogico), p.Caminho));
        }

        Fase = FaseEspaco.Resultado;
        OnPropertyChanged(nameof(NadaSeguro));
    }

    [RelayCommand]
    private void Parar() => _cts?.Cancel();

    [RelayCommand]
    private async Task MandarParaLixeira()
    {
        if (_seguros.Count == 0)
        {
            return;
        }

        var alvos = _seguros.Select(i => new AlvoExclusao(i.Item.Caminho, i.Item.EhPasta, i.Item.TamanhoLogico, i.Item.Identidade, i.Rec)).ToList();
        var previa = PlanejadorExclusao.Planejar(ModoExclusao.Lixeira, alvos, S.Reciclagem.VolumeElegivel);
        if (previa.Alvos.Count == 0)
        {
            AvisosItens.Clear();
            foreach (var b in previa.Bloqueados)
            {
                AvisosItens.Add($"{Path.GetFileName(b.Caminho)}: {b.Motivo}");
            }

            return;
        }

        if (!Confirmar($"Mandar {Formatos.Bytes(previa.BytesEstimados)} de arquivos temporários para a Lixeira?\n\nDá para restaurar pela Lixeira. O espaço só volta quando você esvaziar a Lixeira."))
        {
            return;
        }

        Estado = EstadoAcao.EmAndamento;
        var rel = await S.Limpeza.ExecutarAsync(previa, CancellationToken.None);
        Estado = EstadoAcao.Ociosa;
        AvisosItens.Clear();
        var mudou = rel.Itens.Count(i => i.Resultado == ResultadoExclusaoItem.MudouDesdeAnalise);
        if (mudou > 0)
        {
            AvisosItens.Add(mudou == 1 ? "1 arquivo mudou desde a análise e foi mantido." : $"{mudou} arquivos mudaram desde a análise e foram mantidos.");
        }

        foreach (var f in rel.Itens.Where(i => i.Resultado == ResultadoExclusaoItem.Falha).Take(5))
        {
            AvisosItens.Add($"Sem permissão ou em uso: \"{Path.GetFileName(f.Caminho)}\". Foi mantido.");
        }

        foreach (var b in previa.Bloqueados.Take(5))
        {
            AvisosItens.Add($"\"{Path.GetFileName(b.Caminho)}\" foi mantido: {b.Motivo}");
        }

        LixeiraTitulo = $"{Formatos.Bytes(rel.BytesParaLixeira)} foram para a Lixeira";
        LixeiraTexto = "Dá para restaurar pela Lixeira. O espaço só volta quando você esvaziar a Lixeira.";
        SeguroTexto = null;
        _seguros = [];
        OnPropertyChanged(nameof(NadaSeguro));
        CarregarDiscos();
        await S.RegistrarAsync(TipoRegistro.Limpeza, "Liberar espaço (Lixeira)", LixeiraTitulo, "Concluída");
    }

    [RelayCommand]
    private async Task Revisar()
    {
        _main.IrPara(_main.Armazenamento);
        await _main.Armazenamento.AnalisarVolumeAsync(RaizSistema);
        _main.Armazenamento.FiltroCategoria = "Revisar antes";
    }

    [RelayCommand]
    private static void AbrirPasta(PastaGrandeVM? p)
    {
        if (p is not null)
        {
            AbridorWindows.MostrarNoExplorador(p.Caminho);
        }
    }

    [RelayCommand]
    private void AnaliseDetalhada() => _main.IrPara(_main.Armazenamento);
}
