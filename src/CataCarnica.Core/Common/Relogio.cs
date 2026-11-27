namespace CataCarnica.Core.Common;

public interface IRelogio
{
    DateTimeOffset Agora { get; }
}

public sealed class RelogioSistema : IRelogio
{
    public static readonly RelogioSistema Instancia = new();
    public DateTimeOffset Agora => DateTimeOffset.Now;
}
