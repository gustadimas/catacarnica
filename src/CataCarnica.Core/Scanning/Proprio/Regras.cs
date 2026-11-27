using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace CataCarnica.Core.Scanning.Proprio;

public sealed class FormatoRegrasException(string mensagem) : Exception(mensagem)
{
    public FormatoRegrasException()
        : this("Pacote de regras inválido.")
    {
    }

    public FormatoRegrasException(string mensagem, Exception interna)
        : this(mensagem + " " + interna?.Message)
    {
    }
}

public enum EfeitoRegra
{
    Deteccao,
    Pontos,
}

/// <summary>Uma cadeia de busca já compilada. <see cref="Curinga"/> marca os bytes "??".</summary>
public sealed record CadeiaRegra(string Id, byte[] Padrao, bool[] Curinga, bool SemCaixa, bool Palavra, long? OffsetMin, long? OffsetMax, int AncoraInicio, int AncoraTamanho)
{
    public bool Simples => !Palavra && AncoraInicio == 0 && AncoraTamanho == Padrao.Length;
}

public abstract record CondicaoRegra
{
    public abstract bool Avaliar(IReadOnlySet<string> casadas);
}

public sealed record CondicaoCadeia(string Id) : CondicaoRegra
{
    public override bool Avaliar(IReadOnlySet<string> casadas) => casadas.Contains(Id);
}

public sealed record CondicaoGrupo(string Tipo, int N, IReadOnlyList<CondicaoRegra> De) : CondicaoRegra
{
    public override bool Avaliar(IReadOnlySet<string> casadas)
    {
        var ok = De.Count(c => c.Avaliar(casadas));
        return Tipo switch
        {
            "all" => ok == De.Count,
            "any" => ok > 0,
            _ => ok >= N,
        };
    }
}

public sealed record PrefixoHashRegra(int Bytes, byte[] Sha256, string? SufixoPermitido);

public sealed record Regra(
    string Id,
    string Descricao,
    EfeitoRegra Efeito,
    string Rotulo,
    int Pontos,
    string Familia,
    IReadOnlyList<string> Alvos,
    long? TamanhoMin,
    long? TamanhoMax,
    IReadOnlyList<CadeiaRegra> Cadeias,
    CondicaoRegra? Condicao,
    PrefixoHashRegra? PrefixoHash)
{
    public bool AplicaA(IReadOnlySet<string> categorias, long tamanho) =>
        (Alvos.Count == 0 || Alvos.Any(categorias.Contains))
        && (TamanhoMin is not { } min || tamanho >= min)
        && (TamanhoMax is not { } max || tamanho <= max);
}

public sealed record AcertoRegra(Regra Regra, IReadOnlyList<string> Cadeias);

/// <summary>
/// Pacote de regras no formato próprio <c>cc-regras/1</c> (docs/research/v2/V §7): cadeias texto/hex com "??",
/// condições all/any/n aninhadas, limites de tamanho e offset, e prefixo por hash. Sem regex: desempenho previsível.
/// </summary>
public sealed class PacoteRegras
{
    public const string Formato = "cc-regras/1";
    public const int ProfundidadeMaxima = 4;
    public const int CandidatosPorCadeia = 64;

    private PacoteRegras(string versao, IReadOnlyList<Regra> regras)
    {
        Versao = versao;
        Regras = regras;
        var sensiveis = new List<byte[]>();
        var dobradas = new List<byte[]>();
        var mapaS = new List<(int Regra, int Cadeia)>();
        var mapaD = new List<(int Regra, int Cadeia)>();
        for (var r = 0; r < regras.Count; r++)
        {
            for (var c = 0; c < regras[r].Cadeias.Count; c++)
            {
                var cad = regras[r].Cadeias[c];
                var ancora = cad.Padrao.AsSpan(cad.AncoraInicio, cad.AncoraTamanho).ToArray();
                if (cad.SemCaixa)
                {
                    AhoCorasick.Dobrar(ancora, ancora);
                    dobradas.Add(ancora);
                    mapaD.Add((r, c));
                }
                else
                {
                    sensiveis.Add(ancora);
                    mapaS.Add((r, c));
                }
            }
        }

        Sensivel = sensiveis.Count > 0 ? AhoCorasick.Construir(sensiveis) : null;
        Dobrado = dobradas.Count > 0 ? AhoCorasick.Construir(dobradas) : null;
        MapaSensivel = mapaS;
        MapaDobrado = mapaD;
    }

