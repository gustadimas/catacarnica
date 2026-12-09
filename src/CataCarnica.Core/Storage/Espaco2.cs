using CataCarnica.Core.Jogos;

namespace CataCarnica.Core.Storage;

/// <summary>Do que o disco é feito (como o Armazenamento do Windows). Ordem = ordem da barra.</summary>
public enum CategoriaDisco
{
    Jogos,
    Programas,
    SeusArquivos,
    Sistema,
    Temporarios,
    Lixeira,
    Outros,
}

/// <summary>Um arquivo lido do disco (pela MFT ou pasta a pasta). Tamanho = espaço que ocupa no disco.</summary>
public readonly record struct ArquivoLido(string Pasta, string Nome, long Tamanho, DateTime EscritaUtc, DateTime AcessoUtc, ulong Id)
{
    public string Caminho => CaminhoWin.Juntar(Pasta, Nome);
}

/// <summary>Pastas que decidem a categoria de cada arquivo (todas com barra no fim não; comparação sem diferenciar maiúsculas).</summary>
public sealed record PastasConhecidas(
    string Windows,
    IReadOnlyList<string> Programas,
    IReadOnlyList<string> SeusArquivos,
    IReadOnlyList<string> Temporarios,
    IReadOnlyList<string> Jogos);

/// <summary>Onde vai o que foi limpo.</summary>
public enum DestinoLimpeza
{
    /// <summary>Temporário e cache: apagado de vez (se recria).</summary>
    ApagarDeVez,

    /// <summary>Arquivo da pessoa: vai para a Lixeira.</summary>
    Lixeira,

    /// <summary>Limpo pelo próprio limpador do Windows (Limpeza de Disco).</summary>
    LimpadorWindows,

    /// <summary>Esvaziar a Lixeira.</summary>
    EsvaziarLixeira,
}

/// <summary>
/// Uma sugestão de "Limpar sem risco" (pedido do Dev, 07/12: nome e caminho de cada pasta, como Temp, %TEMP% e Prefetch).
/// </summary>
/// <param name="Pastas">Pastas com variáveis (%TEMP%, %WINDIR%…); "*" num trecho vale para qualquer nome (perfis de navegador).</param>
/// <param name="Extensoes">Se não vazio, só arquivos com estas extensões.</param>
/// <param name="IdadeMinimaDias">Só arquivos sem mudança há pelo menos N dias.</param>
/// <param name="LimpadoresWindows">Nomes dos limpadores em VolumeCaches usados quando o destino é LimpadorWindows.</param>
/// <param name="Processos">Programas que precisam estar fechados (o cache deles fica preso).</param>
public sealed record SugestaoLimpeza(
    string Id,
    string Nome,
    string Onde,
    bool Marcado,
    DestinoLimpeza Destino,
    IReadOnlyList<string> Pastas,
    string OQueE,
    string SeApagar,
    string Fonte,
    string? Nota = null)
{
    public IReadOnlyList<string> Extensoes { get; init; } = [];

    public int IdadeMinimaDias { get; init; }

    public IReadOnlyList<string> LimpadoresWindows { get; init; } = [];

    public IReadOnlyList<string> Processos { get; init; } = [];

    /// <summary>Precisa pausar o Windows Update para limpar.</summary>
    public bool PausaWindowsUpdate { get; init; }

    /// <summary>Só limpa com o programa fechado: aberto, a linha fica desmarcada com "Feche o … para limpar".</summary>
    public bool SoFechado { get; init; }

    /// <summary>Só aparece se houver algo (programa instalado).</summary>
    public bool SoSeTiver { get; init; }

    /// <summary>Nome do programa para as frases ("Discord").</summary>
    public string? Programa { get; init; }
}

