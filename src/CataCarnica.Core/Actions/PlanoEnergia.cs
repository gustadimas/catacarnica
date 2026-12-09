using System.Text.RegularExpressions;
using CataCarnica.Core.Common;

namespace CataCarnica.Core.Actions;

public sealed record PlanoEnergia(Guid Guid, string Nome, bool Ativo);

public enum EstadoAcaoMaquina
{
    Proposta,
    Aplicada,
    Revertida,
    Conflito,
    Falhou,
    PermissaoNegada,
    Cancelada,
}

/// <summary>Registro de ação: alvo, valor anterior, valor novo, consequência, retorno e resultado da releitura.</summary>
public sealed record RegistroAcao(
    string Acao,
    string Alvo,
    string ValorAnterior,
    string ValorProposto,
    string? ValorRelido,
    EstadoAcaoMaquina Estado,
    string Consequencia,
    string? PlanoRetorno,
    bool ExigeElevacao,
    DateTimeOffset Em,
    string? Detalhe = null);

/// <summary>
/// Alterna entre planos de energia já existentes via powercfg (comando fixo, GUID validado).
/// Fluxo: ler estado → propor → aplicar → reler → comparar → registrar. Reversível pelo GUID anterior.
/// </summary>
public sealed partial class ServicoPlanoEnergia
{
    [GeneratedRegex(@"(?<guid>[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})\s+\((?<nome>[^)]*)\)(?<ativo>\s*\*)?", RegexOptions.CultureInvariant)]
    private static partial Regex ReEsquema();

    private readonly IExecutorProcesso _executor;
    private readonly string _powercfg;
    private readonly IRelogio _relogio;

    public ServicoPlanoEnergia(IExecutorProcesso executor, string caminhoPowercfg, IRelogio? relogio = null)
    {
        _executor = executor ?? throw new ArgumentNullException(nameof(executor));
        _powercfg = caminhoPowercfg;
        _relogio = relogio ?? RelogioSistema.Instancia;
    }

    public static IReadOnlyList<PlanoEnergia> InterpretarLista(IEnumerable<string> linhas)
    {
        ArgumentNullException.ThrowIfNull(linhas);
        var planos = new List<PlanoEnergia>();
        foreach (var l in linhas)
        {
            var m = ReEsquema().Match(l);
            if (m.Success && Guid.TryParse(m.Groups["guid"].Value, out var g))
            {
                planos.Add(new PlanoEnergia(g, m.Groups["nome"].Value.Trim(), m.Groups["ativo"].Success));
            }
        }

        return planos;
    }

    public static Guid? InterpretarAtivo(IEnumerable<string> linhas)
    {
        var lista = InterpretarLista(linhas);
        return lista.Count > 0 ? lista[0].Guid : null;
    }

    public async Task<(IReadOnlyList<PlanoEnergia> Planos, string? Erro)> ListarAsync(CancellationToken ct)
    {
        var r = await _executor.ExecutarAsync(new PedidoProcesso(_powercfg, ["/list"], TimeSpan.FromSeconds(15)), ct);
        if (r.Fim != FimProcesso.Encerrou || r.CodigoSaida != 0)
        {
            return ([], r.MensagemFalha ?? string.Join(" ", r.LinhasErro.Concat(r.LinhasSaida).Take(3)));
        }

        var planos = InterpretarLista(r.LinhasSaida);
        return (planos, planos.Count == 0 ? "Nenhum plano reconhecido na saída do powercfg." : null);
    }

    public async Task<Guid?> LerAtivoAsync(CancellationToken ct)
    {
        var r = await _executor.ExecutarAsync(new PedidoProcesso(_powercfg, ["/getactivescheme"], TimeSpan.FromSeconds(15)), ct);
        return r.Fim == FimProcesso.Encerrou && r.CodigoSaida == 0 ? InterpretarAtivo(r.LinhasSaida) : null;
    }

    /// <summary>Ativa um plano existente e confirma pela releitura.</summary>
    public async Task<bool> AtivarAsync(Guid plano, CancellationToken ct)
    {
        var r = await _executor.ExecutarAsync(new PedidoProcesso(_powercfg, ["/setactive", plano.ToString("D")], TimeSpan.FromSeconds(15)), ct);
        return r.Fim == FimProcesso.Encerrou && await LerAtivoAsync(CancellationToken.None) == plano;
    }

