using CataCarnica.Core.Common;

namespace CataCarnica.Tests;

internal sealed class RelogioFixo(DateTimeOffset agora) : IRelogio
{
    public DateTimeOffset Agora { get; set; } = agora;
}

/// <summary>Executor simulado: devolve linhas roteirizadas e registra os pedidos recebidos.</summary>
internal sealed class ExecutorSimulado : IExecutorProcesso
{
    private readonly Func<PedidoProcesso, ResultadoProcesso> _roteiro;

    public ExecutorSimulado(Func<PedidoProcesso, ResultadoProcesso> roteiro) => _roteiro = roteiro;

    public List<PedidoProcesso> Pedidos { get; } = [];

    public Task<ResultadoProcesso> ExecutarAsync(PedidoProcesso pedido, CancellationToken ct)
    {
        Pedidos.Add(pedido);
        var r = _roteiro(pedido);
        foreach (var l in r.LinhasSaida)
        {
            pedido.AoLerLinhaSaida?.Invoke(l);
        }

        foreach (var l in r.LinhasErro)
        {
            pedido.AoLerLinhaErro?.Invoke(l);
        }

        return Task.FromResult(r);
    }

    public static ResultadoProcesso Ok(int codigo, params string[] saida) =>
        new(FimProcesso.Encerrou, codigo, saida, [], true);
}

/// <summary>Pasta temporária descartável para fixtures; removida no Dispose.</summary>
internal sealed class PastaTemporaria : IDisposable
{
    public PastaTemporaria()
    {
        Caminho = Path.Combine(Path.GetTempPath(), "CataCarnica-fx-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Caminho);
    }

    public string Caminho { get; }

    public string Arquivo(string relativo, int bytes = 0, string? conteudo = null)
    {
        var p = Path.Combine(Caminho, relativo);
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        if (conteudo is not null)
        {
            File.WriteAllText(p, conteudo);
        }
        else
        {
            File.WriteAllBytes(p, new byte[bytes]);
        }

        return p;
    }

    public string Pasta(string relativo)
    {
        var p = Path.Combine(Caminho, relativo);
        Directory.CreateDirectory(p);
        return p;
    }

    public void Dispose()
    {
        try
        {
            foreach (var f in Directory.EnumerateFileSystemEntries(Caminho, "*", SearchOption.AllDirectories))
            {
                try
                {
                    File.SetAttributes(f, FileAttributes.Normal);
                }
                catch (IOException)
                {
                }
            }

            Directory.Delete(Caminho, true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
