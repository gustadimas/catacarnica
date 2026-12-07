using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using CataCarnica.Core.Rede;

namespace CataCarnica.Windows.Rede;

/// <summary>
/// Mede o roteador e São Paulo com ping comum (ICMP, o mesmo do "ping" do Windows). Uns 10 s, intercalado. Só mede;
/// não muda nada na rede. Os servidores de São Paulo vêm da lista diária (relays da Valve); sem lista, usa os conhecidos.
/// </summary>
public static class MedidorConexao
{
    /// <summary>Relays da Valve em São Paulo (GetSDRConfig do CS2, 07/12/2026), se a lista diária ainda não trouxe.</summary>
    public static readonly IReadOnlyList<string> SaoPauloConhecidos = ["155.133.227.35", "155.133.227.40", "155.133.227.41", "155.133.227.51"];

    private const int Pings = 20;
    private const int Espera = 1000;

    public static async Task<ResultadoConexao> MedirAsync(IReadOnlyList<string>? saoPaulo, CancellationToken ct)
    {
        var temRede = NetworkInterface.GetIsNetworkAvailable();
        var (gateway, wifi) = Interface();
        var alvos = (saoPaulo is { Count: > 0 } ? saoPaulo : SaoPauloConhecidos).Select(IPAddress.Parse).ToList();
        if (!temRede)
        {
            return AvaliadorConexao.Avaliar(null, null, wifi, temRede: false);
        }

        // Escolhe o relay que responde (um que não responda não deve contar como perda).
        IPAddress? sp = null;
        using (var p = new Ping())
        {
            foreach (var a in alvos)
            {
                ct.ThrowIfCancellationRequested();
                if (await Um(p, a).ConfigureAwait(false) is not null)
                {
                    sp = a;
                    break;
                }
            }
        }

        var roteador = new List<double?>();
        var saoPauloMs = new List<double?>();
        using (var p1 = new Ping())
        using (var p2 = new Ping())
        {
            for (var i = 0; i < Pings; i++)
            {
                ct.ThrowIfCancellationRequested();
                var t1 = gateway is null ? Task.FromResult<double?>(null) : Um(p1, gateway);
                var t2 = sp is null ? Task.FromResult<double?>(null) : Um(p2, sp);
                await Task.WhenAll(t1, t2, Task.Delay(400, ct)).ConfigureAwait(false);
                if (gateway is not null)
                {
                    roteador.Add(await t1.ConfigureAwait(false));
                }

                saoPauloMs.Add(sp is null ? null : await t2.ConfigureAwait(false));
            }
        }

        return AvaliadorConexao.Avaliar(gateway is null ? null : new SeriePing(roteador), new SeriePing(saoPauloMs), wifi, temRede: true);
    }

    private static async Task<double?> Um(Ping p, IPAddress alvo)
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
