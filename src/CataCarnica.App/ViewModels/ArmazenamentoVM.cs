using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Data;
using CataCarnica.Core.Common;
using CataCarnica.Core.History;
using CataCarnica.Core.Storage;
using CataCarnica.Windows.Sistema;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;

namespace CataCarnica.App.ViewModels;

public sealed partial class VolumeItemVM(VolumeInfo v) : ObservableObject
{
    public VolumeInfo Volume { get; } = v;

    [ObservableProperty]
    public partial bool Selecionado { get; set; }

    public string Nome => Volume.Nome;
    public double Ocupacao => (Volume.FracaoUsada ?? 0) * 100;
    public string Detalhe => Volume.Pronto
        ? $"{Formatos.Bytes(Volume.Usado)} usados · {Formatos.Bytes(Volume.LivreParaUsuario)} livres de {Formatos.Bytes(Volume.Capacidade)} · {Volume.SistemaArquivos} · {Volume.Tipo}"
        : $"{Volume.Tipo} · não está pronta";
}

public sealed partial class LinhaRankingVM(ItemRanking item, Recomendacao rec) : ObservableObject
{
    public ItemRanking Item { get; } = item;
    public Recomendacao Recomendacao { get; } = rec;
    public string Caminho => Item.Caminho;
    public string Unidade => Path.GetPathRoot(Item.Caminho) ?? "?";
    public string Tamanho => Formatos.Bytes(Item.TamanhoLogico);
    public string Alocado => Formatos.Bytes(Item.TamanhoAlocado);
    public long Bytes => Item.TamanhoAlocado ?? Item.TamanhoLogico;
    public string Modificado => Item.UltimaEscritaUtc == DateTime.MinValue ? "—" : Item.UltimaEscritaUtc.ToLocalTime().ToString("dd/MM/yyyy", Formatos.PtBr);
    public string Categoria => CataCarnica.Core.Storage.Recomendacao.Rotulo(Recomendacao.Categoria);
    public string Explicacao => $"{Recomendacao.Regra}: {Recomendacao.Evidencia}." + (Recomendacao.Efeito is { } e ? " " + e : string.Empty)
        + (Recomendacao.CustoRegeneracao is { } c ? " Custo: " + c : string.Empty) + (Recomendacao.RotaOficial is { } r ? " Rota oficial: " + r : string.Empty);
    public bool PodeSelecionar => Recomendacao.PermiteExclusao;
    public string Extensao => Item.EhPasta ? "(pasta)" : Path.GetExtension(Item.Caminho).ToLowerInvariant();

    [ObservableProperty]
    public partial bool Selecionado { get; set; }
}

public sealed partial class ArmazenamentoVM : PaginaVM
{
    private CancellationTokenSource? _cts;

    public ArmazenamentoVM(Servicos s)
        : base(s, "Análise detalhada do disco", "")
    {
        PastasView = CollectionViewSource.GetDefaultView(Pastas);
        ArquivosView = CollectionViewSource.GetDefaultView(Arquivos);
        PastasView.Filter = ArquivosView.Filter = Filtrar;
    }

    public override string Descricao => "Todas as pastas e arquivos grandes, com filtros e exclusão definitiva.";

    public ObservableCollection<VolumeItemVM> Volumes { get; } = [];
    public ObservableCollection<LinhaRankingVM> Pastas { get; } = [];
    public ObservableCollection<LinhaRankingVM> Arquivos { get; } = [];
    public ObservableCollection<string> Ignorados { get; } = [];
    public ObservableCollection<string> Bloqueados { get; } = [];
    public ObservableCollection<RegistroExclusao> ResultadoLimpeza { get; } = [];
    public ICollectionView PastasView { get; }
    public ICollectionView ArquivosView { get; }

    public IReadOnlyList<string> Categorias { get; } = ["Todas", "Candidato à limpeza", "Revisar antes", "Gerenciar no aplicativo de origem", "Protegido", "Sem recomendação"];

