using CataCarnica.Core.Common;

namespace CataCarnica.Core.Storage;

public enum ResultadoExclusaoItem
{
    EnviadoParaLixeira,
    ExcluidoPermanentemente,
    ExcluidoPermanentementeInesperado,
    Ignorado,
    Cancelado,
    Falha,
    MudouDesdeAnalise,
}

public sealed record AlvoExclusao(string Caminho, bool EhPasta, long TamanhoEstimado, IdentidadeArquivo? Identidade, Recomendacao Recomendacao);

public sealed record RegistroExclusao(string Caminho, ResultadoExclusaoItem Resultado, long Bytes, string? Detalhe);

/// <summary>Envio à Lixeira (IFileOperation no Windows). Valida o resultado por item.</summary>
public interface IReciclagem
{
    /// <summary>Indica se o volume aceita Lixeira com segurança (local, fixo, NTFS/ReFS, Lixeira ativa) e por quê.</summary>
    (bool Elegivel, string Motivo) VolumeElegivel(string raizVolume);

    Task<IReadOnlyList<RegistroExclusao>> EnviarAsync(IReadOnlyList<AlvoExclusao> alvos, CancellationToken ct);
}

