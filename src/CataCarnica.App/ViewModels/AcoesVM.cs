using System.Collections.ObjectModel;
using CataCarnica.Core.Actions;
using CataCarnica.Core.Common;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CataCarnica.App.ViewModels;

public sealed partial class AcoesVM : PaginaVM
{
    private RegistroAcao? _ultimaAplicada;
    private PlanoEnergia? _anterior;

    public AcoesVM(Servicos s)
        : base(s, "Ajustes rápidos", "")
    {
    }

    public override string Descricao => "Plano de energia e atalhos para telas do Windows.";

    public ObservableCollection<PlanoEnergia> Planos { get; } = [];

    public ObservableCollection<RegistroAcao> Registros { get; } = [];

    [ObservableProperty]
    public partial PlanoEnergia? Atual { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Proposta))]
    public partial PlanoEnergia? Destino { get; set; }

    [ObservableProperty]
    public partial bool PodeReverter { get; set; }

    public string? Proposta => Atual is null || Destino is null || Destino.Guid == Atual.Guid
        ? null
        : $"Alvo: plano de energia ativo. Valor atual: \"{Atual.Nome}\". Novo valor: \"{Destino.Nome}\". " +
          "Consequência: muda consumo, temperatura e desempenho deste PC. Retorno: voltar ao plano anterior pelo botão Reverter (o GUID anterior fica registrado). " +
          "Permissão: conta comum (políticas de empresa podem bloquear). O resultado vale só para este PC; compare com captura A/B na aba Jogos.";

    public static string TextoReparo => RotasWindows.TextoReparoDismSfc;

    public override async Task AoEntrarAsync()
    {
        if (Planos.Count == 0)
        {
            await Ler();
        }

        var h = await S.Repositorio.CarregarHistoricoAsync(S.Configuracoes.RetencaoHistoricoDias);
        Registros.Clear();
        foreach (var a in h.Acoes.Take(50))
        {
            Registros.Add(a);
        }
    }

    [RelayCommand]
    private async Task Ler()
    {
        Estado = EstadoAcao.EmAndamento;
        var (planos, erro) = await S.PlanoEnergia.ListarAsync(CancellationToken.None);
        Planos.Clear();
        foreach (var p in planos)
        {
            Planos.Add(p);
        }

        Atual = planos.FirstOrDefault(p => p.Ativo);
        Destino = null;
        Estado = erro is null ? EstadoAcao.Concluida : EstadoAcao.Indisponivel;
        Mensagem = erro ?? $"Plano ativo lido agora: {Atual?.Nome ?? "não identificado"}.";
    }

    [RelayCommand]
    private async Task Aplicar()
    {
        if (Atual is null || Destino is null || Destino.Guid == Atual.Guid)
        {
            return;
        }

        if (!Confirmar("Aplicar esta mudança?\n\n" + Proposta))
        {
            return;
        }

        var r = await S.PlanoEnergia.AlternarAsync(Atual, Destino, false, CancellationToken.None);
        await Registrar(r);
        if (r.Estado == EstadoAcaoMaquina.Aplicada)
        {
            _anterior = Atual;
            _ultimaAplicada = r;
            PodeReverter = true;
        }

        await Ler();
    }

    [RelayCommand]
    private async Task Reverter()
    {
        if (_anterior is null || _ultimaAplicada is null)
        {
            return;
        }

        var (planos, _) = await S.PlanoEnergia.ListarAsync(CancellationToken.None);
        var atual = planos.FirstOrDefault(p => p.Ativo);
        if (atual is null)
        {
            Mensagem = "Não foi possível ler o plano ativo antes de reverter.";
            return;
        }

        var r = await S.PlanoEnergia.AlternarAsync(atual, _anterior, true, CancellationToken.None);
        await Registrar(r);
        if (r.Estado == EstadoAcaoMaquina.Revertida)
        {
            PodeReverter = false;
        }

        await Ler();
    }

    private async Task Registrar(RegistroAcao r)
    {
        Registros.Insert(0, r);
        Mensagem = $"{r.Acao}: {r.Estado}. Antes: {r.ValorAnterior}; relido: {r.ValorRelido ?? "—"}. {r.Detalhe}";
        await S.Repositorio.RegistrarAcaoAsync(r, S.Configuracoes.RetencaoHistoricoDias);
    }
}
