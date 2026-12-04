using CataCarnica.Core.Common;
using CataCarnica.Core.Jogos;
using CataCarnica.Core.Scanning.Proprio;

namespace CataCarnica.Core.Scanning.Programas;

/// <summary>Selo de cada linha de "Programas no PC". A ordem é a da tela (o que preocupa primeiro).</summary>
public enum SeloPrograma
{
    Virus,
    Suspeito,
    Desconhecido,
    Confiavel,
    DoWindows,
}

/// <summary>Descrição, empresa e produto do .exe (FileVersionInfo).</summary>
public sealed record InfoArquivo(string? Descricao, string? Empresa, string? Produto);

/// <summary>Uma linha da tela "Programas no PC" (programa aberto, juntando os processos do mesmo .exe, ou item que abre com o Windows).</summary>
public sealed record LinhaPrograma(string Chave, string Nome, SeloPrograma Selo, string Frase, string Onde, IReadOnlyList<string> Detalhes)
{
    public int Quantidade { get; init; } = 1;

    public double Cpu { get; init; }

    public long Memoria { get; init; }

    public IReadOnlyList<int> Pids { get; init; } = [];

    public string? Caminho { get; init; }

    public string? Sha256 { get; init; }

    public ItemInicializacao? Inicializacao { get; init; }

    /// <summary>Tirar da inicialização impede um jogo de abrir (Vanguard, Easy Anti-Cheat, BattlEye, FACEIT).</summary>
    public string? AntiTrapacaDe { get; init; }

    public bool Ignorado { get; init; }

    /// <summary>Só sinais fracos (sem assinatura numa pasta arriscada): o VirusTotal decide.</summary>
    public bool Fraco { get; init; }

    public bool NomeDoWindows { get; init; }

    /// <summary>Antitrapaça ou programa que abre os jogos: a tela não oferece Fechar nem Tirar da inicialização.</summary>
    public bool Protegido { get; init; }
}

