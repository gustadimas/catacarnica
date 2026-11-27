using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Data;
using CataCarnica.Core.Common;
using CataCarnica.Core.Hashing;
using CataCarnica.Core.History;
using CataCarnica.Core.Reputation;
using CataCarnica.Core.Scanning;
using CataCarnica.Core.Scanning.ClamAv;
using CataCarnica.Windows.Seguranca;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;

namespace CataCarnica.App.ViewModels;

public sealed partial class ItemVarreduraVM(string caminho) : ObservableObject
{
    public string Caminho { get; } = caminho;

    public string Nome => Path.GetFileName(Caminho);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EstadoTexto))]
    public partial EstadoItem? Estado { get; set; }

    [ObservableProperty]
    public partial string? Motivo { get; set; }

    [ObservableProperty]
    public partial string? Assinatura { get; set; }

    [ObservableProperty]
    public partial string? Motor { get; set; }

    [ObservableProperty]
    public partial string? Sha256 { get; set; }

    [ObservableProperty]
    public partial string? Reputacao { get; set; }

    [ObservableProperty]
    public partial string? SegundaOpiniao { get; set; }

    [ObservableProperty]
    public partial DateTimeOffset? Em { get; set; }

    [ObservableProperty]
    public partial string? PorMotor { get; set; }

    public IReadOnlyList<AchadoMotor> Achados { get; private set; } = [];

    public bool PodeIrParaQuarentena => Estado is EstadoItem.DeteccaoLocal or EstadoItem.Suspeito or EstadoItem.Inconclusivo && Sha256 is not null;

    public string EstadoTexto => Estado is { } e ? EstadoItemTexto.Rotulo(e) : Sha256 is null ? "Aguardando" : "Somente hash calculado";

    public void Aplicar(ResultadoItem r)
    {
        Estado = r.Estado;
        Motivo = r.Motivo;
        Assinatura = r.Assinatura;
        Motor = $"{r.Motor} {r.VersaoMotor} · base {r.VersaoBase ?? "?"}";
        Em = r.Em;
        if (r.Sha256 is not null)
        {
            Sha256 = r.Sha256;
        }

        Achados = r.PorMotor ?? [];
        PorMotor = Achados.Count == 0 ? null : string.Join(Environment.NewLine, Achados.Select(a => "• " + a));
        OnPropertyChanged(nameof(PodeIrParaQuarentena));
    }
}

public sealed partial class VarreduraVM : PaginaVM
{
    private CancellationTokenSource? _cts;

    public VarreduraVM(Servicos s)
        : base(s, "Verificação avançada", "")
    {
        ItensView = CollectionViewSource.GetDefaultView(Itens);
        ItensView.Filter = o => Filtro == "Todos" || (o is ItemVarreduraVM i && i.EstadoTexto == Filtro);
    }

    public override string Descricao => "Escolher motor, listas de vírus conhecidos, AMSI e quarentena.";

    public ObservableCollection<string> Alvos { get; } = [];

    public ObservableCollection<ItemVarreduraVM> Itens { get; } = [];

    public ObservableCollection<string> Ignorados { get; } = [];

    public ICollectionView ItensView { get; }

    public IReadOnlyList<string> Filtros { get; } =
        ["Todos", "Detecção local", "Suspeito (heurística)", "Sem detecção local", "Ignorado", "Falha", "Inconclusivo", "Somente hash calculado"];

    [ObservableProperty]
    public partial string Filtro { get; set; } = "Todos";

    partial void OnFiltroChanged(string value) => ItensView.Refresh();

    [ObservableProperty]
    public partial ItemVarreduraVM? Selecionado { get; set; }

    [ObservableProperty]
    public partial string? MotorTexto { get; set; }

    [ObservableProperty]
    public partial string? BaseTexto { get; set; }

    [ObservableProperty]
    public partial bool MotorDisponivel { get; set; }

    [ObservableProperty]
    public partial string? Escopo { get; set; }

    [ObservableProperty]
    public partial string? Progresso { get; set; }

    [ObservableProperty]
    public partial bool ProgressoIndeterminado { get; set; }

    [ObservableProperty]
    public partial string? Resumo { get; set; }

    [ObservableProperty]
    public partial bool EscopoAmpliado { get; set; }

