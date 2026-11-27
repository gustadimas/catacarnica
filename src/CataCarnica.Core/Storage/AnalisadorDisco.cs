namespace CataCarnica.Core.Storage;

public sealed record ItemRanking(
    string Caminho,
    bool EhPasta,
    long TamanhoLogico,
    long? TamanhoAlocado,
    DateTime UltimaEscritaUtc,
    uint Atributos,
    int Arquivos,
    IdentidadeArquivo? Identidade);

public sealed record ProgressoAnalise(string PastaAtual, long Arquivos, long Pastas, long Bytes, int Ignorados);

public sealed record ResultadoAnalise(
    IReadOnlyList<string> Raizes,
    IReadOnlyList<ItemRanking> MaioresPastas,
    IReadOnlyList<ItemRanking> MaioresArquivos,
    long TotalLogico,
    long? TotalAlocado,
    long Arquivos,
    long Pastas,
    long HardLinksDeduplicados,
    IReadOnlyList<ItemIgnorado> Ignorados,
    bool Cancelada,
    bool AlocadoDisponivel,
    DateTimeOffset Em)
{
    public bool CoberturaParcial => Cancelada || Ignorados.Count > 0;

    public bool EstimativaIncerta => HardLinksDeduplicados > 0 || !AlocadoDisponivel || CoberturaParcial;
}

/// <summary>
/// Analisa uma ou mais raízes só por metadados: rankings independentes de maiores pastas e arquivos,
/// totais lógico e alocado, hard links contados uma vez, reparse points e placeholders não seguidos.
/// </summary>
public sealed class AnalisadorDisco
{
    private readonly IEnumeradorDisco _enumerador;

    public AnalisadorDisco(IEnumeradorDisco enumerador)
    {
        _enumerador = enumerador ?? throw new ArgumentNullException(nameof(enumerador));
    }

    public int LimitePastas { get; init; } = 500;

    public int LimiteArquivos { get; init; } = 1000;