/// <summary>
/// "Programas no PC" (pedido do Dev, 03/12): diz o que é cada programa aberto ou que abre com o Windows e se é perigoso.
/// Usa a mesma análise da Proteção (lista de vírus, assinatura, pasta, conexões); só lê.
/// </summary>
public static class InventarioProgramas
{
    private static readonly (string Exe, string OQueE)[] Conhecidos =
    [
        ("chrome.exe", "Navegador de internet"), ("msedge.exe", "Navegador de internet"), ("firefox.exe", "Navegador de internet"),
        ("opera.exe", "Navegador de internet"), ("brave.exe", "Navegador de internet"), ("vivaldi.exe", "Navegador de internet"),
        ("msedgewebview2.exe", "Peça do Windows que mostra telas de outros apps"),
        ("discord.exe", "App de conversa por voz e texto"), ("whatsapp.exe", "WhatsApp"), ("telegram.exe", "Telegram"),
        ("ms-teams.exe", "Reuniões e conversa (Teams)"), ("teams.exe", "Reuniões e conversa (Teams)"), ("slack.exe", "Conversa de trabalho (Slack)"),
        ("steam.exe", "Loja e biblioteca de jogos"), ("steamwebhelper.exe", "Parte da Steam (as telas da loja)"), ("steamservice.exe", "Parte da Steam"),
        ("epicgameslauncher.exe", "Loja de jogos da Epic"), ("battle.net.exe", "Loja de jogos da Blizzard"), ("eadesktop.exe", "Loja de jogos da EA"),
        ("ubisoftconnect.exe", "Loja de jogos da Ubisoft"), ("galaxyclient.exe", "Loja de jogos da GOG"), ("overwolf.exe", "Programa de complementos para jogos"),
        ("riotclientservices.exe", "Programa da Riot que abre os jogos"), ("riotclientux.exe", "Programa da Riot que abre os jogos"),
        ("riot client.exe", "Programa da Riot que abre os jogos"), ("riotclientcrashhandler.exe", "Parte do programa da Riot"),
        ("valorant-win64-shipping.exe", "VALORANT"), ("valorant.exe", "VALORANT"), ("leagueclient.exe", "League of Legends"),
        ("vgc.exe", "Antitrapaça do VALORANT (Riot Vanguard)"), ("vgtray.exe", "Ícone do Riot Vanguard"),
        ("easyanticheat.exe", "Antitrapaça (Easy Anti-Cheat)"), ("easyanticheat_eos.exe", "Antitrapaça (Easy Anti-Cheat)"),
        ("beservice.exe", "Antitrapaça (BattlEye)"), ("faceit.exe", "FACEIT (partidas e antitrapaça)"), ("faceitservice.exe", "Antitrapaça do FACEIT"),
        ("spotify.exe", "Música (Spotify)"), ("obs64.exe", "Gravação e transmissão de tela (OBS)"),
        ("nvcontainer.exe", "Parte do driver da NVIDIA"), ("nvidia app.exe", "App da NVIDIA (driver e gravação)"), ("nvidia share.exe", "Gravação e sobreposição da NVIDIA"),
        ("nvsphelper64.exe", "Gravação e sobreposição da NVIDIA"), ("nvdisplay.container.exe", "Parte do driver da NVIDIA"),
        ("radeonsoftware.exe", "Programa da placa de vídeo AMD"), ("amdrsserv.exe", "Programa da placa de vídeo AMD"),
        ("onedrive.exe", "Cópia de arquivos na nuvem (OneDrive)"), ("googledrivefs.exe", "Google Drive no PC"), ("dropbox.exe", "Dropbox"),
        ("msiafterburner.exe", "Controle da placa de vídeo (MSI Afterburner)"), ("rtss.exe", "Mostra o FPS na tela (RivaTuner)"),
        ("lghub.exe", "Programa de mouse e teclado Logitech"), ("lghub_agent.exe", "Programa de mouse e teclado Logitech"),
        ("razer synapse 3.exe", "Programa de periféricos Razer"), ("razerappengine.exe", "Programa de periféricos Razer"),
        ("icue.exe", "Programa de periféricos Corsair"), ("wallpaper64.exe", "Papel de parede animado (Wallpaper Engine)"),
        ("code.exe", "Editor de código (VS Code)"), ("devenv.exe", "Visual Studio"), ("rider64.exe", "Editor de código (Rider)"),
        ("unity.exe", "Unity (criação de jogos)"), ("unity hub.exe", "Unity Hub"), ("claude.exe", "Claude"),
        ("explorer.exe", "Área de trabalho, barra de tarefas e pastas do Windows"), ("taskmgr.exe", "Gerenciador de Tarefas"),
    ];

    private static readonly (string Padrao, string Jogo)[] AntiTrapacas =
    [
        ("vgk", "o VALORANT"), ("vgc", "o VALORANT"), ("vanguard", "o VALORANT"), ("easyanticheat", "jogos com Easy Anti-Cheat"),
        ("beservice", "jogos com BattlEye"), ("battleye", "jogos com BattlEye"), ("faceit", "as partidas do FACEIT"),
    ];

    public static string? OQueE(string? exe) =>
        exe is null ? null : Conhecidos.FirstOrDefault(c => c.Exe.Equals(CaminhoWin.Arquivo(exe), StringComparison.OrdinalIgnoreCase)).OQueE;

    /// <summary>De qual jogo é o antitrapaça (nulo se não for).</summary>
    public static string? AntiTrapaca(params string?[] nomes)
    {
        foreach (var n in nomes)
        {
            if (string.IsNullOrEmpty(n))
            {
                continue;
            }

            var a = CaminhoWin.Arquivo(n);
            var semExt = a.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || a.EndsWith(".sys", StringComparison.OrdinalIgnoreCase) ? a[..^4] : a;
            foreach (var (p, jogo) in AntiTrapacas)
            {
                if (semExt.Equals(p, StringComparison.OrdinalIgnoreCase) || (p.Length > 4 && semExt.Contains(p, StringComparison.OrdinalIgnoreCase)))
                {
                    return jogo;
                }
            }
        }

        return null;
    }

