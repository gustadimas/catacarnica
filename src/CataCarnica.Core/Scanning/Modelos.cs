namespace CataCarnica.Core.Scanning;

/// <summary>Estado por item exigido pela especificação (Fase 2, item 4).</summary>
public enum EstadoItem
{
    DeteccaoLocal,
    SemDeteccaoLocal,
    Ignorado,
    Falha,
    Inconclusivo,
}

public static class EstadoItemTexto
{
    public static string Rotulo(EstadoItem e) => e switch
    {
        EstadoItem.DeteccaoLocal => "Detecção local",
        EstadoItem.SemDeteccaoLocal => "Sem detecção local",
        EstadoItem.Ignorado => "Ignorado",
        EstadoItem.Falha => "Falha",
        EstadoItem.Inconclusivo => "Inconclusivo",
        _ => e.ToString(),
    };
}

public sealed record ResultadoItem(
    string Caminho,
    EstadoItem Estado,
    string Motor,
    string? VersaoMotor,
    string? VersaoBase,
    DateTimeOffset Em,
    string? Motivo = null,
    string? Assinatura = null);

public enum EstadoBase
{
    Ausente,
    Desatualizada,
    Aviso,
    Atualizada,
    IdadeIndisponivel,
}

public sealed record EstadoMotor(
    string Motor,
    bool Disponivel,
    string? Versao,
    string? VersaoBase,
    DateTimeOffset? DataBase,
    EstadoBase EstadoBase,
    string Mensagem)
{
    public static EstadoMotor Indisponivel(string motor, string mensagem) =>
        new(motor, false, null, null, null, EstadoBase.Ausente, mensagem);
}

/// <summary>Motor local de varredura (somente detecção; nunca remove, move ou copia).</summary>
public interface IMotorVarredura
{
    string Nome { get; }

    Task<EstadoMotor> ObterEstadoAsync(CancellationToken ct);

    /// <summary>Varre a lista de arquivos já enumerados e filtrados pelo app.</summary>
    Task<ResultadoMotor> VarrerAsync(IReadOnlyList<string> arquivos, IProgress<ResultadoItem>? progresso, CancellationToken ct);
}

public sealed record ResultadoMotor(
    IReadOnlyList<ResultadoItem> Itens,
    bool Cancelado,
    bool ScannerConfirmadoParado,
    string? FalhaGlobal,
    int? CodigoSaida,
    IReadOnlyList<string> LinhasNaoReconhecidas);
