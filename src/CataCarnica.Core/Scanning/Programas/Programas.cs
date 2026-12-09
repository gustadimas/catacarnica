using System.Text.Json.Serialization;
using CataCarnica.Core.Common;
using CataCarnica.Core.Jogos;
using CataCarnica.Core.Scanning.Proprio;

namespace CataCarnica.Core.Scanning.Programas;

/// <summary>O que a Proteção olha além dos arquivos (DESIGN.md 02/12, docs/design/estados.md §2b).</summary>
public enum TipoAlvo
{
    Arquivo,
    ProgramaAberto,
    Instalado,
    Inicializacao,
    Extensao,
}

public enum TipoInicializacao
{
    Registro,
    PastaInicializar,
    Tarefa,
    Servico,
}

public enum GravidadeAchado
{
    Virus,
    Suspeito,
    Indesejado,
}

/// <param name="Remotos">Conexões TCP abertas, como "ip:porta".</param>
public sealed record ProcessoAberto(int Pid, string Nome, string? Caminho, bool TemJanela, double CpuPercentual, IReadOnlyList<string> Remotos)
{
    /// <summary>Memória em uso (bytes), para a tela "Programas no PC".</summary>
    public long Memoria { get; init; }
}

/// <param name="Id">Caminho da chave de desinstalação no registro (HKLM\...\Uninstall\X): identifica o programa.</param>
public sealed record ProgramaInstalado(string Id, string Nome, string? Editor, string? Pasta, string? Desinstalar, bool DoUsuario, string? Exe = null);

/// <param name="Id">Identificador estável: tipo + origem (valor do registro, atalho, tarefa ou serviço).</param>
/// <param name="Origem">Onde mora: chave do registro, caminho do atalho, nome da tarefa ou do serviço.</param>
/// <param name="ValorNome">Nome do valor no registro (Registro) ou nulo.</param>
public sealed record ItemInicializacao(string Id, TipoInicializacao Tipo, string Nome, string Comando, string? Exe, string Origem, string? ValorNome = null, bool DaMaquina = false);

/// <summary>Análise de um executável (o motor próprio + a assinatura), feita uma vez por caminho.</summary>
/// <param name="Impressoes">Impressões digitais (SHA-1 e SHA-256, hex minúsculo) e número de série do certificado que assinou.</param>
public sealed record AnaliseExe(
    string Caminho,
    string? Sha256,
    EstadoItem Estado,
    string? Motivo,
    string? FonteLista,
    EstadoAssinatura Assinatura,
    string? Signatario,
    IReadOnlyList<string> Impressoes)
{
    public bool Assinado => Assinatura is EstadoAssinatura.Valida or EstadoAssinatura.CatalogoWindows;
}

/// <summary>Um achado de programa aberto, instalado ou de inicialização, pronto para a tela.</summary>
/// <param name="Chave">Usada para "Ignorar": programa por hash do .exe, instalado pela chave do registro, inicialização pelo Id.</param>
/// <param name="Fraco">Só sinais fracos (sem assinatura numa pasta arriscada): some se o VirusTotal disser que está limpo.</param>
public sealed record AchadoPrograma(
    TipoAlvo Tipo,
    string Chave,
    string Nome,
    string Onde,
    GravidadeAchado Gravidade,
    string Frase,
    string? Caminho,
    string? Sha256,
    IReadOnlyList<string> Detalhes,
    bool Fraco = false)
{
    public IReadOnlyList<int> Pids { get; init; } = [];

    public ItemInicializacao? Inicializacao { get; init; }

    public ProgramaInstalado? Instalado { get; init; }

    public ExtensaoNavegador? Extensao { get; init; }

    public bool NomeDoWindows { get; init; }

    public string? VirusTotal { get; init; }

    /// <summary>
    /// O próprio arquivo é vírus conhecido (hash da lista ou regra de detecção). Só nesse caso a proteção fecha e põe de
    /// lado sozinha (pedido do Dev, 09/12); certificado abusado ou conexão suspeita continuam só avisando.
    /// </summary>
    public bool VirusConhecido { get; init; }
}