    /// <summary>Programa do próprio Windows: dentro da pasta do Windows e assinado pela Microsoft.</summary>
    public static bool DoWindows(string caminho, AnaliseExe? a, AmbientePastas pastas) =>
        AmbientePastas.Dentro(caminho, pastas.Windows) && a is not null
        && (a.Assinatura == EstadoAssinatura.CatalogoWindows || (a.Assinado && a.Signatario?.Contains("Microsoft", StringComparison.OrdinalIgnoreCase) == true));

    public static IReadOnlyList<LinhaPrograma> Abertos(
        IReadOnlyList<ProcessoAberto> processos,
        AnalisadorProgramas analisador,
        Func<string, AnaliseExe?> analisar,
        Func<string, InfoArquivo?> info,
        AmbientePastas pastas,
        Func<string, bool> ignorado)
    {
        var achados = analisador.Processos(processos, analisar).Where(a => a.Caminho is not null)
            .ToDictionary(a => a.Caminho!, StringComparer.OrdinalIgnoreCase);
        var saida = new List<LinhaPrograma>();
        foreach (var g in processos.Where(p => p.Caminho is not null).GroupBy(p => p.Caminho!, StringComparer.OrdinalIgnoreCase))
        {
            var caminho = g.Key;
            var a = analisar(caminho);
            var inf = info(caminho);
            var exe = CaminhoWin.Arquivo(caminho);
            var nome = NomeAmigavel(exe, inf);
            var chave = AnalisadorProgramas.ChavePrograma(a?.Sha256, caminho);
            var (selo, frase, fraco) = Classificar(caminho, a, inf, achados.GetValueOrDefault(caminho), pastas);
            var ign = ignorado(chave);
            if (ign && selo is SeloPrograma.Suspeito or SeloPrograma.Desconhecido)
            {
                selo = SeloPrograma.Confiavel;
                frase += " Você mandou ignorar.";
            }

            var detalhes = new List<string> { "Caminho: " + caminho, $"Processos ({g.Count()}): " + string.Join(", ", g.Select(p => p.Pid)) };
            detalhes.AddRange(Detalhes(a, inf));
            saida.Add(new LinhaPrograma(chave, nome, selo, frase, pastas.Onde(caminho), detalhes)
            {
                Quantidade = g.Count(),
                Cpu = g.Sum(p => p.CpuPercentual),
                Memoria = g.Sum(p => p.Memoria),
                Pids = [.. g.Select(p => p.Pid)],
                Caminho = caminho,
                Sha256 = a?.Sha256,
                AntiTrapacaDe = AntiTrapaca(exe),
                Ignorado = ign,
                Fraco = fraco,
                NomeDoWindows = NomesDoWindows.EhNomeDoWindows(exe),
                Protegido = AnalisadorProgramas.EhAntitrapaca(caminho, a) || Antitrapacas.NuncaFechar(exe),
            });
        }

        return [.. saida.OrderBy(l => l.Selo).ThenByDescending(l => l.Cpu).ThenBy(l => l.Nome, StringComparer.CurrentCultureIgnoreCase)];
    }

