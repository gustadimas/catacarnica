using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using CataCarnica.Core.Rede;

namespace CataCarnica.Windows.Rede;

/// <summary>Um jogo a medir: nome no cartão e até onde medir.</summary>
public sealed record AlvoPing(string Jogo, DestinoPing Destino);

/// <summary>
/// Mede o ping de cada jogo até onde ele joga (estados.md §6c): CS2/Dota 2/Deadlock por ping comum (ICMP) até o melhor
/// relay da Valve em São Paulo; Valorant e Apex por UDP até o "ping beacon" da AWS São Paulo (feito pela Amazon para medir
/// latência de jogo, porta 7770); Fortnite até o endereço oficial de teste da Epic no Brasil. 30 medidas a cada 0,4 s (a AWS aceita até 3 por segundo), mais o roteador. Só mede; não muda nada.
/// </summary>
public static class MedidorConexao
{
    /// <summary>Relays da Valve em São Paulo (GetSDRConfig do CS2, 07/12/2026), se a lista diária ainda não trouxe.</summary>
    public static readonly IReadOnlyList<string> SaoPauloConhecidos = ["155.133.227.35", "155.133.227.40", "155.133.227.41", "155.133.227.51"];

    /// <summary>Ping beacon UDP da AWS em São Paulo (documentação do Amazon GameLift: "UDP ping beacons").</summary>
    public const string AwsSaoPaulo = "gamelift-ping.sa-east-1.api.aws";

    public const int PortaAws = 7770;

    /// <summary>Endereço oficial de teste de ping da Epic para o Brasil (Fortnite).</summary>
    public const string EpicBrasil = "ping-br.ds.on.epicgames.com";

    private const int Medidas = 30;
    private const int Intervalo = 400;
    private const int Espera = 1000;

    public static async Task<PainelConexao> MedirAsync(IReadOnlyList<AlvoPing> alvos, IReadOnlyList<string>? valve, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(alvos);
        var hora = DateTime.Now.ToString("HH'h'mm", System.Globalization.CultureInfo.InvariantCulture);
        var temRede = NetworkInterface.GetIsNetworkAvailable();
        var (gateway, wifi) = Interface();
        if (!temRede)
        {
            return AvaliadorConexao.Avaliar(null, [], wifi, temRede: false, hora);
        }

        // Escolhe o relay da Valve mais rápido (o jogo também escolhe o melhor caminho).
        IPAddress? relay = null;
        if (alvos.Any(a => a.Destino == DestinoPing.ValveSaoPaulo))
        {
            relay = await MelhorRelayAsync((valve is { Count: > 0 } ? valve : SaoPauloConhecidos).Select(IPAddress.Parse).ToList(), ct).ConfigureAwait(false);
        }

        var aws = alvos.Any(a => a.Destino == DestinoPing.AwsSaoPaulo) ? await ResolverAsync(AwsSaoPaulo, ct).ConfigureAwait(false) : null;
        var epic = alvos.Any(a => a.Destino == DestinoPing.EpicSaoPaulo) ? await ResolverAsync(EpicBrasil, ct).ConfigureAwait(false) : null;

        var tRoteador = gateway is null ? Task.FromResult<SeriePing?>(null) : Opcional(SerieIcmpAsync(gateway, ct));
        var tValve = relay is null ? Task.FromResult(Vazia()) : SerieIcmpAsync(relay, ct);
        var tAws = aws is null ? Task.FromResult(Vazia()) : SerieUdpAsync(aws, ct);
        var tEpic = epic is null ? Task.FromResult(Vazia()) : SerieIcmpAsync(epic, ct);
        await Task.WhenAll((Task)tRoteador, tValve, tAws, tEpic).ConfigureAwait(false);
        var jogos = alvos.Select(a => new PingJogo(a.Jogo, a.Destino, a.Destino switch
        {
            DestinoPing.ValveSaoPaulo => tValve.Result,
            DestinoPing.AwsSaoPaulo => tAws.Result,
            DestinoPing.EpicSaoPaulo => tEpic.Result,
            _ => new SeriePing([]),
        })).ToList();
        return AvaliadorConexao.Avaliar(tRoteador.Result, jogos, wifi, temRede: true, hora);
    }

