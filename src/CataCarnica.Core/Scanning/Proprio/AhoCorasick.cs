namespace CataCarnica.Core.Scanning.Proprio;

/// <summary>
/// Autômato Aho-Corasick sobre bytes, com tabela de transição plana (estados × 256) e estado contínuo entre blocos.
/// Implementação própria (docs/research/v2/V §7).
/// </summary>
public sealed class AhoCorasick
{
    private readonly int[] _prox;
    private readonly int[][] _saidas;

    private AhoCorasick(int[] prox, int[][] saidas)
    {
        _prox = prox;
        _saidas = saidas;
    }

    public int Estados => _saidas.Length;

    public static AhoCorasick Construir(IReadOnlyList<byte[]> padroes)
    {
        ArgumentNullException.ThrowIfNull(padroes);
        var linhas = new List<int[]> { NovaLinha() };
        var saidas = new List<List<int>> { new() };
        for (var id = 0; id < padroes.Count; id++)
        {
            var p = padroes[id];
            if (p.Length == 0)
            {
                throw new ArgumentException("Padrão vazio.", nameof(padroes));
            }

            var s = 0;
            foreach (var b in p)
            {
                if (linhas[s][b] < 0)
                {
                    linhas[s][b] = linhas.Count;
                    linhas.Add(NovaLinha());
                    saidas.Add(new());
                }

                s = linhas[s][b];
            }

            saidas[s].Add(id);
        }

        var falha = new int[linhas.Count];
        var fila = new Queue<int>();
        for (var c = 0; c < 256; c++)
        {
            if (linhas[0][c] < 0)
            {
                linhas[0][c] = 0;
            }
            else
            {
                falha[linhas[0][c]] = 0;
                fila.Enqueue(linhas[0][c]);
            }
        }

        while (fila.Count > 0)
        {
            var r = fila.Dequeue();
            for (var c = 0; c < 256; c++)
            {
                var u = linhas[r][c];
                if (u < 0)
                {
                    linhas[r][c] = linhas[falha[r]][c];
                    continue;
                }

                fila.Enqueue(u);
                falha[u] = linhas[falha[r]][c];
                saidas[u].AddRange(saidas[falha[u]]);
            }
        }

        var prox = new int[linhas.Count * 256];
        for (var i = 0; i < linhas.Count; i++)
        {
            linhas[i].CopyTo(prox, i * 256);
        }

        return new AhoCorasick(prox, saidas.Select(l => l.Distinct().ToArray()).ToArray());

        static int[] NovaLinha()
        {
            var r = new int[256];
            Array.Fill(r, -1);
            return r;
        }
    }

    /// <summary>Alimenta um bloco. <paramref name="achado"/> recebe (id do padrão, offset do último byte do casamento).</summary>
    public int Alimentar(int estado, ReadOnlySpan<byte> bloco, long deslocamento, Action<int, long> achado)
    {
        ArgumentNullException.ThrowIfNull(achado);
        var prox = _prox;
        for (var i = 0; i < bloco.Length; i++)
        {
            estado = prox[(estado << 8) | bloco[i]];
            var s = _saidas[estado];
            if (s.Length != 0)
            {
                foreach (var id in s)
                {
                    achado(id, deslocamento + i);
                }
            }
        }

        return estado;
    }

    /// <summary>Dobra ASCII A–Z para minúsculas (para padrões sem distinção de maiúsculas).</summary>
    public static void Dobrar(ReadOnlySpan<byte> origem, Span<byte> destino)
    {
        for (var i = 0; i < origem.Length; i++)
        {
            var b = origem[i];
            destino[i] = b is >= (byte)'A' and <= (byte)'Z' ? (byte)(b | 0x20) : b;
        }
    }
}
