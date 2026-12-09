# Antitrapaças: o que cada um exige e o que o CataCarniça nunca pode mexer

Pesquisa de 03/12/2026 (pedido do Dev: "FACEIT, Gamers Club e tudo desse nicho, pra não desligar nem mexer nisso").
Fontes oficiais quando existem; o resto está marcado como "comunidade". Exigências mudam em ondas: o app trata
"pode exigir" como exigido quando o Dev joga naquela plataforma.

## 1. Exigências por antitrapaça

| Antitrapaça | Onde aparece | TPM 2.0 | Secure Boot | VBS (isolamento de núcleo) | Integridade de Memória (HVCI) | IOMMU (VT-d / AMD-Vi) | Virtualização (VT-x/SVM) | Windows 11 | Fonte |
|---|---|---|---|---|---|---|---|---|---|
| FACEIT | CS2 (FACEIT, e ESL Play, que foi para a FACEIT) | exige (todos, desde 25/11/2025) | exige | exige (em ondas; começou por Elo > 3000) | só se o antitrapaça pedir | exige (em ondas) | exige (base do VBS) | exige a partir de 14/10/2026 | FACEIT Help Center |
| Gamers Club (Anti-Cheat 2.0) | CS2 na GC | em teste para parte dos jogadores | exige (todos, desde mar/2026) | em teste | a página de VBS diz "deve estar ativada obrigatoriamente" quando pedida | anunciado | exige para o VBS | — | Help Center GC, Draft5 (12/03/2026) |
| Riot Vanguard | VALORANT, League of Legends | exige | exige (VALORANT no Windows 11) | pode exigir (algumas contas/PCs) | pode exigir | pode exigir | — | Pre-Check pede 11 25H2 | Riot Support |
| EA Javelin | Battlefield 6, Battlefield 2042, EA FC | exige (BF6) | exige | PC capaz de VBS (BF6) | PC capaz de HVCI (BF6) | — | — | — | EA |
| Ricochet | Call of Duty BO6/BO7, Warzone, MW4 | exige | exige | — | — | — | — | — | Activision |
| Easy Anti-Cheat | Fortnite, Apex, Rust, Elden Ring… | só em torneios do Fortnite | só em torneios do Fortnite | só em torneios | — | só em torneios do Fortnite (desde 19/02/2026) | — | — | Epic |
| BattlEye | Rainbow Six Siege, PUBG, DayZ, Destiny 2 | não exige (Siege anunciou para o topo do ranqueado) | idem | — | — | — | — | — | BattlEye/Ubisoft |
| ACE (Tencent) | Delta Force, Arena Breakout Infinite | Delta Force pede a alguns | Delta Force pede a alguns | **às vezes pede DESLIGADO** | **às vezes pede DESLIGADA** | — | — | — | PCGamingWiki (comunidade), Delta Force |
| Denuvo Anti-Cheat | ARC Raiders e outros | não exige | não exige | — | — | — | — | — | comunidade |
| nProtect GameGuard, XIGNCODE3 | MMOs coreanos | — | — | — | drivers antigos **impedem ligar** a Integridade de Memória | — | — | — | comunidade |
| VAC (Steam), Hyperion (Roblox), NetEase (Marvel Rivals) | — | não exige | não exige | — | — | — | — | — | comunidade |

**Conflito real:** ACE (Delta Force, Naraka) pode pedir a Integridade de Memória/VBS **desligada**, e FACEIT, Gamers Club
e Vanguard podem pedir **ligada**. Não dá para ter os dois ao mesmo tempo. O app mostra o conflito e não escolhe.

## 2. Como reconhecer cada um no PC (só leitura)

| Antitrapaça | Serviço / driver | Programa / pasta |
|---|---|---|
| FACEIT | serviço `FACEIT`, driver `faceit.sys` | `FACEIT.exe`, `faceitservice.exe`; `Program Files\FACEIT AC` |
| Gamers Club | driver `gcsys64.sys` | `GCAC.exe`, `GCLauncher.exe`; `Program Files (x86)\Gamers Club Anti-Cheat` ou `%LocalAppData%\Programs\gamers-club-anti-cheat` |
| Riot Vanguard | driver `vgk`, serviço `vgc` | `vgc.exe`, `vgtray.exe`; `Program Files\Riot Vanguard` |
| EA Javelin | serviço `EAAntiCheatService` | `EAAntiCheat.GameService.exe` |
| Ricochet | driver do jogo (`randgrid`) | jogo CoD instalado (Battle.net/Steam) |
| Easy Anti-Cheat | serviços `EasyAntiCheat`, `EasyAntiCheat_EOS` | pasta `EasyAntiCheat` no jogo |
| BattlEye | serviço `BEService`, driver `BEDaisy.sys` | pasta `BattlEye` no jogo |
| ACE | serviços `ACE-BASE`, `ACE-GAME` (AntiCheatExpert) | pasta `AntiCheatExpert` |
| Denuvo Anti-Cheat | serviço `denuvo-anti-cheat` | — |
| GameGuard | serviço `npggsvc` | `GameMon.des` |
| XIGNCODE3 | driver `xhunter1.sys` | — |
| mhyprot (Genshin e outros HoYoverse) | `mhyprot2/3` | — |