/// <summary>Pastas do Windows desta conta, injetadas para os testes rodarem fora do Windows.</summary>
public sealed record AmbientePastas(string Windows, string Perfil, string Temp, string AppDataRoaming, string AppDataLocal, string Downloads, string ProgramData, string Publica, string ProgramFiles, string ProgramFilesX86)
{
    public static AmbientePastas DoSistema()
    {
        var perfil = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return new(
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            perfil,
            Path.GetTempPath(),
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Path.Combine(perfil, "Downloads"),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            Environment.GetEnvironmentVariable("PUBLIC") ?? @"C:\Users\Public",
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86));
    }

    public static bool Dentro(string caminho, string pasta)
    {
        if (string.IsNullOrEmpty(pasta))
        {
            return false;
        }

        var p = pasta.TrimEnd('\\', '/');
        return caminho.Length > p.Length && caminho.StartsWith(p, StringComparison.OrdinalIgnoreCase) && caminho[p.Length] is '\\' or '/';
    }

    /// <summary>Pasta onde um programa não costuma morar, em palavras simples; nulo se for um lugar normal.</summary>
    public string? PastaArriscada(string caminho)
    {
        if (Dentro(caminho, Temp))
        {
            return "pasta de arquivos temporários";
        }

        if (Dentro(caminho, Downloads))
        {
            return "Downloads";
        }

        if (Dentro(caminho, AppDataRoaming))
        {
            return "AppData\\Roaming (pasta escondida do seu usuário)";
        }

        if (Dentro(caminho, AppDataLocal) && !Dentro(caminho, CaminhoWin.Juntar(AppDataLocal, "Programs")) && !Dentro(caminho, CaminhoWin.Juntar(AppDataLocal, "Microsoft\\WindowsApps")))
        {
            return "AppData\\Local (pasta escondida do seu usuário)";
        }

        if (Dentro(caminho, Publica))
        {
            return "pasta Pública";
        }

        if (caminho.Contains("\\$Recycle.Bin\\", StringComparison.OrdinalIgnoreCase))
        {
            return "Lixeira";
        }

        return Dentro(caminho, ProgramData) ? "ProgramData (pasta escondida do Windows)" : null;
    }

    /// <summary>"Onde fica" curto: a pasta, relativa ao seu usuário quando dá.</summary>
    public string Onde(string caminho)
    {
        var pasta = CaminhoWin.Pasta(caminho);
        if (Dentro(pasta, Perfil))
        {
            return pasta[(Perfil.TrimEnd('\\', '/').Length + 1)..];
        }

        return pasta;
    }
}

/// <summary>Uma linha de comando lida: o programa e o arquivo que de fato tem o código (DLL do rundll32, script).</summary>
public sealed record ComandoLido(string? Exe, string Argumentos, string? Alvo);

public static class ComandoWin
{
    private static readonly string[] Executaveis = [".exe", ".com", ".scr", ".bat", ".cmd", ".pif"];
    private static readonly string[] Scripts = [".vbs", ".vbe", ".js", ".jse", ".wsf", ".ps1", ".hta"];

    public static ComandoLido Ler(string comando, Func<string, string>? expandir = null, Func<string, bool>? existe = null)
    {
        var c = (expandir ?? (s => s))(comando ?? string.Empty).Trim();
        if (c.Length == 0)
        {
            return new(null, string.Empty, null);
        }

        string exe;
        string args;
        if (c[0] == '"')
        {
            var fim = c.IndexOf('"', 1);
            exe = fim < 0 ? c[1..] : c[1..fim];
            args = fim < 0 ? string.Empty : c[(fim + 1)..].Trim();
        }
        else
        {
            (exe, args) = SemAspas(c, existe);
        }

        exe = exe.Trim();
        var nome = CaminhoWin.Arquivo(exe).ToLowerInvariant();
        string? alvo = exe;
        if (nome is "rundll32.exe" or "rundll32")
        {
            var a = args.TrimStart('"');
            var virgula = a.IndexOf(',');
            var dll = (virgula < 0 ? a.Split(' ')[0] : a[..virgula]).Trim().Trim('"');
            alvo = dll.Length > 0 ? dll : exe;
        }
        else if (nome is "wscript.exe" or "cscript.exe" or "mshta.exe" or "powershell.exe" or "pwsh.exe" or "regsvr32.exe" or "cmd.exe"
                 or "wscript" or "cscript" or "mshta" or "powershell" or "pwsh" or "regsvr32" or "cmd")
        {
            alvo = PrimeiroScript(args) ?? exe;
        }

        return new(exe, args, alvo);
    }

