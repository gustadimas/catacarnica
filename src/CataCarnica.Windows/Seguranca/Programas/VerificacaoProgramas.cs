using System.Collections.Concurrent;
using CataCarnica.Core.Reputation;
using CataCarnica.Core.Scanning;
using CataCarnica.Core.Scanning.Programas;
using CataCarnica.Core.Scanning.Proprio;
using CataCarnica.Windows.Seguranca.Proprio;

namespace CataCarnica.Windows.Seguranca.Programas;

public sealed record PassoProgramas(int Passo, string Texto, string? Atual = null);

public sealed record ResultadoProgramas(
    IReadOnlyList<AchadoPrograma> Achados,
    int ProcessosVistos,
    int NaoDeuParaVer,
    int Instalados,
    int Inicializacao,
    string? AvisoVirusTotal)
{
    public int Extensoes { get; init; }
}

/// <summary>O que a tela "Programas no PC" mostra.</summary>
public sealed record ResultadoInventario(IReadOnlyList<LinhaPrograma> Abertos, IReadOnlyList<LinhaPrograma> Inicio, int ProcessosDoSistema, int NaoDeuParaVer);

/// <summary>
/// Verificação dos programas abertos, instalados e do que abre com o Windows (passos 2 a 4 da Proteção).
/// Cada .exe é analisado uma vez (cache por caminho, tamanho e data); só lê, nunca muda nada.
/// </summary>
public sealed class VerificacaoProgramas(
    MotorProprio motor,
    IVerificadorAssinatura assinatura,
    Func<ListaServidores> servidores,
    Func<ListaCertificados> certificados,
    Func<string, bool> ignorado,
    Func<ResultadoItem, string> explicar)
{
    public const int MaximoVirusTotal = 20;

    private readonly ConcurrentDictionary<string, (long Tamanho, DateTime Data, AnaliseExe Analise)> _cache = new(StringComparer.OrdinalIgnoreCase);

    public AnaliseExe? Analisar(string caminho, CancellationToken ct)
    {
        FileInfo fi;
        try
        {
            fi = new FileInfo(caminho);
            if (!fi.Exists)
            {
                return null;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }

        if (_cache.TryGetValue(caminho, out var c) && c.Tamanho == fi.Length && c.Data == fi.LastWriteTimeUtc)
        {
            return c.Analise;
        }

        var r = motor.Analisar(caminho, ct);
        var sig = assinatura.Verificar(caminho);
        var fonte = r.PorMotor?.FirstOrDefault(m => m.Motor == "Hash conhecido" && m.Veredito == VereditoMotor.Detectado)?.Motivos is { Count: > 0 } ms && ms[0] is var m
            ? new[] { ColecaoBasesHashes.FonteMalwareBazaar, ColecaoBasesHashes.FonteThreatFox, ColecaoBasesHashes.FonteUsuario }.FirstOrDefault(f => m.Contains(f, StringComparison.Ordinal))
            : null;
        var impressoes = sig.Estado is EstadoAssinatura.Valida or EstadoAssinatura.NaoConfiavel or EstadoAssinatura.Invalida ? VerificadorAuthenticode.Impressoes(caminho) : [];
        var a = new AnaliseExe(caminho, r.Sha256, r.Estado, r.Estado == EstadoItem.Suspeito ? explicar(r) : r.Motivo, fonte, sig.Estado, sig.Signatario, impressoes);
        _cache[caminho] = (fi.Length, fi.LastWriteTimeUtc, a);
        return a;
    }

    private static readonly ConcurrentDictionary<string, InfoArquivo?> CacheInfo = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Descrição, empresa e produto do .exe (o que o Gerenciador de Tarefas mostra como "Descrição").</summary>
    public static InfoArquivo? Info(string caminho) => CacheInfo.GetOrAdd(caminho, c =>
    {
        try
        {
            var v = System.Diagnostics.FileVersionInfo.GetVersionInfo(c);
            return new InfoArquivo(Limpo(v.FileDescription), Limpo(v.CompanyName), Limpo(v.ProductName));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    });

    private static string? Limpo(string? t) => string.IsNullOrWhiteSpace(t) ? null : t.Trim();

    /// <summary>Tudo o que está aberto e o que abre com o Windows, cada um com seu selo (só lê).</summary>
    public async Task<ResultadoInventario> InventarioAsync(CancellationToken ct)
    {
        var pastas = AmbientePastas.DoSistema();
        var analisador = new AnalisadorProgramas(pastas, servidores(), certificados(), _ => false);
        var leitura = await ColetorProgramas.ProcessosAsync(ct).ConfigureAwait(false);
        var inicio = await Task.Run(() => ColetorProgramas.Inicializacao()
            .Where(i => !string.Equals(i.Exe, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase)).ToList(), ct).ConfigureAwait(false);
        var caminhos = leitura.Processos.Select(p => p.Caminho!).Concat(inicio.Where(i => i.Exe is not null).Select(i => i.Exe!))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        await Parallel.ForEachAsync(caminhos, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = ct }, (c, t) =>
        {
            Analisar(c, t);
            Info(c);
            return ValueTask.CompletedTask;
        }).ConfigureAwait(false);
        var abertos = InventarioProgramas.Abertos(leitura.Processos, analisador, c => Analisar(c, ct), Info, pastas, ignorado);
        var linhasInicio = InventarioProgramas.Inicializacao(inicio, analisador, c => Analisar(c, ct), Info, pastas, ignorado);
        return new ResultadoInventario(abertos, linhasInicio, leitura.DoSistema, leitura.NaoDeuParaVer);
    }

    public async Task<ResultadoProgramas> ExecutarAsync(ServicoReputacao? virusTotal, IProgress<PassoProgramas>? progresso, CancellationToken ct)
    {
        var pastas = AmbientePastas.DoSistema();
        var analisador = new AnalisadorProgramas(pastas, servidores(), certificados(), ignorado);

        // Passo 2: programas abertos
        progresso?.Report(new(2, "Programas abertos: lendo…"));
        var leitura = await ColetorProgramas.ProcessosAsync(ct).ConfigureAwait(false);
        var caminhos = leitura.Processos.Select(p => p.Caminho!).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var feitos = 0;
        await Parallel.ForEachAsync(caminhos, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = ct }, (c, t) =>
        {
            Analisar(c, t);
            var n = Interlocked.Increment(ref feitos);
            progresso?.Report(new(2, $"Programas abertos: {n} de {caminhos.Count}", c));
            return ValueTask.CompletedTask;
        }).ConfigureAwait(false);
        var achados = new List<AchadoPrograma>(analisador.Processos(leitura.Processos, c => Analisar(c, ct)));

        // Passo 3: instalados e inicialização
        progresso?.Report(new(3, "Instalados, o que abre com o Windows e extensões do navegador"));
        var (instalados, inicio, extensoes) = await Task.Run(() => (ColetorProgramas.Instalados(), ColetorProgramas.Inicializacao(), ColetorExtensoes.Ler()), ct).ConfigureAwait(false);
        // O próprio CataCarniça (que abre com o Windows) não entra na conta.
        achados.AddRange(analisador.Inicializacao([.. inicio.Where(i => !string.Equals(i.Exe, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase))], c => Analisar(c, ct)));
        achados.AddRange(analisador.Instalados(instalados));
        achados.AddRange(AnalisadorExtensoes.Avaliar(extensoes, ignorado));

        // Passo 4: VirusTotal, só para o que ficou em dúvida (sem assinatura)
        string? aviso = null;
        var duvidas = achados.Where(a => a.Tipo is TipoAlvo.ProgramaAberto or TipoAlvo.Inicializacao && a.Sha256 is not null && a.Gravidade != GravidadeAchado.Virus)
            .OrderBy(a => a.Fraco).Take(MaximoVirusTotal).ToList();
        var respondidos = new HashSet<AchadoPrograma>();
        if (duvidas.Count > 0 && virusTotal is not null)
        {
            for (var i = 0; i < duvidas.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                progresso?.Report(new(4, $"Perguntando ao VirusTotal: {i + 1} de {duvidas.Count} (até 4 por minuto no plano grátis)"));
                var a = duvidas[i];
                var r = await virusTotal.ConsultarAsync(a.Sha256!, ct).ConfigureAwait(false);
                var idx = achados.IndexOf(a);
                switch (r.Estado)
                {
                    case EstadoReputacao.Deteccoes or EstadoReputacao.ZeroSinalizando:
                        var novo = AnalisadorProgramas.ComVirusTotal(a, r.Maliciosos ?? 0, r.TotalMotores ?? 0);
                        if (novo is null)
                        {
                            achados.RemoveAt(idx);
                        }
                        else
                        {
                            achados[idx] = novo;
                        }

                        respondidos.Add(a);
                        continue;
                    case EstadoReputacao.Desconhecido:
                        achados[idx] = a with { Frase = a.Frase + " O VirusTotal nunca viu este arquivo.", Fraco = false };
                        respondidos.Add(a);
                        continue;
                    case EstadoReputacao.LimiteAtingido:
                        aviso = $"O limite de hoje do VirusTotal acabou. {(duvidas.Count - i == 1 ? "O outro fica" : $"Os outros {duvidas.Count - i} ficam")} para amanhã.";
                        break;
                    case EstadoReputacao.CredencialInvalida or EstadoReputacao.SemPermissao:
                        aviso = "O VirusTotal recusou a chave.";
                        break;
                    case EstadoReputacao.SemChave:
                        aviso = null;
                        break;
                    default:
                        aviso = "Sem internet: o VirusTotal ficou de fora desta vez.";
                        break;
                }

                break;
            }
        }

        // Quem ficou só com sinais fracos e sem resposta continua na lista, dizendo isso.
        for (var i = 0; i < achados.Count; i++)
        {
            if (virusTotal is not null && achados[i].Fraco && !respondidos.Contains(achados[i]))
            {
                achados[i] = achados[i] with { Frase = achados[i].Frase + " Ainda não perguntei ao VirusTotal." };
            }
        }

        return new ResultadoProgramas(achados, leitura.Processos.Count, leitura.NaoDeuParaVer, instalados.Count, inicio.Count, aviso) { Extensoes = extensoes.Count };
    }
}
