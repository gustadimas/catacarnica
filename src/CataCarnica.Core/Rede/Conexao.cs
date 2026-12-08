using System.Globalization;
using CataCarnica.Core.Simples;

namespace CataCarnica.Core.Rede;

/// <summary>Média, mediana, oscilação e perda de uma série de pings (null = sem resposta).</summary>
public sealed record SeriePing(IReadOnlyList<double?> Amostras)
{
    public int Enviados => Amostras.Count;

    public int Respondidos => Amostras.Count(a => a is not null);

    /// <summary>Perda em % (0–100).</summary>
    public double Perda => Enviados == 0 ? 0 : 100.0 * (Enviados - Respondidos) / Enviados;

    public double? Media => Respondidos == 0 ? null : Amostras.Where(a => a is not null).Average(a => a!.Value);

    /// <summary>Mediana: o "ping normal", sem ser puxado por um pico isolado.</summary>
    public double? Mediana
    {
        get
        {
            var r = Amostras.Where(a => a is not null).Select(a => a!.Value).Order().ToList();
            return r.Count == 0 ? null : r.Count % 2 == 1 ? r[r.Count / 2] : (r[(r.Count / 2) - 1] + r[r.Count / 2]) / 2;
        }
    }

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

    /// <summary>Sem a primeira medida (ela sempre sai mais lenta: o caminho ainda está sendo montado).</summary>
    public SeriePing SemAPrimeira() => Amostras.Count > 1 ? new SeriePing([.. Amostras.Skip(1)]) : this;
}

/// <summary>Até onde o ping de um jogo é medido.</summary>
public enum DestinoPing
{
    /// <summary>Servidores (relays) da Valve em São Paulo: CS2, Dota 2, Deadlock.</summary>
    ValveSaoPaulo,

    /// <summary>AWS São Paulo por UDP (a Riot hospeda o Valorant lá; o número bate com o do jogo). Apex também joga na AWS São Paulo.</summary>
    AwsSaoPaulo,

    /// <summary>Endereço oficial de teste de ping da Epic para o Brasil (ping-br.ds.on.epicgames.com): Fortnite.</summary>
    EpicSaoPaulo,

    /// <summary>Jogo online sem servidor público para medir (o servidor não responde ou o jogo não publica): não inventa número.</summary>
    SemServidor,
}

/// <summary>Quais jogos dá para medir e até onde (pesquisa de 07/12, testada no PC do Dev).</summary>
public static class CatalogoPing
{
    private static readonly (string[] Processos, string Jogo, DestinoPing Destino)[] Tabela =
    [
        (["cs2"], "CS2", DestinoPing.ValveSaoPaulo),
        (["dota2"], "Dota 2", DestinoPing.ValveSaoPaulo),
        (["deadlock", "project8"], "Deadlock", DestinoPing.ValveSaoPaulo),
        (["VALORANT", "VALORANT-Win64-Shipping"], "Valorant", DestinoPing.AwsSaoPaulo),
        (["r5apex", "r5apex_dx12"], "Apex Legends", DestinoPing.AwsSaoPaulo),
        (["FortniteClient-Win64-Shipping", "FortniteLauncher"], "Fortnite", DestinoPing.EpicSaoPaulo),
        (["LeagueClient", "League of Legends"], "League of Legends", DestinoPing.SemServidor),
        (["RainbowSix", "RainbowSix_Vulkan", "RainbowSix_BE", "RainbowSixGame"], "Rainbow Six Siege", DestinoPing.SemServidor),
        (["cod", "ModernWarfare", "BlackOps6", "BlackOpsColdWar"], "Call of Duty", DestinoPing.SemServidor),
        (["Overwatch"], "Overwatch 2", DestinoPing.SemServidor),
        (["TslGame"], "PUBG", DestinoPing.SemServidor),
        (["RocketLeague"], "Rocket League", DestinoPing.SemServidor),
        (["Marvel-Win64-Shipping", "MarvelRivals_Launcher"], "Marvel Rivals", DestinoPing.SemServidor),
    ];

    /// <summary>Um alvo por jogo online instalado (pelo nome do processo, sem .exe); os que dá para medir vêm primeiro.</summary>
    public static IReadOnlyList<(string Jogo, DestinoPing Destino)> Alvos(IEnumerable<string> processos)
    {
        var p = new HashSet<string>(processos, StringComparer.OrdinalIgnoreCase);
        return [.. Tabela.Where(t => t.Processos.Any(p.Contains)).Select(t => (t.Jogo, t.Destino))
            .OrderBy(t => t.Destino == DestinoPing.SemServidor).ThenBy(t => t.Jogo, StringComparer.CurrentCulture)];
    }
}

/// <summary>O ping medido para um jogo.</summary>
public sealed record PingJogo(string Jogo, DestinoPing Destino, SeriePing Serie);

/// <summary>Um bloco do cartão: número grande, barra colorida e o que ele significa.</summary>
public sealed record Medidor(string Titulo, string Valor, double Fracao, Tom Tom, string Frase);

/// <summary>O que o cartão "Sua conexão para jogos" mostra: uma linha por jogo e os blocos de oscilação e perda.</summary>
public sealed record PainelConexao(IReadOnlyList<Medidor> Jogos, IReadOnlyList<Medidor> Medidores, string Rodape, Tom Tom, string? Nota);

/// <summary>
/// Regras do cartão de conexão (estados.md §6c, revisado em 07/12). Um ping por jogo, oscilação e perda; o roteador
/// separa "rede da sua casa" de "caminho da operadora". Calibrado no PC do Dev: Valorant 49–50 ms no jogo e 49 ms na
/// AWS São Paulo; CS2 30 ms no jogo e 34 ms nos relays da Valve (o jogo mede pelo próprio caminho dele).
/// </summary>
public static class AvaliadorConexao
{
    public const double PingBom = 40;
    public const double PingAlto = 80;
    public const double OscilacaoBoa = 5;
    public const double OscilacaoAlta = 15;
    public const double PerdaRuim = 2;