    private static (string Exe, string Args) SemAspas(string c, Func<string, bool>? existe)
    {
        var partes = c.Split(' ');
        for (var i = 0; i < partes.Length; i++)
        {
            var candidato = string.Join(' ', partes[..(i + 1)]);
            var resto = string.Join(' ', partes[(i + 1)..]).Trim();
            if (Executaveis.Any(e => candidato.EndsWith(e, StringComparison.OrdinalIgnoreCase)) && (existe is null || existe(candidato) || i == partes.Length - 1))
            {
                return (candidato, resto);
            }

            if (existe is not null && existe(candidato))
            {
                return (candidato, resto);
            }
        }

        return (partes[0], string.Join(' ', partes[1..]).Trim());
    }

    private static string? PrimeiroScript(string args)
    {
        foreach (var bruto in args.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var t = bruto.Trim('"', '\'');
            if (Scripts.Any(e => t.EndsWith(e, StringComparison.OrdinalIgnoreCase)) && (t.Contains('\\') || t.Contains('/')))
            {
                return t;
            }
        }

        return null;
    }
}

/// <summary>Linhas de comando que baixam ou escondem código (persistência por script).</summary>
public static class HeuristicaComando
{
    public static string? Avaliar(string comando)
    {
        var c = comando.ToLowerInvariant();
        var ps = c.Contains("powershell", StringComparison.Ordinal) || c.Contains("pwsh", StringComparison.Ordinal);
        if (ps && (c.Contains(" -enc", StringComparison.Ordinal) || c.Contains(" -encodedcommand", StringComparison.Ordinal) || c.Contains(" -e ", StringComparison.Ordinal) || c.Contains(" -ec ", StringComparison.Ordinal)))
        {
            return "Roda um comando escondido (codificado) do PowerShell.";
        }

        if (ps && (c.Contains("downloadstring", StringComparison.Ordinal) || c.Contains("downloadfile", StringComparison.Ordinal) || c.Contains("invoke-webrequest", StringComparison.Ordinal)
                   || c.Contains("iwr ", StringComparison.Ordinal) || c.Contains("invoke-expression", StringComparison.Ordinal) || c.Contains("iex", StringComparison.Ordinal)
                   || c.Contains("frombase64string", StringComparison.Ordinal)))
        {
            return "Baixa e roda código pelo PowerShell.";
        }

        if (c.Contains("mshta", StringComparison.Ordinal) && (c.Contains("http:", StringComparison.Ordinal) || c.Contains("https:", StringComparison.Ordinal) || c.Contains("javascript:", StringComparison.Ordinal) || c.Contains("vbscript:", StringComparison.Ordinal)))
        {
            return "Abre código da internet como programa (mshta).";
        }

        if (c.Contains("regsvr32", StringComparison.Ordinal) && c.Contains("/i:http", StringComparison.Ordinal))
        {
            return "Baixa e registra código da internet (regsvr32).";
        }

        if (c.Contains("certutil", StringComparison.Ordinal) && c.Contains("urlcache", StringComparison.Ordinal)
            || c.Contains("bitsadmin", StringComparison.Ordinal) && c.Contains("/transfer", StringComparison.Ordinal))
        {
            return "Baixa arquivos da internet toda vez que o Windows liga.";
        }

        return null;
    }
}

/// <summary>Programas do Windows que vírus costumam imitar, e onde eles moram de verdade.</summary>
public static class NomesDoWindows
{
    private static readonly HashSet<string> DoSystem32 = new(StringComparer.OrdinalIgnoreCase)
    {
        "svchost.exe", "lsass.exe", "csrss.exe", "winlogon.exe", "services.exe", "smss.exe", "wininit.exe", "spoolsv.exe", "taskhostw.exe",
        "dllhost.exe", "conhost.exe", "rundll32.exe", "ctfmon.exe", "dwm.exe", "sihost.exe", "runtimebroker.exe", "searchindexer.exe",
        "audiodg.exe", "fontdrvhost.exe", "wuauclt.exe", "lsm.exe", "taskmgr.exe", "regsvr32.exe", "mshta.exe", "wscript.exe", "cscript.exe",
    };

