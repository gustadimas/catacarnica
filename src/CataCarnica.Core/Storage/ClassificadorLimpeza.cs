namespace CataCarnica.Core.Storage;

public enum CategoriaLimpeza
{
    SemRecomendacao,
    CandidatoLimpeza,
    RevisarAntes,
    GerenciarNoApp,
    Protegido,
}

public sealed record Recomendacao(
    CategoriaLimpeza Categoria,
    string Regra,
    string Evidencia,
    string? Efeito = null,
    string? CustoRegeneracao = null,
    string? RotaOficial = null)
{
    public bool PermiteExclusao => Categoria is CategoriaLimpeza.CandidatoLimpeza or CategoriaLimpeza.RevisarAntes or CategoriaLimpeza.SemRecomendacao;

    public static string Rotulo(CategoriaLimpeza c) => c switch
    {
        CategoriaLimpeza.CandidatoLimpeza => "Candidato à limpeza",
        CategoriaLimpeza.RevisarAntes => "Revisar antes",
        CategoriaLimpeza.GerenciarNoApp => "Gerenciar no aplicativo de origem",
        CategoriaLimpeza.Protegido => "Protegido",
        _ => "Sem recomendação",
    };
}