/// <summary>As sugestões, na ordem da tela. Fontes em docs/research/espaco-em-disco.md.</summary>
public static class CatalogoLimpeza
{
    private static readonly string[] Navegadores =
    [
        @"%LOCALAPPDATA%\Google\Chrome\User Data\*\Cache", @"%LOCALAPPDATA%\Google\Chrome\User Data\*\Code Cache", @"%LOCALAPPDATA%\Google\Chrome\User Data\*\GPUCache",
        @"%LOCALAPPDATA%\Microsoft\Edge\User Data\*\Cache", @"%LOCALAPPDATA%\Microsoft\Edge\User Data\*\Code Cache", @"%LOCALAPPDATA%\Microsoft\Edge\User Data\*\GPUCache",
        @"%LOCALAPPDATA%\BraveSoftware\Brave-Browser\User Data\*\Cache", @"%LOCALAPPDATA%\BraveSoftware\Brave-Browser\User Data\*\Code Cache",
        @"%LOCALAPPDATA%\Vivaldi\User Data\*\Cache", @"%LOCALAPPDATA%\Opera Software\Opera Stable\Cache", @"%LOCALAPPDATA%\Opera Software\Opera GX Stable\Cache",
        @"%LOCALAPPDATA%\Mozilla\Firefox\Profiles\*\cache2",
    ];

    private static readonly string[] Lancadores =
    [
        @"%PROGRAMFILES(X86)%\Steam\appcache\httpcache", @"%PROGRAMFILES(X86)%\Steam\logs", @"%PROGRAMFILES(X86)%\Steam\dumps",
        @"%LOCALAPPDATA%\Steam\htmlcache", @"%LOCALAPPDATA%\Riot Games\Riot Client\Logs", @"%LOCALAPPDATA%\Riot Games\Riot Client\Data\Cache",
        @"%LOCALAPPDATA%\EpicGamesLauncher\Saved\webcache", @"%LOCALAPPDATA%\EpicGamesLauncher\Saved\webcache_4430", @"%LOCALAPPDATA%\EpicGamesLauncher\Saved\Logs",
        @"%LOCALAPPDATA%\Electronic Arts\EA Desktop\Logs", @"%PROGRAMDATA%\Battle.net\Agent\Logs", @"%LOCALAPPDATA%\Battle.net\Cache",
    ];

    /// <summary>Cache de um programa (só a pasta de cache; conversas, contas e configurações nunca entram).</summary>
    private static SugestaoLimpeza App(string id, string programa, string oQueE, string seApagar, string[] processos, params string[] pastas) =>
        new(id, "Cache do " + programa, oQueE, true, DestinoLimpeza.ApagarDeVez, pastas, oQueE + ".", seApagar, "Pastas de cache do próprio " + programa)
        {
            Processos = processos, SoFechado = true, SoSeTiver = true, Programa = programa,
        };