## 3. O que o CataCarniça nunca faz (regra do produto)

1. **Recursos de segurança do Windows:** nunca desliga TPM, Secure Boot, VBS/isolamento de núcleo, Integridade de Memória,
   Hyper-V/hipervisor (`hypervisorlaunchtype`), virtualização, proteção de DMA do kernel, assinatura de drivers
   (nada de "test signing"), depuração do kernel, DEP/CFG/proteção contra exploração. A única exceção antiga, "desligar a
   Integridade de Memória", deixa de existir quando há antitrapaça que pode exigi-la.
2. **Programas de antitrapaça:** nunca fecha (Modo partida, "Programas pesados"), nunca põe de lado nem chama de suspeito
   na Proteção, nunca tira da inicialização sem o aviso "o jogo não abre", nunca bloqueia conexão. Na tela "Programas no
   PC" aparecem como "Antitrapaça · Confiável" quando assinados pela empresa certa.
3. **Programas que abrem os jogos:** Riot Client, cliente da FACEIT, cliente da Gamers Club, Steam, EA app, Battle.net,
   Epic, Ubisoft Connect: nunca fechados pelo Modo partida.
4. **O que o app não consegue mudar:** BIOS (TPM, Secure Boot, IOMMU, virtualização). Ele só explica o passo a passo.

## Fontes

- FACEIT — Windows Security Requirements FAQ: https://support.faceit.com/hc/en-us/articles/23117181142556
- FACEIT — Enabling Memory Integrity (HVCI): https://support.faceit.com/hc/en-us/articles/8546882512284-Enabling-Memory-Integrity-HVCI
- FACEIT — CS2 Anti-Cheat Measures: https://support.faceit.com/hc/en-us/articles/27611617036188-CS2-Anti-Cheat-Measures-ENC
- Gamers Club — Anti-Cheat 2.0, requisitos: https://help.gamersclub.com.br/pt_br/anti-cheat-requisitos-de-seguranca-Hye6a8OiWl
- Gamers Club — VBS: https://help.gamersclub.com.br/pt_br/seguranca-baseada-em-virtualizacao-vbs-rJwsIqi_Zl
- Draft5 — GC anuncia melhorias no Anti-Cheat 2.0 (12/03/2026): https://draft5.gg/noticia/gamers-club-anuncia-melhorias-no-anti-cheat-2-0
- Riot — Vanguard security requirements: https://support.riotgames.com/en-us/riot/performance/vanguard-security-requirements
- Riot — Vanguard Pre-Check: https://support.riotgames.com/en-us/riot/performance/vanguard-pre-check
- EA — Battlefield 6 Secure Boot: https://www.ea.com/games/battlefield/battlefield-6/news/secure-boot-information
- Epic — Fortnite anti-cheat PC requirements: https://www.fortnite.com/news/new-fortnite-anti-cheat-pc-requirements-and-latest-legal-action
- Microsoft — Driver compatibility with memory integrity: https://learn.microsoft.com/en-us/windows-hardware/test/hlk/testref/driver-compatibility-with-device-guard
- Packet.guru — Games that require Secure Boot and TPM 2.0 (comunidade): https://packet.guru/blog/games-that-require-secure-boot
- Riptweaks — Anti-cheat error fixes, ACE/Delta Force (comunidade): https://riptweaks.com/support/anti-cheat/
- Advanced Uninstaller — Gamers Club Anti-Cheat (GCAC.exe): https://www.advanceduninstaller.com/Gamers-Club-Anti-Cheat-409b589716234dcaf35612e98a366ec6-application.htm

## Requisitos por plataforma e caminhos na BIOS (08/12/2026)

- FACEIT — Windows Security Requirements FAQ (Windows 11 a partir de 14/10/2026; TPM 2.0, Secure Boot, UEFI+GPT; IOMMU e VBS em ondas): https://support.faceit.com/hc/en-us/articles/23117181142556
- Um blog russo (cyber.sports.ru) cita prorrogação do Windows 10 até 10/2027; a página oficial não confirma: https://cyber.sports.ru/cs/blogs/3565333.html
- Riot — Valorant patch 13.11: TPM 2.0 e Secure Boot no Windows 10 para Ascendente+ a partir de 11/12/2026 (resumo da ExitLag): https://www.exitlag.com/blog/pt/valorant-patch-13-11-vanguard/
- ASUS — Secure Boot e fTPM (Boot › Secure Boot › OS Type: Windows UEFI mode; Advanced › AMD fTPM configuration): https://www.asus.com/support/FAQ/1055973
- MSI — TPM (Settings › Security › Trusted Computing) e Secure Boot em AM4: https://www.msi.com/blog/How-to-Enable-TPM-on-MSI-Motherboards-Featuring-TPM-2-0 e https://www.msi.com/blog/how-to-enable-secure-boot-and-tpm-2.0-on-msi-am4-motherboards
- Gigabyte — Settings › AMD CPU fTPM; Boot › CSM Support: Disabled; Boot › Secure Boot: https://www.gigabyte.com/Support/Consumer/FAQ/4395
- ASRock — Boot › CSM: Disabled; Security › Secure Boot: https://www.asrock.com/support/faq.asp?id=548
- Gamers Club não publica requisitos de segurança do PC; o app mostra TPM e Secure Boot com essa nota.