    public static string AvisoAlcance => ResumoVarredura.AvisoAlcance;

    public string AvisoReputacao => S.ProvedorReputacao.DescricaoPrivacidade;

    public string ConsumoReputacao => $"Consumo hoje: {S.Reputacao.UsadasHoje} de {S.Reputacao.LimiteDiario} consultas (1 por item, cache de 24 h).";

    public override async Task AoEntrarAsync()
    {
        EscopoAmpliado = S.Configuracoes.PermitirRaizDeVolume;
        _carregandoConfig = true;
        MotorEscolhido = S.UsandoClamAv ? Motores[1] : Motores[0];
        AmsiAtivo = S.Configuracoes.AmsiAtivo;
        _carregandoConfig = false;
        AtualizarBases();
        AtualizarQuarentena();
        await AtualizarMotor();
    }

    [RelayCommand]
    private async Task AtualizarMotor()
    {
        S.RecarregarMotor();
        var e = await S.MotorAtivo.ObterEstadoAsync(CancellationToken.None);
        MotorDisponivel = e.Disponivel;
        if (!S.UsandoClamAv)
        {
            MotorTexto = $"CataCarniça {e.Versao} (motor próprio: hash conhecido, assinatura, heurística, regras{(S.Configuracoes.AmsiAtivo ? ", AMSI" : string.Empty)})";
            BaseTexto = e.Mensagem;
            return;
        }

        MotorTexto = e.Disponivel ? $"ClamAV {e.Versao} em {S.ClamAv?.Pasta}" : "ClamAV não encontrado neste PC";
        BaseTexto = e.EstadoBase switch
        {
            EstadoBase.Ausente => "Base de assinaturas ausente. ",
            EstadoBase.Desatualizada => "Base velha. ",
            EstadoBase.Aviso => "Base com alguns dias. ",
            EstadoBase.Atualizada => "Base atualizada. ",
            _ => "Idade da base não verificada. ",
        } + (e.VersaoBase is { } vb ? $"Versão {vb}, {Formatos.DataHora(e.DataBase)}. " : string.Empty) + e.Mensagem;
    }

    [RelayCommand]
    private void AdicionarArquivos()
    {
        var d = new OpenFileDialog { Multiselect = true, Title = "Escolha arquivos para verificar", CheckFileExists = true };
        if (d.ShowDialog() == true)
        {
            foreach (var f in d.FileNames)
            {
                if (!Alvos.Contains(f))
                {
                    Alvos.Add(f);
                }
            }
        }
    }

    [RelayCommand]
    private void AdicionarPasta()
    {
        var d = new OpenFolderDialog { Title = "Escolha uma pasta (comece por uma pasta pequena)", Multiselect = true };
        if (d.ShowDialog() == true)
        {
            foreach (var f in d.FolderNames)
            {
                if (!Alvos.Contains(f))
                {
                    Alvos.Add(f);
                }
            }
        }
    }

    [RelayCommand]
    private void LimparAlvos()
    {
        Alvos.Clear();
        Itens.Clear();
        Ignorados.Clear();
        Escopo = Resumo = Progresso = null;
        Estado = EstadoAcao.Ociosa;
    }

    [RelayCommand]
    private async Task Iniciar()
    {
        if (Alvos.Count == 0 || Ocupado)
        {
            return;
        }

        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        Estado = EstadoAcao.EmAndamento;
        Itens.Clear();
        Ignorados.Clear();
        Resumo = null;
        ProgressoIndeterminado = true;
        Progresso = "Enumerando o escopo…";
        var alvos = Alvos.ToList();
        var enumeracao = await Task.Run(() => EnumeradorAlvos.Enumerar(alvos, new LimitesEnumeracao(), EscopoAmpliado, ct), ct);
        foreach (var ig in enumeracao.Ignorados.Take(2000))
        {
            Ignorados.Add($"{ig.Caminho} — {ig.Motivo}");
        }

        Escopo = $"{enumeracao.Arquivos.Count} arquivos no escopo; {enumeracao.Ignorados.Count} itens ignorados" + (enumeracao.LimiteAtingido ? " (limite atingido)." : ".");
        var mapa = new Dictionary<string, ItemVarreduraVM>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in enumeracao.Arquivos)
        {
            var vm = new ItemVarreduraVM(a);
            mapa[a] = vm;
            Itens.Add(vm);
        }

