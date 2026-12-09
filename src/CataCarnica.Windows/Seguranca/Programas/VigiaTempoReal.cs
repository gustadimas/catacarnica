using System.Diagnostics;
using CataCarnica.Core.Scanning.Programas;

namespace CataCarnica.Windows.Seguranca.Programas;

public enum TipoAlerta
{
    ProgramaAberto,
    ServidorDeVirus,
}

public sealed record AlertaTempoReal(TipoAlerta Tipo, string Titulo, string Texto, AchadoPrograma Achado);

/// <summary>
/// Proteção em tempo real dos programas: a cada 3 segundos vê quem abriu (e analisa o .exe uma vez), a cada 30 segundos
/// confere as conexões com a lista de servidores de vírus. Ela só avisa; quem fecha e põe de lado vírus conhecido é a tela
/// de Proteção, se "Pôr de lado sozinho" estiver ligado (pedido do Dev, 09/12). Conexão suspeita sozinha nunca fecha nada.
/// Os downloads são vigiados à parte (MonitorPastas).
/// </summary>
public sealed class VigiaTempoReal : IDisposable
{
    private readonly VerificacaoProgramas _verificacao;
    private readonly Func<ListaServidores> _servidores;
    private readonly Func<ListaCertificados> _certificados;
    private readonly Func<string, bool> _ignorado;
    private readonly Action<AlertaTempoReal> _alertar;
    private readonly HashSet<int> _vistos = [];
    private readonly HashSet<string> _avisados = new(StringComparer.OrdinalIgnoreCase);
    private readonly CancellationTokenSource _cts = new();
    private Task? _laco;

    public VigiaTempoReal(VerificacaoProgramas verificacao, Func<ListaServidores> servidores, Func<ListaCertificados> certificados,
        Func<string, bool> ignorado, Action<AlertaTempoReal> alertar)
    {
        _verificacao = verificacao;
        _servidores = servidores;
        _certificados = certificados;
        _ignorado = ignorado;
        _alertar = alertar;
    }

    public void Iniciar() => _laco ??= Task.Run(() => LacoAsync(_cts.Token));

    private async Task LacoAsync(CancellationToken ct)
    {
        // Os processos que já estavam abertos ficam para a verificação normal; aqui só os novos.
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                _vistos.Add(p.Id);
            }
        }

        var ciclo = 0;
        using var relogio = new PeriodicTimer(TimeSpan.FromSeconds(3));
        while (await relogio.WaitForNextTickAsync(ct).ConfigureAwait(false))
        {
            try
            {
                NovosProcessos(ct);
                if (++ciclo % 10 == 0)
                {
                    Conexoes();
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                // um ciclo ruim não para o vigia
            }
        }
    }

    private void NovosProcessos(CancellationToken ct)
    {
        var atuais = new HashSet<int>();
        var novos = new List<ProcessoAberto>();
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                atuais.Add(p.Id);
                if (_vistos.Contains(p.Id) || p.Id == Environment.ProcessId)
                {
                    continue;
                }

                if (ColetorProgramas.CaminhoDoProcesso(p.Id) is { } caminho && !_avisados.Contains(caminho))
                {
                    novos.Add(new ProcessoAberto(p.Id, p.ProcessName, caminho, true, 0, []));
                }
            }
        }

        _vistos.IntersectWith(atuais);
        _vistos.UnionWith(atuais);
        if (novos.Count == 0)
        {
            return;
        }

        var analisador = new AnalisadorProgramas(AmbientePastas.DoSistema(), _servidores(), _certificados(), _ignorado);
        foreach (var a in analisador.Processos(novos, c => _verificacao.Analisar(c, ct)))
        {
            // Só avisa o que é forte: vírus da lista, certificado de vírus, nome do Windows fora do lugar, comportamento suspeito.
            if (a.Fraco || a.Caminho is null || !_avisados.Add(a.Caminho))
            {
                continue;
            }

            var titulo = a.Gravidade == GravidadeAchado.Virus ? $"Vírus conhecido aberto: {a.Nome}" : $"Programa suspeito aberto: {a.Nome}";
            _alertar(new AlertaTempoReal(TipoAlerta.ProgramaAberto, titulo, Curto(a.Frase) + " Clique para ver.", a));
        }
    }

    private void Conexoes()
    {
        var servidores = _servidores();
        if (servidores.Quantidade == 0)
        {
            return;
        }

        foreach (var (pid, remotos) in ColetorProgramas.Conexoes())
        {
            if (remotos.FirstOrDefault(r => servidores.Procurar(r) is not null) is not { } remoto
                || ColetorProgramas.CaminhoDoProcesso(pid) is not { } caminho || !_avisados.Add(caminho + "|rede"))
            {
                continue;
            }

            if (AnalisadorProgramas.EhAntitrapaca(caminho, _verificacao.Analisar(caminho, CancellationToken.None)))
            {
                continue;
            }

            var familia = servidores.Procurar(remoto);
            var nome = Path.GetFileName(caminho);
            var achado = new AchadoPrograma(TipoAlvo.ProgramaAberto, AnalisadorProgramas.ChavePrograma(null, caminho), nome, AmbientePastas.DoSistema().Onde(caminho),
                GravidadeAchado.Virus, "Está conectado a um servidor de vírus conhecido" + (string.IsNullOrWhiteSpace(familia) ? "." : $" ({familia})."),
                caminho, null, ["Caminho: " + caminho, $"Conexão com {remoto} (lista ThreatFox: {familia})"])
            { Pids = [pid] };
            if (_ignorado(achado.Chave))
            {
                continue;
            }

            _alertar(new AlertaTempoReal(TipoAlerta.ServidorDeVirus, "Conexão com servidor de vírus", $"\"{nome}\" está conectado a um servidor de vírus conhecido. Clique para ver.", achado));
        }
    }

    private static string Curto(string frase)
    {
        var i = frase.IndexOf(". ", StringComparison.Ordinal);
        return i > 0 ? frase[..(i + 1)] : frase;
    }

    public void Dispose()
    {
        _cts.Cancel();
        try
        {
            _laco?.Wait(TimeSpan.FromSeconds(2));
        }
        catch (AggregateException)
        {
        }

        _cts.Dispose();
    }
}