    public static IReadOnlyList<SugestaoLimpeza> Todas { get; } =
    [
        new("win-temp", "Temporários do Windows", @"C:\Windows\Temp", true, DestinoLimpeza.ApagarDeVez, [@"%WINDIR%\Temp"],
            "Arquivos que o Windows e os instaladores criam enquanto trabalham.", "Nada: quem precisar cria de novo. O que estiver em uso fica para o próximo reinício.",
            "Microsoft (Limpeza de Disco: Arquivos temporários)") { IdadeMinimaDias = 1 },
        new("user-temp", "Seus temporários", @"%TEMP%", true, DestinoLimpeza.ApagarDeVez, [@"%TEMP%"],
            "A pasta de temporários da sua conta (AppData\\Local\\Temp).", "Nada: os programas criam de novo. O que estiver em uso fica para o próximo reinício.",
            "Microsoft (Configurações › Armazenamento › Arquivos temporários)") { IdadeMinimaDias = 1 },
        new("wu", "Restos do Windows Update", "Atualizações já instaladas e o download delas", true, DestinoLimpeza.LimpadorWindows,
            [@"%WINDIR%\SoftwareDistribution\Download"], "Cópias de atualizações que o Windows já instalou.",
            "Não dá mais para desinstalar essas atualizações antigas. O Windows Update é pausado durante a limpeza e volta sozinho.",
            "Microsoft (Limpeza de Disco: Limpeza do Windows Update)")
        { LimpadoresWindows = ["Update Cleanup", "Windows Upgrade Log Files", "Temporary Setup Files", "Setup Log Files"], PausaWindowsUpdate = true },
        new("do", "Cache de entrega do Windows", "Otimização de Entrega: atualizações guardadas para outros PCs", true, DestinoLimpeza.LimpadorWindows,
            [@"%WINDIR%\ServiceProfiles\NetworkService\AppData\Local\Microsoft\Windows\DeliveryOptimization\Cache"],
            "Atualizações que o Windows guarda para mandar a outros PCs.", "Não é seu. O Windows baixa de novo se precisar.",
            "Microsoft (Limpeza de Disco: Arquivos de Otimização de Entrega)") { LimpadoresWindows = ["Delivery Optimization Files"] },
        new("erros", "Relatórios de erro e despejos de memória", @"C:\Windows\Minidump, MEMORY.DMP, relatórios do Windows", true, DestinoLimpeza.ApagarDeVez,
            [@"%WINDIR%\Minidump", @"%WINDIR%\MEMORY.DMP", @"%WINDIR%\LiveKernelReports", @"%PROGRAMDATA%\Microsoft\Windows\WER\ReportArchive",
             @"%PROGRAMDATA%\Microsoft\Windows\WER\ReportQueue", @"%LOCALAPPDATA%\CrashDumps", @"%LOCALAPPDATA%\Microsoft\Windows\WER"],
            "Cópias da memória e relatórios gravados quando algo travou.", "Somem as provas de travamentos antigos. Os novos continuam sendo gravados.",
            "Microsoft (Limpeza de Disco: Relatórios de erros do Windows)") { LimpadoresWindows = ["Windows Error Reporting Files"] },
        new("navegadores", "Cache dos navegadores", "Só o cache do Chrome, Edge, Brave, Opera, Vivaldi e Firefox", true, DestinoLimpeza.ApagarDeVez, Navegadores,
            "Cópias de páginas e imagens para abrir sites mais rápido.", "Os sites abrem um pouco mais devagar na primeira vez. Senhas, histórico, abas e logins ficam.",
            "Documentação dos navegadores; ideia do BleachBit (só cache)")
        { Processos = ["chrome", "msedge", "brave", "opera", "vivaldi", "firefox"] },
        new("lancadores", "Cache dos lançadores", "Steam, Riot Client, Epic, EA app e Battle.net: páginas e registros", true, DestinoLimpeza.ApagarDeVez, Lancadores,
            "Páginas da loja e registros de funcionamento guardados pelos lançadores.", "Nada nos jogos: saves e configurações não estão aqui.",
            "Pastas de cache e de registro dos próprios lançadores")
        { Processos = ["steam", "steamwebhelper", "RiotClientServices", "EpicGamesLauncher", "EADesktop", "Battle.net"] },
        App("discord", "Discord", "Imagens, emojis e vídeos que o Discord guarda", "O Discord baixa de novo imagens e emojis.", ["Discord", "DiscordPTB", "DiscordCanary"],
            @"%APPDATA%\discord\Cache", @"%APPDATA%\discord\Code Cache", @"%APPDATA%\discord\GPUCache",
            @"%APPDATA%\discordptb\Cache", @"%APPDATA%\discordcanary\Cache"),
        App("spotify", "Spotify", "Músicas que o Spotify guardou para tocar mais rápido (não as baixadas por você)",
            "As músicas tocam pela internet de novo. As que você baixou para ouvir sem internet ficam.", ["Spotify"],
            @"%LOCALAPPDATA%\Spotify\Data", @"%LOCALAPPDATA%\Packages\SpotifyAB.SpotifyMusic_zpdnekdrzrea0\LocalCache\Spotify\Data"),
        App("teams", "Microsoft Teams", "Páginas e imagens que o Teams guarda", "O Teams demora um pouco mais para abrir na primeira vez. Conversas e conta ficam.",
            ["ms-teams", "Teams"],
            @"%LOCALAPPDATA%\Packages\MSTeams_8wekyb3d8bbwe\LocalCache\Microsoft\MSTeams\EBWebView\Default\Cache",
            @"%LOCALAPPDATA%\Packages\MSTeams_8wekyb3d8bbwe\LocalCache\Microsoft\MSTeams\EBWebView\Default\Code Cache",
            @"%APPDATA%\Microsoft\Teams\Cache", @"%APPDATA%\Microsoft\Teams\Code Cache", @"%APPDATA%\Microsoft\Teams\GPUCache"),
        App("slack", "Slack", "Páginas e imagens que o Slack guarda", "O Slack baixa de novo imagens e arquivos que você abrir. Conversas e conta ficam.", ["slack"],
            @"%APPDATA%\Slack\Cache", @"%APPDATA%\Slack\Code Cache", @"%APPDATA%\Slack\GPUCache"),
        new("miniaturas", "Miniaturas e logs do Windows", "Miniaturas das pastas e registros de instalação", true, DestinoLimpeza.LimpadorWindows,
            [@"%LOCALAPPDATA%\Microsoft\Windows\Explorer", @"%WINDIR%\Logs\CBS", @"%WINDIR%\Panther"],
            "Miniaturas das fotos e vídeos nas pastas e registros de instalação do Windows.", "As miniaturas são refeitas quando você abrir as pastas.",
            "Microsoft (Limpeza de Disco: Miniaturas)") { LimpadoresWindows = ["Thumbnail Cache"], Extensoes = [".db", ".log", ".cab"] },
        new("shaders", "Cache de shaders", "DirectX, NVIDIA e Steam", false, DestinoLimpeza.ApagarDeVez,
            [@"%LOCALAPPDATA%\D3DSCache", @"%LOCALAPPDATA%\NVIDIA\DXCache", @"%LOCALAPPDATA%\NVIDIA\GLCache", @"%LOCALAPPDATA%\AMD\DxCache",
             @"%PROGRAMFILES(X86)%\Steam\steamapps\shadercache"],
            "Gráficos que os jogos já prepararam para a sua placa de vídeo.", "O jogo cria de novo, e as primeiras partidas podem dar uma travadinha.",
            "Microsoft (Limpeza de Disco: Cache de Sombreador DirectX)", "O jogo cria de novo, e as primeiras partidas podem dar uma travadinha."),
        new("prefetch", "Prefetch", @"C:\Windows\Prefetch", false, DestinoLimpeza.ApagarDeVez, [@"%WINDIR%\Prefetch"],
            "Atalhos que o Windows guarda para abrir os programas mais rápido.",
            "O Windows cria de novo, e cada programa demora um pouco mais para abrir na próxima vez. Não deixa o PC mais rápido.",
            "Microsoft (o Prefetch é gerenciado pelo próprio Windows)",
            "O Windows recria sozinho. Apagar não deixa o PC mais rápido: o próximo início dos programas fica um pouco mais lento.") { Extensoes = [".pf"] },
        new("instaladores", "Instaladores esquecidos em Downloads", @"Downloads: .exe, .msi e .zip sem mudar há mais de 30 dias", false, DestinoLimpeza.Lixeira,
            [@"%USERPROFILE%\Downloads"], "Instaladores que você já usou e ficaram na pasta Downloads.",
            "Vão para a Lixeira: dá para devolver de lá.", "Microsoft (Configurações › Armazenamento: Downloads)", "Vão para a Lixeira.")
        { Extensoes = [".exe", ".msi", ".zip", ".7z", ".rar"], IdadeMinimaDias = 30 },
        new("lixeira", "Esvaziar a Lixeira", "Tudo o que está na Lixeira", false, DestinoLimpeza.EsvaziarLixeira, [],
            "Arquivos que você já apagou.", "Apaga de vez: não dá para devolver.", "Microsoft (Limpeza de Disco: Lixeira)", "Apaga de vez."),
    ];
}

