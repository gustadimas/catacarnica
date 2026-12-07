using System.Collections.ObjectModel;
using System.Diagnostics;
using CataCarnica.Core.History;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CataCarnica.App.ViewModels;

/// <summary>
/// Configurações enxutas (07/12): só o histórico e os dados locais. Saíram a chave do VirusTotal (vem embutida),
/// o consentimento de reputação, as dependências e as opções da Verificação avançada e do Armazenamento antigo.
/// </summary>
public sealed partial class ConfiguracoesVM : PaginaVM
{
    public ConfiguracoesVM(Servicos s)
        : base(s, "Configurações", "")
    {
    }

    public override string Descricao => "Histórico do que o app fez e onde ficam os dados.";

    public ObservableCollection<EntradaHistorico> Historico { get; } = [];

    [ObservableProperty]
    public partial int RetencaoDias { get; set; }

    public string PoliticaDados =>
        "Tudo fica neste PC, em " + S.Caminhos.Raiz + ". Não há telemetria nem servidor do app. " +
        "O que sai pela internet: a pergunta ao GitHub se há versão nova e a lista de vírus conhecidos (só downloads); " +
        "e, para programas que o app não reconhece, o SHA-256 do arquivo vai ao VirusTotal. O arquivo em si nunca sai do PC.";

    public override async Task AoEntrarAsync()
    {
        RetencaoDias = S.Configuracoes.RetencaoHistoricoDias;
        await RecarregarHistorico();
    }

    private async Task RecarregarHistorico()
    {
        var h = await S.Repositorio.CarregarHistoricoAsync(S.Configuracoes.RetencaoHistoricoDias);
        Historico.Clear();
        foreach (var e in h.Entradas.Take(300))
        {
            Historico.Add(e);
        }
    }

    [RelayCommand]
    private async Task Salvar()
    {
        await S.SalvarConfiguracoesAsync(S.Configuracoes with { RetencaoHistoricoDias = Math.Clamp(RetencaoDias, 1, 3650) });
        Mensagem = "Configurações salvas.";
        await RecarregarHistorico();
    }

    [RelayCommand]
    private async Task LimparHistorico()
    {
        if (!Confirmar("Apagar o histórico local e o cache de reputação? Isso não afeta arquivos nem o Windows."))
        {
            return;
        }

        await S.Repositorio.LimparHistoricoAsync();
        S.Reputacao.LimparCache();
        await RecarregarHistorico();
        Mensagem = "Histórico local apagado.";
    }

    [RelayCommand]
    private void AbrirPastaDados()
    {
        var explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        using var _ = Process.Start(new ProcessStartInfo(explorer) { ArgumentList = { S.Caminhos.Raiz }, UseShellExecute = false });
    }
}
