using CataCarnica.Core.Common;

namespace CataCarnica.Core.Scanning;

/// <summary>
/// Resume uma varredura e decide a frase permitida. "Sem detecções nesta varredura" só aparece
/// com cobertura completa; um resultado pontual nunca certifica que o PC está livre de malware.
/// </summary>
public sealed record ResumoVarredura(
    string Motor,
    string? VersaoMotor,
    string? VersaoBase,
    int Enumerados,
    int Verificados,
    int Deteccoes,
    int SemDeteccao,
    int Ignorados,
    int Falhas,
    int Inconclusivos,
    bool Cancelada,
    string? FalhaGlobal,
    EstadoBase EstadoBase,
    int Suspeitos = 0)
{
    public const string AvisoAlcance =
        "A varredura cobre apenas os arquivos acessíveis no escopo escolhido e o motor usado. Ela não certifica que o PC está livre de malware.";

    public bool CoberturaCompleta =>
        !Cancelada && FalhaGlobal is null && Ignorados == 0 && Falhas == 0 && Inconclusivos == 0
        && Verificados == Enumerados && Verificados > 0;

    public EstadoAcao Estado => FalhaGlobal is not null && Verificados == 0
        ? EstadoAcao.Erro
        : Cancelada ? EstadoAcao.Cancelada
        : CoberturaCompleta ? EstadoAcao.Concluida
        : EstadoAcao.Parcial;

    public string Frase
    {
        get
        {
            if (FalhaGlobal is not null && Verificados == 0)
            {
                return "A varredura não foi concluída: " + FalhaGlobal;
            }

            if (Verificados == 0)
            {
                return "Zero arquivos verificados.";
            }

            if (Deteccoes > 0)
            {
                return Deteccoes == 1
                    ? "1 detecção local nesta varredura. Revise a evidência e use a rota oficial de confirmação."
                    : $"{Deteccoes} detecções locais nesta varredura. Revise a evidência e use a rota oficial de confirmação.";
            }

            if (Suspeitos > 0)
            {
                return Suspeitos == 1
                    ? "Nenhum vírus confirmado. 1 arquivo parece suspeito pelo jeito que se comporta, o que não quer dizer que esteja infectado. Veja os motivos e peça uma segunda opinião."
                    : $"Nenhum vírus confirmado. {Suspeitos} arquivos parecem suspeitos pelo jeito que se comportam, o que não quer dizer que estejam infectados. Veja os motivos e peça uma segunda opinião.";
            }

            if (CoberturaCompleta && EstadoBase is EstadoBase.Atualizada or EstadoBase.Aviso)
            {
                return "Sem detecções nesta varredura.";
            }

            var partes = new List<string> { $"Nenhuma detecção nos {Verificados} arquivos verificados, com cobertura parcial" };
            if (Cancelada)
            {
                partes.Add("varredura cancelada");
            }

            if (Ignorados > 0)
            {
                partes.Add($"{Ignorados} ignorados");
            }

            if (Falhas > 0)
            {
                partes.Add($"{Falhas} com falha");
            }

            if (Inconclusivos > 0)
            {
                partes.Add($"{Inconclusivos} inconclusivos");
            }

            if (EstadoBase is not (EstadoBase.Atualizada or EstadoBase.Aviso))
            {
                partes.Add("base de assinaturas " + (EstadoBase == EstadoBase.Desatualizada ? "desatualizada" : "com idade não verificada"));
            }

            return string.Join("; ", partes) + ".";
        }
    }

    public static ResumoVarredura Calcular(
        string motor,
        string? versaoMotor,
        string? versaoBase,
        EstadoBase estadoBase,
        int enumerados,
        IReadOnlyCollection<AlvoIgnorado> ignoradosNaEnumeracao,
        ResultadoMotor resultado)
    {
        ArgumentNullException.ThrowIfNull(ignoradosNaEnumeracao);
        ArgumentNullException.ThrowIfNull(resultado);
        var itens = resultado.Itens;
        var det = itens.Count(i => i.Estado == EstadoItem.DeteccaoLocal);
        var sem = itens.Count(i => i.Estado == EstadoItem.SemDeteccaoLocal);
        var ign = itens.Count(i => i.Estado == EstadoItem.Ignorado) + ignoradosNaEnumeracao.Count;
        var fal = itens.Count(i => i.Estado == EstadoItem.Falha);
        var inc = itens.Count(i => i.Estado == EstadoItem.Inconclusivo);
        var sus = itens.Count(i => i.Estado == EstadoItem.Suspeito);
        return new ResumoVarredura(motor, versaoMotor, versaoBase, enumerados, det + sem + sus, det, sem, ign, fal, inc,
            resultado.Cancelado, resultado.FalhaGlobal, estadoBase, sus);
    }
}
