using System.Globalization;

namespace CataCarnica.Core.Games;

public enum EsquemaPresentMon
{
    NaoSuportado,
    V1,
    V2Unificado,
    V2Puro,
    V200,
}

public sealed record GrupoCaptura(string Aplicacao, string ProcessId, string SwapChain)
{
    public override string ToString() => $"{Aplicacao} (PID {ProcessId}, swap chain {SwapChain})";
}

public sealed record SerieCaptura(string Nome, string Descricao, IReadOnlyList<double> ValoresMs, int Descartados);

public sealed record FluxoCaptura(
    GrupoCaptura Grupo,
    SerieCaptura Apresentacao,
    SerieCaptura? Exibicao,
    SerieCaptura? GpuBusy,
    IReadOnlyDictionary<string, int> ModosApresentacao,
    IReadOnlyDictionary<string, int> SyncIntervals);

public sealed record CapturaImportada(
    string Origem,
    EsquemaPresentMon Esquema,
    IReadOnlyList<string> Colunas,
    IReadOnlyList<FluxoCaptura> Fluxos,
    IReadOnlyList<string> Avisos)
{
    /// <summary>Fluxo padrão: maior soma da série principal. O usuário pode trocar.</summary>
    public FluxoCaptura? FluxoPadrao => Fluxos.OrderByDescending(f => f.Apresentacao.ValoresMs.Sum()).FirstOrDefault();
}

public sealed class FormatoCapturaException(string mensagem) : Exception(mensagem)
{
    public FormatoCapturaException()
        : this("Formato de captura não suportado.")
    {
    }

    public FormatoCapturaException(string mensagem, Exception interna)
        : this(mensagem + " " + interna?.Message)
    {
    }
}

/// <summary>
/// Importa CSV do PresentMon (1.7–1.9.x, 2.0.0, 2.1–2.3.0, 2.3.1–2.6.0) por detecção de cabeçalho
/// (docs/research/D-jogos-medicao.md §3.1–3.2). Nunca mistura swap chains.
/// </summary>
public static class ImportadorPresentMon
{
    public const long TamanhoMaximoBytes = 512L * 1024 * 1024;

    public static EsquemaPresentMon DetectarEsquema(IReadOnlyCollection<string> colunas)
    {
        ArgumentNullException.ThrowIfNull(colunas);
        var c = new HashSet<string>(colunas, StringComparer.OrdinalIgnoreCase);
        if (c.Contains("Dropped") && c.Contains("msBetweenPresents"))
        {
            return EsquemaPresentMon.V1;
        }

        if (c.Contains("MsBetweenPresents") && c.Contains("MsBetweenAppStart"))
        {
            return EsquemaPresentMon.V2Unificado;
        }

        if (c.Contains("FrameTime") && c.Contains("CPUBusy"))
        {
            return EsquemaPresentMon.V2Puro;
        }

        return c.Contains("CPUBusy") && c.Contains("CPUWait") ? EsquemaPresentMon.V200 : EsquemaPresentMon.NaoSuportado;
    }

    public static CapturaImportada ImportarArquivo(string caminho)
    {
        var info = new FileInfo(caminho);
        if (!info.Exists)
        {
            throw new FormatoCapturaException("Arquivo não encontrado.");
        }

        if (info.Length > TamanhoMaximoBytes)
        {
            throw new FormatoCapturaException($"Arquivo maior que {TamanhoMaximoBytes / (1024 * 1024)} MiB.");
        }

        using var leitor = new StreamReader(caminho, detectEncodingFromByteOrderMarks: true);
        return Importar(leitor, Path.GetFileName(caminho));
    }

    public static CapturaImportada Importar(TextReader leitor, string origem)
    {
        ArgumentNullException.ThrowIfNull(leitor);
        string? cabecalho;
        do
        {
            cabecalho = leitor.ReadLine();
        }
        while (cabecalho is not null && string.IsNullOrWhiteSpace(cabecalho));

        if (cabecalho is null)
        {
            throw new FormatoCapturaException("Arquivo vazio.");
        }

        cabecalho = cabecalho.TrimStart('﻿');
        if (cabecalho.Contains(';', StringComparison.Ordinal) && !cabecalho.Contains(',', StringComparison.Ordinal))
        {
            throw new FormatoCapturaException(
                "O arquivo usa ';' como separador (provavelmente regravado no Excel em pt-BR). Use o CSV original do PresentMon.");
        }

        var colunas = cabecalho.Split(',').Select(s => s.Trim()).ToList();
        var esquema = DetectarEsquema(colunas);
        if (esquema == EsquemaPresentMon.NaoSuportado)
        {
            throw new FormatoCapturaException("Cabeçalho não reconhecido como PresentMon. Colunas encontradas: " + string.Join(", ", colunas.Take(12)) + (colunas.Count > 12 ? "…" : string.Empty));
        }

        var idx = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < colunas.Count; i++)
        {
            idx.TryAdd(colunas[i], i);
        }