    public static IReadOnlyList<LinhaPrograma> Inicializacao(
        IReadOnlyList<ItemInicializacao> itens,
        AnalisadorProgramas analisador,
        Func<string, AnaliseExe?> analisar,
        Func<string, InfoArquivo?> info,
        AmbientePastas pastas,
        Func<string, bool> ignorado)
    {
        var achados = analisador.Inicializacao(itens, analisar).Where(a => a.Inicializacao is not null)
            .ToDictionary(a => a.Inicializacao!.Id, StringComparer.OrdinalIgnoreCase);
        var saida = new List<LinhaPrograma>();
        foreach (var i in itens)
        {
            var a = i.Exe is null ? null : analisar(i.Exe);
            var inf = i.Exe is null ? null : info(i.Exe);
            var chave = AnalisadorProgramas.ChaveInicializacao(i);
            var achado = achados.GetValueOrDefault(i.Id);
            var (selo, frase, fraco) = i.Exe is null
                ? (achado is null ? SeloPrograma.Desconhecido : Selo(achado.Gravidade), achado?.Frase ?? "Não deu para achar o programa que este item abre.", achado?.Fraco ?? false)
                : Classificar(i.Exe, a, inf, achado, pastas);
            var jogo = AntiTrapaca(i.Nome, i.Exe, i.Origem);
            if (jogo is not null && selo is not (SeloPrograma.Virus or SeloPrograma.Suspeito))
            {
                frase = frase.TrimEnd('.') + $". Tirar impede {jogo} de abrir.";
            }

            if (selo is not (SeloPrograma.Virus or SeloPrograma.Suspeito))
            {
                frase += i.Tipo switch
                {
                    TipoInicializacao.Servico => " Roda em segundo plano desde que o Windows liga.",
                    TipoInicializacao.Tarefa => " Abre por uma tarefa agendada.",
                    _ => " Abre quando você entra no Windows.",
                };
            }

            var ign = ignorado(chave);
            if (ign && selo is SeloPrograma.Suspeito or SeloPrograma.Desconhecido)
            {
                selo = SeloPrograma.Confiavel;
                frase += " Você mandou ignorar.";
            }

            var nome = selo is SeloPrograma.Virus or SeloPrograma.Suspeito && achado is not null
                ? achado.Nome
                : i.Exe is not null && (OQueE(i.Exe) is not null || !string.IsNullOrWhiteSpace(inf?.Produto)) ? NomeAmigavel(CaminhoWin.Arquivo(i.Exe), inf, i.Nome) : i.Nome;
            var onde = selo is SeloPrograma.Virus or SeloPrograma.Suspeito && achado is not null
                ? achado.Onde
                : i.Tipo switch
                {
                    TipoInicializacao.Servico => "Serviço do Windows",
                    TipoInicializacao.Tarefa => "Tarefa agendada",
                    TipoInicializacao.PastaInicializar => "Pasta Inicializar",
                    _ => i.DaMaquina ? "Registro do Windows (todas as contas)" : "Registro do Windows (sua conta)",
                };
            var detalhes = new List<string> { "Comando: " + i.Comando, "Origem: " + i.Origem };
            detalhes.AddRange(Detalhes(a, inf));
            saida.Add(new LinhaPrograma(chave, nome, selo, frase.Trim(), onde, detalhes)
            {
                Caminho = i.Exe,
                Sha256 = a?.Sha256,
                Inicializacao = i,
                AntiTrapacaDe = jogo,
                Ignorado = ign,
                Fraco = fraco,
                Protegido = i.Exe is not null && AnalisadorProgramas.EhAntitrapaca(i.Exe, a),
            });
        }

        return [.. saida.OrderBy(l => l.Selo).ThenBy(l => l.Nome, StringComparer.CurrentCultureIgnoreCase)];
    }

    /// <summary>Junta a resposta do VirusTotal numa linha "Desconhecido" ou "Suspeito".</summary>
    public static LinhaPrograma ComVirusTotal(LinhaPrograma l, int maliciosos, int total)
    {
        var texto = maliciosos == 0 ? $"No VirusTotal, nenhum de {total} antivírus acusa." : $"No VirusTotal, {maliciosos} de {total} antivírus acusam.";
        var selo = maliciosos >= 5 ? SeloPrograma.Virus
            : maliciosos > 0 ? SeloPrograma.Suspeito
            : l.Fraco || l.Selo == SeloPrograma.Desconhecido ? SeloPrograma.Desconhecido
            : l.Selo;
        return l with { Selo = selo, Frase = l.Frase + " " + texto, Fraco = false };
    }