    public static bool EhNomeDoWindows(string nome) => DoSystem32.Contains(nome) || nome.Equals("explorer.exe", StringComparison.OrdinalIgnoreCase);

    /// <summary>Frase se o programa tem nome do Windows fora do lugar, ou imita um (svch0st.exe). Nulo se está tudo certo.</summary>
    public static string? Disfarce(string caminho, string pastaWindows, bool assinado)
    {
        var nome = CaminhoWin.Arquivo(caminho);
        var pasta = CaminhoWin.Pasta(caminho).TrimEnd('\\', '/');
        var win = pastaWindows.TrimEnd('\\', '/');
        bool Em(params string[] subpastas) => subpastas.Any(s => pasta.Equals(s.Length == 0 ? win : win + "\\" + s, StringComparison.OrdinalIgnoreCase));

        if (nome.Equals("explorer.exe", StringComparison.OrdinalIgnoreCase))
        {
            return Em(string.Empty, "SysWOW64") ? null : "Tem o nome do Explorador de Arquivos do Windows, mas está fora da pasta do Windows.";
        }

        if (DoSystem32.Contains(nome))
        {
            return Em("System32", "SysWOW64") || pasta.StartsWith(win + "\\WinSxS", StringComparison.OrdinalIgnoreCase) || pasta.StartsWith(win + "\\servicing", StringComparison.OrdinalIgnoreCase)
                ? null
                : $"Tem o nome de um programa do Windows ({nome}), mas está fora da pasta do Windows.";
        }

        if (assinado)
        {
            return null;
        }

        var semExt = Path.GetFileNameWithoutExtension(nome);
        foreach (var original in DoSystem32.Append("explorer.exe"))
        {
            var o = Path.GetFileNameWithoutExtension(original);
            if (o.Length >= 6 && semExt.Length >= 6 && Distancia(semExt.ToLowerInvariant(), o) == 1)
            {
                return $"O nome imita um programa do Windows ({original}).";
            }
        }

        return null;
    }

    internal static int Distancia(string a, string b)
    {
        var d = new int[a.Length + 1, b.Length + 1];
        for (var i = 0; i <= a.Length; i++)
        {
            d[i, 0] = i;
        }

        for (var j = 0; j <= b.Length; j++)
        {
            d[0, j] = j;
        }

        for (var i = 1; i <= a.Length; i++)
        {
            for (var j = 1; j <= b.Length; j++)
            {
                var custo = a[i - 1] == b[j - 1] ? 0 : 1;
                d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + custo);
            }
        }

        return d[a.Length, b.Length];
    }
}

/// <summary>
/// Programas indesejados conhecidos (adware, navegadores e barras que vêm escondidos, "otimizadores" que assustam para vender, ativadores piratas).
/// Lista própria do CataCarniça, feita a partir de informação pública; compara com o nome, o editor e o nome do .exe.
/// </summary>
public static class ProgramasIndesejados
{
    private const string Navegador = "Navegador ou barra que costuma vir escondido em outros instaladores e mostra anúncios.";
    private const string Otimizador = "\"Otimizador\" que exagera problemas para vender a versão paga.";
    private const string Ativador = "Ativador pirata do Windows ou do Office. Costuma vir junto com vírus.";
    private const string Anuncios = "Programa de anúncios conhecido.";
    private const string Loja = "Loja de programas conhecida por mostrar anúncios e instalar outros programas.";

    private static readonly (string Padrao, string Frase)[] Lista =
    [
        ("onelaunch", Navegador), ("wave browser", Navegador), ("wavesor", Navegador), ("shift browser", Navegador), ("web companion", Anuncios),
        ("webcompanion", Anuncios), ("bytefence", Otimizador), ("segurazo", Otimizador), ("santivirus", Otimizador), ("pc app store", Loja),
        ("reimage repair", Otimizador), ("restoro", Otimizador), ("fortect", Otimizador), ("driver support", Otimizador), ("ask toolbar", Navegador),
        ("search protect", Navegador), ("mindspark", Navegador), ("fromdoctopdf", Navegador), ("conduit", Navegador), ("babylon toolbar", Navegador),
        ("delta toolbar", Navegador), ("wajam", Anuncios), ("yontoo", Anuncios), ("crossrider", Anuncios), ("spigot", Anuncios), ("sweetim", Anuncios),
        ("iminent", Anuncios), ("opencandy", Anuncios), ("installcore", Anuncios), ("pc optimizer pro", Otimizador), ("advanced pc cleaner", Otimizador),
        ("smart pc cleaner", Otimizador), ("winzip driver updater", Otimizador), ("mypc backup", Otimizador), ("pc accelerate", Otimizador),
        ("pckeeper", Otimizador), ("speedupmypc", Otimizador), ("regclean pro", Otimizador), ("total pc cleaner", Otimizador), ("cleanmypc", Otimizador),
        ("kmspico", Ativador), ("kmsauto", Ativador), ("kms auto", Ativador), ("kmsnano", Ativador), ("microsoft toolkit", Ativador),
    ];