    /// <summary>Aplica o plano destino se o ativo ainda for o "esperado" (lido na proposta); senão informa conflito.</summary>
    public async Task<RegistroAcao> AlternarAsync(PlanoEnergia esperadoAtual, PlanoEnergia destino, bool ehReversao, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(esperadoAtual);
        ArgumentNullException.ThrowIfNull(destino);
        var acao = ehReversao ? "Voltar ao plano de energia anterior" : "Alternar plano de energia";
        var consequencia = "Muda o plano de energia ativo do Windows para este usuário. Pode alterar consumo, temperatura e desempenho.";
        var retorno = $"Voltar para \"{esperadoAtual.Nome}\" ({esperadoAtual.Guid}).";

        var (planos, erro) = await ListarAsync(ct);
        if (erro is not null || planos.All(p => p.Guid != destino.Guid))
        {
            return new(acao, destino.Nome, esperadoAtual.Nome, destino.Nome, null, EstadoAcaoMaquina.Falhou, consequencia, retorno, false, _relogio.Agora,
                erro ?? "Esse plano de energia não existe mais.");
        }

        var atual = await LerAtivoAsync(ct);
        if (atual != esperadoAtual.Guid)
        {
            var nomeAtual = planos.FirstOrDefault(p => p.Guid == atual)?.Nome ?? atual?.ToString() ?? "desconhecido";
            return new(acao, destino.Nome, esperadoAtual.Nome, destino.Nome, nomeAtual, EstadoAcaoMaquina.Conflito, consequencia, retorno, false, _relogio.Agora,
                $"O plano ativo mudou fora do app (agora: {nomeAtual}). Recarregue antes de aplicar.");
        }

        var r = await _executor.ExecutarAsync(new PedidoProcesso(_powercfg, ["/setactive", destino.Guid.ToString("D")], TimeSpan.FromSeconds(15)), ct);
        if (r.Fim == FimProcesso.Cancelado)
        {
            return new(acao, destino.Nome, esperadoAtual.Nome, destino.Nome, null, EstadoAcaoMaquina.Cancelada, consequencia, retorno, false, _relogio.Agora);
        }

        var relido = await LerAtivoAsync(CancellationToken.None);
        var nomeRelido = planos.FirstOrDefault(p => p.Guid == relido)?.Nome ?? relido?.ToString();
        var negado = r.LinhasSaida.Concat(r.LinhasErro).Any(l => l.Contains("acesso", StringComparison.OrdinalIgnoreCase) || l.Contains("access", StringComparison.OrdinalIgnoreCase));
        var estado = relido == destino.Guid
            ? (ehReversao ? EstadoAcaoMaquina.Revertida : EstadoAcaoMaquina.Aplicada)
            : negado ? EstadoAcaoMaquina.PermissaoNegada : EstadoAcaoMaquina.Falhou;
        return new(acao, destino.Nome, esperadoAtual.Nome, destino.Nome, nomeRelido, estado, consequencia, retorno, false, _relogio.Agora,
            estado is EstadoAcaoMaquina.Aplicada or EstadoAcaoMaquina.Revertida ? "Releitura confirma o novo plano ativo." : "A releitura não confirma a mudança. " + string.Join(" ", r.LinhasErro.Take(2)));
    }
}

/// <summary>Rotas oficiais do Windows abertas pelo app (somente navegação, nenhuma alteração).</summary>
public static class RotasWindows
{
    public const string Armazenamento = "ms-settings:storagesense";
    public const string RecomendacoesLimpeza = "ms-settings:storagerecommendations";
    public const string Graficos = "ms-settings:display-advancedgraphics";
    public const string AppsInicializacao = "ms-settings:startupapps";
    public const string SegurancaWindows = "windowsdefender://threat";
    public const string HistoricoProtecao = "windowsdefender://history";
    public const string WindowsUpdate = "ms-settings:windowsupdate";
    public const string EnergiaBateria = "ms-settings:powersleep";
    public const string SafetyScanner = "https://learn.microsoft.com/defender-endpoint/safety-scanner-download";
    public const string EsetOnline = "https://www.eset.com/us/home/online-scanner/";
    public const string ReparoSfc = "https://support.microsoft.com/windows/using-system-file-checker-in-windows";
    public const string GuiaRemocaoMalware = "https://support.microsoft.com/defender/troubleshoot-problems-with-detecting-and-removing-malware";
    public const string IsolamentoNucleo = "windowsdefender://coreisolation";
    public const string DriverNvidia = "https://www.nvidia.com/Download/index.aspx";
    public const string DriverAmd = "https://www.amd.com/en/support/download/drivers.html";
    public const string DesempenhoWindows = "SystemPropertiesPerformance.exe";
    public const string ChaveAbuse = "https://auth.abuse.ch/";
    public const string ChaveVirusTotal = "https://www.virustotal.com/gui/join-us";
    public const string DriversOpcionais = "ms-settings:windowsupdate-optionalupdates";
    public const string Notificacoes = "ms-settings:notifications";
    public const string AssistenteFoco = "ms-settings:quiethours";
    public const string RestauracaoSistema = "rstrui.exe";
    public const string ProtecaoSistema = "SystemPropertiesProtection.exe";

    private static readonly HashSet<string> Permitidas = new(StringComparer.OrdinalIgnoreCase)
    {
        Armazenamento, RecomendacoesLimpeza, Graficos, AppsInicializacao, SegurancaWindows, HistoricoProtecao, WindowsUpdate, EnergiaBateria,
        SafetyScanner, EsetOnline, ReparoSfc, GuiaRemocaoMalware, IsolamentoNucleo, DriverNvidia, DriverAmd, DesempenhoWindows,
        ChaveAbuse, ChaveVirusTotal, DriversOpcionais, Notificacoes, AssistenteFoco,
        RestauracaoSistema, ProtecaoSistema,
    };

    /// <summary>Só URIs fixas desta lista podem ser abertas.</summary>
    public static bool EhPermitida(string uri) => Permitidas.Contains(uri);

    public const string TextoReparoDismSfc =
        "Para conferir e consertar os arquivos do Windows (DISM e SFC), use Mais ferramentas › Consertar o Windows › Arquivos do Windows corrompidos.";
}

/// <summary>Planos de energia para a otimização de jogos, pelo powercfg.</summary>
public sealed class PlanosPowercfg(ServicoPlanoEnergia servico) : CataCarnica.Core.Otimizacao.IPlanosEnergia
{
    public async Task<(IReadOnlyList<PlanoEnergia> Planos, Guid? Ativo)> LerAsync(CancellationToken ct)
    {
        var (planos, _) = await servico.ListarAsync(ct);
        var ativo = planos.FirstOrDefault(p => p.Ativo)?.Guid ?? await servico.LerAtivoAsync(ct);
        return (planos, ativo);
    }

    public Task<bool> AtivarAsync(Guid plano, CancellationToken ct) => servico.AtivarAsync(plano, ct);
}
