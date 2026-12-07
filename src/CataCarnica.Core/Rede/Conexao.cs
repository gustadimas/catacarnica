using System.Globalization;
using CataCarnica.Core.Simples;

namespace CataCarnica.Core.Rede;

/// <summary>Média, oscilação e perda de uma série de pings (null = sem resposta).</summary>
public sealed record SeriePing(IReadOnlyList<double?> Amostras)
{
    public int Enviados => Amostras.Count;

    public int Respondidos => Amostras.Count(a => a is not null);

    /// <summary>Perda em % (0–100).</summary>
    public double Perda => Enviados == 0 ? 0 : 100.0 * (Enviados - Respondidos) / Enviados;

    public double? Media => Respondidos == 0 ? null : Amostras.Where(a => a is not null).Average(a => a!.Value);

    /// <summary>Oscilação (jitter): média da diferença entre respostas seguidas, como nos medidores de jogo e no RFC 3550.</summary>
    public double? Oscilacao
    {
        get
        {
            var r = Amostras.Where(a => a is not null).Select(a => a!.Value).ToList();
            if (r.Count < 2)
            {
                return null;
            }

            double soma = 0;
            for (var i = 1; i < r.Count; i++)
            {
                soma += Math.Abs(r[i] - r[i - 1]);
            }

            return soma / (r.Count - 1);
        }
    }

    public bool NadaVoltou => Enviados > 0 && Respondidos == 0;
}

/// <summary>O que o cartão "Sua conexão para jogos" mostra.</summary>
public sealed record ResultadoConexao(Tom Tom, string Linha, string? Nota);

/// <summary>
/// Regras do cartão de conexão (estados.md §6c, 07/12). O roteador separa "rede da sua casa" de "caminho da operadora";
/// São Paulo é medido até os servidores da Valve (os da Riot não são públicos).
/// </summary>
public static class AvaliadorConexao
{
    /// <summary>Perda a partir da qual é problema (2% já aparece como travadinha).</summary>
    public const double PerdaRuim = 2;

    /// <summary>Oscilação a partir da qual vale avisar (ms).</summary>
    public const double OscilacaoAlta = 10;

    /// <summary>Ping até São Paulo a partir do qual vale avisar (ms).</summary>
    public const double PingAlto = 80;

    public const string NotaRota =
        "Medido até os servidores da Valve em São Paulo (CS2). O Valorant também fica em São Paulo, mas a rota da sua operadora até a Riot pode ser outra.";

    public static ResultadoConexao Avaliar(SeriePing? roteador, SeriePing? saoPaulo, bool wifi, bool temRede)
    {
        saoPaulo ??= new SeriePing([]);
        var meio = wifi ? "Wi-Fi" : "cabo";
        if (!temRede || (saoPaulo.Respondidos == 0 && roteador is null or { Respondidos: 0 }))
        {
            return new(Tom.Neutro, "Sem internet agora", null);
        }

        if (roteador is { Respondidos: > 0 } r && r.Perda >= PerdaRuim)
        {
            return new(Tom.Ruim, $"Perda de {Pct(r.Perda)} já no seu roteador · {meio}",
                wifi ? "O problema está na rede da sua casa: aproxime do roteador ou use cabo." : "O problema está na rede da sua casa: confira o cabo e reinicie o roteador.");
        }

        if (saoPaulo.Respondidos == 0)
        {
            var casa = roteador is { Media: { } mr } ? $" · roteador {Ms(mr)}, sem perda" : string.Empty;
            return new(Tom.Atencao, "Não consegui medir até São Paulo agora" + casa, null);
        }

        var media = saoPaulo.Media!.Value;
        if (saoPaulo.Perda >= PerdaRuim)
        {
            return new(Tom.Ruim, $"Até São Paulo {Ms(media)} · {Pct(saoPaulo.Perda)} de perda · {meio}",
                "A rede da sua casa está bem (roteador sem perda). A perda está no caminho da operadora: vale reclamar com ela.");
        }

        var osc = saoPaulo.Oscilacao ?? 0;
        var linha = $"Até São Paulo {Ms(media)} · oscilação {Ms(osc)} · sem perda · {meio}";
        var ruimJogo = osc >= OscilacaoAlta || media >= PingAlto;
        if (wifi)
        {
            return new(ruimJogo ? Tom.Atencao : Tom.Bom, linha, "Você faz: use cabo. O Wi-Fi oscila mais e isso aparece como travadinha na partida.");
        }

        if (media >= PingAlto)
        {
            return new(Tom.Atencao, linha, "Ping alto até São Paulo. Se você mora longe, é normal; se não, vale falar com a operadora.");
        }

        return new(ruimJogo ? Tom.Atencao : Tom.Bom, linha, NotaRota);
    }

    private static string Ms(double v) => Math.Round(v, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture) + " ms";

    private static string Pct(double v) => Math.Round(v, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture) + "%";
}