    public static string? Procurar(params string?[] textos)
    {
        foreach (var t in textos)
        {
            if (string.IsNullOrWhiteSpace(t))
            {
                continue;
            }

            foreach (var (padrao, frase) in Lista)
            {
                if (t.Contains(padrao, StringComparison.OrdinalIgnoreCase))
                {
                    return frase;
                }
            }
        }

        return null;
    }
}

/// <summary>Servidores de vírus (ip:porta de comando e controle) do ThreatFox, com o nome da família.</summary>
public sealed class ListaServidores
{
    private readonly Dictionary<string, string> _servidores;

    public ListaServidores(IEnumerable<KeyValuePair<string, string>> servidores)
    {
        _servidores = new(StringComparer.OrdinalIgnoreCase);
        foreach (var (k, v) in servidores)
        {
            _servidores[Normalizar(k)] = v;
        }
    }

    public static ListaServidores Vazia { get; } = new([]);

    public int Quantidade => _servidores.Count;

    public IReadOnlyDictionary<string, string> Itens => _servidores;

    /// <summary>"[::ffff:1.2.3.4]:80" e "1.2.3.4:80" viram a mesma coisa.</summary>
    public static string Normalizar(string ipPorta)
    {
        var s = ipPorta.Trim().Trim('"');
        s = s.Replace("[::ffff:", "[", StringComparison.OrdinalIgnoreCase);
        if (s.StartsWith('[') && s.IndexOf(']') is var f and > 0 && !s[1..f].Contains(':', StringComparison.Ordinal))
        {
            s = s[1..f] + s[(f + 1)..];
        }

        return s;
    }

    public string? Procurar(string ipPorta) => _servidores.TryGetValue(Normalizar(ipPorta), out var familia) ? familia : null;
}

/// <summary>Certificados de assinatura usados por vírus (CSCB do MalwareBazaar): impressões e números de série.</summary>
public sealed class ListaCertificados(IEnumerable<string> valores)
{
    private readonly HashSet<string> _valores = new(valores.Select(Normalizar).Where(v => v.Length >= 8), StringComparer.Ordinal);

    public static ListaCertificados Vazia { get; } = new([]);

    public int Quantidade => _valores.Count;

    public IEnumerable<string> Valores => _valores;

    public static string Normalizar(string v) => new([.. v.Where(Uri.IsHexDigit).Select(char.ToLowerInvariant)]);

    public bool Contem(IEnumerable<string> impressoes) => impressoes.Any(i => _valores.Contains(Normalizar(i)));
}

/// <summary>Junta processos, inicialização e instalados com a análise dos .exe e as listas: devolve só o que merece atenção.</summary>
public sealed class AnalisadorProgramas(AmbientePastas pastas, ListaServidores servidores, ListaCertificados certificados, Func<string, bool> ignorado)
{
    public const double CpuMinerador = 25;

    public static string ChavePrograma(string? sha256, string caminho) => "exe|" + (sha256 ?? caminho.ToLowerInvariant());

    public static string ChaveInicializacao(ItemInicializacao i) => "ini|" + i.Id.ToLowerInvariant();

    public static string ChaveInstalado(ProgramaInstalado p) => "app|" + p.Id.ToLowerInvariant();

    public static string ChaveArquivo(string? sha256, string caminho) => "arq|" + (sha256 ?? caminho.ToLowerInvariant());