    public ResultadoAnalise Analisar(IReadOnlyList<string> raizes, IProgress<ProgressoAnalise>? progresso, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(raizes);
        var comparador = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var pastas = new Dictionary<string, AgregadoPasta>(comparador);
        var maioresArquivos = new PriorityQueue<ItemRanking, long>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var ignorados = new List<ItemIgnorado>();
        long totalLog = 0, totalAloc = 0, nArq = 0, nPastas = 0, dedup = 0;
        var alocadoOk = _enumerador.ForneceAlocadoEIdentidade;
        var cancelada = false;
        var ultimoProgresso = Environment.TickCount64;
        var raizesNormalizadas = new List<string>();

        foreach (var raizOriginal in raizes)
        {
            var raiz = Path.GetFullPath(raizOriginal);
            raizesNormalizadas.Add(raiz);
            if (!Directory.Exists(raiz))
            {
                ignorados.Add(new(raiz, "Pasta ou unidade indisponível"));
                continue;
            }

            var pilha = new Stack<string>();
            pilha.Push(raiz);
            pastas[raiz] = new AgregadoPasta(null, Directory.GetLastWriteTimeUtc(raiz), null, null);
            while (pilha.Count > 0)
            {
                if (ct.IsCancellationRequested)
                {
                    cancelada = true;
                    break;
                }

                var atual = pilha.Pop();
                nPastas++;
                List<EntradaDisco> filhos;
                try
                {
                    filhos = _enumerador.ListarFilhos(atual).ToList();
                }
                catch (UnauthorizedAccessException)
                {
                    ignorados.Add(new(atual, "Acesso negado"));
                    continue;
                }
                catch (DirectoryNotFoundException)
                {
                    ignorados.Add(new(atual, "Removida durante a análise"));
                    continue;
                }
                catch (IOException ex)
                {
                    ignorados.Add(new(atual, "Erro de leitura: " + ex.Message));
                    continue;
                }

                foreach (var e in filhos)
                {
                    if (AtributosArquivo.EhLink(e.Atributos))
                    {
                        ignorados.Add(new(e.Caminho, DescreverLink(e.TagReparse) + " (não seguido)"));
                        continue;
                    }

                    if (e.EhPasta)
                    {
                        pastas[e.Caminho] = new AgregadoPasta(atual, e.UltimaEscritaUtc, e.SerialVolume, e.IdArquivo);
                        pilha.Push(e.Caminho);
                        continue;
                    }

                    if (AtributosArquivo.EhPlaceholderNuvem(e.Atributos))
                    {
                        ignorados.Add(new(e.Caminho, "Arquivo na nuvem sem conteúdo local (não aberto)"));
                        continue;
                    }

                    if (e.IdArquivo is not null && !ids.Add(e.SerialVolume + ":" + e.IdArquivo))
                    {
                        dedup++;
                        continue;
                    }

                    nArq++;
                    totalLog += e.TamanhoLogico;
                    if (e.TamanhoAlocado is { } al)
                    {
                        totalAloc += al;
                    }
                    else
                    {
                        alocadoOk = false;
                    }

                    var item = new ItemRanking(e.Caminho, false, e.TamanhoLogico, e.TamanhoAlocado, e.UltimaEscritaUtc, e.Atributos, 1,
                        new IdentidadeArquivo(e.SerialVolume, e.IdArquivo, e.TamanhoLogico, e.UltimaEscritaUtc, e.Atributos));
                    var chave = e.TamanhoAlocado ?? e.TamanhoLogico;
                    if (maioresArquivos.Count < LimiteArquivos)
                    {
                        maioresArquivos.Enqueue(item, chave);
                    }
                    else if (maioresArquivos.TryPeek(out _, out var menor) && chave > menor)
                    {
                        maioresArquivos.DequeueEnqueue(item, chave);
                    }

                    // Soma no pai e em todos os ancestrais até a raiz.
                    var p = atual;
                    while (p is not null && pastas.TryGetValue(p, out var ag))
                    {
                        ag.Logico += e.TamanhoLogico;
                        ag.Alocado += e.TamanhoAlocado ?? e.TamanhoLogico;
                        ag.Arquivos++;
                        p = ag.Pai;
                    }
                }

                if (progresso is not null && Environment.TickCount64 - ultimoProgresso > 200)
                {
                    ultimoProgresso = Environment.TickCount64;
                    progresso.Report(new ProgressoAnalise(atual, nArq, nPastas, totalLog, ignorados.Count));
                }
            }

            if (cancelada)
            {
                break;
            }
        }

        var raizSet = new HashSet<string>(raizesNormalizadas, comparador);
        var topPastas = pastas
            .Where(kv => !raizSet.Contains(kv.Key))
            .OrderByDescending(kv => alocadoOk ? kv.Value.Alocado : kv.Value.Logico)
            .Take(LimitePastas)
            .Select(kv => new ItemRanking(kv.Key, true, kv.Value.Logico, alocadoOk ? kv.Value.Alocado : null, kv.Value.UltimaEscrita,
                AtributosArquivo.Directory, kv.Value.Arquivos, new IdentidadeArquivo(kv.Value.Serial, kv.Value.Id, 0, kv.Value.UltimaEscrita, AtributosArquivo.Directory)))
            .ToList();
        var topArquivos = new List<ItemRanking>(maioresArquivos.Count);
        while (maioresArquivos.TryDequeue(out var it, out _))
        {
            topArquivos.Add(it);
        }

        topArquivos.Reverse();
        progresso?.Report(new ProgressoAnalise(string.Empty, nArq, nPastas, totalLog, ignorados.Count));
        return new ResultadoAnalise(raizesNormalizadas, topPastas, topArquivos, totalLog, alocadoOk ? totalAloc : null, nArq, nPastas, dedup,
            ignorados, cancelada, alocadoOk, DateTimeOffset.Now);
    }

    public static string DescreverLink(uint tag) => tag switch
    {
        0xA0000003 => "Junção ou ponto de montagem",
        0xA000000C => "Link simbólico",
        0 => "Link ou ponto de nova análise",
        _ => $"Ponto de nova análise (tag 0x{tag:X8})",
    };

    private sealed class AgregadoPasta(string? pai, DateTime ultimaEscrita, ulong? serial, string? id)
    {
        public string? Pai { get; } = pai;
        public ulong? Serial { get; } = serial;
        public string? Id { get; } = id;
        public DateTime UltimaEscrita { get; } = ultimaEscrita;
        public long Logico { get; set; }
        public long Alocado { get; set; }
        public int Arquivos { get; set; }
    }
}
