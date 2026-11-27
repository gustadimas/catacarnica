using System.Collections.ObjectModel;
using System.Diagnostics;
using CataCarnica.Core.Common;
using CataCarnica.Core.History;
using CataCarnica.Windows.Seguranca;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;

namespace CataCarnica.App.ViewModels;

public sealed record LinhaDependencia(string Nome, string Estado, string Detalhe);

public sealed partial class ConfiguracoesVM : PaginaVM
{
    public ConfiguracoesVM(Servicos s)
        : base(s, "Configurações", "")
    {
    }

    public override string Descricao => "Histórico, privacidade e chave do VirusTotal.";

    public ObservableCollection<EntradaHistorico> Historico { get; } = [];

    public ObservableCollection<LinhaDependencia> Dependencias { get; } = [];

    [ObservableProperty]
    public partial string? PastaClamAv { get; set; }

    [ObservableProperty]
    public partial bool ReputacaoAtivada { get; set; }

    [ObservableProperty]
    public partial bool Consentimento { get; set; }

    [ObservableProperty]
    public partial int RetencaoDias { get; set; }

    [ObservableProperty]
    public partial bool PermitirRaizDeVolume { get; set; }

    [ObservableProperty]
    public partial int DiasTemporario { get; set; }

    [ObservableProperty]
    public partial string? EstadoChave { get; set; }

    public string PastaDados => S.Caminhos.Raiz;

    public string TextoPrivacidade => S.ProvedorReputacao.DescricaoPrivacidade;

    public string PoliticaDados =>
        "Tudo fica neste PC, em " + S.Caminhos.Raiz + ". O CataCarniça não tem telemetria, backend, serviço residente nem item de inicialização. " +
        "Arquivos escaneados, listas de disco, histórico de exclusão e relatórios importados nunca saem do PC. A única saída de rede opcional é a consulta de reputação por SHA-256 e o freshclam quando você pede.";

    public string Consumo => $"{S.Reputacao.UsadasHoje} de {S.Reputacao.LimiteDiario} consultas usadas hoje (UTC); limite local de 1 consulta a cada 15 s.";

    public override async Task AoEntrarAsync()
    {
        var c = S.Configuracoes;
        PastaClamAv = c.PastaClamAv;
        ReputacaoAtivada = c.ReputacaoAtivada;
        Consentimento = c.ConsentimentoReputacao;
        RetencaoDias = c.RetencaoHistoricoDias;
        PermitirRaizDeVolume = c.PermitirRaizDeVolume;
        DiasTemporario = c.DiasTemporario;
        EstadoChave = S.Chave.Existe ? "Chave salva (protegida com DPAPI da sua conta)." : "Nenhuma chave salva.";
        OnPropertyChanged(nameof(Consumo));
        await RecarregarHistorico();
        await VerificarDependencias();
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
    private async Task VerificarDependencias()
    {
        Dependencias.Clear();
        S.RecarregarMotor();
        var m = await S.MotorClamAv.ObterEstadoAsync(CancellationToken.None);
        Dependencias.Add(new("ClamAV (clamscan)", m.Disponivel ? "Disponível" : "Indisponível", m.Disponivel ? $"{m.Versao} em {S.ClamAv?.Pasta}. {m.Mensagem}" : m.Mensagem));
        var mp = LeitorDefender.LocalizarMpCmdRun();
        Dependencias.Add(new("Microsoft Defender (MpCmdRun)", mp is null ? "Não encontrado" : "Encontrado", mp ?? "Segunda opinião local indisponível."));
        Dependencias.Add(new("VirusTotal (opcional)", S.Chave.Existe && Consentimento && ReputacaoAtivada ? "Configurado" : "Desligado", Consumo));
        Dependencias.Add(new("PresentMon (opcional)", "Importação de CSV", "A captura ativa não faz parte desta versão; importe o CSV gerado pelo PresentMon."));
        Dependencias.Add(new("Sensores ao vivo", "Fora desta versão", "Sem driver próprio; importe relatórios do HWMonitor ou CPU-Z."));
    }

    [RelayCommand]
    private void EscolherPastaClamAv()
    {
        var d = new OpenFolderDialog { Title = "Pasta onde está o clamscan.exe (instalação oficial do ClamAV)" };
        if (d.ShowDialog() == true)
        {
            PastaClamAv = d.FolderName;
        }
    }

    [RelayCommand]
    private async Task Salvar()
    {
        if (ReputacaoAtivada && !Consentimento)
        {
            Informar("Para ativar a consulta de reputação, marque que leu e aceita o aviso de privacidade.");
            return;
        }

        await S.SalvarConfiguracoesAsync(S.Configuracoes with
        {
            PastaClamAv = string.IsNullOrWhiteSpace(PastaClamAv) ? null : PastaClamAv,
            ReputacaoAtivada = ReputacaoAtivada,
            ConsentimentoReputacao = Consentimento,
            RetencaoHistoricoDias = Math.Clamp(RetencaoDias, 1, 3650),
            PermitirRaizDeVolume = PermitirRaizDeVolume,
            DiasTemporario = Math.Clamp(DiasTemporario, 1, 365),
        });
        S.RecarregarMotor();
        Mensagem = "Configurações salvas.";
        await VerificarDependencias();
    }

    public void SalvarChave(string chave)
    {
        if (string.IsNullOrWhiteSpace(chave))
        {
            return;
        }

        S.Chave.Salvar(chave);
        S.Reputacao.RedefinirCredencial();
        EstadoChave = "Chave salva (protegida com DPAPI da sua conta).";
    }

    [RelayCommand]
    private void RemoverChave()
    {
        S.Chave.Remover();
        EstadoChave = "Chave removida.";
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