    public IReadOnlyList<AchadoPrograma> Processos(IReadOnlyList<ProcessoAberto> processos, Func<string, AnaliseExe?> analisar)
    {
        var saida = new List<AchadoPrograma>();
        foreach (var g in processos.Where(p => p.Caminho is not null).GroupBy(p => p.Caminho!, StringComparer.OrdinalIgnoreCase))
        {
            var caminho = g.Key;
            var a = analisar(caminho);
            var chave = ChavePrograma(a?.Sha256, caminho);
            if (ignorado(chave) || EhAntitrapaca(caminho, a))
            {
                continue;
            }

            var motivos = new List<(GravidadeAchado G, string F)>();
            var detalhes = new List<string> { "Caminho: " + caminho, "Processos: " + string.Join(", ", g.Select(p => p.Pid)) };
            if (a?.Sha256 is { } sha)
            {
                detalhes.Add("SHA-256: " + sha);
            }

            Comum(a, motivos, detalhes);
            foreach (var r in g.SelectMany(p => p.Remotos).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (servidores.Procurar(r) is { } familia)
                {
                    motivos.Add((GravidadeAchado.Virus, "Está conectado a um servidor de vírus conhecido" + (string.IsNullOrWhiteSpace(familia) || familia.Equals("unknown", StringComparison.OrdinalIgnoreCase) ? "." : $" ({familia}).")));
                    detalhes.Add($"Conexão com {r} (lista ThreatFox: {familia})");
                    break;
                }
            }

            var disfarce = NomesDoWindows.Disfarce(caminho, pastas.Windows, a?.Assinado ?? false);
            if (disfarce is not null)
            {
                motivos.Add((GravidadeAchado.Suspeito, disfarce));
            }

            var fraco = false;
            if (motivos.Count == 0 && a is { Assinado: false } && pastas.PastaArriscada(caminho) is { } lugar)
            {
                var cpu = g.Sum(p => p.CpuPercentual);
                var escondido = g.All(p => !p.TemJanela);
                if (escondido && cpu >= CpuMinerador)
                {
                    motivos.Add((GravidadeAchado.Suspeito, $"Roda escondido da {lugar}, sem assinatura, e usa {cpu:0}% do processador."));
                }
                else
                {
                    motivos.Add((GravidadeAchado.Suspeito, $"Sem assinatura e aberto da {lugar}."));
                    fraco = true;
                }
            }

            if (motivos.Count == 0)
            {
                continue;
            }

            saida.Add(Montar(TipoAlvo.ProgramaAberto, chave, CaminhoWin.Arquivo(caminho), pastas.Onde(caminho), motivos, caminho, a?.Sha256, detalhes, fraco) with
            {
                Pids = [.. g.Select(p => p.Pid)],
                NomeDoWindows = NomesDoWindows.EhNomeDoWindows(CaminhoWin.Arquivo(caminho)),
                VirusConhecido = a?.Estado == EstadoItem.DeteccaoLocal,
            });
        }

        return saida;
    }

    public IReadOnlyList<AchadoPrograma> Inicializacao(IReadOnlyList<ItemInicializacao> itens, Func<string, AnaliseExe?> analisar)
    {
        var saida = new List<AchadoPrograma>();
        foreach (var i in itens)
        {
            var chave = ChaveInicializacao(i);
            if (ignorado(chave))
            {
                continue;
            }

            var motivos = new List<(GravidadeAchado G, string F)>();
            var detalhes = new List<string> { "Comando: " + i.Comando, "Origem: " + i.Origem };
            if (HeuristicaComando.Avaliar(i.Comando) is { } frase)
            {
                motivos.Add((GravidadeAchado.Suspeito, frase));
            }

            var alvo = i.Exe;
            var a = alvo is null ? null : analisar(alvo);
            if (alvo is not null && EhAntitrapaca(alvo, a))
            {
                continue;
            }

            if (a?.Sha256 is { } sha)
            {
                detalhes.Add("SHA-256: " + sha);
            }

            Comum(a, motivos, detalhes);
            if (ProgramasIndesejados.Procurar(i.Nome, alvo is null ? null : CaminhoWin.Arquivo(alvo), a?.Signatario) is { } pup)
            {
                motivos.Add((GravidadeAchado.Indesejado, pup + " Abre com o Windows."));
            }

            var fraco = false;
            if (motivos.Count == 0 && alvo is not null && a is { Assinado: false } && pastas.PastaArriscada(alvo) is { } lugar)
            {
                motivos.Add((GravidadeAchado.Suspeito, $"Abre com o Windows um programa sem assinatura da {lugar}."));
                fraco = true;
            }

            if (motivos.Count == 0)
            {
                continue;
            }

            var nome = i.Tipo switch
            {
                TipoInicializacao.Tarefa => $"Tarefa agendada \"{i.Nome}\"",
                TipoInicializacao.Servico => $"Serviço \"{i.Nome}\"",
                _ => i.Nome,
            };
            var onde = alvo is null ? "Abre com o Windows" : "Abre " + pastas.Onde(alvo) + "\\" + CaminhoWin.Arquivo(alvo);
            saida.Add(Montar(TipoAlvo.Inicializacao, chave, nome, onde, motivos, alvo, a?.Sha256, detalhes, fraco) with { Inicializacao = i });
        }

        return saida;
    }

