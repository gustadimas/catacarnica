using System.Collections.ObjectModel;
using System.Text;
using System.Windows;
using CataCarnica.Core.Common;
using CataCarnica.Core.History;
using CataCarnica.Core.Scanning;
using CataCarnica.Core.Scanning.Proprio;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;

namespace CataCarnica.App.ViewModels;

public sealed record LinhaBaseVM(string Fonte, string Estado, string Detalhe);

/// <summary>Parte da tela de Varredura ligada ao motor próprio: bases de hashes, AMSI, monitor e quarentena.</summary>
public sealed partial class VarreduraVM
{
    private bool _carregandoConfig;

    public IReadOnlyList<string> Motores { get; } = ["CataCarniça (motor próprio)", "ClamAV (programa externo, se instalado)"];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UsandoMotorProprio), nameof(UsandoClamAv))]
    public partial string? MotorEscolhido { get; set; }

    public bool UsandoClamAv => !UsandoMotorProprio;

    async partial void OnMotorEscolhidoChanged(string? value)
    {
        if (_carregandoConfig || value is null)
        {
            return;
        }

        var nome = value.StartsWith("ClamAV", StringComparison.Ordinal) ? "ClamAV" : "CataCarniça";
        if (nome != S.Configuracoes.MotorPreferido)
        {
            await S.SalvarConfiguracoesAsync(S.Configuracoes with { MotorPreferido = nome });
            await AtualizarMotor();
        }
    }

    public bool UsandoMotorProprio => MotorEscolhido?.StartsWith("CataCarniça", StringComparison.Ordinal) ?? true;

    public static string AvisoMotorProprio =>
        "Verificação local com motores próprios: compara com listas públicas de malware conhecido (baixadas por você), regras próprias e sinais heurísticos. " +
        "Não é um antivírus comercial: sem nuvem, sem emulação, sem proteção residente (fechou o app, parou) e sem remoção automática. " +
        "\"Sem detecção local\" não quer dizer \"limpo\".";

    public ObservableCollection<LinhaBaseVM> Bases { get; } = [];

    [ObservableProperty]
    public partial string? ChaveMalwareBazaar { get; set; }

    public bool TemChaveMalwareBazaar => S.ChaveMalwareBazaar.Existe;

    public static string AvisoMalwareBazaar =>
        "A lista do MalwareBazaar (abuse.ch) é gratuita para uso pessoal, não comercial, e exige uma Auth-Key da sua conta. " +
        "O download envia à abuse.ch o seu IP e a chave. A lista recente cobre as últimas 48 h; para a lista completa, baixe o arquivo no site e use \"Importar lista completa…\".";

    public static string RotaMalwareBazaar => ClienteMalwareBazaar.PaginaExport;

    [ObservableProperty]
    public partial bool AmsiAtivo { get; set; }

    async partial void OnAmsiAtivoChanged(bool value)
    {
        if (_carregandoConfig || value == S.Configuracoes.AmsiAtivo)
        {
            return;
        }

        if (value && !Confirmar("Ligar o AMSI?\n\nScripts, atalhos e macros também serão entregues ao antivírus instalado no Windows (normalmente o Microsoft Defender), que pode enviar conteúdo à nuvem dele conforme as configurações dele. Arquivos executáveis não são enviados ao AMSI."))
        {
            _carregandoConfig = true;
            AmsiAtivo = false;
            _carregandoConfig = false;
            return;
        }

        await S.SalvarConfiguracoesAsync(S.Configuracoes with { AmsiAtivo = value });
        await AtualizarMotor();
        Mensagem = S.EstadoAmsi;
    }

    // ---------- Bases de hashes ----------
    private void AtualizarBases()
    {
        Bases.Clear();
        foreach (var e in S.Bases.Estados(DateTimeOffset.Now))
        {
            var estado = e.Existe ? e.Estado switch
            {
                EstadoBase.Desatualizada => "Desatualizada (mais de 7 dias)",
                EstadoBase.Aviso => "Com alguns dias",
                _ => "Em dia",
            } : "Ausente";
            Bases.Add(new LinhaBaseVM(e.Fonte, estado, e.Mensagem));
        }

        foreach (var p in S.ProblemasBases)
        {
            Bases.Add(new LinhaBaseVM("Problema", "Ignorada", p));
        }

        OnPropertyChanged(nameof(TemChaveMalwareBazaar));
    }

    [RelayCommand]
    private void SalvarChaveMalwareBazaar()
    {
        if (string.IsNullOrWhiteSpace(ChaveMalwareBazaar))
        {
            Informar("Cole a Auth-Key da sua conta abuse.ch.");
            return;
        }

        S.ChaveMalwareBazaar.Salvar(ChaveMalwareBazaar);
        ChaveMalwareBazaar = null;
        OnPropertyChanged(nameof(TemChaveMalwareBazaar));
        Mensagem = "Chave salva com proteção do Windows (DPAPI), só para a sua conta neste PC.";
    }

    [RelayCommand]
    private void RemoverChaveMalwareBazaar()
    {
        S.ChaveMalwareBazaar.Remover();
        OnPropertyChanged(nameof(TemChaveMalwareBazaar));
        Mensagem = "Chave do MalwareBazaar removida.";
    }

    [RelayCommand]
    private async Task BaixarListaRecente()
    {
        var chave = S.ChaveMalwareBazaar.Ler();
        if (chave is null)
        {
            Informar("Salve primeiro a sua Auth-Key do abuse.ch.");
            return;
        }

        if (!Confirmar("Baixar agora a lista recente (48 h) de SHA-256 do MalwareBazaar?\n\n" + AvisoMalwareBazaar))
        {
            return;
        }

        Estado = EstadoAcao.EmAndamento;
        Progresso = "Baixando a lista do MalwareBazaar…";
        using var cliente = new ClienteMalwareBazaar();
        var r = await cliente.BaixarRecentesAsync(chave, S.Configuracoes.UltimoDownloadMalwareBazaar, DateTimeOffset.Now, CancellationToken.None);
        if (r.Sucesso || !r.Mensagem.Contains("menos de 24 h", StringComparison.Ordinal))
        {
            await S.SalvarConfiguracoesAsync(S.Configuracoes with { UltimoDownloadMalwareBazaar = DateTimeOffset.Now });
        }

        if (r.Sucesso)
        {
            try
            {
                var lista = r.Lista!;
                var msg = await Task.Run(() => S.Bases.Importar(ColecaoBasesHashes.FonteMalwareBazaar, lista, r.DataFonte ?? DateTimeOffset.Now, DateTimeOffset.Now, substituir: false));
                Mensagem = msg;
                Estado = EstadoAcao.Concluida;
                await S.RegistrarAsync(TipoRegistro.Varredura, "Lista MalwareBazaar atualizada", msg, "Concluída");
            }
            catch (Exception ex) when (ex is FormatoBaseException or IOException or UnauthorizedAccessException)
            {
                Mensagem = "Falha ao gravar a base: " + ex.Message;
                Estado = EstadoAcao.Erro;
            }
        }
        else
        {
            Mensagem = r.Mensagem;
            Estado = EstadoAcao.Erro;
        }

        Progresso = null;
        S.RecarregarBases();
        AtualizarBases();
        await AtualizarMotor();
    }

    [RelayCommand]
    private Task ImportarListaCompleta() => ImportarLista(ColecaoBasesHashes.FonteMalwareBazaar, substituir: true,
        "Escolha o export completo do MalwareBazaar (SHA-256, .txt, .csv ou .zip)");

    [RelayCommand]
    private Task ImportarListaPessoal() => ImportarLista(ColecaoBasesHashes.FonteUsuario, substituir: false,
        "Escolha uma lista de SHA-256 (uma por linha, .txt/.csv/.zip)");

    private async Task ImportarLista(string fonte, bool substituir, string titulo)
    {
        var d = new OpenFileDialog { Title = titulo, Filter = "Listas de hashes (*.txt;*.csv;*.zip)|*.txt;*.csv;*.zip|Todos os arquivos|*.*" };
        if (d.ShowDialog() != true)
        {
            return;
        }

        Estado = EstadoAcao.EmAndamento;
        Progresso = "Lendo e ordenando a lista…";
        try
        {
            var caminho = d.FileName;
            var msg = await Task.Run(() =>
            {
                var lista = LeitorListaHashes.LerArquivo(caminho);
                return S.Bases.Importar(fonte, lista, File.GetLastWriteTimeUtc(caminho), DateTimeOffset.Now, substituir);
            });
            Mensagem = msg;
            Estado = EstadoAcao.Concluida;
            await S.RegistrarAsync(TipoRegistro.Varredura, $"Lista importada ({fonte})", msg, "Concluída");
        }
        catch (Exception ex) when (ex is FormatoBaseException or IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Mensagem = ex.Message;
            Estado = EstadoAcao.Erro;
        }

        Progresso = null;
        S.RecarregarBases();
        AtualizarBases();
        await AtualizarMotor();
    }

    // ---------- Monitor ----------
    [ObservableProperty]
    public partial bool MonitorAtivo { get; set; }

    public ObservableCollection<string> EventosMonitor { get; } = [];

    public static string AvisoMonitor =>
        "Verifica arquivos novos em Downloads e na Área de Trabalho assim que terminam de ser gravados, só enquanto o CataCarniça estiver aberto. " +
        "Não é proteção residente: fechou o app, o monitoramento para. Nada é bloqueado, movido ou apagado sozinho.";

    partial void OnMonitorAtivoChanged(bool value)
    {
        S.Monitor?.Dispose();
        S.Monitor = null;
        if (!value)
        {
            Adicionar("Monitoramento desligado.");
            return;
        }

        var pastas = new[]
        {
            new PastaMonitorada(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"), false),
            new PastaMonitorada(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), false),
        };
        var m = new MonitorPastas(pastas, AoArquivoNovoAsync);
        m.Aviso += t => Application.Current?.Dispatcher.InvokeAsync(() => Adicionar(t));
        m.Iniciar();
        S.Monitor = m;
        Adicionar("Monitorando: " + string.Join("; ", m.Pastas));
    }

    private void Adicionar(string texto)
    {
        EventosMonitor.Insert(0, $"{DateTime.Now:HH:mm:ss} {texto}");
        while (EventosMonitor.Count > 200)
        {
            EventosMonitor.RemoveAt(EventosMonitor.Count - 1);
        }
    }

    private async Task AoArquivoNovoAsync(string caminho, CancellationToken ct)
    {
        var r = await Task.Run(() => S.MotorProprio.Analisar(caminho, ct), ct).ConfigureAwait(false);
        var disp = Application.Current?.Dispatcher;
        if (disp is null)
        {
            return;
        }

        await disp.InvokeAsync(async () =>
        {
            var vm = new ItemVarreduraVM(caminho);
            vm.Aplicar(r);
            Itens.Insert(0, vm);
            Adicionar($"{Path.GetFileName(caminho)}: {EstadoItemTexto.Rotulo(r.Estado)}");
            if (r.Estado is EstadoItem.DeteccaoLocal or EstadoItem.Suspeito)
            {
                Selecionado = vm;
                await S.RegistrarAsync(TipoRegistro.Varredura, "Monitor: arquivo novo sinalizado", $"{Path.GetFileName(caminho)} — {EstadoItemTexto.Rotulo(r.Estado)}", r.Estado.ToString());
                Informar($"Arquivo novo sinalizado pelo monitor:\n\n{caminho}\n\n{EstadoItemTexto.Rotulo(r.Estado)}: {r.Motivo}\n\nNada foi feito com o arquivo. Veja os detalhes na aba Varredura.",
                    MessageBoxImage.Warning);
            }
        });
    }

    // ---------- Quarentena ----------
    public ObservableCollection<ItemQuarentena> ItensQuarentena { get; } = [];

    [ObservableProperty]
    public partial ItemQuarentena? QuarentenaSelecionado { get; set; }

    private void AtualizarQuarentena()
    {
        ItensQuarentena.Clear();
        foreach (var i in S.Quarentena.Listar())
        {
            ItensQuarentena.Add(i);
        }
    }

    [RelayCommand]
    private async Task MoverParaQuarentena()
    {
        var item = Selecionado;
        if (item is null || !item.PodeIrParaQuarentena)
        {
            Informar("Selecione um item com detecção, suspeita ou resultado inconclusivo (e com SHA-256 calculado).");
            return;
        }

        if (!Confirmar($"Mover \"{item.Nome}\" para a quarentena?\n\nMotivo: {item.Motivo}\n\nO arquivo é cifrado numa pasta do CataCarniça e o original é apagado. Você pode restaurá-lo depois. " +
            "Se for um programa em uso, feche-o antes (o CataCarniça nunca encerra processos).", icone: MessageBoxImage.Warning))
        {
            return;
        }

        var r = await Task.Run(() => S.Quarentena.Mover(item.Caminho, item.Sha256!, item.Motor ?? "CataCarniça", item.Motivo ?? string.Empty));
        Mensagem = r.Mensagem;
        if (r.Sucesso)
        {
            Itens.Remove(item);
            await S.RegistrarAsync(TipoRegistro.Varredura, "Quarentena", $"{item.Nome} — {r.Mensagem}", "Concluída", new() { ["sha256"] = item.Sha256! });
        }

        AtualizarQuarentena();
    }

    [RelayCommand]
    private async Task RestaurarDaQuarentena()
    {
        var q = QuarentenaSelecionado;
        if (q is null)
        {
            Informar("Selecione um item da quarentena.");
            return;
        }

        if (!Confirmar($"Restaurar \"{q.Nome}\" para {Path.GetDirectoryName(q.CaminhoOriginal)}?\n\nEle foi para a quarentena por: {q.Motivo}\n\nSó restaure se tiver certeza de que é seguro.", icone: MessageBoxImage.Warning))
        {
            return;
        }

        var r = await Task.Run(() => S.Quarentena.Restaurar(q.Id));
        Mensagem = r.Mensagem;
        if (r.Sucesso)
        {
            await S.RegistrarAsync(TipoRegistro.Varredura, "Restaurado da quarentena", r.Mensagem, "Concluída", new() { ["sha256"] = q.Sha256 });
        }

        AtualizarQuarentena();
    }

    [RelayCommand]
    private async Task ExcluirDaQuarentena()
    {
        var q = QuarentenaSelecionado;
        if (q is null)
        {
            Informar("Selecione um item da quarentena.");
            return;
        }

        if (!Confirmar($"Excluir definitivamente \"{q.Nome}\" da quarentena?", icone: MessageBoxImage.Warning)
            || !Confirmar("Tem certeza? Depois disso não será possível restaurar.", icone: MessageBoxImage.Warning))
        {
            return;
        }

        var r = S.Quarentena.Excluir(q.Id);
        Mensagem = r.Mensagem;
        await S.RegistrarAsync(TipoRegistro.Varredura, "Excluído da quarentena", q.Nome, r.Sucesso ? "Concluída" : "Erro", new() { ["sha256"] = q.Sha256 });
        AtualizarQuarentena();
    }

    /// <summary>Relatório para segunda opinião: nome, tamanho, hash e motores, sem caminho completo nem nome de usuário.</summary>
    [RelayCommand]
    private void CopiarRelatorio()
    {
        var item = Selecionado;
        if (item is null)
        {
            Informar("Selecione um item na lista.");
            return;
        }

        var sb = new StringBuilder();
        sb.AppendLine("Relatório do CataCarniça (verificação local)");
        sb.AppendLine($"Arquivo: {item.Nome}");
        if (File.Exists(item.Caminho))
        {
            sb.AppendLine($"Tamanho: {new FileInfo(item.Caminho).Length} bytes");
        }

        sb.AppendLine($"SHA-256: {item.Sha256 ?? "não calculado"}");
        sb.AppendLine($"Estado: {item.EstadoTexto}");
        sb.AppendLine($"Motor: {item.Motor}");
        foreach (var a in item.Achados)
        {
            sb.AppendLine("- " + a);
        }

        if (item.Sha256 is { } h)
        {
            sb.AppendLine($"MalwareBazaar: https://bazaar.abuse.ch/sample/{h}/");
        }

        Clipboard.SetText(sb.ToString());
        Mensagem = "Relatório copiado (sem caminho completo nem nome de usuário).";
    }
}