        int Col(string nome) => idx.TryGetValue(nome, out var i) ? i : -1;
        var cApp = Col("Application");
        var cPid = Col("ProcessID");
        var cSwap = Col("SwapChainAddress");
        var cModo = Col("PresentMode");
        var cSync = Col("SyncInterval");
        var cGpuBusy = esquema switch
        {
            EsquemaPresentMon.V2Unificado => Col("MsGPUBusy"),
            EsquemaPresentMon.V2Puro or EsquemaPresentMon.V200 => Col("GPUBusy"),
            _ => -1,
        };
        var cDropped = Col("Dropped");
        var (cApres, nomeApres, descApres, cApres2) = esquema switch
        {
            EsquemaPresentMon.V1 => (Col("msBetweenPresents"), "msBetweenPresents", "Cadência de apresentação (intervalo entre chamadas Present)", -1),
            EsquemaPresentMon.V2Unificado => (Col("MsBetweenPresents"), "MsBetweenPresents", "Cadência de apresentação (intervalo entre chamadas Present)", -1),
            EsquemaPresentMon.V2Puro => (Col("FrameTime"), "FrameTime", "Cadência de início do app (FrameTime ≈ MsBetweenAppStart)", -1),
            _ => (Col("CPUBusy"), "CPUBusy+CPUWait", "Cadência estimada (CPUBusy + CPUWait; esquema 2.0.0, validação pendente)", Col("CPUWait")),
        };
        var (cExib, nomeExib) = esquema switch
        {
            EsquemaPresentMon.V1 or EsquemaPresentMon.V2Unificado => (Col("MsBetweenDisplayChange"), "MsBetweenDisplayChange"),
            _ => (Col("DisplayedTime"), "DisplayedTime"),
        };

        var acumulado = new Dictionary<GrupoCaptura, Acumulador>();
        var avisos = new List<string>();
        var linhasMalformadas = 0;
        string? linha;
        var numero = 1;
        while ((linha = leitor.ReadLine()) is not null)
        {
            numero++;
            if (string.IsNullOrWhiteSpace(linha))
            {
                continue;
            }

            var campos = linha.Split(',');
            if (campos.Length < colunas.Count - 1)
            {
                linhasMalformadas++;
                continue;
            }

            var grupo = new GrupoCaptura(
                Campo(campos, cApp) ?? "?",
                Campo(campos, cPid) ?? "?",
                Campo(campos, cSwap) ?? "?");
            if (!acumulado.TryGetValue(grupo, out var a))
            {
                a = new Acumulador();
                acumulado[grupo] = a;
            }

            var ap = Numero(campos, cApres);
            if (cApres2 >= 0)
            {
                var w = Numero(campos, cApres2);
                ap = ap is { } x && w is { } y ? x + y : null;
            }

            if (ap is { } v)
            {
                a.Apresentacao.Add(v);
            }
            else
            {
                a.DescApres++;
            }

            if (cExib >= 0)
            {
                var dropped = cDropped >= 0 && Campo(campos, cDropped) == "1";
                var e = dropped ? null : Numero(campos, cExib);
                if (e is { } ev)
                {
                    a.Exibicao.Add(ev);
                }
                else
                {
                    a.DescExib++;
                }
            }

            if (cGpuBusy >= 0 && Numero(campos, cGpuBusy) is { } gb && ap is { })
            {
                a.GpuBusy.Add(gb);
                a.ApresComGpu.Add(ap.Value);
            }

            Contar(a.Modos, Campo(campos, cModo));
            Contar(a.Sync, Campo(campos, cSync));
        }

        if (linhasMalformadas > 0)
        {
            avisos.Add($"{linhasMalformadas} linhas com número de colunas incompatível foram ignoradas.");
        }

        if (esquema == EsquemaPresentMon.V200)
        {
            avisos.Add("Esquema 2.0.0: a série principal é estimada por CPUBusy + CPUWait (validação pendente). Prefira PresentMon 2.3.1 ou mais recente.");
        }

        var fluxos = acumulado
            .Where(kv => kv.Value.Apresentacao.Count > 0)
            .Select(kv => new FluxoCaptura(
                kv.Key,
                new SerieCaptura(nomeApres, descApres, kv.Value.Apresentacao, kv.Value.DescApres),
                cExib >= 0 ? new SerieCaptura(nomeExib, "Cadência de exibição (tempo de cada quadro na tela)", kv.Value.Exibicao, kv.Value.DescExib) : null,
                kv.Value.GpuBusy.Count > 0 ? new SerieCaptura("GPUBusy", "Tempo de GPU ocupada por quadro", kv.Value.GpuBusy, 0) : null,
                kv.Value.Modos,
                kv.Value.Sync))
            .ToList();
        if (fluxos.Count > 1)
        {
            avisos.Add($"A captura tem {fluxos.Count} fluxos (processo/swap chain). Escolha um; eles nunca são misturados.");
        }

        if (fluxos.Count == 0)
        {
            throw new FormatoCapturaException("Nenhuma amostra válida na série principal.");
        }

        return new CapturaImportada(origem, esquema, colunas, fluxos, avisos);

        static string? Campo(string[] campos, int i) => i >= 0 && i < campos.Length ? campos[i].Trim() : null;

        static double? Numero(string[] campos, int i)
        {
            var s = Campo(campos, i);
            return s is not null && !s.Equals("NA", StringComparison.OrdinalIgnoreCase)
                && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v)
                && double.IsFinite(v) && v > 0 ? v : null;
        }

        static void Contar(Dictionary<string, int> d, string? chave)
        {
            if (!string.IsNullOrEmpty(chave))
            {
                d[chave] = d.GetValueOrDefault(chave) + 1;
            }
        }
    }

    private sealed class Acumulador
    {
        public List<double> Apresentacao { get; } = [];
        public List<double> Exibicao { get; } = [];
        public List<double> GpuBusy { get; } = [];
        public List<double> ApresComGpu { get; } = [];
        public Dictionary<string, int> Modos { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, int> Sync { get; } = new(StringComparer.Ordinal);
        public int DescApres { get; set; }
        public int DescExib { get; set; }
    }
}