    public static string Fonte(DestinoPing d) => d switch
    {
        DestinoPing.ValveSaoPaulo => "servidores da Valve em São Paulo",
        DestinoPing.AwsSaoPaulo => "AWS São Paulo",
        DestinoPing.EpicSaoPaulo => "teste oficial da Epic no Brasil",
        _ => "sem servidor público",
    };

    public static PainelConexao Avaliar(SeriePing? roteador, IReadOnlyList<PingJogo> jogos, bool wifi, bool temRede, string hora)
    {
        ArgumentNullException.ThrowIfNull(jogos);
        var meio = wifi ? "Wi-Fi" : "cabo";
        roteador = roteador?.SemAPrimeira();
        var semServidor = jogos.Where(j => j.Destino == DestinoPing.SemServidor).ToList();
        var js = jogos.Where(j => j.Destino != DestinoPing.SemServidor).Select(j => j with { Serie = j.Serie.SemAPrimeira() }).ToList();
        if (!temRede || (js.All(j => j.Serie.Respondidos == 0) && roteador is null or { Respondidos: 0 }))
        {
            return new([], [], "Sem internet agora", Tom.Neutro, null);
        }

        var linhas = new List<Medidor>();
        var medidores = new List<Medidor>();
        foreach (var j in js)
        {
            if (j.Serie.Mediana is not { } ms)
            {
                linhas.Add(new(j.Jogo, "—", 0, Tom.Neutro, "não respondeu agora"));
                continue;
            }

            var tom = ms <= PingBom ? Tom.Bom : ms <= PingAlto ? Tom.Atencao : Tom.Ruim;
            var frase = ms <= PingBom ? "ótimo para jogar" : ms <= PingAlto ? "dá para jogar" : "alto";
            linhas.Add(new(j.Jogo, Ms(ms), Math.Min(1, ms / 120), tom, frase));
        }

        linhas.AddRange(semServidor.Select(j => new Medidor(j.Jogo, "—", 0, Tom.Neutro, "sem servidor para medir")));

        var respondeu = js.Where(j => j.Serie.Respondidos > 0).ToList();
        var osc = respondeu.Count == 0 ? null : respondeu.Select(j => j.Serie.Oscilacao).Max();
        if (osc is { } o)
        {
            var tom = o <= OscilacaoBoa ? Tom.Bom : o <= OscilacaoAlta ? Tom.Atencao : Tom.Ruim;
            var frase = o <= OscilacaoBoa ? "estável" : o <= OscilacaoAlta ? "oscila um pouco" : "oscila muito";
            medidores.Add(new("Oscilação", Ms(o), Math.Min(1, o / 30), tom, frase));
        }
        else
        {
            medidores.Add(new("Oscilação", "—", 0, Tom.Neutro, "sem medida"));
        }

        var perda = respondeu.Count == 0 ? (double?)null : respondeu.Max(j => j.Serie.Perda);
        if (perda is { } p)
        {
            var tom = p == 0 ? Tom.Bom : p < PerdaRuim ? Tom.Atencao : Tom.Ruim;
            var frase = p == 0 ? "nada se perdeu" : p < PerdaRuim ? "perda pequena" : "perda alta";
            medidores.Add(new("Perda", Pct(p), Math.Min(1, p / 10), tom, frase));
        }
        else
        {
            medidores.Add(new("Perda", "—", 0, Tom.Neutro, "sem medida"));
        }

        var casa = roteador switch
        {
            { Respondidos: > 0 } r when r.Perda >= PerdaRuim => $"roteador com {Pct(r.Perda)} de perda",
            { Mediana: { } mr } => $"roteador {Ms(mr)}",
            _ => "roteador não respondeu",
        };
        var rodape = $"{Primeira(meio)} · {casa} · medido às {hora}";

        // Nota: a coisa mais útil para fazer, uma só.
        string? nota;
        var piorTom = medidores.Concat(linhas).Select(m => m.Tom).DefaultIfEmpty(Tom.Neutro).Max();
        if (roteador is { Respondidos: > 0 } rr && rr.Perda >= PerdaRuim)
        {
            nota = wifi ? "A perda já começa na rede da sua casa: aproxime do roteador ou use cabo." : "A perda já começa na rede da sua casa: confira o cabo e reinicie o roteador.";
            piorTom = Tom.Ruim;
        }
        else if (perda >= PerdaRuim)
        {
            nota = "A rede da sua casa está bem. A perda está no caminho da operadora, então vale reclamar com ela.";
        }
        else if (wifi)
        {
            nota = "Use cabo: o Wi-Fi oscila mais e isso aparece como travadinha na partida.";
        }
        else if (respondeu.Count < js.Count)
        {
            nota = "Um dos servidores não respondeu agora. Tente medir de novo daqui a pouco.";
        }
        else
        {
            nota = "Cada jogo é medido até onde ele joga: " + string.Join("; ", js.Select(j => $"{j.Jogo}, {Fonte(j.Destino)}")) + ". O número do jogo pode ficar alguns ms diferente."
                   + (semServidor.Count > 0 ? " Alguns jogos não têm servidor público para medir, então o ping deles só aparece dentro do jogo." : string.Empty);
        }

        return new(linhas, medidores, rodape, piorTom, nota);
    }

    private static string Primeira(string s) => char.ToUpperInvariant(s[0]) + s[1..];

    private static string Ms(double v) => Math.Round(v, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture) + " ms";

    private static string Pct(double v) => Math.Round(v, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture) + "%";
}
