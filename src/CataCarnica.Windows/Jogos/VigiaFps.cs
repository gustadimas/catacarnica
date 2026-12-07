using System.Diagnostics;
using CataCarnica.Core.Games;

namespace CataCarnica.Windows.Jogos;

/// <summary>
/// FPS antes e depois (DESIGN.md 07/12): com o app aberto, olha a lista de programas a cada 5 s. Quando um jogo
/// instalado abre, liga a leitura de quadros pelo próprio Windows (ETW, a mesma do PresentMon) só para aquele
/// processo e, quando ele fecha, entrega a média da partida. Não abre, não injeta nada e não toca no jogo nem no
/// antitrapaça: só lê os eventos de apresentação de quadros que o Windows publica.
/// </summary>
public sealed class VigiaFps : IDisposable
{
    private const string SufixoUnreal = "-Win64-Shipping";
    private readonly Func<IReadOnlyCollection<string>> _jogos;
    private readonly Timer _timer;
    private int _rodando;
    private CapturaJogoAoVivo? _captura;
    private AcumuladorPartida? _acumulado;
    private Process? _processo;
    private string? _jogo;
    private DateTime _abriuEm;
    private bool _desligada;

    /// <param name="jogos">Nomes de processo (sem .exe) dos jogos instalados; lido a cada volta.</param>
    public VigiaFps(Func<IReadOnlyCollection<string>> jogos)
    {
        _jogos = jogos;
        _timer = new Timer(_ => Volta(), null, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5));
    }

    /// <summary>Terminou uma partida: o jogo (nome do exe) e a medida (null se não deu para ler).</summary>
    public event Action<string, AcumuladorPartida?>? PartidaTerminou;

    /// <summary>Algum jogo instalado está aberto agora (o cartão da conexão não mede durante a partida).</summary>
    public bool JogoAberto => Volatile.Read(ref _jogo) is not null;

    private void Volta()
    {
        if (Interlocked.Exchange(ref _rodando, 1) == 1 || _desligada)
        {
            return;
        }

        try
        {
            if (_processo is null)
            {
                Procurar();
            }
            else if (_processo.HasExited)
            {
                Terminar();
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            Terminar();
        }
        finally
        {
            Volatile.Write(ref _rodando, 0);
        }
    }

    private void Procurar()
    {
        var jogos = new HashSet<string>(_jogos(), StringComparer.OrdinalIgnoreCase);
        if (jogos.Count == 0)
        {
            return;
        }

        foreach (var p in Process.GetProcesses())
        {
            var nome = p.ProcessName;
            var chave = nome.EndsWith(SufixoUnreal, StringComparison.OrdinalIgnoreCase) ? nome[..^SufixoUnreal.Length] : nome;
            if (_processo is null && jogos.Contains(chave))
            {
                // Unreal (Valorant e outros): o jogo de verdade é o "-Win64-Shipping"; o .exe da pasta só abre ele.
                if (nome == chave && Process.GetProcessesByName(nome + SufixoUnreal) is { Length: > 0 } irmaos)
                {
                    foreach (var i in irmaos)
                    {
                        i.Dispose();
                    }

                    p.Dispose();
                    continue;
                }

                Comecar(p, chave);
                continue;
            }

            p.Dispose();
        }
    }

    private void Comecar(Process p, string jogo)
    {
        _processo = p;
        Volatile.Write(ref _jogo, jogo);
        _abriuEm = DateTime.UtcNow;
        _acumulado = new AcumuladorPartida();
        var c = new CapturaJogoAoVivo();
        if (c.Iniciar() != 0)
        {
            c.Dispose();
            _acumulado = null; // não deu para ligar a leitura: a partida conta como "não consegui ler"
            return;
        }

        var acc = _acumulado;
        c.AoQuadroAlvo = acc.Adicionar;
        c.PidAlvo = (uint)p.Id;
        _captura = c;
    }

    private void Terminar()
    {
        var jogo = _jogo;
        var acc = _acumulado;
        var aberto = DateTime.UtcNow - _abriuEm;
        _captura?.Dispose();
        _captura = null;
        _processo?.Dispose();
        _processo = null;
        _acumulado = null;
        Volatile.Write(ref _jogo, null);
        if (jogo is null)
        {
            return;
        }

        if (acc is { Vale: true })
        {
            PartidaTerminou?.Invoke(jogo, acc);
        }
        else if (acc is null || aberto > TimeSpan.FromMinutes(2))
        {
            // Ficou aberto um bom tempo e não veio quadro, ou a leitura nem ligou.
            PartidaTerminou?.Invoke(jogo, null);
        }
    }

    public void Dispose()
    {
        _desligada = true;
        _timer.Dispose();
        _captura?.Dispose();
        _processo?.Dispose();
    }
}
