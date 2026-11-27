namespace CataCarnica.Core.Reputation;

public enum EstadoReputacao
{
    Deteccoes,
    ZeroSinalizando,
    Desconhecido,
    CredencialInvalida,
    SemPermissao,
    LimiteAtingido,
    TempoEsgotado,
    Indisponivel,
    RespostaInvalida,
    SemChave,
    HashInvalido,
}

public sealed record ResultadoReputacao(
    string Provedor,
    string Sha256,
    EstadoReputacao Estado,
    string Mensagem,
    DateTimeOffset ConsultadoEm,
    int? Maliciosos = null,
    int? Suspeitos = null,
    int? NaoDetectados = null,
    int? Inofensivos = null,
    int? OutrosResultados = null,
    DateTimeOffset? DataAnalise = null,
    IReadOnlyList<string>? MotoresSinalizando = null,
    bool DoCache = false,
    DateTimeOffset? PausarAte = null)
{
    public int? TotalMotores => Maliciosos + Suspeitos + NaoDetectados + Inofensivos + OutrosResultados;

    public bool PodeIrParaCache => Estado is EstadoReputacao.Deteccoes or EstadoReputacao.ZeroSinalizando or EstadoReputacao.Desconhecido;

    public TimeSpan ValidadeCache => Estado == EstadoReputacao.Desconhecido ? TimeSpan.FromHours(6) : TimeSpan.FromHours(24);
}

public interface IProvedorReputacao
{
    string Nome { get; }

    /// <summary>Descrição exibida antes do consentimento: para onde vai o hash e o que sai da máquina.</summary>
    string DescricaoPrivacidade { get; }

    Task<ResultadoReputacao> ConsultarAsync(string sha256, CancellationToken ct);
}

/// <summary>Armazena a chave do usuário (DPAPI CurrentUser no Windows).</summary>
public interface IArmazenamentoChave
{
    bool Existe { get; }

    string? Ler();

    void Salvar(string chave);

    void Remover();
}