/// <summary>Decide a categoria de cada pasta (com cache: a mesma pasta não é avaliada duas vezes).</summary>
public sealed class MapaCategorias(PastasConhecidas pastas)
{
    private readonly Dictionary<string, CategoriaDisco> _cache = new(StringComparer.OrdinalIgnoreCase);

    public CategoriaDisco Categoria(string pasta)
    {
        if (_cache.TryGetValue(pasta, out var c))
        {
            return c;
        }

        c = Calcular(pasta);
        _cache[pasta] = c;
        return c;
    }

    private CategoriaDisco Calcular(string pasta)
    {
        var raizTam = Math.Min(3, pasta.Length);
        var semRaiz = pasta[raizTam..];
        if (semRaiz.StartsWith("$Recycle.Bin", StringComparison.OrdinalIgnoreCase))
        {
            return CategoriaDisco.Lixeira;
        }

        if (pastas.Temporarios.Any(t => Dentro(pasta, t)))
        {
            return CategoriaDisco.Temporarios;
        }

        if (pastas.Jogos.Any(j => Dentro(pasta, j)))
        {
            return CategoriaDisco.Jogos;
        }

        if (Dentro(pasta, pastas.Windows) || semRaiz.StartsWith("System Volume Information", StringComparison.OrdinalIgnoreCase)
            || semRaiz.Length == 0 && pasta.Length > 0)
        {
            return CategoriaDisco.Sistema; // na raiz ficam pagefile.sys, hiberfil.sys e swapfile.sys
        }

        if (pastas.SeusArquivos.Any(s => Dentro(pasta, s)))
        {
            return CategoriaDisco.SeusArquivos;
        }

        return pastas.Programas.Any(p => Dentro(pasta, p)) ? CategoriaDisco.Programas : CategoriaDisco.Outros;
    }

