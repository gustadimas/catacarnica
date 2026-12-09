using System.Diagnostics;
using System.Runtime.Versioning;
using CataCarnica.Core.Otimizacao;

namespace CataCarnica.Windows.Jogos;

/// <summary>
/// Modo partida: com o app aberto, olha a lista de programas a cada 5 s. Quando um jogo marcado aparece, fecha os
/// programas pesados (pelo X da janela) e, se ligado, põe a energia no máximo e segura o Windows Update até o jogo fechar
/// (<see cref="PartidaTemporaria"/>). Só lê a lista de processos; nunca abre nem toca no jogo.
/// Programas de conversa (Discord, Teams…) nunca entram na lista (ver <see cref="ColetorJogo.Pesados"/>).
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class VigiaPartida : IDisposable
{
    private readonly IProgramas _programas;
    private readonly Func<IReadOnlyList<ProgramaPesado>> _pesados;
    private readonly Func<IReadOnlyCollection<string>> _jogos;
    private readonly PeriodicTimer _timer = new(TimeSpan.FromSeconds(5));
    private readonly CancellationTokenSource _cts = new();
    private readonly PartidaTemporaria? _temporaria;
    private readonly Func<(bool Fechar, OpcoesPartida Opcoes)> _opcoes;
    private bool _jogoAberto;

    /// <param name="jogos">Nomes de processo (sem .exe) dos jogos marcados; lido a cada volta.</param>
    /// <param name="opcoes">O que fazer (lido quando o jogo abre): fechar pesados, energia, Windows Update.</param>
    public VigiaPartida(IProgramas programas, Func<IReadOnlyList<ProgramaPesado>> pesados, Func<IReadOnlyCollection<string>> jogos,
        PartidaTemporaria? temporaria = null, Func<(bool Fechar, OpcoesPartida Opcoes)>? opcoes = null)
    {
        _temporaria = temporaria;
        _opcoes = opcoes ?? (() => (true, new OpcoesPartida(false, false)));
        _jogos = jogos ?? throw new ArgumentNullException(nameof(jogos));
        _programas = programas ?? throw new ArgumentNullException(nameof(programas));
        _pesados = pesados ?? throw new ArgumentNullException(nameof(pesados));
        _ = RodarAsync();
    }

    /// <summary>Avisa a tela (na thread do timer): texto curto do que foi feito.</summary>
    public event Action<string>? Aviso;

    private string? JogoAberto()
    {
        foreach (var nome in _jogos())
        {
            var ps = Process.GetProcessesByName(nome);
            foreach (var p in ps)
            {
                p.Dispose();
            }

            if (ps.Length > 0)
            {
                return nome;
            }
        }

        return null;
    }

    private async Task RodarAsync()
    {
        try
        {
            while (await _timer.WaitForNextTickAsync(_cts.Token).ConfigureAwait(false))
            {
                var jogo = JogoAberto();
                var aberto = jogo is not null;
                if (aberto && !_jogoAberto)
                {
                    var (fechar, opcoes) = _opcoes();
                    var partes = new List<string>();
                    if (fechar)
                    {
                        var alvo = _pesados().Where(p => p.Processo.Length > 0).ToList();
                        if (alvo.Count > 0)
                        {
                            var n = await _programas.FecharAsync(alvo.Select(p => p.Processo).ToList(), _cts.Token).ConfigureAwait(false);
                            partes.Add(n > 0
                                ? $"{(n == 1 ? "1 programa fechado" : $"{n} programas fechados")} ({string.Join(", ", alvo.Select(p => p.Nome))})"
                                : "os programas pesados pediram para continuar abertos");
                        }
                    }

                    if (_temporaria is not null)
                    {
                        partes.AddRange(await _temporaria.ComecarAsync(opcoes, _cts.Token).ConfigureAwait(false));
                    }

                    if (partes.Count > 0)
                    {
                        Aviso?.Invoke($"{jogo} aberto: {string.Join(", ", partes)}.");
                    }
                }
                else if (!aberto && _jogoAberto && _temporaria is { TemPendente: true })
                {
                    if (await _temporaria.TerminarAsync(_cts.Token).ConfigureAwait(false) is { } fim)
                    {
                        Aviso?.Invoke(fim);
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
