using System.Diagnostics;
using System.Runtime.Versioning;
using CataCarnica.Core.Otimizacao;

namespace CataCarnica.Windows.Jogos;

/// <summary>
/// Modo partida: com o app aberto, olha a lista de programas a cada 5 s. Quando o Valorant aparece,
/// fecha os programas pesados (pelo X da janela). Só lê a lista de processos; nunca abre nem toca no jogo.
/// Programas de conversa (Discord, Teams…) nunca entram na lista (ver <see cref="ColetorJogo.Pesados"/>).
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class VigiaPartida : IDisposable
{
    private const string ProcessoJogo = "VALORANT-Win64-Shipping";

    private readonly IProgramas _programas;
    private readonly Func<IReadOnlyList<ProgramaPesado>> _pesados;
    private readonly PeriodicTimer _timer = new(TimeSpan.FromSeconds(5));
    private readonly CancellationTokenSource _cts = new();
    private bool _jogoAberto;

    public VigiaPartida(IProgramas programas, Func<IReadOnlyList<ProgramaPesado>> pesados)
    {
        _programas = programas ?? throw new ArgumentNullException(nameof(programas));
        _pesados = pesados ?? throw new ArgumentNullException(nameof(pesados));
        _ = RodarAsync();
    }

    /// <summary>Avisa a tela (na thread do timer): texto curto do que foi feito.</summary>
    public event Action<string>? Aviso;

    private static bool JogoAberto()
    {
        var ps = Process.GetProcessesByName(ProcessoJogo);
        foreach (var p in ps)
        {
            p.Dispose();
        }

        return ps.Length > 0;
    }

    private async Task RodarAsync()
    {
        try
        {
            while (await _timer.WaitForNextTickAsync(_cts.Token).ConfigureAwait(false))
            {
                var aberto = JogoAberto();
                if (aberto && !_jogoAberto)
                {
                    var alvo = _pesados().Where(p => p.Processo.Length > 0).ToList();
                    if (alvo.Count > 0)
                    {
                        var n = await _programas.FecharAsync(alvo.Select(p => p.Processo).ToList(), _cts.Token).ConfigureAwait(false);
                        Aviso?.Invoke(n > 0
                            ? $"O Valorant abriu: fechei {string.Join(", ", alvo.Select(p => p.Nome))}."
                            : "O Valorant abriu, mas os programas pesados pediram para continuar abertos.");
                    }
                }

                _jogoAberto = aberto;
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        _timer.Dispose();
        _cts.Dispose();
    }
}