    public static bool Dentro(string caminho, string pasta) =>
        pasta.Length > 0 && caminho.StartsWith(pasta, StringComparison.OrdinalIgnoreCase)
        && (caminho.Length == pasta.Length || caminho[pasta.Length] == '\\' || pasta.EndsWith('\\'));
}

/// <summary>Uma pasta de sugestão já com as variáveis trocadas; "*" vale para qualquer nome naquele trecho.</summary>
public sealed class PadraoPasta
{
    private readonly string[] _partes;

    public PadraoPasta(string expandido)
    {
        Texto = expandido.TrimEnd('\\');
        _partes = Texto.Split('\\');
    }

    public string Texto { get; }

    /// <summary>A pasta está dentro do padrão (ou é ele).</summary>
    public bool Contem(string pasta)
    {
        var p = pasta.Split('\\');
        if (p.Length < _partes.Length)
        {
            return false;
        }

        for (var i = 0; i < _partes.Length; i++)
        {
            if (_partes[i] != "*" && !string.Equals(_partes[i], p[i], StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>O padrão é um arquivo (ex.: %WINDIR%\MEMORY.DMP) e este é ele.</summary>
    public bool EhOArquivo(string caminho) => !Texto.Contains('*', StringComparison.Ordinal) && string.Equals(Texto, caminho, StringComparison.OrdinalIgnoreCase);
}

/// <summary>Quanto cada sugestão libera e quais arquivos ela pega (só lê).</summary>
public sealed class ContagemSugestao(SugestaoLimpeza s, IReadOnlyList<PadraoPasta> padroes)
{
    public SugestaoLimpeza Sugestao { get; } = s;

    public IReadOnlyList<PadraoPasta> Padroes { get; } = padroes;

    public long Bytes { get; private set; }

    public int Arquivos { get; private set; }

    /// <summary>Arquivos que entram (para a Lixeira, quando o destino é a Lixeira).</summary>
    public List<string> Caminhos { get; } = [];

    public bool Pega(ArquivoLido a, DateTime agoraUtc, Func<string, bool> pastaPega)
    {
        if (Sugestao.Extensoes.Count > 0 && !Sugestao.Extensoes.Any(e => a.Nome.EndsWith(e, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        if (Sugestao.IdadeMinimaDias > 0 && (agoraUtc - a.EscritaUtc).TotalDays < Sugestao.IdadeMinimaDias)
        {
            return false;
        }

        if (!pastaPega(a.Pasta) && !Padroes.Any(p => p.EhOArquivo(a.Caminho)))
        {
            return false;
        }

        // Instaladores esquecidos: só os que estão direto em Downloads.
        if (Sugestao.Destino == DestinoLimpeza.Lixeira && !Padroes.Any(p => string.Equals(p.Texto, a.Pasta, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        Bytes += a.Tamanho;
        Arquivos++;
        if (Sugestao.Destino == DestinoLimpeza.Lixeira)
        {
            Caminhos.Add(a.Caminho);
        }

        return true;
    }

    public void SomarLimpadorWindows(long bytes) => Bytes = Math.Max(Bytes, bytes);

    public void Definir(long bytes, int arquivos)
    {
        Bytes = bytes;
        Arquivos = arquivos;
    }
}

/// <summary>Arquivo candidato a repetido ou esquecido.</summary>
public sealed record ArquivoCandidato(string Caminho, long Tamanho, DateTime EscritaUtc, DateTime AcessoUtc, ulong Id);

/// <summary>Grupo de arquivos iguais (mesmo conteúdo).</summary>
public sealed record GrupoRepetido(long Tamanho, IReadOnlyList<ArquivoCandidato> Copias)
{
    public long Sobra => Tamanho * (Copias.Count - 1);
}

/// <summary>Junta o que foi lido de todos os discos.</summary>
public sealed class AgregadorEspaco
{
    /// <summary>
    /// Ajusta as categorias de um disco ao espaço usado que o Windows informa. Se a soma ficar abaixo do usado, a sobra
    /// vai para "Outros" (MFT, metadados). Se passar (arquivo contado em dobro, leitura errada), "Outros" encolhe primeiro
    /// e, se ainda sobrar, as outras categorias são reduzidas na mesma proporção: a barra nunca mostra mais que o usado.
    /// </summary>
    /// <returns>As categorias ajustadas e quanto passava do usado (0 se não passava).</returns>
    public static (long[] Categorias, long Excesso) AjustarAoUsado(long[] categorias, long usado)
    {
        var c = (long[])categorias.Clone();
        var o = (int)CategoriaDisco.Outros;
        usado = Math.Max(0, usado);
        var semOutros = c.Sum() - c[o];
        var excesso = Math.Max(0, c.Sum() - usado);
        if (semOutros <= usado)
        {
            c[o] = usado - semOutros;
            return (c, excesso);
        }

        c[o] = 0;
        var fator = (double)usado / semOutros;
        for (var i = 0; i < c.Length; i++)
        {
            c[i] = (long)(c[i] * fator);
        }

        return (c, excesso);
    }

    public const long MinimoRepetido = 1L << 20;
    public const long MinimoEsquecido = 500L << 20;
    public const int DiasEsquecido = 180;

    private readonly MapaCategorias _mapa;
    private readonly List<ContagemSugestao> _sugestoes;
    private readonly Dictionary<string, bool> _podeCandidato = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<long, List<ArquivoCandidato>> _porTamanho = [];
    private readonly IReadOnlyList<string> _pastasMedidas;
    private readonly DateTime _agora;

    /// <param name="pastasMedidas">Pastas de jogos e programas: o tamanho de cada uma é somado.</param>
    public AgregadorEspaco(PastasConhecidas pastas, IReadOnlyList<SugestaoLimpeza> sugestoes, Func<string, string> expandir, IReadOnlyList<string> pastasMedidas, DateTime agoraUtc)
    {
        _mapa = new MapaCategorias(pastas);
        _sugestoes = [.. sugestoes.Select(s => new ContagemSugestao(s, [.. s.Pastas.Select(p => new PadraoPasta(expandir(p)))]))];
        _pastasMedidas = pastasMedidas;
        _agora = agoraUtc;
    }

    public Dictionary<string, long[]> PorDisco { get; } = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<ContagemSugestao> Sugestoes => _sugestoes;

    public Dictionary<string, long> TamanhoPastas { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Quantos níveis de pasta são somados para "Pastas que mais ocupam".</summary>
    public const int NiveisPastas = 3;

    /// <summary>Pastas do 1º ao 3º nível de cada disco, para "Pastas que mais ocupam".</summary>
    public Dictionary<string, long> PrimeirosNiveis { get; } = new(StringComparer.OrdinalIgnoreCase);

    public List<ArquivoCandidato> Esquecidos { get; } = [];

    public long Arquivos { get; private set; }

    private sealed record InfoPasta(string Disco, CategoriaDisco Categoria, int[] Sugestoes, string? Medida, string[] Niveis, bool Candidato);

    private readonly Dictionary<string, InfoPasta> _infoPasta = new(StringComparer.OrdinalIgnoreCase);
    private HashSet<string>? _arquivosExatos;

    private InfoPasta Info(string pasta)
    {
        if (_infoPasta.TryGetValue(pasta, out var i))
        {
            return i;
        }

        var partes = pasta.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        var niveis = new string[Math.Min(NiveisPastas, partes.Length - 1)];
        for (var k = 0; k < niveis.Length; k++)
        {
            niveis[k] = string.Join('\\', partes, 0, k + 2);
        }

        i = new InfoPasta(
            pasta.Length >= 2 ? pasta[..2].ToUpperInvariant() : "?",
            _mapa.Categoria(pasta),
            [.. _sugestoes.Select((s, k) => (s, k)).Where(x => x.s.Padroes.Any(p => p.Contem(pasta))).Select(x => x.k)],
            _pastasMedidas.Where(m => MapaCategorias.Dentro(pasta, m)).OrderByDescending(m => m.Length).FirstOrDefault(),
            niveis,
            PodeCandidato(pasta));
        _infoPasta[pasta] = i;
        return i;
    }

    public void Adicionar(ArquivoLido a)
    {
        Arquivos++;
        var info = Info(a.Pasta);
        if (!PorDisco.TryGetValue(info.Disco, out var cat))
        {
            cat = new long[Enum.GetValues<CategoriaDisco>().Length];
            PorDisco[info.Disco] = cat;
        }

        cat[(int)info.Categoria] += a.Tamanho;

        foreach (var k in info.Sugestoes)
        {
            if (_sugestoes[k].Pega(a, _agora, _ => true))
            {
                break;
            }
        }

        _arquivosExatos ??= new HashSet<string>(
            _sugestoes.SelectMany(s => s.Padroes).Where(p => !p.Texto.Contains('*', StringComparison.Ordinal) && Path.HasExtension(p.Texto)).Select(p => p.Texto),
            StringComparer.OrdinalIgnoreCase);
        if (_arquivosExatos.Count > 0 && _arquivosExatos.Contains(a.Caminho))
        {
            foreach (var s in _sugestoes.Where(s => s.Padroes.Any(p => p.EhOArquivo(a.Caminho))))
            {
                s.Pega(a, _agora, _ => false);
            }
        }

        if (info.Medida is { } m)
        {
            TamanhoPastas[m] = TamanhoPastas.GetValueOrDefault(m) + a.Tamanho;
        }

        foreach (var n in info.Niveis)
        {
            PrimeirosNiveis[n] = PrimeirosNiveis.GetValueOrDefault(n) + a.Tamanho;
        }

        if (a.Tamanho >= MinimoRepetido && info.Candidato)
        {
            var c = new ArquivoCandidato(a.Caminho, a.Tamanho, a.EscritaUtc, a.AcessoUtc, a.Id);
            if (!_porTamanho.TryGetValue(a.Tamanho, out var l))
            {
                l = [];
                _porTamanho[a.Tamanho] = l;
            }

            l.Add(c);
            var ultimo = a.AcessoUtc > a.EscritaUtc ? a.AcessoUtc : a.EscritaUtc;
            if (a.Tamanho >= MinimoEsquecido && (_agora - ultimo).TotalDays >= DiasEsquecido)
            {
                Esquecidos.Add(c);
            }
        }
    }

    /// <summary>Repetidos e esquecidos só nas pastas da pessoa e em outros discos; nunca Windows, programas, jogos, temporários ou Lixeira.</summary>
    private bool PodeCandidato(string pasta)
    {
        if (_podeCandidato.TryGetValue(pasta, out var r))
        {
            return r;
        }

        var c = _mapa.Categoria(pasta);
        var nome = pasta.Split('\\');
        r = c is CategoriaDisco.SeusArquivos or CategoriaDisco.Outros
            && !nome.Any(n => n.StartsWith('.') || n.Equals("node_modules", StringComparison.OrdinalIgnoreCase) || n.Equals("AppData", StringComparison.OrdinalIgnoreCase)
                              || n.Equals("ProgramData", StringComparison.OrdinalIgnoreCase));
        _podeCandidato[pasta] = r;
        return r;
    }

    /// <summary>Grupos com o mesmo tamanho (mais de um arquivo, sem contar o mesmo arquivo por dois caminhos).</summary>
    public IReadOnlyList<List<ArquivoCandidato>> GruposPorTamanho() =>
        [.. _porTamanho.Values.Select(l => l.DistinctBy(c => c.Id == 0 ? (object)c.Caminho : c.Id).ToList()).Where(l => l.Count > 1)];

    /// <summary>
    /// As pastas que mais ocupam, sem uma dentro da outra: as do 3º nível e, mais acima, só as que não têm subpasta com
    /// arquivos (ex.: E:\\Filmes com os filmes direto nela).
    /// </summary>
    public IReadOnlyList<(string Pasta, long Tamanho)> PastasMaiores(int quantas)
    {
        var comFilha = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var k in PrimeirosNiveis.Keys)
        {
            var i = k.LastIndexOf('\\');
            if (i > 2)
            {
                comFilha.Add(k[..i]);
            }
        }

        return [.. PrimeirosNiveis.Where(kv => kv.Key.Count(c => c == '\\') == NiveisPastas || !comFilha.Contains(kv.Key))
            .OrderByDescending(kv => kv.Value).Take(quantas).Select(kv => (kv.Key, kv.Value))];
    }

    /// <summary>Total de cada categoria somando os discos.</summary>
    public long Total(CategoriaDisco c) => PorDisco.Values.Sum(v => v[(int)c]);
}

/// <summary>Repetidos em três passos (ideia do Czkawka/fclones): tamanho → início e fim → conteúdo inteiro.</summary>
public static class AchadorRepetidos
{
    public static IReadOnlyList<GrupoRepetido> Achar(
        IReadOnlyList<List<ArquivoCandidato>> porTamanho,
        Func<string, string?> hashParcial,
        Func<string, string?> hashCompleto,
        CancellationToken ct,
        IProgress<int>? progresso = null)
    {
        var saida = new List<GrupoRepetido>();
        var feitos = 0;
        foreach (var grupo in porTamanho)
        {
            ct.ThrowIfCancellationRequested();
            foreach (var parcial in grupo.GroupBy(c => hashParcial(c.Caminho)).Where(g => g.Key is not null && g.Count() > 1))
            {
                foreach (var completo in parcial.GroupBy(c => hashCompleto(c.Caminho)).Where(g => g.Key is not null && g.Count() > 1))
                {
                    saida.Add(new GrupoRepetido(grupo[0].Tamanho, [.. completo.OrderBy(c => c.Caminho.Length).ThenBy(c => c.Caminho, StringComparer.OrdinalIgnoreCase)]));
                }
            }

            progresso?.Report(feitos += grupo.Count);
        }

        return [.. saida.OrderByDescending(g => g.Sobra)];
    }
}