        if (enumeracao.Cancelado)
        {
            Terminar(EstadoAcao.Cancelada, "Cancelado durante a enumeração.");
            return;
        }

        var motor = S.MotorAtivo;
        var estadoMotor = await motor.ObterEstadoAsync(ct);
        if (!estadoMotor.Disponivel)
        {
            await SomenteHashAsync(ct);
            return;
        }

        var feitos = 0;
        var total = enumeracao.Arquivos.Count;
        Progresso = S.UsandoClamAv ? $"Carregando a base do ClamAV (pode levar de 10 a 30 s)… 0 de {total} itens" : $"Analisando… 0 de {total} itens";
        var prog = new Progress<ResultadoItem>(r =>
        {
            if (mapa.TryGetValue(r.Caminho, out var vm))
            {
                vm.Aplicar(r);
            }

            feitos++;
            ProgressoIndeterminado = false;
            Progresso = $"{feitos} de {total} itens com resultado do motor";
        });
        var resultado = await Task.Run(() => motor.VarrerAsync(enumeracao.Arquivos, prog, ct), CancellationToken.None);
        foreach (var r in resultado.Itens)
        {
            if (mapa.TryGetValue(r.Caminho, out var vm))
            {
                vm.Aplicar(r);
            }
        }

        var resumo = ResumoVarredura.Calcular(motor.Nome, estadoMotor.Versao, estadoMotor.VersaoBase, estadoMotor.EstadoBase, total, enumeracao.Ignorados, resultado);
        S.UltimaVarredura = resumo;
        var parada = resultado.Cancelado
            ? (resultado.ScannerConfirmadoParado ? " O processo do scanner foi encerrado." : " Não foi possível confirmar que o scanner parou.")
            : string.Empty;
        Terminar(resumo.Estado, resumo.Frase + parada + (resultado.LinhasNaoReconhecidas.Count > 0 ? $" {resultado.LinhasNaoReconhecidas.Count} linhas do motor não reconhecidas." : string.Empty));
        await S.RegistrarAsync(TipoRegistro.Varredura, $"Varredura {motor.Nome} ({total} arquivos)", resumo.Frase, resumo.Estado.ToString(),
            new()
            {
                ["detecoes"] = resumo.Deteccoes.ToString(Formatos.PtBr),
                ["suspeitos"] = resumo.Suspeitos.ToString(Formatos.PtBr),
                ["ignorados"] = resumo.Ignorados.ToString(Formatos.PtBr),
                ["falhas"] = resumo.Falhas.ToString(Formatos.PtBr),
            });
    }

    private async Task SomenteHashAsync(CancellationToken ct)
    {
        var total = Itens.Count;
        var feitos = 0;
        ProgressoIndeterminado = false;
        foreach (var item in Itens.ToList())
        {
            if (ct.IsCancellationRequested)
            {
                break;
            }

            var r = await Task.Run(() => CalculadoraSha256.CalcularAsync(item.Caminho, null, ct), CancellationToken.None);
            item.Sha256 = r.Sha256Hex;
            item.Motivo = r.Valido ? "Motor local não conectado: apenas o SHA-256 foi calculado." : r.Motivo;
            item.Em = r.Em;
            item.Motor = "Nenhum motor";
            feitos++;
            Progresso = $"{feitos} de {total} hashes calculados";
        }

        Terminar(ct.IsCancellationRequested ? EstadoAcao.Cancelada : EstadoAcao.Parcial,
            "Somente hash calculado: o ClamAV não está instalado, então nenhum arquivo foi verificado por malware. Escolha o motor próprio do CataCarniça ou instale o ClamAV.");
    }

    private void Terminar(EstadoAcao estado, string resumo)
    {
        Estado = estado;
        Resumo = resumo;
        ProgressoIndeterminado = false;
        ItensView.Refresh();
        _cts?.Dispose();
        _cts = null;
    }

    [RelayCommand]
    private void Cancelar() => _cts?.Cancel();

    [RelayCommand]
    private async Task ConsultarReputacao()
    {
        var item = Selecionado;
        if (item is null)
        {
            Informar("Selecione um item na lista.");
            return;
        }

        if (!S.Configuracoes.ReputacaoAtivada || !S.Configuracoes.ConsentimentoReputacao || !S.Chave.Existe)
        {
            Informar("A consulta de reputação é opcional e está desligada. Ative-a em Histórico e configurações, aceite o aviso de privacidade e informe a sua chave do VirusTotal.");
            return;
        }

        if (!Confirmar($"Enviar ao VirusTotal somente o SHA-256 de \"{item.Nome}\"?\n\n{AvisoReputacao}\n\n{ConsumoReputacao}"))
        {
            return;
        }

        if (item.Sha256 is null)
        {
            var h = await Task.Run(() => CalculadoraSha256.CalcularAsync(item.Caminho, null, CancellationToken.None));
            if (!h.Valido)
            {
                item.Reputacao = "Hash indisponível: " + h.Motivo;
                return;
            }

            item.Sha256 = h.Sha256Hex;
        }

        var r = await S.Reputacao.ConsultarAsync(item.Sha256!, CancellationToken.None);
        item.Reputacao = $"{r.Provedor}: {r.Mensagem}" + (r.DoCache ? " (cache local)" : string.Empty)
            + (r.MotoresSinalizando is { Count: > 0 } m ? " Motores: " + string.Join("; ", m) : string.Empty);
        OnPropertyChanged(nameof(ConsumoReputacao));
        await S.SalvarEstadoAsync();
        await S.RegistrarAsync(TipoRegistro.Reputacao, "Consulta de reputação", r.Mensagem, r.Estado.ToString());
    }

    [RelayCommand]
    private async Task SegundaOpiniaoDefender()
    {
        var item = Selecionado;
        if (item is null)
        {
            Informar("Selecione um item na lista.");
            return;
        }

        var mp = LeitorDefender.LocalizarMpCmdRun();
        if (mp is null)
        {
            Informar("MpCmdRun.exe não foi encontrado: o Microsoft Defender não está presente neste Windows.");
            return;
        }

        if (!Confirmar($"Pedir ao Microsoft Defender uma análise somente leitura de \"{item.Nome}\"?\n\nComando: MpCmdRun -Scan -ScanType 3 -File <item> -DisableRemediation\nEsta análise ignora exclusões, não remove nada e o resultado só aparece aqui (não no histórico do Defender). Pode exigir administrador."))
        {
            return;
        }

        item.SegundaOpiniao = "Analisando com o Defender…";
        var motor = new MotorDefender(mp, S.Executor);
        var r = await motor.VarrerAsync([item.Caminho], null, CancellationToken.None);
        var ri = r.Itens[0];
        item.SegundaOpiniao = $"{EstadoItemTexto.Rotulo(ri.Estado)}" + (ri.Assinatura is { } a ? $": {a}" : string.Empty) + (ri.Motivo is { } m ? $" — {m}" : string.Empty);
    }

    [RelayCommand]
    private async Task AtualizarBase()
    {
        if (!Confirmar("Executar o freshclam uma vez para baixar a base oficial do ClamAV?\n\nO download vai para a pasta do CataCarniça (%LocalAppData%). Envia ao CDN do ClamAV o IP e a versão do motor. No máximo uma tentativa por hora."))
        {
            return;
        }

        Estado = EstadoAcao.EmAndamento;
        ProgressoIndeterminado = true;
        Progresso = "Atualizando a base com o freshclam…";
        var r = await AtualizadorFreshclam.AtualizarAsync(S.ClamAv, S.Caminhos.ClamAvBase, S.Caminhos.ClamAvConfig, S.Configuracoes.UltimaTentativaFreshclam,
            S.Executor, RelogioSistema.Instancia, CancellationToken.None);
        if (r.Estado is not (EstadoAtualizacao.IntervaloMinimo or EstadoAtualizacao.Indisponivel))
        {
            await S.SalvarConfiguracoesAsync(S.Configuracoes with { UltimaTentativaFreshclam = DateTimeOffset.Now });
        }

        ProgressoIndeterminado = false;
        Progresso = null;
        Estado = r.Estado is EstadoAtualizacao.Atualizada or EstadoAtualizacao.JaEstavaAtualizada ? EstadoAcao.Concluida : EstadoAcao.Erro;
        Mensagem = r.Mensagem;
        await AtualizarMotor();
    }
}