    /// <summary>Antitrapaça assinado pela empresa dele: nunca vira aviso (docs/research/antitrapacas.md).</summary>
    public static bool EhAntitrapaca(string caminho, AnaliseExe? a) =>
        a is { Assinatura: EstadoAssinatura.Valida } && Antitrapacas.De(caminho, true, a.Signatario) is not null;

    public IReadOnlyList<AchadoPrograma> Instalados(IReadOnlyList<ProgramaInstalado> programas)
    {
        var saida = new List<AchadoPrograma>();
        foreach (var p in programas)
        {
            var chave = ChaveInstalado(p);
            if (ignorado(chave) || ProgramasIndesejados.Procurar(p.Nome, p.Editor) is not { } frase)
            {
                continue;
            }

            var onde = (p.Pasta is { Length: > 0 } pasta && AmbientePastas.Dentro(pasta, pastas.Perfil) ? "Instalado na sua pasta de usuário" : "Instalado no PC")
                + " · " + (string.IsNullOrWhiteSpace(p.Editor) ? "Editor desconhecido" : p.Editor);
            saida.Add(new AchadoPrograma(TipoAlvo.Instalado, chave, p.Nome, onde, GravidadeAchado.Indesejado, frase, p.Pasta, null,
                ["Registro: " + p.Id, "Desinstalador: " + (p.Desinstalar ?? "não informado")]) { Instalado = p });
        }

        return saida;
    }

    /// <summary>Junta a resposta do VirusTotal. Nulo = some da lista (só sinais fracos e ninguém acusa).</summary>
    public static AchadoPrograma? ComVirusTotal(AchadoPrograma a, int maliciosos, int total)
    {
        var texto = maliciosos == 0 ? $"No VirusTotal, nenhum de {total} antivírus acusa." : $"No VirusTotal, {maliciosos} de {total} antivírus acusam.";
        if (maliciosos == 0 && a.Fraco)
        {
            return null;
        }

        var gravidade = maliciosos >= 5 ? GravidadeAchado.Virus : a.Gravidade;
        return a with { Gravidade = gravidade, Frase = a.Frase + " " + texto, VirusTotal = texto, Fraco = false };
    }

    private void Comum(AnaliseExe? a, List<(GravidadeAchado, string)> motivos, List<string> detalhes)
    {
        if (a is null)
        {
            return;
        }

        if (a.Estado == EstadoItem.DeteccaoLocal)
        {
            motivos.Add((GravidadeAchado.Virus, $"Está na lista de vírus{(a.FonteLista is { } f ? " do " + f : string.Empty)}."));
        }

        if (certificados.Contem(a.Impressoes))
        {
            motivos.Add((GravidadeAchado.Virus, "Foi assinado com um certificado que vírus usam."));
            detalhes.Add("Certificado na lista de certificados roubados ou abusados (MalwareBazaar).");
        }

        if (a.Estado == EstadoItem.Suspeito)
        {
            motivos.Add((GravidadeAchado.Suspeito, a.Motivo ?? "Faz coisas que vírus costumam fazer."));
        }

        detalhes.Add("Assinatura: " + (a.Signatario is { } s ? $"{a.Assinatura} ({s})" : a.Assinatura.ToString()));
    }

    private static AchadoPrograma Montar(TipoAlvo tipo, string chave, string nome, string onde, List<(GravidadeAchado G, string F)> motivos, string? caminho, string? sha, List<string> detalhes, bool fraco)
    {
        var g = motivos.Min(m => m.G); // Virus < Suspeito < Indesejado
        var frase = string.Join(" ", motivos.OrderBy(m => m.G).Select(m => m.F).Distinct(StringComparer.Ordinal).Take(3));
        return new AchadoPrograma(tipo, chave, nome, onde, g, frase, caminho, sha, detalhes, fraco);
    }
}

