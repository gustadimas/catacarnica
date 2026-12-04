using CataCarnica.Core.Jogos;

namespace CataCarnica.Core.Scanning.Programas;

/// <summary>
/// Antitrapaças e programas que abrem os jogos (pedido do Dev, 03/12: "só de ele não mexer já tá ótimo").
/// O CataCarniça nunca fecha, nunca põe de lado, nunca chama de suspeito e nunca tira da inicialização o que está aqui,
/// desde que o arquivo esteja assinado pela empresa certa (um vírus com o mesmo nome continua sendo pego).
/// Pesquisa e fontes: docs/research/antitrapacas.md.
/// </summary>
public static class Antitrapacas
{
    /// <param name="Processos">Nomes do .exe/.sys sem extensão.</param>
    /// <param name="Pastas">Trechos de caminho (com barras) onde ele mora.</param>
    /// <param name="Empresas">Trechos do nome de quem assina (Authenticode).</param>
    public sealed record Antitrapaca(string Nome, string[] Processos, string[] Pastas, string[] Empresas);

    public static IReadOnlyList<Antitrapaca> Conhecidos { get; } =
    [
        new("Riot Vanguard", ["vgc", "vgk", "vgtray"], [@"\Riot Vanguard\"], ["Riot Games"]),
        new("FACEIT", ["faceit", "faceitservice", "faceitclient"], [@"\FACEIT AC\", @"\FACEIT\"], ["FACEIT"]),
        new("Gamers Club", ["gcac", "gclauncher", "gcsys64", "gamers club anti-cheat"], [@"\Gamers Club Anti-Cheat\", @"\gamers-club-anti-cheat\"], ["Gamers Club", "EMAC LAB"]),
        new("Easy Anti-Cheat", ["easyanticheat", "easyanticheat_eos", "easyanticheat_eos_setup", "easyanticheat_setup"], [@"\EasyAntiCheat"], ["Epic Games", "Kamu"]),
        new("BattlEye", ["beservice", "beservice_x64", "bedaisy", "beclient", "beclient_x64"], [@"\BattlEye\"], ["BattlEye"]),
        new("EA Javelin", ["eaanticheat.gameservice", "eaanticheat.gameservicelauncher", "eaanticheat.installer"], [@"\EA AntiCheat", @"\EAAntiCheat"], ["Electronic Arts"]),
        new("Ricochet", ["randgrid", "atvi-randgrid_sr", "atvi-randgrid_msstore"], [], ["Activision"]),
        new("ACE", ["sguard64", "sguardsvc64", "ace-base", "ace-game", "acebase", "anticheatexpert"], [@"\AntiCheatExpert\"], ["Tencent", "ANTICHEATEXPERT"]),
        new("Denuvo Anti-Cheat", ["denuvo-anti-cheat", "denuvo-anti-cheat-update-service"], [@"\Denuvo Anti-Cheat\"], ["Denuvo", "Irdeto"]),
        new("nProtect GameGuard", ["gamemon", "gamemon64", "npggsvc", "gameguard"], [@"\GameGuard\"], ["INCA Internet"]),
        new("XIGNCODE3", ["xhunter1", "xxd-0.xem", "x3"], [], ["Wellbia"]),
        new("mhyprot (HoYoverse)", ["mhyprot", "mhyprot2", "mhyprot3"], [], ["miHoYo", "COGNOSPHERE", "HoYoverse"]),
    ];

    /// <summary>Programas que abrem os jogos: o Modo partida e "Programas pesados" nunca fecham.</summary>
    public static IReadOnlyList<string> Lancadores { get; } =
    [
        "RiotClientServices", "RiotClientUx", "RiotClientUxRender", "RiotClientCrashHandler", "Riot Client",
        "FACEIT", "GCLauncher", "GCAC",
        "steam", "steamwebhelper", "steamservice",
        "EADesktop", "EABackgroundService", "EALauncher", "Origin",
        "EpicGamesLauncher", "EpicWebHelper", "EpicOnlineServicesHost",
        "Battle.net", "Agent", "Blizzard Battle.net",
        "upc", "UbisoftConnect", "UplayWebCore",
        "GalaxyClient", "GalaxyClientService",
    ];

    private static readonly HashSet<string> NuncaFecharNomes = new(
        Conhecidos.SelectMany(a => a.Processos).Concat(Lancadores), StringComparer.OrdinalIgnoreCase);

    /// <summary>Nome de processo (sem .exe) que o app nunca fecha.</summary>
    public static bool NuncaFechar(string processo)
    {
        ArgumentNullException.ThrowIfNull(processo);
        var p = processo.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? processo[..^4] : processo;
        return NuncaFecharNomes.Contains(p);
    }

    /// <summary>
    /// De qual antitrapaça é este arquivo, se o nome (ou a pasta) bater E o arquivo estiver assinado pela empresa dele.
    /// Sem assinatura válida da empresa certa, nulo: pode ser um vírus usando o nome.
    /// </summary>
    public static Antitrapaca? De(string caminho, bool assinadoValido, string? signatario)
    {
        ArgumentNullException.ThrowIfNull(caminho);
        if (!assinadoValido || string.IsNullOrWhiteSpace(signatario))
        {
            return null;
        }

        var arquivo = CaminhoWin.Arquivo(caminho);
        var semExt = arquivo.Contains('.', StringComparison.Ordinal) && (arquivo.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            || arquivo.EndsWith(".sys", StringComparison.OrdinalIgnoreCase) || arquivo.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            ? arquivo[..^4]
            : arquivo;
        foreach (var a in Conhecidos)
        {
            var bateNome = a.Processos.Any(p => p.Equals(semExt, StringComparison.OrdinalIgnoreCase));
            var batePasta = a.Pastas.Any(p => caminho.Contains(p, StringComparison.OrdinalIgnoreCase));
            if ((bateNome || batePasta) && a.Empresas.Any(e => signatario.Contains(e, StringComparison.OrdinalIgnoreCase)))
            {
                return a;
            }
        }

        return null;
    }
}
