namespace CataCarnica.Core.Common;

/// <summary>Estado único por ação, usado em todas as telas.</summary>
public enum EstadoAcao
{
    Ociosa,
    EmAndamento,
    Concluida,
    Parcial,
    Cancelada,
    Indisponivel,
    Erro,
}

/// <summary>Disponibilidade de um dado coletado. Valor ausente nunca vira zero.</summary>
public enum Disponibilidade
{
    Disponivel,
    Ausente,
    AcessoInsuficiente,
    NaoSuportado,
    Erro,
}

public static class EstadoAcaoTexto
{
    public static string Rotulo(EstadoAcao estado) => estado switch
    {
        EstadoAcao.Ociosa => "Aguardando",
        EstadoAcao.EmAndamento => "Em andamento",
        EstadoAcao.Concluida => "Concluída",
        EstadoAcao.Parcial => "Parcial",
        EstadoAcao.Cancelada => "Cancelada",
        EstadoAcao.Indisponivel => "Indisponível",
        EstadoAcao.Erro => "Erro",
        _ => estado.ToString(),
    };

    public static string Rotulo(Disponibilidade d) => d switch
    {
        Disponibilidade.Disponivel => "Disponível",
        Disponibilidade.Ausente => "Indisponível",
        Disponibilidade.AcessoInsuficiente => "Acesso insuficiente",
        Disponibilidade.NaoSuportado => "Não suportado",
        Disponibilidade.Erro => "Erro na leitura",
        _ => d.ToString(),
    };
}

/// <summary>
/// Valor medido com origem, unidade, horário e disponibilidade ao lado.
/// </summary>
public sealed record Medida<T>(
    T? Valor,
    string? Unidade,
    string Origem,
    DateTimeOffset ColetadoEm,
    Disponibilidade Disponibilidade,
    string? Motivo = null)
{
    public bool TemValor => Disponibilidade == Disponibilidade.Disponivel && Valor is not null;

    public static Medida<T> De(T valor, string? unidade, string origem, DateTimeOffset em) =>
        new(valor, unidade, origem, em, Disponibilidade.Disponivel);

    public static Medida<T> Sem(string origem, DateTimeOffset em, Disponibilidade motivo, string? detalhe = null) =>
        new(default, null, origem, em, motivo, detalhe);

    public override string ToString() => TemValor
        ? (Unidade is null ? $"{Valor}" : $"{Valor} {Unidade}")
        : EstadoAcaoTexto.Rotulo(Disponibilidade);
}
