using System.Collections.ObjectModel;
using System.Diagnostics;
using CataCarnica.Core.Common;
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
    public ConfiguracoesVM(Servicos s, MainViewModel main)
        : base(s, "Configurações", "")
    {
        Main = main;
    }

    public override string Descricao => "Atualizações, histórico do que o app fez e onde ficam os dados.";

    /// <summary>Atualizações (verificar, atualizar) moram no MainViewModel: a faixa do topo e o menu do ícone usam o mesmo estado.</summary>
    public MainViewModel Main { get; }

    public string VersaoTexto => $"Versão {MainViewModel.VersaoAtual.ToString(3)}";

    /// <summary>Cópias do app fora de Arquivos de Programas (só apagadas com o clique do Dev).</summary>
    public ObservableCollection<string> CopiasAntigas { get; } = [];

    [RelayCommand]
    private void ApagarCopia(string? caminho)
    {
        if (caminho is null || !Confirmar($"Apagar a cópia antiga do app?\n\n{caminho}\n\nO CataCarniça instalado continua funcionando."))
        {
            return;
        }

        try
        {
            File.Delete(caminho);
            CopiasAntigas.Remove(caminho);
            RegistroApp.Info("Cópia antiga do app apagada (pedido seu): " + caminho);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Informar("Não deu para apagar agora: " + ex.Message + "\n\nSe ela estiver aberta, feche e tente de novo.");
        }
    }

    [RelayCommand]
    private static void Desinstalar()
    {
        var exe = CataCarnica.Windows.Sistema.Instalacao.Exe;
        if (!File.Exists(exe))
        {
            return;
        }

        using var _ = Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false, Arguments = CataCarnica.Windows.Sistema.Instalador.ArgumentoDesinstalar });
    }

    public ObservableCollection<EntradaHistorico> Historico { get; } = [];

    [ObservableProperty]
    public partial int RetencaoDias { get; set; }

    public string PoliticaDados =>
        "Tudo fica neste PC, em " + S.Caminhos.Raiz + ". Não há telemetria nem servidor do app. " +
        "O que passa pela internet: a consulta ao GitHub para saber se tem versão nova, o download da lista de vírus conhecidos " +
        "e, para programas que o app não reconhece, a impressão digital (SHA-256) do arquivo, enviada ao VirusTotal. " +
        "A medição de ping só manda pacotes de teste aos servidores dos jogos, e a busca por drivers opcionais é feita pelo próprio Windows Update. " +
        "O arquivo em si nunca sai do PC.";

    public override async Task AoEntrarAsync()
    {
        RetencaoDias = S.Configuracoes.RetencaoHistoricoDias;
        await RecarregarHistorico();
        if (!S.Demo)
        {
            var copias = await Task.Run(CataCarnica.Windows.Sistema.Instalador.CopiasAntigas);
            CopiasAntigas.Clear();
            foreach (var c in copias)
            {
                CopiasAntigas.Add(c);
            }
        }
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
        if (!Confirmar("Apagar o histórico do app e a memória do que o VirusTotal já respondeu? Seus arquivos e o Windows não mudam."))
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