/// <summary>O que a pessoa mandou ignorar. Arquivo e programa pelo hash: se o arquivo mudar, volta a avisar.</summary>
public sealed record ItemIgnorado(TipoAlvo Tipo, string Chave, string Nome, string Onde, DateTimeOffset Em);

/// <summary>Uma entrada da inicialização que o app tirou, com o necessário para devolver.</summary>
public sealed record InicializacaoDesligada(Guid Id, ItemInicializacao Item, string? Valor, string? TipoValor, string? CaminhoGuardado, int? InicioAnterior, DateTimeOffset Em);

[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true)]
[JsonSerializable(typeof(List<ItemIgnorado>))]
[JsonSerializable(typeof(List<InicializacaoDesligada>))]
[JsonSerializable(typeof(EstadoListas))]
internal sealed partial class ProtecaoJsonContext : JsonSerializerContext;

/// <summary>Lista de ignorados salva em disco (ignorados.json).</summary>
public sealed class ListaIgnorados(string arquivo)
{
    private readonly Lock _trava = new();
    private List<ItemIgnorado> _itens = [];

    public IReadOnlyList<ItemIgnorado> Itens
    {
        get
        {
            lock (_trava)
            {
                return [.. _itens.OrderByDescending(i => i.Em)];
            }
        }
    }

    public async Task CarregarAsync(CancellationToken ct = default)
    {
        var lidos = await ArquivoAtomico.CarregarJsonAsync(arquivo, ProtecaoJsonContext.Default.ListItemIgnorado, ct).ConfigureAwait(false) ?? [];
        lock (_trava)
        {
            _itens = lidos;
        }
    }

    public bool Contem(string chave)
    {
        lock (_trava)
        {
            return _itens.Any(i => string.Equals(i.Chave, chave, StringComparison.OrdinalIgnoreCase));
        }
    }

    public Task AdicionarAsync(ItemIgnorado item, CancellationToken ct = default)
    {
        lock (_trava)
        {
            _itens.RemoveAll(i => string.Equals(i.Chave, item.Chave, StringComparison.OrdinalIgnoreCase));
            _itens.Add(item);
        }

        return SalvarAsync(ct);
    }

    public Task RemoverAsync(string chave, CancellationToken ct = default)
    {
        lock (_trava)
        {
            _itens.RemoveAll(i => string.Equals(i.Chave, chave, StringComparison.OrdinalIgnoreCase));
        }

        return SalvarAsync(ct);
    }

    private Task SalvarAsync(CancellationToken ct)
    {
        List<ItemIgnorado> copia;
        lock (_trava)
        {
            copia = [.. _itens];
        }

        return ArquivoAtomico.SalvarJsonAsync(arquivo, copia, ProtecaoJsonContext.Default.ListItemIgnorado, ct);
    }
}

/// <summary>Diário das entradas de inicialização tiradas pelo app (para "Desfazer").</summary>
public sealed class DiarioInicializacao(string arquivo)
{
    public async Task<List<InicializacaoDesligada>> LerAsync(CancellationToken ct = default) =>
        await ArquivoAtomico.CarregarJsonAsync(arquivo, ProtecaoJsonContext.Default.ListInicializacaoDesligada, ct).ConfigureAwait(false) ?? [];

    public async Task AdicionarAsync(InicializacaoDesligada d, CancellationToken ct = default)
    {
        var l = await LerAsync(ct).ConfigureAwait(false);
        l.Add(d);
        await ArquivoAtomico.SalvarJsonAsync(arquivo, l, ProtecaoJsonContext.Default.ListInicializacaoDesligada, ct).ConfigureAwait(false);
    }

    public async Task RemoverAsync(Guid id, CancellationToken ct = default)
    {
        var l = await LerAsync(ct).ConfigureAwait(false);
        l.RemoveAll(x => x.Id == id);
        await ArquivoAtomico.SalvarJsonAsync(arquivo, l, ProtecaoJsonContext.Default.ListInicializacaoDesligada, ct).ConfigureAwait(false);
    }
}
