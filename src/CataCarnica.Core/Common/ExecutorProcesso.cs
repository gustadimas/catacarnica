using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace CataCarnica.Core.Common;

/// <summary>Pedido de execução de um helper de console com comando fixo e argumentos validados.</summary>
public sealed record PedidoProcesso(
    string Executavel,
    IReadOnlyList<string> Argumentos,
    TimeSpan Tempolimite,
    string? PastaTrabalho = null)
{
    public Action<string>? AoLerLinhaSaida { get; init; }
    public Action<string>? AoLerLinhaErro { get; init; }
}

public enum FimProcesso
{
    Encerrou,
    TempoEsgotado,
    Cancelado,
    FalhaAoIniciar,
}

public sealed record ResultadoProcesso(
    FimProcesso Fim,
    int? CodigoSaida,
    IReadOnlyList<string> LinhasSaida,
    IReadOnlyList<string> LinhasErro,
    bool ProcessoConfirmadoEncerrado,
    string? MensagemFalha = null);

public interface IExecutorProcesso
{
    Task<ResultadoProcesso> ExecutarAsync(PedidoProcesso pedido, CancellationToken ct);
}

/// <summary>
/// Decodifica linhas de saída: tenta UTF-8 estrito e cai para a página OEM do sistema.
/// (clamscan 1.5.5 chama SetConsoleOutputCP(CP_UTF8), mas a doc diz OEM — ver PESQUISA §5.3.)
/// </summary>
public sealed class DecodificadorLinhas
{
    private static readonly UTF8Encoding Utf8Estrito = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    private readonly Encoding _reserva;

    public DecodificadorLinhas(Encoding? reserva = null)
    {
        _reserva = reserva ?? EncodingOemDoSistema();
    }

    public static Encoding EncodingOemDoSistema()
    {
        try
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            var oem = CultureInfo.CurrentCulture.TextInfo.OEMCodePage;
            return Encoding.GetEncoding(oem);
        }
        catch (ArgumentException)
        {
            return Encoding.Latin1;
        }
        catch (NotSupportedException)
        {
            return Encoding.Latin1;
        }
    }

    public string Decodificar(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length > 0 && bytes[^1] == (byte)'\r')
        {
            bytes = bytes[..^1];
        }

        try
        {
            return Utf8Estrito.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return _reserva.GetString(bytes);
        }
    }
}

/// <summary>
/// Execução de processo próprio: caminho absoluto, ArgumentList, sem shell, leitura assíncrona,
/// tempo-limite e cancelamento. Só processos iniciados aqui entram no controle de tempo.
/// </summary>
public sealed class ExecutorProcesso : IExecutorProcesso
{
    private readonly DecodificadorLinhas _decodificador;

    public ExecutorProcesso(DecodificadorLinhas? decodificador = null)
    {
        _decodificador = decodificador ?? new DecodificadorLinhas();
    }

    public async Task<ResultadoProcesso> ExecutarAsync(PedidoProcesso pedido, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(pedido);
        if (!Path.IsPathFullyQualified(pedido.Executavel) || !File.Exists(pedido.Executavel))
        {
            return new ResultadoProcesso(FimProcesso.FalhaAoIniciar, null, [], [], true,
                "Executável inexistente ou caminho não absoluto: " + pedido.Executavel);
        }

        var psi = new ProcessStartInfo(pedido.Executavel)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = false,
            WorkingDirectory = pedido.PastaTrabalho ?? Path.GetDirectoryName(pedido.Executavel)!,
        };
        foreach (var a in pedido.Argumentos)
        {
            psi.ArgumentList.Add(a);
        }

        using var processo = new Process { StartInfo = psi };
        try
        {
            if (!processo.Start())
            {
                return new ResultadoProcesso(FimProcesso.FalhaAoIniciar, null, [], [], true, "Processo não iniciou.");
            }
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            return new ResultadoProcesso(FimProcesso.FalhaAoIniciar, null, [], [], true, ex.Message);
        }

        var saida = new List<string>();
        var erro = new List<string>();
        var leituraSaida = LerLinhasAsync(processo.StandardOutput.BaseStream, saida, pedido.AoLerLinhaSaida);
        var leituraErro = LerLinhasAsync(processo.StandardError.BaseStream, erro, pedido.AoLerLinhaErro);

        using var limite = new CancellationTokenSource(pedido.Tempolimite);
        using var ligado = CancellationTokenSource.CreateLinkedTokenSource(ct, limite.Token);
        var fim = FimProcesso.Encerrou;
        try
        {
            await processo.WaitForExitAsync(ligado.Token);
        }
        catch (OperationCanceledException)
        {
            fim = ct.IsCancellationRequested ? FimProcesso.Cancelado : FimProcesso.TempoEsgotado;
            try
            {
                processo.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // Já terminou.
            }
        }

        var encerrado = true;
        if (fim != FimProcesso.Encerrou)
        {
            using var espera = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            try
            {
                await processo.WaitForExitAsync(espera.Token);
            }
            catch (OperationCanceledException)
            {
                encerrado = false;
            }
        }

        try
        {
            await Task.WhenAll(leituraSaida, leituraErro).WaitAsync(TimeSpan.FromSeconds(10), CancellationToken.None);
        }
        catch (TimeoutException)
        {
        }

        int? codigo = encerrado && processo.HasExited ? processo.ExitCode : null;
        lock (saida)
        {
            lock (erro)
            {
                return new ResultadoProcesso(fim, fim == FimProcesso.Encerrou ? codigo : null, [.. saida], [.. erro], encerrado);
            }
        }
    }

    private async Task LerLinhasAsync(Stream fluxo, List<string> destino, Action<string>? callback)
    {
        var buffer = new byte[16 * 1024];
        var acumulado = new List<byte>(1024);
        int lidos;
        while ((lidos = await fluxo.ReadAsync(buffer)) > 0)
        {
            for (var i = 0; i < lidos; i++)
            {
                if (buffer[i] == (byte)'\n')
                {
                    Emitir(acumulado, destino, callback);
                    acumulado.Clear();
                }
                else
                {
                    acumulado.Add(buffer[i]);
                }
            }
        }

        if (acumulado.Count > 0)
        {
            Emitir(acumulado, destino, callback);
        }
    }

    private void Emitir(List<byte> bytes, List<string> destino, Action<string>? callback)
    {
        var linha = _decodificador.Decodificar(bytes.ToArray());
        lock (destino)
        {
            destino.Add(linha);
        }

        callback?.Invoke(linha);
    }
}