    private static async Task<IPAddress?> ResolverAsync(string host, CancellationToken ct)
    {
        try
        {
            return (await Dns.GetHostAddressesAsync(host, AddressFamily.InterNetwork, ct).ConfigureAwait(false)).FirstOrDefault();
        }
        catch (SocketException)
        {
            return null;
        }
    }

    private static async Task<SeriePing?> Opcional(Task<SeriePing> t) => await t.ConfigureAwait(false);

    private static SeriePing Vazia() => new([.. Enumerable.Repeat<double?>(null, Medidas)]);

    private static async Task<IPAddress?> MelhorRelayAsync(IReadOnlyList<IPAddress> relays, CancellationToken ct)
    {
        IPAddress? melhor = null;
        var menor = double.MaxValue;
        using var p = new Ping();
        foreach (var r in relays)
        {
            var amostras = new List<double>();
            for (var i = 0; i < 3; i++)
            {
                ct.ThrowIfCancellationRequested();
                if (await IcmpAsync(p, r).ConfigureAwait(false) is { } ms)
                {
                    amostras.Add(ms);
                }
            }

            if (amostras.Count > 0 && amostras.Min() < menor)
            {
                menor = amostras.Min();
                melhor = r;
            }
        }

        return melhor;
    }

    private static async Task<SeriePing> SerieIcmpAsync(IPAddress alvo, CancellationToken ct)
    {
        var r = new List<double?>();
        using var p = new Ping();
        for (var i = 0; i < Medidas; i++)
        {
            var espera = Task.Delay(Intervalo, ct);
            r.Add(await IcmpAsync(p, alvo).ConfigureAwait(false));
            await espera.ConfigureAwait(false);
        }

        return new SeriePing(r);
    }

    private static async Task<double?> IcmpAsync(Ping p, IPAddress alvo)
    {
        try
        {
            var r = await p.SendPingAsync(alvo, Espera).ConfigureAwait(false);
            return r.Status == IPStatus.Success ? r.RoundtripTime : null;
        }
        catch (PingException)
        {
            return null;
        }
    }

    /// <summary>UDP como o jogo: manda "ping", o beacon devolve; tempo pelo relógio de alta resolução.</summary>
    private static async Task<SeriePing> SerieUdpAsync(IPAddress alvo, CancellationToken ct)
    {
        var r = new List<double?>();
        using var u = new UdpClient(AddressFamily.InterNetwork);
        u.Connect(alvo, PortaAws);
        var msg = "ping"u8.ToArray();
        for (var i = 0; i < Medidas; i++)
        {
            var espera = Task.Delay(Intervalo, ct);
            var t = Stopwatch.GetTimestamp();
            try
            {
                await u.SendAsync(msg, ct).ConfigureAwait(false);
                using var limite = CancellationTokenSource.CreateLinkedTokenSource(ct);
                limite.CancelAfter(Espera);
                await u.ReceiveAsync(limite.Token).ConfigureAwait(false);
                r.Add(Stopwatch.GetElapsedTime(t).TotalMilliseconds);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                r.Add(null);
            }
            catch (SocketException)
            {
                r.Add(null);
            }

            await espera.ConfigureAwait(false);
        }

        return new SeriePing(r);
    }

    /// <summary>Roteador (gateway IPv4) e se a conexão em uso é Wi-Fi: a interface ativa com gateway e mais tráfego.</summary>
    private static (IPAddress? Gateway, bool WiFi) Interface()
    {
        try
        {
            var i = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
                .Select(n => (n, gw: n.GetIPProperties().GatewayAddresses.Select(g => g.Address).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork
                    && !a.Equals(IPAddress.Any))))
                .Where(x => x.gw is not null)
                .OrderByDescending(x => x.n.GetIPStatistics().BytesReceived)
                .FirstOrDefault();
            return i.n is null ? (null, false) : (i.gw, i.n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211);
        }
        catch (NetworkInformationException)
        {
            return (null, false);
        }
    }
}
