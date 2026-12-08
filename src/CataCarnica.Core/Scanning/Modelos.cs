namespace CataCarnica.Core.Scanning;

/// <summary>Estado por item exigido pela especificação (Fase 2, item 4).</summary>
public enum EstadoItem
{
    DeteccaoLocal,
    SemDeteccaoLocal,
    Ignorado,
    Falha,
    Inconclusivo,

    /// <summary>Só a heurística do motor próprio: características comuns em malware, sem confirmação.</summary>
    Suspeito,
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
        EstadoItem.Suspeito => "Suspeito (heurística)",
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
    string? Assinatura = null,
    string? Sha256 = null,
    IReadOnlyList<AchadoMotor>? PorMotor = null);

public enum VereditoMotor
{
    Detectado,
    Suspeito,
    Atencao,
    SemAchado,
    Permitido,
    NaoAplicavel,
    Ignorado,
    Indisponivel,
    Falha,
}

/// <summary>Resultado de um motor interno do motor próprio (hash, assinatura, heurística, regras, AMSI).</summary>
public sealed record AchadoMotor(string Motor, VereditoMotor Veredito, int Pontos, IReadOnlyList<string> Motivos)
{
    public string VereditoTexto => Veredito switch
    {
        VereditoMotor.Detectado => "Detectado",
        VereditoMotor.Suspeito => "Suspeito",
        VereditoMotor.Atencao => "Atenção",
        VereditoMotor.SemAchado => "Sem achado",
        VereditoMotor.Permitido => "Permitido",
        VereditoMotor.NaoAplicavel => "Não se aplica",
        VereditoMotor.Ignorado => "Ignorado",
        VereditoMotor.Indisponivel => "Indisponível",
        _ => "Falha",
    };

    public override string ToString() =>
        $"{Motor}: {VereditoTexto}" + (Pontos > 0 ? $" ({Pontos} pts)" : string.Empty) + (Motivos.Count > 0 ? " · " + string.Join(" ", Motivos) : string.Empty);
}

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