    public string Versao { get; }

    public IReadOnlyList<Regra> Regras { get; }

    internal AhoCorasick? Sensivel { get; }

    internal AhoCorasick? Dobrado { get; }

    internal IReadOnlyList<(int Regra, int Cadeia)> MapaSensivel { get; }

    internal IReadOnlyList<(int Regra, int Cadeia)> MapaDobrado { get; }

    /// <summary>Pacote embutido no app (strings em hexadecimal para não disparar outros antivírus).</summary>
    public static PacoteRegras Embutido()
    {
        using var s = typeof(PacoteRegras).Assembly.GetManifestResourceStream("CataCarnica.Core.Scanning.Proprio.regras.json")
            ?? throw new FormatoRegrasException("Pacote de regras embutido ausente.");
        using var r = new StreamReader(s, Encoding.UTF8);
        return Carregar(r.ReadToEnd());
    }

    public static PacoteRegras Carregar(string json)
    {
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        }
        catch (JsonException ex)
        {
            throw new FormatoRegrasException("JSON inválido.", ex);
        }

        using (doc)
        {
            var raiz = doc.RootElement;
            if (Texto(raiz, "formato") != Formato)
            {
                throw new FormatoRegrasException($"Formato esperado: {Formato}.");
            }

            var regras = new List<Regra>();
            var ids = new HashSet<string>(StringComparer.Ordinal);
            if (!raiz.TryGetProperty("regras", out var lista) || lista.ValueKind != JsonValueKind.Array)
            {
                throw new FormatoRegrasException("Campo \"regras\" ausente.");
            }

            foreach (var el in lista.EnumerateArray())
            {
                var r = LerRegra(el);
                if (!ids.Add(r.Id))
                {
                    throw new FormatoRegrasException($"Regra repetida: {r.Id}.");
                }

                regras.Add(r);
            }

            return new PacoteRegras(Texto(raiz, "versao") ?? "?", regras);
        }
    }

    private static string? Texto(JsonElement e, string nome) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(nome, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static long? Numero(JsonElement e, string nome) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(nome, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt64() : null;

    private static bool Booleano(JsonElement e, string nome) =>
        e.TryGetProperty(nome, out var v) && v.ValueKind == JsonValueKind.True;

    private static Regra LerRegra(JsonElement el)
    {
        var id = Texto(el, "id") ?? throw new FormatoRegrasException("Regra sem id.");
        string Erro(string m) => $"Regra {id}: {m}";
        var efeito = Texto(el, "efeito") switch
        {
            "deteccao" => EfeitoRegra.Deteccao,
            "pontos" => EfeitoRegra.Pontos,
            var x => throw new FormatoRegrasException(Erro($"efeito desconhecido \"{x}\".")),
        };
        var pontos = (int)(Numero(el, "pontos") ?? 0);
        if (efeito == EfeitoRegra.Pontos && (pontos is <= 0 or > 100 || Texto(el, "familia") is null))
        {
            throw new FormatoRegrasException(Erro("regra de pontos precisa de \"pontos\" (1–100) e \"familia\"."));
        }

        var alvos = el.TryGetProperty("alvo", out var a) && a.ValueKind == JsonValueKind.Array
            ? a.EnumerateArray().Select(x => x.GetString() ?? string.Empty).Where(x => x.Length > 0).ToList()
            : [];
        long? tmin = null, tmax = null;
        if (el.TryGetProperty("tamanho", out var t))
        {
            tmin = Numero(t, "min");
            tmax = Numero(t, "max");
        }

        PrefixoHashRegra? prefixo = null;
        if (el.TryGetProperty("prefixoHash", out var ph))
        {
            var hex = Texto(ph, "sha256") ?? string.Empty;
            var bytes = (int)(Numero(ph, "bytes") ?? 0);
            if (hex.Length != 64 || bytes is <= 0 or > 65536)
            {
                throw new FormatoRegrasException(Erro("prefixoHash inválido."));
            }

            prefixo = new PrefixoHashRegra(bytes, Convert.FromHexString(hex), Texto(el, "sufixoPermitido"));
        }

        var cadeias = new List<CadeiaRegra>();
        if (el.TryGetProperty("strings", out var ss) && ss.ValueKind == JsonValueKind.Array)
        {
            foreach (var s in ss.EnumerateArray())
            {
                cadeias.AddRange(LerCadeia(s, Erro));
            }
        }

        if (cadeias.Count == 0 && prefixo is null)
        {
            throw new FormatoRegrasException(Erro("sem strings e sem prefixoHash."));
        }

        var idsCadeias = cadeias.Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
        CondicaoRegra? cond = null;
        if (el.TryGetProperty("condicao", out var c))
        {
            cond = LerCondicao(c, idsCadeias, 1, Erro);
        }
        else if (cadeias.Count > 0)
        {
            cond = new CondicaoGrupo("any", 1, idsCadeias.Select(x => (CondicaoRegra)new CondicaoCadeia(x)).ToList());
        }

        return new Regra(id, Texto(el, "descricao") ?? id, efeito, Texto(el, "rotulo") ?? Texto(el, "descricao") ?? id, pontos,
            Texto(el, "familia") ?? string.Empty, alvos, tmin, tmax, cadeias, cond, prefixo);
    }

    private static IEnumerable<CadeiaRegra> LerCadeia(JsonElement s, Func<string, string> erro)
    {
        var id = Texto(s, "id") ?? throw new FormatoRegrasException(erro("string sem id."));
        var semCaixa = Booleano(s, "nocase");
        var palavra = Booleano(s, "palavra");
        long? omin = null, omax = null;
        if (s.TryGetProperty("offset", out var o))
        {
            omin = Numero(o, "min");
            omax = Numero(o, "max");
        }

        byte[] padrao;
        bool[] curinga;
        var texto = Texto(s, "texto");
        var hex = Texto(s, "hex");
        if (texto is not null)
        {
            padrao = Encoding.UTF8.GetBytes(texto);
            curinga = new bool[padrao.Length];
        }
        else if (hex is not null)
        {
            var partes = hex.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .SelectMany(p => p.Length % 2 == 0 ? Enumerable.Range(0, p.Length / 2).Select(i => p.Substring(i * 2, 2)) : throw new FormatoRegrasException(erro($"hex ímpar em \"{id}\".")))
                .ToList();
            padrao = new byte[partes.Count];
            curinga = new bool[partes.Count];
            for (var i = 0; i < partes.Count; i++)
            {
                if (partes[i] == "??")
                {
                    curinga[i] = true;
                }
                else if (!byte.TryParse(partes[i], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out padrao[i]))
                {
                    throw new FormatoRegrasException(erro($"hex inválido em \"{id}\"."));
                }
            }
        }
        else
        {
            throw new FormatoRegrasException(erro($"string \"{id}\" sem texto nem hex."));
        }

        yield return Compilar(id, padrao, curinga, semCaixa, palavra, omin, omax, erro);
        if (Booleano(s, "wide"))
        {
            var w = new byte[padrao.Length * 2];
            var wc = new bool[padrao.Length * 2];
            for (var i = 0; i < padrao.Length; i++)
            {
                w[i * 2] = padrao[i];
                wc[i * 2] = curinga[i];
            }

            yield return Compilar(id, w, wc, semCaixa, palavra, omin, omax, erro);
        }
    }

    private static CadeiaRegra Compilar(string id, byte[] p, bool[] c, bool semCaixa, bool palavra, long? omin, long? omax, Func<string, string> erro)
    {
        int melhorIni = 0, melhorTam = 0, ini = 0;
        for (var i = 0; i <= p.Length; i++)
        {
            if (i == p.Length || c[i])
            {
                if (i - ini > melhorTam)
                {
                    melhorIni = ini;
                    melhorTam = i - ini;
                }

                ini = i + 1;
            }
        }

        if (melhorTam < 3)
        {
            throw new FormatoRegrasException(erro($"string \"{id}\" sem âncora literal de 3 bytes ou mais."));
        }

        return new CadeiaRegra(id, p, c, semCaixa, palavra, omin, omax, melhorIni, melhorTam);
    }

    private static CondicaoRegra LerCondicao(JsonElement c, HashSet<string> ids, int profundidade, Func<string, string> erro)
    {
        if (profundidade > ProfundidadeMaxima)
        {
            throw new FormatoRegrasException(erro("condição aninhada demais."));
        }

        if (c.ValueKind == JsonValueKind.String)
        {
            var id = c.GetString()!;
            return ids.Contains(id) ? new CondicaoCadeia(id) : throw new FormatoRegrasException(erro($"condição cita string inexistente \"{id}\"."));
        }

        var tipo = Texto(c, "tipo");
        if (tipo is not ("all" or "any" or "n") || !c.TryGetProperty("de", out var de) || de.ValueKind != JsonValueKind.Array)
        {
            throw new FormatoRegrasException(erro("condição inválida (use all, any ou n com \"de\")."));
        }

        var filhos = de.EnumerateArray().Select(x => LerCondicao(x, ids, profundidade + 1, erro)).ToList();
        var n = (int)(Numero(c, "n") ?? 1);
        if (filhos.Count == 0 || (tipo == "n" && (n < 1 || n > filhos.Count)))
        {
            throw new FormatoRegrasException(erro("condição vazia ou n fora do intervalo."));
        }

        return new CondicaoGrupo(tipo, n, filhos);
    }
}

/// <summary>Estado de casamento de um arquivo: alimentado em blocos, concluído com acesso aleatório para conferir curingas e bordas.</summary>
public sealed class AvaliadorRegras
{
    private readonly PacoteRegras _p;
    private readonly List<long>[][] _candidatos;
    private readonly Action<int, long> _aoSensivel;
    private readonly Action<int, long> _aoDobrado;
    private byte[] _dobra = [];
    private int _estadoS;
    private int _estadoD;

    public AvaliadorRegras(PacoteRegras pacote)
    {
        ArgumentNullException.ThrowIfNull(pacote);
        _p = pacote;
        _candidatos = pacote.Regras.Select(r => r.Cadeias.Select(_ => new List<long>()).ToArray()).ToArray();
        _aoSensivel = (id, fim) => Registrar(_p.MapaSensivel[id], fim);
        _aoDobrado = (id, fim) => Registrar(_p.MapaDobrado[id], fim);
    }

    private void Registrar((int Regra, int Cadeia) alvo, long fimAncora)
    {
        var lista = _candidatos[alvo.Regra][alvo.Cadeia];
        if (lista.Count < PacoteRegras.CandidatosPorCadeia)
        {
            var cad = _p.Regras[alvo.Regra].Cadeias[alvo.Cadeia];
            lista.Add(fimAncora - (cad.AncoraInicio + cad.AncoraTamanho - 1));
        }
    }

    public void Alimentar(ReadOnlySpan<byte> bloco, long offset)
    {
        if (_p.Sensivel is { } s)
        {
            _estadoS = s.Alimentar(_estadoS, bloco, offset, _aoSensivel);
        }

        if (_p.Dobrado is { } d)
        {
            if (_dobra.Length < bloco.Length)
            {
                _dobra = new byte[bloco.Length];
            }

            AhoCorasick.Dobrar(bloco, _dobra);
            _estadoD = d.Alimentar(_estadoD, _dobra.AsSpan(0, bloco.Length), offset, _aoDobrado);
        }
    }

    /// <summary>Confere candidatos e condições. <paramref name="inicio"/> = primeiros bytes do arquivo (para prefixo por hash).</summary>
    public IReadOnlyList<AcertoRegra> Concluir(IFonteBytes fonte, IReadOnlySet<string> categorias, ReadOnlySpan<byte> inicio)
    {
        ArgumentNullException.ThrowIfNull(fonte);
        var acertos = new List<AcertoRegra>();
        for (var r = 0; r < _p.Regras.Count; r++)
        {
            var regra = _p.Regras[r];
            if (!regra.AplicaA(categorias, fonte.Tamanho))
            {
                continue;
            }

            if (regra.PrefixoHash is { } ph && !ConferePrefixo(ph, inicio, fonte.Tamanho))
            {
                continue;
            }

            var casadas = new HashSet<string>(StringComparer.Ordinal);
            for (var c = 0; c < regra.Cadeias.Count; c++)
            {
                var cad = regra.Cadeias[c];
                if (!casadas.Contains(cad.Id) && _candidatos[r][c].Any(ini => Confere(cad, ini, fonte)))
                {
                    casadas.Add(cad.Id);
                }
            }

            if (regra.Condicao is null || regra.Condicao.Avaliar(casadas))
            {
                acertos.Add(new AcertoRegra(regra, casadas.Order(StringComparer.Ordinal).ToList()));
            }
        }

        return acertos;
    }

    /// <summary>Atalho para conteúdo em memória (scripts normalizados, payloads decodificados).</summary>
    public static IReadOnlyList<AcertoRegra> AvaliarMemoria(PacoteRegras pacote, ReadOnlyMemory<byte> dados, IReadOnlySet<string> categorias)
    {
        var a = new AvaliadorRegras(pacote);
        a.Alimentar(dados.Span, 0);
        return a.Concluir(new FonteMemoria(dados), categorias, dados.Span[..Math.Min(dados.Length, 65536)]);
    }

    private static bool ConferePrefixo(PrefixoHashRegra ph, ReadOnlySpan<byte> inicio, long tamanho)
    {
        if (tamanho < ph.Bytes || inicio.Length < ph.Bytes)
        {
            return false;
        }

        Span<byte> h = stackalloc byte[32];
        SHA256.HashData(inicio[..ph.Bytes], h);
        if (!h.SequenceEqual(ph.Sha256))
        {
            return false;
        }

        if (tamanho == ph.Bytes)
        {
            return true;
        }

        if (ph.SufixoPermitido != "whitespace-eicar" || inicio.Length < tamanho)
        {
            return false;
        }

        foreach (var b in inicio[ph.Bytes..(int)tamanho])
        {
            if (b is not ((byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n' or 0x1A))
            {
                return false;
            }
        }

        return true;
    }

    private static bool Confere(CadeiaRegra c, long ini, IFonteBytes f)
    {
        if (ini < 0 || (c.OffsetMin is { } min && ini < min) || (c.OffsetMax is { } max && ini > max))
        {
            return false;
        }

        if (c.Simples)
        {
            return true;
        }

        var antes = c.Palavra && ini > 0 ? 1 : 0;
        var buf = new byte[c.Padrao.Length + antes + (c.Palavra ? 1 : 0)];
        var n = f.Ler(ini - antes, buf);
        if (n < antes + c.Padrao.Length)
        {
            return false;
        }

        for (var i = 0; i < c.Padrao.Length; i++)
        {
            if (c.Curinga[i])
            {
                continue;
            }

            var b = buf[antes + i];
            var p = c.Padrao[i];
            if (c.SemCaixa)
            {
                b = b is >= (byte)'A' and <= (byte)'Z' ? (byte)(b | 0x20) : b;
                p = p is >= (byte)'A' and <= (byte)'Z' ? (byte)(p | 0x20) : p;
            }

            if (b != p)
            {
                return false;
            }
        }

        if (c.Palavra)
        {
            if (antes == 1 && EhPalavra(buf[0]))
            {
                return false;
            }

            if (n > antes + c.Padrao.Length && EhPalavra(buf[antes + c.Padrao.Length]))
            {
                return false;
            }
        }

        return true;

        static bool EhPalavra(byte b) => b is (>= (byte)'a' and <= (byte)'z') or (>= (byte)'A' and <= (byte)'Z') or (>= (byte)'0' and <= (byte)'9') or (byte)'_';
    }
}