    [ObservableProperty]
    public partial string FiltroTexto { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string FiltroCategoria { get; set; } = "Todas";

    [ObservableProperty]
    public partial double FiltroMinimoMiB { get; set; }

    partial void OnFiltroTextoChanged(string value) => Refiltrar();
    partial void OnFiltroCategoriaChanged(string value) => Refiltrar();
    partial void OnFiltroMinimoMiBChanged(double value) => Refiltrar();

    [ObservableProperty]
    public partial string? PastaEspecifica { get; set; }

    [ObservableProperty]
    public partial string? Progresso { get; set; }

    [ObservableProperty]
    public partial string? ResumoAnalise { get; set; }

    [ObservableProperty]
    public partial PreviaExclusao? Previa { get; set; }

    [ObservableProperty]
    public partial string? ResumoLimpeza { get; set; }

    [ObservableProperty]
    public partial string ConfirmacaoDigitada { get; set; } = string.Empty;

    public string AvisoLixeira => "Enviar para a Lixeira é a ação padrão. Itens enviados à Lixeira continuam ocupando o mesmo disco até ela ser esvaziada; restaure pela Lixeira se precisar. A exclusão definitiva é uma ação separada.";

    private bool Filtrar(object o)
    {
        if (o is not LinhaRankingVM l)
        {
            return false;
        }

        return (string.IsNullOrWhiteSpace(FiltroTexto) || l.Caminho.Contains(FiltroTexto, StringComparison.OrdinalIgnoreCase))
            && (FiltroCategoria == "Todas" || l.Categoria == FiltroCategoria)
            && l.Bytes >= FiltroMinimoMiB * 1024 * 1024;
    }

    private void Refiltrar()
    {
        PastasView.Refresh();
        ArquivosView.Refresh();
    }

    public override Task AoEntrarAsync()
    {
        if (Volumes.Count == 0)
        {
            RecarregarVolumes();
        }

        return Task.CompletedTask;
    }

    [RelayCommand]
    private void RecarregarVolumes()
    {
        Volumes.Clear();
        foreach (var v in S.Volumes.Listar())
        {
            Volumes.Add(new VolumeItemVM(v));
        }
    }

    [RelayCommand]
    private void EscolherPasta()
    {
        var d = new OpenFolderDialog { Title = "Pasta para analisar" };
        if (d.ShowDialog() == true)
        {
            PastaEspecifica = d.FolderName;
        }
    }

    public async Task AnalisarVolumeAsync(string raiz)
    {
        RecarregarVolumes();
        foreach (var v in Volumes)
        {
            v.Selecionado = string.Equals(v.Volume.Raiz, raiz, StringComparison.OrdinalIgnoreCase);
        }

        PastaEspecifica = null;
        FiltroCategoria = "Todas";
        await Analisar();
    }

    [RelayCommand]
    private async Task Analisar()
    {
        var raizes = !string.IsNullOrWhiteSpace(PastaEspecifica)
            ? [PastaEspecifica!]
            : Volumes.Where(v => v.Selecionado && v.Volume.Pronto).Select(v => v.Volume.Raiz).ToList();
        if (raizes.Count == 0)
        {
            Informar("Marque uma ou mais unidades ou escolha uma pasta.");
            return;
        }

        await AnalisarRaizes(raizes);
    }

    [RelayCommand]
    private async Task EntrarNaPasta(LinhaRankingVM? l)
    {
        if (l?.Item.EhPasta == true)
        {
            PastaEspecifica = l.Caminho;
            await AnalisarRaizes([l.Caminho]);
        }
    }

    private async Task AnalisarRaizes(IReadOnlyList<string> raizes)
    {
        _cts = new CancellationTokenSource();
        Estado = EstadoAcao.EmAndamento;
        Pastas.Clear();
        Arquivos.Clear();
        Ignorados.Clear();
        Previa = null;
        var prog = new Progress<ProgressoAnalise>(p =>
            Progresso = $"{p.Arquivos:N0} arquivos · {p.Pastas:N0} pastas · {Formatos.Bytes(p.Bytes)} · {p.Ignorados} ignorados · {p.PastaAtual}");
        var analisador = new AnalisadorDisco(S.Enumerador);
        var r = await Task.Run(() => analisador.Analisar(raizes, prog, _cts.Token));
        var classificador = S.Classificador;
        var agora = DateTime.UtcNow;
        foreach (var p in r.MaioresPastas)
        {
            Pastas.Add(new LinhaRankingVM(p, classificador.Classificar(p.Caminho, true, p.Atributos, p.UltimaEscritaUtc, agora)));
        }

        foreach (var a in r.MaioresArquivos)
        {
            Arquivos.Add(new LinhaRankingVM(a, classificador.Classificar(a.Caminho, false, a.Atributos, a.UltimaEscritaUtc, agora)));
        }

        foreach (var i in r.Ignorados.Take(3000))
        {
            Ignorados.Add($"{i.Caminho} — {i.Motivo}");
        }

        Estado = r.Cancelada ? EstadoAcao.Cancelada : r.CoberturaParcial ? EstadoAcao.Parcial : EstadoAcao.Concluida;
        var alocado = r.TotalAlocado is { } ta ? $", {Formatos.Bytes(ta)} alocados" : " (tamanho alocado indisponível neste volume)";
        ResumoAnalise = $"Escopo examinado: {Formatos.Bytes(r.TotalLogico)} lógicos{alocado} em {r.Arquivos:N0} arquivos e {r.Pastas:N0} pastas; "
            + $"{r.Ignorados.Count} itens fora da análise; {r.HardLinksDeduplicados} hard links contados uma vez. Análise de {Formatos.DataHora(r.Em)}. "
            + (r.EstimativaIncerta ? "Estimativas de liberação são aproximadas (cobertura parcial, links ou alocado indisponível). " : string.Empty)
            + "O espaço livre do volume é medido pelo Windows; os totais acima medem só o escopo examinado.";
        Progresso = null;
        _cts.Dispose();
        _cts = null;
    }

    [RelayCommand]
    private void Cancelar() => _cts?.Cancel();

    [RelayCommand]
    private static void MostrarNoExplorador(LinhaRankingVM? l)
    {
        if (l is not null)
        {
            AbridorWindows.MostrarNoExplorador(l.Caminho);
        }
    }

    private List<AlvoExclusao> Selecao() =>
        Pastas.Concat(Arquivos).Where(l => l.Selecionado)
            .Select(l => new AlvoExclusao(l.Caminho, l.Item.EhPasta, l.Bytes, l.Item.Identidade, l.Recomendacao)).ToList();

    [RelayCommand]
    private void PreviaLixeira() => MontarPrevia(ModoExclusao.Lixeira);

    [RelayCommand]
    private void PreviaPermanente() => MontarPrevia(ModoExclusao.Permanente);

    private void MontarPrevia(ModoExclusao modo)
    {
        var sel = Selecao();
        if (sel.Count == 0)
        {
            Informar("A seleção está vazia. Marque os itens que você revisou.");
            return;
        }

        Previa = PlanejadorExclusao.Planejar(modo, sel, modo == ModoExclusao.Lixeira ? S.Reciclagem.VolumeElegivel : null);
        Bloqueados.Clear();
        foreach (var b in Previa.Bloqueados)
        {
            Bloqueados.Add($"{b.Caminho} — {b.Motivo}");
        }

        ConfirmacaoDigitada = string.Empty;
    }

    [RelayCommand]
    private void CancelarPrevia() => Previa = null;

    [RelayCommand]
    private async Task ConfirmarExclusao()
    {
        if (Previa is not { } p || p.Alvos.Count == 0)
        {
            return;
        }

        if (p.Modo == ModoExclusao.Permanente && !string.Equals(ConfirmacaoDigitada.Trim(), "EXCLUIR", StringComparison.Ordinal))
        {
            Informar("Para excluir definitivamente, digite EXCLUIR no campo de confirmação.");
            return;
        }

        var texto = p.Modo == ModoExclusao.Lixeira
            ? $"Enviar {p.Alvos.Count} itens ({Formatos.Bytes(p.BytesEstimados)}) para a Lixeira?\n\n{p.Consequencia}"
            : $"EXCLUIR DEFINITIVAMENTE {p.Alvos.Count} itens ({Formatos.Bytes(p.BytesEstimados)})?\n\n{p.Consequencia}\n\nCaminhos:\n" + string.Join("\n", p.Alvos.Take(15).Select(a => a.Caminho)) + (p.Alvos.Count > 15 ? "\n…" : string.Empty);
        if (!Confirmar(texto, "Confirmar exclusão", System.Windows.MessageBoxImage.Warning))
        {
            return;
        }

        _cts = new CancellationTokenSource();
        Estado = EstadoAcao.EmAndamento;
        Progresso = "Revalidando cada item e executando…";
        var rel = await S.Limpeza.ExecutarAsync(p, _cts.Token);
        ResultadoLimpeza.Clear();
        foreach (var i in rel.Itens)
        {
            ResultadoLimpeza.Add(i);
        }

        var saldos = string.Join("; ", p.Volumes.Select(v => $"{v}: {Formatos.Bytes(rel.LivreAntes.GetValueOrDefault(v))} → {Formatos.Bytes(rel.LivreDepois.GetValueOrDefault(v))} livres (saldo medido {Formatos.Bytes(rel.SaldoMedido(v))})"));
        ResumoLimpeza = $"Enviados à Lixeira: {Formatos.Bytes(rel.BytesParaLixeira)} (continuam no disco até esvaziar a Lixeira). Excluídos definitivamente: {Formatos.Bytes(rel.BytesExcluidos)}. {saldos}."
            + (rel.HouveExclusaoPermanenteInesperada ? " ATENÇÃO: o Windows excluiu itens sem passar pela Lixeira (veja a lista)." : string.Empty);
        var falhas = rel.Itens.Count(i => i.Resultado is ResultadoExclusaoItem.Falha or ResultadoExclusaoItem.MudouDesdeAnalise or ResultadoExclusaoItem.Ignorado or ResultadoExclusaoItem.Cancelado);
        Estado = falhas == 0 ? EstadoAcao.Concluida : EstadoAcao.Parcial;
        Progresso = null;
        Previa = null;
        _cts.Dispose();
        _cts = null;
        await S.RegistrarAsync(TipoRegistro.Limpeza, p.Modo == ModoExclusao.Lixeira ? "Envio à Lixeira" : "Exclusão definitiva", ResumoLimpeza, Estado.ToString(),
            new() { ["itens"] = rel.Itens.Count.ToString(Formatos.PtBr), ["falhas"] = falhas.ToString(Formatos.PtBr) });
        foreach (var l in Pastas.Concat(Arquivos))
        {
            l.Selecionado = false;
        }

        RecarregarVolumes();
    }

    /// <summary>Teste T-R1 com fixture descartável em %TEMP%: confirma no Windows que o envio à Lixeira funciona.</summary>
    [RelayCommand]
    private async Task ValidarLixeira()
    {
        var pasta = Path.Combine(Path.GetTempPath(), "CataCarnica-fx-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(pasta);
        var arq = Path.Combine(pasta, "teste-lixeira-catacarnica.txt");
        await File.WriteAllTextAsync(arq, "Arquivo descartável do teste de Lixeira do CataCarniça.");
        var id = S.Enumerador.LerIdentidade(arq);
        var r = await S.Reciclagem.EnviarAsync([new AlvoExclusao(arq, false, 64, id, new Recomendacao(CategoriaLimpeza.CandidatoLimpeza, "Teste", "Fixture descartável"))], CancellationToken.None);
        var item = r.Count > 0 ? r[0] : null;
        try
        {
            Directory.Delete(pasta, recursive: false);
        }
        catch (IOException)
        {
        }

        Informar(item?.Resultado == ResultadoExclusaoItem.EnviadoParaLixeira
            ? "Teste concluído: o arquivo descartável foi para a Lixeira (pode apagá-lo de lá)."
            : $"O teste não confirmou o envio à Lixeira: {item?.Resultado} — {item?.Detalhe}. Não use a ação Lixeira até investigar.",
            item?.Resultado == ResultadoExclusaoItem.EnviadoParaLixeira ? System.Windows.MessageBoxImage.Information : System.Windows.MessageBoxImage.Warning);
    }
}