    public static LinhaPrograma NuncaVisto(LinhaPrograma l) => l with { Frase = l.Frase + " O VirusTotal nunca viu este arquivo.", Fraco = false };

    private static SeloPrograma Selo(GravidadeAchado g) => g == GravidadeAchado.Virus ? SeloPrograma.Virus : SeloPrograma.Suspeito;

    private static (SeloPrograma Selo, string Frase, bool Fraco) Classificar(string caminho, AnaliseExe? a, InfoArquivo? inf, AchadoPrograma? achado, AmbientePastas pastas)
    {
        if (achado is not null)
        {
            return (Selo(achado.Gravidade), achado.Frase, achado.Fraco);
        }

        if (a is null)
        {
            return (SeloPrograma.Desconhecido, "Não deu para ler o arquivo.", false);
        }

        if (AnalisadorProgramas.EhAntitrapaca(caminho, a))
        {
            return (SeloPrograma.Confiavel, Juntar($"Antitrapaça ({Antitrapacas.De(caminho, true, a.Signatario)!.Nome})", a.Signatario, "assinado") + " O app não mexe nele.", false);
        }

        if (DoWindows(caminho, a, pastas))
        {
            return (SeloPrograma.DoWindows, Juntar(OQueE(caminho) ?? inf?.Descricao, "Microsoft", "parte do Windows"), false);
        }

        var empresa = a.Signatario ?? inf?.Empresa;
        if (a.Assinado)
        {
            return (SeloPrograma.Confiavel, Juntar(OQueE(caminho) ?? Descricao(inf, caminho), empresa, "assinado"), false);
        }

        var descricao = OQueE(caminho) ?? (inf?.Descricao is { Length: > 0 } d ? $"\"{d}\"" : "Sem descrição");
        return (SeloPrograma.Desconhecido, Juntar(descricao, inf?.Empresa is { Length: > 0 } e ? e : "sem empresa", "sem assinatura"), false);
    }

    private static string? Descricao(InfoArquivo? inf, string caminho)
    {
        var d = inf?.Descricao?.Trim();
        return string.IsNullOrEmpty(d) || d.Equals(CaminhoWin.Arquivo(caminho), StringComparison.OrdinalIgnoreCase) ? null : d;
    }

    private static string Juntar(params string?[] partes) =>
        string.Join(" · ", partes.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p!.Trim())) + ".";

    private static string NomeAmigavel(string exe, InfoArquivo? inf, string? alternativo = null)
    {
        var produto = inf?.Produto?.Trim();
        var descricao = inf?.Descricao?.Trim();
        // Nome curto e reconhecível: o produto ("Google Chrome", "Discord"), senão a descrição, senão o nome do .exe sem extensão.
        var nome = !string.IsNullOrEmpty(produto) && produto.Length <= 40 && !produto.Contains("Microsoft® Windows®", StringComparison.Ordinal) ? produto
            : !string.IsNullOrEmpty(descricao) && descricao.Length <= 40 ? descricao
            : alternativo ?? (exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? exe[..^4] : exe);
        return nome;
    }

    private static IEnumerable<string> Detalhes(AnaliseExe? a, InfoArquivo? inf)
    {
        if (inf?.Descricao is { Length: > 0 } d)
        {
            yield return "Descrição: " + d;
        }

        if (inf?.Empresa is { Length: > 0 } e)
        {
            yield return "Empresa: " + e;
        }

        if (a is not null)
        {
            yield return "Assinatura: " + (a.Signatario is { } s ? $"{a.Assinatura} ({s})" : a.Assinatura.ToString());
            if (a.Sha256 is { } sha)
            {
                yield return "SHA-256: " + sha;
            }
        }
    }
}
