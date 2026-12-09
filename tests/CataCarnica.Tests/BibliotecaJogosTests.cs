using CataCarnica.Core.Jogos;
using Xunit;

namespace CataCarnica.Tests;

public sealed class BibliotecaJogosTests
{
    [Fact]
    public void Steam_bibliotecas_e_manifesto()
    {
        const string vdf = """
            "libraryfolders"
            {
                "0" { "path" "C:\\Program Files (x86)\\Steam" "apps" { "730" "1" } }
                "1" { "path" "D:\\SteamLibrary" }
            }
            """;
        Assert.Equal([@"C:\Program Files (x86)\Steam", @"D:\SteamLibrary"], LeitoresLojas.BibliotecasSteam(vdf));

        const string acf = """
            "AppState"
            {
                "appid"		"730"
                "name"		"Counter-Strike 2"
                "installdir"		"Counter-Strike Global Offensive"
                "UserConfig" { "name" "outro" }
            }
            """;
        Assert.Equal(("Counter-Strike 2", "Counter-Strike Global Offensive"), LeitoresLojas.ManifestoSteam(acf));
        Assert.Null(LeitoresLojas.ManifestoSteam("\"AppState\" { }"));
    }

    [Fact]
    public void Epic_manifesto_so_jogos()
    {
        const string jogo = """{"DisplayName":"Fortnite","InstallLocation":"C:\\Program Files\\Epic Games\\Fortnite","LaunchExecutable":"FortniteGame/Binaries/Win64/FortniteClient-Win64-Shipping.exe","AppCategories":["public","games","applications"]}""";
        Assert.Equal(("Fortnite", @"C:\Program Files\Epic Games\Fortnite", "FortniteGame/Binaries/Win64/FortniteClient-Win64-Shipping.exe"), LeitoresLojas.ManifestoEpic(jogo));
        Assert.Null(LeitoresLojas.ManifestoEpic("""{"DisplayName":"Unreal Engine","InstallLocation":"C:\\UE","AppCategories":["engines"]}"""));
        Assert.Null(LeitoresLojas.ManifestoEpic("{quebrado"));
    }

    [Fact]
    public void Riot_e_icone_do_registro()
    {
        Assert.Equal(@"C:\Riot Games\VALORANT\live", LeitoresLojas.PastaRiot("product_install_full_path: \"C:/Riot Games/VALORANT/live\"\nproduct_install_root: \"C:/\""));
        Assert.Equal(@"C:\Games\R6\RainbowSix.exe", LeitoresLojas.ExeDoIcone("\"C:\\Games\\R6\\RainbowSix.exe\",0"));
        Assert.Null(LeitoresLojas.ExeDoIcone(@"C:\Games\x\icone.ico"));
    }

    [Fact]
    public void Escolhe_o_exe_do_jogo_e_nao_o_lancador_nem_o_desinstalador()
    {
        Assert.Equal(@"D:\S\common\Counter-Strike Global Offensive\game\bin\win64\cs2.exe",
            EscolhaExe.Conhecido(@"D:\S\common\Counter-Strike Global Offensive"));
        Assert.Equal(@"C:\Riot Games\VALORANT\live\ShooterGame\Binaries\Win64\VALORANT-Win64-Shipping.exe", EscolhaExe.Conhecido(@"C:\Riot Games\VALORANT\live"));

        var exes = new (string, long)[]
        {
            (@"D:\Jogo\unins000.exe", 3_000_000),
            (@"D:\Jogo\UnityCrashHandler64.exe", 1_500_000),
            (@"D:\Jogo\Hades II.exe", 700_000),
            (@"D:\Jogo\redist\vc_redist.x64.exe", 25_000_000),
        };
        Assert.Equal(@"D:\Jogo\Hades II.exe", EscolhaExe.Escolher("Hades II", exes));
        Assert.Null(EscolhaExe.Escolher("Nada", [(@"D:\x\setup.exe", 9_000_000)]));
    }

    [Fact]
    public void Mesmo_exe_em_duas_fontes_vira_uma_linha_com_a_loja()
    {
        var a = new JogoInstalado("VALORANT-Win64-Shipping", Loja.Windows, @"C:\Riot Games\VALORANT\live\ShooterGame\Binaries\Win64\VALORANT-Win64-Shipping.exe", null);
        var b = new JogoInstalado("VALORANT", Loja.Riot, @"c:\riot games\valorant\live\shootergame\binaries\win64\valorant-win64-shipping.exe", null);
        var j = MesclaJogos.Juntar([a, b]);
        Assert.Equal("VALORANT", Assert.Single(j).Nome);
    }

    [Fact]
    public void Le_a_ultima_jogada_do_Steam_so_dentro_de_apps()
    {
        const string vdf = """
            "UserLocalConfigStore"
            {
              "Software"
              {
                "Valve"
                {
                  "Steam"
                  {
                    "apps"
                    {
                      "730"
                      {
                        "LastPlayed"    "1733700000"
                        "Playtime"      "1234"
                      }
                      "570"
                      {
                        "cloud" { "last_sync_state" "synchronized" }
                        "LastPlayed"    "1700000000"
                      }
                      "999" { "LastPlayed" "0" }
                    }
                  }
                }
              }
              "friends" { "LastPlayed" "1733700000" }
            }
            """;
        var r = LeitoresLojas.UltimasJogadasSteam(vdf);
        Assert.Equal(2, r.Count);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1733700000).UtcDateTime, r["730"]);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1700000000).UtcDateTime, r["570"]);
    }

    [Fact]
    public void Ultimo_uso_pega_o_mais_recente_entre_os_exe_e_a_loja()
    {
        var pf = new Dictionary<string, DateTime>
        {
            ["VALORANT-WIN64-SHIPPING.EXE"] = new(2026, 12, 8, 0, 0, 0, DateTimeKind.Utc),
            ["RIOTCLIENTSERVICES.EXE"] = new(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc),
        };
        Assert.Equal(new DateTime(2026, 12, 8, 0, 0, 0, DateTimeKind.Utc), LeitoresLojas.UltimoUso(["VALORANT.exe", "VALORANT-Win64-Shipping.exe"], pf, null));
        Assert.Equal(new DateTime(2026, 12, 9, 0, 0, 0, DateTimeKind.Utc), LeitoresLojas.UltimoUso(["x.exe"], pf, new DateTime(2026, 12, 9, 0, 0, 0, DateTimeKind.Utc)));
        Assert.Null(LeitoresLojas.UltimoUso(["x.exe", string.Empty], pf, null));
    }
}
