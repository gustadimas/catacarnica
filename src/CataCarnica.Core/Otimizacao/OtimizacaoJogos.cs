using System.Globalization;
using System.Text;
using System.Text.Json.Serialization;
using CataCarnica.Core.Actions;
using CataCarnica.Core.Common;
using CataCarnica.Core.Jogos;

namespace CataCarnica.Core.Otimizacao;

// ───────────────────────── Acesso ao sistema (abstrato, para testar fora do Windows) ─────────────────────────

public enum Colmeia
{
    Usuario,
    Maquina,
}

public enum TipoValor
{
    Dword,
    Texto,
}

/// <summary>Valor de registro reduzido ao que a otimização usa: DWORD ou texto.</summary>
public sealed record ValorRegistro(TipoValor Tipo, string Dados)
{
    public static ValorRegistro DeDword(int v) => new(TipoValor.Dword, v.ToString(CultureInfo.InvariantCulture));

    public static ValorRegistro DeTexto(string v) => new(TipoValor.Texto, v);

    public int? ComoDword => Tipo == TipoValor.Dword && int.TryParse(Dados, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : null;

    /// <summary>Forma guardada no diário: "D:1" ou "T:texto".</summary>
    public string Serializar() => (Tipo == TipoValor.Dword ? "D:" : "T:") + Dados;

    public static ValorRegistro? Desserializar(string? s) => s switch
    {
        null => null,
        _ when s.StartsWith("D:", StringComparison.Ordinal) => new(TipoValor.Dword, s[2..]),
        _ when s.StartsWith("T:", StringComparison.Ordinal) => new(TipoValor.Texto, s[2..]),
        _ => null,
    };
}

public interface IRegistroAjustes
{
    /// <summary>Lê um valor; nulo se a chave ou o valor não existem.</summary>
    ValorRegistro? Ler(Colmeia colmeia, string chave, string nome);

    /// <summary>Grava; lança <see cref="UnauthorizedAccessException"/> sem permissão.</summary>
    void Gravar(Colmeia colmeia, string chave, string nome, ValorRegistro valor);

    void Apagar(Colmeia colmeia, string chave, string nome);
}

public sealed record MonitorInfo(string Dispositivo, string Nome, int Largura, int Altura, int HzAtual, int HzMaximo, bool Principal);

public interface IMonitores
{
    IReadOnlyList<MonitorInfo> Listar();

    /// <summary>Muda a taxa mantendo a resolução atual. Devolve falso se o Windows recusar.</summary>
    bool DefinirHz(string dispositivo, int hz);
}

public interface IPlanosEnergia
{
    Task<(IReadOnlyList<PlanoEnergia> Planos, Guid? Ativo)> LerAsync(CancellationToken ct);

    Task<bool> AtivarAsync(Guid plano, CancellationToken ct);
}

/// <summary>
/// Configurações 3D do driver NVIDIA (as do Painel de Controle NVIDIA), pelo nvapi64.dll do próprio driver.
/// Lê e grava no perfil do Valorant (o resto do PC não muda); <see cref="LerGlobal"/> lê as configurações globais.
/// Nulo = não gravado naquele perfil (vale o que vem de cima).
/// </summary>
public interface IDriverNvidia
{
    bool Disponivel { get; }

    /// <summary>Valor no perfil do jogo cujo executável é <paramref name="exe"/> (só o nome do arquivo); nulo = não gravado lá.</summary>
    uint? Ler(string exe, uint id);

    uint? LerGlobal(uint id);

    /// <summary>Grava no perfil do jogo (cria o perfil se faltar) e salva; lança <see cref="UnauthorizedAccessException"/> sem administrador.</summary>
    void Gravar(string exe, uint id, uint valor);
}

/// <summary>IDs e valores do NvApiDriverSettings.h (documentação pública da NVIDIA).</summary>
public static class AjustesNvidia
{
    public const uint EnergiaId = 0x1057EB71;       // Power management mode
    public const uint EnergiaMaximo = 0x00000001;   // Prefer maximum performance
    public const uint EnergiaPadrao = 0x00000005;   // Normal (optimal power)
    public const uint VsyncId = 0x00A879CF;         // Vertical sync
    public const uint VsyncDoJogo = 0x60925292;     // Use the 3D application setting
    public const uint VsyncForcado = 0x47814940;    // Force on
    public const uint LimiteFpsId = 0x10835002;     // Max frame rate (0 = desligado)
    public const uint TexturaId = 0x00CE2691;       // Texture filtering - Quality
    public const uint TexturaQualidade = 0x00000000;
    public const uint TexturaAltoDesempenho = 0x00000014;
    public const uint PreRenderId = 0x007BA09E;     // Low latency mode / Maximum pre-rendered frames (1 = Ligado)
    public const uint PreRenderLigado = 0x00000001;

    public static uint Padrao(uint id) => id switch
    {
        EnergiaId => EnergiaPadrao,
        VsyncId => VsyncDoJogo,
        TexturaId => TexturaQualidade,
        _ => 0,
    };
}

public sealed record PlacaVideo(string Nome, uint Fabricante, long MemoriaDedicada, int Saidas, DateTime? DataDriver, string? Driver)
{
    public const uint Nvidia = 0x10DE;
    public const uint Amd = 0x1002;
    public const uint Intel = 0x8086;

    /// <summary>Placa dedicada: NVIDIA ou AMD com pelo menos 2 GB próprios (o vídeo do Ryzen G tem bem menos).</summary>
    public bool Dedicada => Fabricante is Nvidia or Amd && MemoriaDedicada >= 2L * 1024 * 1024 * 1024;
}

public sealed record ProgramaPesado(string Nome, long Memoria, string Processo = "");

public interface IProgramas
{
    /// <summary>Pede para fechar como se a pessoa clicasse no X (nunca mata o processo). Devolve quantos fecharam.</summary>
    Task<int> FecharAsync(IReadOnlyCollection<string> processos, CancellationToken ct);
}

/// <summary>O que o coletor do Windows leu (fora do registro), num instante.</summary>
public sealed record FotoJogo(
    IReadOnlyList<PlacaVideo> Placas,
    IReadOnlyList<MonitorInfo> Monitores,
    int? RamMtConfigurada,
    int? RamPentes,
    string? CaminhoValorant,
    IReadOnlyList<ProgramaPesado> Pesados,
    DateTimeOffset Em)
{
    /// <summary>Velocidade que o próprio pente informa ao Windows (SMBIOS "Speed"); nem sempre é a do XMP.</summary>
    public int? RamMtNominal { get; init; }

    /// <summary>Driver Game Ready mais novo da NVIDIA (vem da lista diária do app; null se não veio).</summary>
    public DriverPublicado? NvidiaMaisNovo { get; init; }

    /// <summary>Processador AMD (o driver de chipset só é conferido nele).</summary>
    public bool ProcessadorAmd { get; init; }

    /// <summary>"AMD Chipset Software" instalado (null = não está).</summary>
    public DriverInstalado? ChipsetAmd { get; init; }

    /// <summary>Drivers opcionais que o Windows Update oferece (null = não foi perguntado).</summary>
    public IReadOnlyList<string>? DriversOpcionais { get; init; }

    /// <summary>O Windows Update não respondeu a tempo.</summary>
    public bool DriversOpcionaisFalhou { get; init; }

    /// <summary>Placas de rede com cabo ligadas agora (Wi-Fi fica de fora).</summary>
    public IReadOnlyList<PlacaRede> PlacasRede { get; init; } = [];
}

/// <summary>Um driver publicado pelo fabricante.</summary>
public sealed record DriverPublicado(string Versao, DateTime? Data, string Url);

/// <summary>Versão de driver NVIDIA no formato do site ("621.47").</summary>
public static class VersaoNvidia
{
    /// <summary>"621.47" → 62147. Null se não for uma versão NVIDIA.</summary>
    public static int? Ler(string? texto)
    {
        if (texto is null)
        {
            return null;
        }

        var p = texto.Trim().Split('.');
        return p.Length == 2 && p[0].Length is >= 3 and <= 4 && p[1].Length == 2 && int.TryParse(p[0], System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture, out var a) && int.TryParse(p[1], System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture, out var b) ? (a * 100) + b : null;
    }

    /// <summary>Versão do Windows ("32.0.15.6094") para a da NVIDIA ("560.94"): os 5 últimos dígitos das duas últimas partes.</summary>
    public static string? DoWindows(string? driverWindows)
    {
        var p = driverWindows?.Trim().Split('.');
        if (p is not { Length: 4 } || p[2].Length == 0 || p[3].Length != 4 || !(p[2] + p[3]).All(char.IsAsciiDigit))
        {
            return null;
        }

        var d = p[2] + p[3];
        if (d.Length < 5)
        {
            return null;
        }

        var cinco = d[^5..];
        return $"{int.Parse(cinco[..3], System.Globalization.CultureInfo.InvariantCulture)}.{cinco[3..]}";
    }
}

// ───────────────────────── Resultado da verificação ─────────────────────────

public enum GrupoItem
{
    /// <summary>O app corrige com um clique (e desfaz).</summary>
    Corrigir,

    /// <summary>O app ensina; quem faz é a pessoa.</summary>
    VoceFaz,

    Certo,

    NaoDeuParaVer,
}

public enum CategoriaItem
{
    Windows,
    PlacaVideo,
    Monitor,
    Energia,
    Sistema,
}

public sealed record ItemJogo(
    string Id,
    GrupoItem Grupo,
    string Titulo,
    string Frase,
    string? Rota = null,
    string? TextoRota = null,
    bool PedeReiniciar = false,
    bool PedeAdmin = false,
    IReadOnlyList<string>? Passos = null,
    bool GanhoPequeno = false,
    bool ReduzProtecao = false,
    bool SemDesfazer = false,
    bool SoSemJogo = false)
{
    public CategoriaItem Categoria => Id switch
    {
        "cabo" or "driver" => CategoriaItem.PlacaVideo,
        _ when Id.StartsWith("monitor", StringComparison.Ordinal) => CategoriaItem.Monitor,
        "plano" or "modo-energia" => CategoriaItem.Energia,
        "ram" or "hvci" or "pesados" or "chipset" or "drivers-opcionais" => CategoriaItem.Sistema,
        _ => CategoriaItem.Windows,
    };

    /// <summary>Vem marcado para aplicar; ganho pequeno fica desmarcado.</summary>
    public bool MarcadoPorPadrao => Grupo == GrupoItem.Corrigir && !GanhoPequeno && !ReduzProtecao;
}

public sealed record LimiteJogo(string Titulo, string Frase);

public sealed record VerificacaoJogo(IReadOnlyList<ItemJogo> Itens, LimiteJogo Limite, IReadOnlyList<string> DicasValorant, DateTimeOffset Em)
{
    public IEnumerable<ItemJogo> Grupo(GrupoItem g) => Itens.Where(i => i.Grupo == g);

    public int Corrigiveis => Itens.Count(i => i.Grupo == GrupoItem.Corrigir);

    public int Certos => Itens.Count(i => i.Grupo == GrupoItem.Certo);

    public bool TudoCerto => Itens.All(i => i.Grupo is GrupoItem.Certo or GrupoItem.NaoDeuParaVer || i.GanhoPequeno || i.ReduzProtecao);

    public bool PedeReiniciar => Itens.Any(i => i.PedeReiniciar);
}

// ───────────────────────── Aplicar / desfazer ─────────────────────────

public enum TipoMudanca
{
    Registro,
    Monitor,
    Plano,
    Nvidia,

    /// <summary>Opção do plano de energia atual (powercfg); Alvo = "subgrupo|opção", Antes/Depois = "ac|dc".</summary>
    Energia,
}

/// <summary>Uma linha do diário: o que foi mudado, como estava e como ficou.</summary>
public sealed record MudancaFeita(string ItemId, TipoMudanca Tipo, string Alvo, string? Antes, string Depois, DateTimeOffset Em);

public enum ResultadoAplicar
{
    Aplicado,
    MudouDesdeVerificacao,
    PrecisaAdmin,
    Falhou,
}

public sealed record ResultadoItem(string ItemId, ResultadoAplicar Resultado, string Frase);

public enum ResultadoDesfazer
{
    Voltou,
    MudouDepois,
    PrecisaAdmin,
    Falhou,
}

public sealed record ResultadoDesfeito(MudancaFeita Mudanca, ResultadoDesfazer Resultado, string Frase);

public sealed record DiarioOtimizacao(List<MudancaFeita> Mudancas);

[JsonSerializable(typeof(DiarioOtimizacao))]
internal sealed partial class OtimizacaoJsonContext : JsonSerializerContext;

public sealed record VerificacaoDoJogo(JogoInstalado Jogo, IReadOnlyList<ItemJogo> Itens)
{
    public int Corrigiveis => Itens.Count(i => i.Grupo == GrupoItem.Corrigir && !i.GanhoPequeno);

    public bool TudoCerto => Itens.All(i => i.Grupo is GrupoItem.Certo or GrupoItem.NaoDeuParaVer || i.GanhoPequeno);
}

/// <summary>Ids dos itens por jogo: "jogo|&lt;caminho do exe&gt;|&lt;tipo&gt;".</summary>
public static class IdJogo
{
    public static string Montar(string exe, string tipo) => "jogo|" + exe + "|" + tipo;

    public static (string Exe, string Tipo)? Ler(string id)
    {
        ArgumentNullException.ThrowIfNull(id);
        if (!id.StartsWith("jogo|", StringComparison.Ordinal))
        {
            return null;
        }

        var ultimo = id.LastIndexOf('|');
        return ultimo > 5 ? (id[5..ultimo], id[(ultimo + 1)..]) : null;
    }

    public static bool DoJogo(string id, string exe) => Ler(id) is var (e, _) && string.Equals(e, exe, StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Verifica o Windows para jogos (só lê), aplica o que a pessoa marcar e desfaz tudo pelo diário.
/// Nunca toca no processo nem nos arquivos do jogo; nunca desliga proteção sozinho.
/// </summary>
public sealed class OtimizadorJogos
{
    // Chaves usadas (documentadas pela Microsoft ou gravadas pelas próprias Configurações do Windows).
    internal const string ChaveGameBar = @"Software\Microsoft\GameBar";
    internal const string ChaveGpuPrefs = @"Software\Microsoft\DirectX\UserGpuPreferences";
    internal const string NomeGlobalDx = "DirectXUserGlobalSettings";
    internal const string ChaveGameDvr = @"Software\Microsoft\Windows\CurrentVersion\GameDVR";
    internal const string ChaveHags = @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers";
    /// <summary>Só para desfazer o que versões antigas mudaram; o app não desliga mais a Integridade de Memória.</summary>
    internal const string ChaveHvci = @"SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity";
    internal const string ChaveVersao = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion";
    internal const string ChaveEfeitos = @"Software\Microsoft\Windows\CurrentVersion\Explorer\VisualEffects";
    internal const string ChaveModoEnergia = @"SYSTEM\CurrentControlSet\Control\Power\User\PowerSchemes";
    internal const string ModoEficiencia = "961cc777-2547-4f9d-8174-7d86181b8a7a";
    internal const string ModoDesempenho = "ded574b5-45a0-4f42-8737-46345c09c238";

    public static readonly Guid PlanoEconomia = new("a1841308-3541-4fab-bc81-f71556f20b4a");
    public static readonly Guid PlanoEquilibrado = new("381b4222-f694-41f0-9685-ff5bb260df2e");

    private readonly IRegistroAjustes _reg;
    private readonly IMonitores _monitores;
    private readonly IPlanosEnergia _planos;
    private readonly IRelogio _relogio;
    private readonly IDriverNvidia? _nvidia;
    private readonly IProgramas? _programas;
    private readonly ISistemaAoVivo? _aoVivo;
    private readonly IOpcaoEnergia? _energia;

    public OtimizadorJogos(
        IRegistroAjustes registro, IMonitores monitores, IPlanosEnergia planos, IRelogio? relogio = null, IDriverNvidia? nvidia = null, IProgramas? programas = null,
        ISistemaAoVivo? aoVivo = null, IOpcaoEnergia? energia = null)
    {
        _aoVivo = aoVivo;
        _energia = energia;
        _nvidia = nvidia;
        _programas = programas;
        _reg = registro ?? throw new ArgumentNullException(nameof(registro));
        _monitores = monitores ?? throw new ArgumentNullException(nameof(monitores));
        _planos = planos ?? throw new ArgumentNullException(nameof(planos));
        _relogio = relogio ?? RelogioSistema.Instancia;
    }

    public static IReadOnlyList<string> DicasValorant { get; } =
    [
        "Ligue o NVIDIA Reflex (Vídeo › Gráficos), se sua placa for NVIDIA.",
        "Deixe em Baixa: Qualidade do Material, da Textura, dos Detalhes e da Interface.",
        "Desligue: Melhorar Nitidez, Nitidez Experimental, Bloom, Distorção e Sombras.",
        "Teste em tela cheia e com o VSync desligado, e fique com o que for melhor.",
    ];

    // ── Verificar (só lê) ──

    public async Task<VerificacaoJogo> VerificarAsync(FotoJogo foto, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(foto);
        var itens = new List<ItemJogo>();
        Seguro(itens, "modo-jogo", "Modo de Jogo", ModoJogo);
        Seguro(itens, "janela", "Otimizações para jogos em janela", JanelaOtimizada);
        Seguro(itens, "gravacao", "Gravação em segundo plano", Gravacao);
        itens.AddRange(Monitores(foto));
        itens.Add(await PlanoAsync(ct).ConfigureAwait(false));
        Seguro(itens, "modo-energia", "Modo de energia do Windows", ModoEnergia);
        Seguro(itens, "hags", "Agendamento de GPU por hardware", Hags);
        Seguro(itens, "visual", "Efeitos visuais do Windows", Efeitos);
        Seguro(itens, "mouse", "Aceleração do mouse", Mouse);
        Seguro(itens, "teclas", "Aviso das teclas de aderência", Aderencia);
        itens.Add(await UsbAsync(ct).ConfigureAwait(false));
        Seguro(itens, "inicio-rapido", "Inicialização rápida do Windows", InicioRapido);
        Seguro(itens, "trim", "TRIM dos SSDs", Trim);
        foreach (var placa in foto.PlacasRede)
        {
            Seguro(itens, "rede:" + placa.ChaveClasse, "Economia de energia da placa de rede", () => Rede(placa));
        }

        itens.Add(Cabo(foto));
        itens.Add(Ram(foto));
        // Integridade de Memória: o app não mexe mais (FACEIT, Gamers Club e Vanguard podem exigir; pedido do Dev, 03/12).
        itens.Add(Driver(foto));
        itens.Add(Chipset(foto));
        itens.Add(Opcionais(foto));
        itens.Add(Pesados(foto));
        itens.RemoveAll(i => i.Id.Length == 0);
        return new VerificacaoJogo(itens, Limite(foto, itens), DicasValorant, _relogio.Agora);
    }

    private static void Seguro(List<ItemJogo> itens, string id, string titulo, Func<ItemJogo> avaliar)
    {
        try
        {
            itens.Add(avaliar());
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException or InvalidOperationException)
        {
            itens.Add(new(id, GrupoItem.NaoDeuParaVer, titulo, "Não deu para ver: o Windows não deixou ler este ajuste."));
        }
    }

    private static readonly ItemJogo Pular = new(string.Empty, GrupoItem.Certo, string.Empty, string.Empty);

    private ItemJogo ModoJogo() =>
        _reg.Ler(Colmeia.Usuario, ChaveGameBar, "AutoGameModeEnabled")?.ComoDword == 0
            ? new("modo-jogo", GrupoItem.Corrigir, "Modo de Jogo", "Está desligado. Ligado, o Windows dá prioridade ao jogo e segura atualizações durante a partida.")
            : new("modo-jogo", GrupoItem.Certo, "Modo de Jogo", "Ligado.");

    private int? BuildWindows() =>
        int.TryParse(_reg.Ler(Colmeia.Maquina, ChaveVersao, "CurrentBuildNumber")?.Dados, NumberStyles.Integer, CultureInfo.InvariantCulture, out var b) ? b : null;

    private ItemJogo JanelaOtimizada()
    {
        if (BuildWindows() is < 22000)
        {
            return Pular; // Só existe no Windows 11.
        }

        var atual = PreferenciasDx.Ler(_reg.Ler(Colmeia.Usuario, ChaveGpuPrefs, NomeGlobalDx)?.Dados);
        return atual.TryGetValue("SwapEffectUpgradeEnable", out var v) && v == "1"
            ? new("janela", GrupoItem.Certo, "Otimizações para jogos em janela", "Ligadas.")
            : new("janela", GrupoItem.Corrigir, "Otimizações para jogos em janela",
                "Estão desligadas. Ajudam jogos DirectX 11, como o Valorant, em janela ou sem borda.");
    }

    private ItemJogo Gravacao() =>
        _reg.Ler(Colmeia.Usuario, ChaveGameDvr, "HistoricalCaptureEnabled")?.ComoDword == 1
            ? new("gravacao", GrupoItem.Corrigir, "Gravação em segundo plano",
                "O Xbox Game Bar está gravando o tempo todo para guardar os últimos minutos. Isso gasta placa de vídeo durante o jogo.")
            : new("gravacao", GrupoItem.Certo, "Gravação em segundo plano", "Desligada.");

    private static IEnumerable<ItemJogo> Monitores(FotoJogo foto)
    {
        if (foto.Monitores.Count == 0)
        {
            yield return new("monitor", GrupoItem.NaoDeuParaVer, "Taxa do monitor", "Não deu para ver os monitores.");
            yield break;
        }

        var varios = foto.Monitores.Count > 1;
        foreach (var m in foto.Monitores.OrderByDescending(m => m.Principal))
        {
            var id = "monitor:" + m.Dispositivo;
            var titulo = varios ? $"Taxa do monitor · {m.Nome}" : "Taxa do monitor";
            yield return m.HzAtual < m.HzMaximo
                ? new(id, GrupoItem.Corrigir, titulo, $"Está em {m.HzAtual} Hz, mas ele aceita {m.HzMaximo} Hz.")
                : new(id, GrupoItem.Certo, titulo, $"{m.HzAtual} Hz, o máximo dele.");
        }
    }

    private async Task<ItemJogo> PlanoAsync(CancellationToken ct)
    {
        const string titulo = "Plano de energia";
        var (planos, ativo) = await _planos.LerAsync(ct).ConfigureAwait(false);
        if (ativo is null)
        {
            return new("plano", GrupoItem.NaoDeuParaVer, titulo, "Não deu para ler o plano de energia.");
        }

        var nome = planos.FirstOrDefault(p => p.Guid == ativo)?.Nome ?? "desconhecido";
        return ativo == PlanoEconomia && planos.Any(p => p.Guid == PlanoEquilibrado)
            ? new("plano", GrupoItem.Corrigir, titulo, $"Está em \"{nome}\", que segura o processador. O certo para jogar é Equilibrado.")
            : new("plano", GrupoItem.Certo, titulo, $"\"{nome}\".");
    }

    private ItemJogo ModoEnergia()
    {
        const string titulo = "Modo de energia do Windows";
        var v = _reg.Ler(Colmeia.Maquina, ChaveModoEnergia, "ActiveOverlayAcPowerScheme")?.Dados;
        return v switch
        {
            _ when string.Equals(v, ModoEficiencia, StringComparison.OrdinalIgnoreCase) =>
                new("modo-energia", GrupoItem.VoceFaz, titulo, "Está em \"Melhor eficiência energética\", que segura o processador. Mude para \"Melhor desempenho\".",
                    RotasWindows.EnergiaBateria, "Abrir Energia"),
            _ when string.Equals(v, ModoDesempenho, StringComparison.OrdinalIgnoreCase) => new("modo-energia", GrupoItem.Certo, titulo, "\"Melhor desempenho\"."),
            _ => new("modo-energia", GrupoItem.Certo, titulo, "Equilibrado."),
        };
    }

    private ItemJogo Efeitos() =>
        _reg.Ler(Colmeia.Usuario, ChaveEfeitos, "VisualFXSetting")?.ComoDword == 2
            ? new("visual", GrupoItem.Certo, "Efeitos visuais do Windows", "Em \"Ajustar para obter um melhor desempenho\".")
            : new("visual", GrupoItem.VoceFaz, "Efeitos visuais do Windows",
                "Animações e sombras das janelas. Desligar deixa a área de trabalho mais leve, mas dentro do jogo quase não muda.",
                RotasWindows.DesempenhoWindows, "Abrir Opções de desempenho", GanhoPequeno: true);

    private ItemJogo Hags()
    {
        const string titulo = "Agendamento de GPU por hardware";
        return _reg.Ler(Colmeia.Maquina, ChaveHags, "HwSchMode")?.ComoDword switch
        {
            1 => new("hags", GrupoItem.Corrigir, titulo, "Está desligado. Ligado, a placa de vídeo organiza o próprio trabalho e tira peso do processador.",
                PedeReiniciar: true, PedeAdmin: true),
            2 => new("hags", GrupoItem.Certo, titulo, "Ligado."),
            _ => new("hags", GrupoItem.Certo, titulo, "No padrão do Windows."),
        };
    }

    private static ItemJogo Cabo(FotoJogo foto)
    {
        const string titulo = "Cabo do monitor";
        var dedicada = foto.Placas.FirstOrDefault(p => p.Dedicada);
        if (dedicada is null)
        {
            return Pular;
        }

        if (dedicada.Saidas < 0)
        {
            return new("cabo", GrupoItem.NaoDeuParaVer, titulo, "Não deu para ver onde o monitor está ligado.");
        }

        return dedicada.Saidas == 0 && foto.Placas.Any(p => !p.Dedicada && p.Saidas > 0)
            ? new("cabo", GrupoItem.VoceFaz, titulo, $"O monitor está ligado na placa-mãe, não na {dedicada.Nome}.",
                Passos: ["Desligue o cabo da saída da placa-mãe (perto do USB).", $"Ligue na saída da {dedicada.Nome} (mais abaixo, na horizontal)."])
            : new("cabo", GrupoItem.Certo, titulo, $"Ligado na {dedicada.Nome}.");
    }

    /// <summary>O WMI às vezes informa o clock real (1600) em vez da taxa (3200).</summary>
    public static int? TaxaRam(int? valor) => valor switch
    {
        null or <= 0 => null,
        < 1700 => valor * 2,
        _ => valor,
    };

    private static readonly IReadOnlyList<string> PassosXmp =
    [
        "Reinicie o PC e aperte Delete (ou F2) na tela da placa-mãe para entrar na BIOS.",
        "Procure XMP, DOCP ou EXPO (quase sempre na primeira tela ou em \"Ai Tweaker\"/\"OC\").",
        "Escolha o Perfil 1, salve com F10 e confirme.",
        "Volte aqui e verifique de novo.",
        "Se o PC travar ou o FACEIT reclamar depois disso, volte o XMP para o padrão (Auto).",
    ];

    private static ItemJogo Ram(FotoJogo foto)
    {
        const string titulo = "Velocidade da memória";
        var mt = TaxaRam(foto.RamMtConfigurada);
        if (mt is null)
        {
            return new("ram", GrupoItem.NaoDeuParaVer, titulo, "Não deu para ler a velocidade da memória.");
        }

        // O próprio pente diz que aguenta mais: certeza (o XMP pode ir além, mas isso o Windows não informa).
        if (TaxaRam(foto.RamMtNominal) is { } nominal && nominal >= mt + 200)
        {
            return new("ram", GrupoItem.VoceFaz, titulo, $"Está em {mt} MT/s, mas ela aguenta {nominal}. Ligue o XMP (ou DOCP/EXPO) na BIOS.", Passos: PassosXmp);
        }

        if (mt >= 3000)
        {
            return new("ram", GrupoItem.Certo, titulo, $"{mt} MT/s.");
        }

        if (mt >= 2800 && foto.RamPentes >= 4)
        {
            return new("ram", GrupoItem.Certo, titulo, $"{mt} MT/s: normal com quatro pentes.");
        }

        return new("ram", GrupoItem.VoceFaz, titulo, $"Está em {mt} MT/s. Se a sua memória tiver XMP, provavelmente vai a 3200: confira na BIOS.", Passos: PassosXmp);
    }

    private ItemJogo Driver(FotoJogo foto)
    {
        const string titulo = "Driver de vídeo";
        var p = foto.Placas.FirstOrDefault(x => x.Dedicada);
        if (p is null)
        {
            return Pular;
        }

        // NVIDIA com a versão mais nova vinda da lista diária: compara a versão.
        if (p.Fabricante == PlacaVideo.Nvidia && foto.NvidiaMaisNovo is { } novo && VersaoNvidia.DoWindows(p.Driver) is { } atual
            && VersaoNvidia.Ler(atual) is { } a && VersaoNvidia.Ler(novo.Versao) is { } n)
        {
            var quando = novo.Data is { } d ? $", de {d:dd/MM/yyyy}" : string.Empty;
            return a < n
                ? new("driver", GrupoItem.VoceFaz, titulo, $"Driver novo da NVIDIA: {novo.Versao}{quando} (você tem {atual}).", novo.Url, "Abrir no site da NVIDIA")
                : new("driver", GrupoItem.Certo, titulo, $"{atual}, o mais novo.");
        }

        if (p.DataDriver is not { } data)
        {
            return new("driver", GrupoItem.NaoDeuParaVer, titulo, "Não deu para ler a data do driver.");
        }

        var dias = (_relogio.Agora.UtcDateTime.Date - data.Date).TotalDays;
        var site = p.Fabricante == PlacaVideo.Nvidia ? RotasWindows.DriverNvidia : RotasWindows.DriverAmd;
        return dias > 180
            ? new("driver", GrupoItem.VoceFaz, titulo, $"É de {data:dd/MM/yyyy}. Drivers novos costumam trazer ajustes para jogos recentes.", site, "Abrir o site do fabricante")
            : new("driver", GrupoItem.Certo, titulo, $"De {data:dd/MM/yyyy}.");
    }

    private ItemJogo Pesados(FotoJogo foto)
    {
        const string titulo = "Programas pesados abertos";
        if (foto.Pesados.Count == 0)
        {
            return new("pesados", GrupoItem.Certo, titulo, "Nenhum programa pesado aberto agora.");
        }

        var lista = string.Join(", ", foto.Pesados.Take(5).Select(p => $"{p.Nome} ({Formatos.Bytes(p.Memoria)})"));
        return _programas is null
            ? new("pesados", GrupoItem.VoceFaz, titulo, "Feche antes de jogar: " + lista + ".")
            : new("pesados", GrupoItem.Corrigir, titulo,
                "Fecha " + lista + " como se você clicasse no X. Nada é apagado, e o que tiver algo para salvar vai perguntar antes. Não tem desfazer, então abra de novo depois se precisar.",
                SemDesfazer: true);
    }

    private ItemJogo Mouse()
    {
        const string titulo = "Aceleração do mouse";
        return AjustesExtras.Ligado(_reg.Ler(Colmeia.Usuario, AjustesExtras.ChaveMouse, "MouseSpeed"))
            ? new("mouse", GrupoItem.Corrigir, titulo,
                "Está ligada (\"Aumentar a precisão do ponteiro\"). Atrapalha a mira, porque o mesmo movimento da mão anda mais ou menos dependendo da velocidade.")
            : new("mouse", GrupoItem.Certo, titulo, "Desligada.");
    }

    private ItemJogo Aderencia()
    {
        const string titulo = "Aviso das teclas de aderência";
        var flags = int.TryParse(_reg.Ler(Colmeia.Usuario, AjustesExtras.ChaveAderencia, "Flags")?.Dados, NumberStyles.Integer, CultureInfo.InvariantCulture, out var f) ? f : 510;
        return (flags & AjustesExtras.AtalhoAderencia) != 0
            ? new("teclas", GrupoItem.Corrigir, titulo,
                "Ligado: apertar Shift 5 vezes no meio da partida abre um aviso do Windows e tira você do jogo.")
            : new("teclas", GrupoItem.Certo, titulo, "Desligado.");
    }

    private async Task<ItemJogo> UsbAsync(CancellationToken ct)
    {
        const string titulo = "Suspensão seletiva de USB";
        if (_energia is null)
        {
            return Pular;
        }

        try
        {
            var v = await _energia.LerAsync(AjustesExtras.SubUsb, AjustesExtras.OpcaoSuspensaoUsb, ct).ConfigureAwait(false);
            return v switch
            {
                null => Pular,
                { Ac: 0 } => new("usb", GrupoItem.Certo, titulo, "Desligada no plano de energia atual."),
                _ => new("usb", GrupoItem.Corrigir, titulo,
                    "Ligada: o Windows pode pôr mouse, teclado ou receptor sem fio para dormir, e eles demoram um instante para responder quando você volta a mexer.",
                    GanhoPequeno: true),
            };
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            return Pular;
        }
    }

    private ItemJogo InicioRapido() =>
        _reg.Ler(Colmeia.Maquina, AjustesExtras.ChaveInicioRapido, "HiberbootEnabled")?.ComoDword == 1
            ? new("inicio-rapido", GrupoItem.Corrigir, "Inicialização rápida do Windows",
                "Ligada: o \"Desligar\" não desliga de verdade, ele hiberna o sistema. Desligada, cada desligamento recarrega os drivers do zero e o PC liga alguns segundos mais devagar.",
                GanhoPequeno: true)
            : new("inicio-rapido", GrupoItem.Certo, "Inicialização rápida do Windows", "Desligada: o \"Desligar\" desliga de verdade.");

    private ItemJogo Trim() =>
        _reg.Ler(Colmeia.Maquina, AjustesExtras.ChaveSistemaArquivos, "DisableDeleteNotification")?.ComoDword == 1
            ? new("trim", GrupoItem.Corrigir, "TRIM dos SSDs", "Desligado: o SSD fica mais lento com o tempo, porque não fica sabendo quais espaços estão livres.")
            : new("trim", GrupoItem.Certo, "TRIM dos SSDs", "Ligado.");

    private ItemJogo Rede(PlacaRede placa)
    {
        var id = "rede:" + placa.ChaveClasse;
        var titulo = "Economia de energia da placa de rede";
        var ligadas = AjustesExtras.EconomiaRede.Where(n => AjustesExtras.Ligado(_reg.Ler(Colmeia.Maquina, placa.ChaveClasse, n))).ToList();
        var pnp = _reg.Ler(Colmeia.Maquina, placa.ChaveClasse, "PnPCapabilities")?.ComoDword;
        var desligaSozinha = pnp is null or 0;
        if (ligadas.Count == 0 && !desligaSozinha)
        {
            return new(id, GrupoItem.Certo, titulo, $"Desligada na {placa.Nome}.");
        }

        return new(id, GrupoItem.Corrigir, titulo,
            $"Ligada na {placa.Nome}. Pode causar picos de ping. Ao aplicar, a internet cai por uns 5 segundos enquanto a placa reinicia.",
            GanhoPequeno: true, SoSemJogo: true);
    }

    private static ItemJogo Chipset(FotoJogo foto)
    {
        const string titulo = "Driver de chipset AMD";
        if (!foto.ProcessadorAmd)
        {
            return Pular;
        }

        if (foto.ChipsetAmd is not { } c)
        {
            return new("chipset", GrupoItem.VoceFaz, titulo,
                "Não está instalado. Ele ajuda o Windows a usar bem os núcleos e a energia do Ryzen.", AjustesExtras.UrlDriversAmd, "Abrir no site da AMD");
        }

        return c.InstaladoEm is { } em && (DateTime.Now - em).TotalDays > 365
            ? new("chipset", GrupoItem.VoceFaz, titulo, $"Versão {c.Versao}, instalada em {em:dd/MM/yyyy}. Pode ter uma mais nova no site da AMD.",
                AjustesExtras.UrlDriversAmd, "Abrir no site da AMD", GanhoPequeno: true)
            : new("chipset", GrupoItem.Certo, titulo, $"Versão {c.Versao}.");
    }

    private static ItemJogo Opcionais(FotoJogo foto)
    {
        const string titulo = "Drivers opcionais do Windows Update";
        if (foto.DriversOpcionaisFalhou)
        {
            return new("drivers-opcionais", GrupoItem.NaoDeuParaVer, titulo, "Não deu para ver os drivers agora: o Windows Update demorou para responder.");
        }

        if (foto.DriversOpcionais is not { } lista)
        {
            return Pular;
        }

        if (lista.Count == 0)
        {
            return new("drivers-opcionais", GrupoItem.Certo, titulo, "Nenhum esperando.");
        }

        var nomes = string.Join("; ", lista.Take(3)) + (lista.Count > 3 ? "…" : string.Empty);
        return new("drivers-opcionais", GrupoItem.VoceFaz, titulo,
            $"{(lista.Count == 1 ? "1 driver opcional disponível" : $"{lista.Count} drivers opcionais disponíveis")}: {nomes}. Instale pelo Windows Update.",
            AjustesExtras.RotaOpcionais, "Abrir Windows Update", GanhoPequeno: true);
    }

    private static LimiteJogo Limite(FotoJogo foto, List<ItemJogo> itens)
    {
        if (itens.Any(i => i.Id == "cabo" && i.Grupo == GrupoItem.VoceFaz))
        {
            return new("Cabo do monitor na placa-mãe", "O jogo pode estar passando pelo vídeo do processador, que é bem mais fraco.");
        }

        var principal = foto.Monitores.FirstOrDefault(m => m.Principal) ?? (foto.Monitores.Count > 0 ? foto.Monitores[0] : null);
        if (principal is not null && principal.HzAtual < principal.HzMaximo)
        {
            return new($"Monitor em {principal.HzAtual} Hz", $"Ele aceita {principal.HzMaximo} Hz. Corrigir isso é o que você mais vai notar.");
        }

        if (principal is not null && principal.HzMaximo <= 100)
        {
            return new($"Monitor de {principal.HzMaximo} Hz",
                $"A tela mostra até {principal.HzMaximo} quadros por segundo. FPS acima disso diminui um pouco o atraso, mas não deixa o jogo mais liso.");
        }

        if (itens.Any(i => i.Id == "ram" && i.Grupo == GrupoItem.VoceFaz))
        {
            return new("Memória abaixo da velocidade", "Ligar o XMP/DOCP na BIOS é o ganho grátis que sobrou.");
        }

        return foto.Placas.Any(p => p.Dedicada)
            ? new("Processador", "Com a placa de vídeo que você tem, quem limita o FPS no Valorant é o processador.")
            : new("Placa de vídeo", "O jogo roda no vídeo do processador. Uma placa de vídeo dedicada é o que mais subiria o FPS.");
    }

    // ── Por jogo (só o que o PC e o driver fazem pelo jogo; nunca os arquivos nem o processo do jogo) ──

    /// <summary>Ajustes do PC para um jogo: placa de vídeo, otimizações em janela e o perfil dele no driver NVIDIA.</summary>
    public VerificacaoDoJogo VerificarJogo(JogoInstalado jogo, FotoJogo foto)
    {
        ArgumentNullException.ThrowIfNull(jogo);
        ArgumentNullException.ThrowIfNull(foto);
        if (jogo.Exe is not { } exe)
        {
            return new VerificacaoDoJogo(jogo, []);
        }

        var nomeExe = CaminhoWin.Arquivo(exe);
        var itens = new List<ItemJogo>();
        string Id(string tipo) => IdJogo.Montar(exe, tipo);
        try
        {
            var prefs = PreferenciasDx.Ler(_reg.Ler(Colmeia.Usuario, ChaveGpuPrefs, exe)?.Dados);
            if (foto.Placas.Count >= 2 && foto.Placas.FirstOrDefault(p => p.Dedicada) is { } ded)
            {
                itens.Add(prefs.TryGetValue("GpuPreference", out var g) && g == "2"
                    ? new(Id("gpu"), GrupoItem.Certo, "Placa de vídeo", $"Usa a {ded.Nome}.")
                    : new(Id("gpu"), GrupoItem.Corrigir, "Placa de vídeo",
                        $"O Windows escolhe a placa sozinho. \"Alto desempenho\" garante a {ded.Nome} e não o vídeo do processador."));
            }

            if (BuildWindows() is not < 22000)
            {
                var global = PreferenciasDx.Ler(_reg.Ler(Colmeia.Usuario, ChaveGpuPrefs, NomeGlobalDx)?.Dados);
                var ligado = (global.TryGetValue("SwapEffectUpgradeEnable", out var gl) && gl == "1")
                    || (prefs.TryGetValue("SwapEffectUpgradeEnable", out var pj) && pj == "1");
                itens.Add(ligado
                    ? new(Id("janela"), GrupoItem.Certo, "Otimizações para jogo em janela", "Ligadas.")
                    : new(Id("janela"), GrupoItem.Corrigir, "Otimizações para jogo em janela",
                        "Desligadas neste jogo. Elas só ajudam jogos DirectX 10 e 11 em janela ou sem borda. Em tela cheia não fazem diferença."));
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            itens.Add(new(Id("gpu"), GrupoItem.NaoDeuParaVer, "Placa de vídeo", "Não deu para ver: o Windows não deixou ler este ajuste."));
        }

        if (_nvidia is not null && foto.Placas.Any(p => p.Dedicada && p.Fabricante == PlacaVideo.Nvidia))
        {
            itens.AddRange(NvidiaDoJogo(nomeExe, Id));
        }

        return new VerificacaoDoJogo(jogo, itens);
    }

    private IEnumerable<ItemJogo> NvidiaDoJogo(string exe, Func<string, string> id)
    {
        var nv = _nvidia!;
        (uint? E, uint? V, uint? L, uint? T, uint? P)? lido = null;
        if (nv.Disponivel)
        {
            try
            {
                uint? Efetivo(uint a) => nv.Ler(exe, a) ?? nv.LerGlobal(a);
                lido = (Efetivo(AjustesNvidia.EnergiaId), Efetivo(AjustesNvidia.VsyncId), Efetivo(AjustesNvidia.LimiteFpsId),
                    Efetivo(AjustesNvidia.TexturaId), Efetivo(AjustesNvidia.PreRenderId));
            }
            catch (InvalidOperationException)
            {
                lido = null;
            }
        }

        if (lido is not var (energia, vsync, limite, textura, prerender))
        {
            yield return new(id("nv-energia"), GrupoItem.NaoDeuParaVer, "Painel de Controle NVIDIA", "Não deu para ler as configurações do driver NVIDIA.");
            yield break;
        }

        yield return energia == AjustesNvidia.EnergiaMaximo
            ? new(id("nv-energia"), GrupoItem.Certo, "NVIDIA · Gerenciamento de energia", "\"Preferir desempenho máximo\".")
            : new(id("nv-energia"), GrupoItem.Corrigir, "NVIDIA · Gerenciamento de energia",
                "Está em \"Normal\": em jogo leve a placa tende a baixar o clock no meio da partida. \"Preferir desempenho máximo\" evita isso só neste jogo, e o resto do PC continua economizando.",
                PedeAdmin: true);

        yield return vsync == AjustesNvidia.VsyncForcado
            ? new(id("nv-vsync"), GrupoItem.Corrigir, "NVIDIA · Sincronização vertical",
                "O driver força a sincronização vertical: o FPS fica preso na taxa do monitor. Deixar por conta do jogo solta o FPS.", PedeAdmin: true)
            : new(id("nv-vsync"), GrupoItem.Certo, "NVIDIA · Sincronização vertical", "Fica por conta do jogo.");

        yield return limite is > 0
            ? new(id("nv-limite"), GrupoItem.Corrigir, "NVIDIA · Taxa máxima de quadros", $"O driver limita este jogo a {limite} FPS.", PedeAdmin: true)
            : new(id("nv-limite"), GrupoItem.Certo, "NVIDIA · Taxa máxima de quadros", "Sem limite no driver.");

        yield return prerender == AjustesNvidia.PreRenderLigado
            ? new(id("nv-latencia"), GrupoItem.Certo, "NVIDIA · Modo de baixa latência", "Ligado.")
            : new(id("nv-latencia"), GrupoItem.Corrigir, "NVIDIA · Modo de baixa latência",
                "Diminui o atraso entre o clique e a tela. Se o jogo tiver NVIDIA Reflex, ligue o Reflex no menu do jogo: ele manda.", PedeAdmin: true);

        yield return textura == AjustesNvidia.TexturaAltoDesempenho
            ? new(id("nv-textura"), GrupoItem.Certo, "NVIDIA · Filtragem de textura", "\"Alto desempenho\".")
            : new(id("nv-textura"), GrupoItem.Corrigir, "NVIDIA · Filtragem de textura",
                "\"Alto desempenho\" deixa as texturas um pouco menos nítidas de longe em troca de alguns quadros.", PedeAdmin: true, GanhoPequeno: true);
    }

    public Task<IReadOnlyList<ResultadoItem>> AplicarNoJogoAsync(
        JogoInstalado jogo, IReadOnlyCollection<string> ids, FotoJogo foto, DiarioOtimizacao diario, IProgress<int>? progresso, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ids);
        ArgumentNullException.ThrowIfNull(diario);
        return AplicarItensAsync(VerificarJogo(jogo, foto).Itens, ids, foto, diario, progresso, ct);
    }

    // ── Aplicar ──

    /// <summary>
    /// Aplica os itens marcados. Antes de cada um, verifica de novo: se mudou desde a verificação, não mexe.
    /// Cada mudança vai para o diário antes de a próxima começar.
    /// </summary>
    public async Task<IReadOnlyList<ResultadoItem>> AplicarAsync(
        IReadOnlyCollection<string> ids, FotoJogo foto, DiarioOtimizacao diario, IProgress<int>? progresso, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ids);
        ArgumentNullException.ThrowIfNull(foto);
        ArgumentNullException.ThrowIfNull(diario);
        foto = foto with { Monitores = _monitores.Listar() };
        var agora = await VerificarAsync(foto, ct).ConfigureAwait(false);
        return await AplicarItensAsync(agora.Itens, ids, foto, diario, progresso, ct).ConfigureAwait(false);
    }

    private async Task<IReadOnlyList<ResultadoItem>> AplicarItensAsync(
        IReadOnlyList<ItemJogo> agora, IReadOnlyCollection<string> ids, FotoJogo foto, DiarioOtimizacao diario, IProgress<int>? progresso, CancellationToken ct)
    {
        var resultados = new List<ResultadoItem>();
        var n = 0;
        foreach (var id in ids)
        {
            ct.ThrowIfCancellationRequested();
            progresso?.Report(++n);
            var item = agora.FirstOrDefault(i => i.Id == id);
            if (item is null || item.Grupo != GrupoItem.Corrigir)
            {
                resultados.Add(new(id, ResultadoAplicar.MudouDesdeVerificacao, "Mudou desde a verificação, então não mexi aqui."));
                continue;
            }

            try
            {
                var feitas = await AplicarItemAsync(item, foto, ct).ConfigureAwait(false);
                if (feitas is null)
                {
                    resultados.Add(new(id, ResultadoAplicar.Falhou, "O Windows não deixou mudar. Nada foi alterado aqui."));
                    continue;
                }

                diario.Mudancas.AddRange(feitas);
                resultados.Add(new(id, ResultadoAplicar.Aplicado, item.PedeReiniciar ? "Vale depois de reiniciar o PC." : "Feito."));
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException)
            {
                resultados.Add(new(id, ResultadoAplicar.PrecisaAdmin, "Precisa abrir o CataCarniça como administrador."));
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException)
            {
                resultados.Add(new(id, ResultadoAplicar.Falhou, "O Windows não deixou mudar. Nada foi alterado aqui."));
            }
        }

        return resultados;
    }

    private async Task<List<MudancaFeita>?> AplicarItemAsync(ItemJogo item, FotoJogo foto, CancellationToken ct)
    {
        if (IdJogo.Ler(item.Id) is var (exeCompleto, tipo))
        {
            var exe = CaminhoWin.Arquivo(exeCompleto);
            return tipo switch
            {
                "gpu" => [MesclarDx(item.Id, exeCompleto, "GpuPreference", "2")],
                "janela" => [MesclarDx(item.Id, exeCompleto, "SwapEffectUpgradeEnable", "1")],
                "nv-energia" => [GravarNvidia(item.Id, exe, AjustesNvidia.EnergiaId, AjustesNvidia.EnergiaMaximo)],
                "nv-vsync" => [GravarNvidia(item.Id, exe, AjustesNvidia.VsyncId, AjustesNvidia.VsyncDoJogo)],
                "nv-limite" => [GravarNvidia(item.Id, exe, AjustesNvidia.LimiteFpsId, 0)],
                "nv-textura" => [GravarNvidia(item.Id, exe, AjustesNvidia.TexturaId, AjustesNvidia.TexturaAltoDesempenho)],
                "nv-latencia" => [GravarNvidia(item.Id, exe, AjustesNvidia.PreRenderId, AjustesNvidia.PreRenderLigado)],
                _ => null,
            };
        }

        switch (item.Id)
        {
            case "modo-jogo":
                return [GravarRegistro(item.Id, Colmeia.Usuario, ChaveGameBar, "AutoGameModeEnabled", ValorRegistro.DeDword(1))];
            case "gravacao":
                return [GravarRegistro(item.Id, Colmeia.Usuario, ChaveGameDvr, "HistoricalCaptureEnabled", ValorRegistro.DeDword(0))];
            case "hags":
                return [GravarRegistro(item.Id, Colmeia.Maquina, ChaveHags, "HwSchMode", ValorRegistro.DeDword(2))];
            case "mouse":
            {
                List<MudancaFeita> m =
                [
                    GravarRegistro(item.Id, Colmeia.Usuario, AjustesExtras.ChaveMouse, "MouseSpeed", ValorRegistro.DeTexto("0")),
                    GravarRegistro(item.Id, Colmeia.Usuario, AjustesExtras.ChaveMouse, "MouseThreshold1", ValorRegistro.DeTexto("0")),
                    GravarRegistro(item.Id, Colmeia.Usuario, AjustesExtras.ChaveMouse, "MouseThreshold2", ValorRegistro.DeTexto("0")),
                ];
                _aoVivo?.Atualizar(item.Id);
                return m;
            }

            case "teclas":
            {
                var flags = int.TryParse(_reg.Ler(Colmeia.Usuario, AjustesExtras.ChaveAderencia, "Flags")?.Dados, NumberStyles.Integer, CultureInfo.InvariantCulture, out var f) ? f : 510;
                List<MudancaFeita> m = [GravarRegistro(item.Id, Colmeia.Usuario, AjustesExtras.ChaveAderencia, "Flags",
                    ValorRegistro.DeTexto((flags & ~AjustesExtras.AtalhoAderencia).ToString(CultureInfo.InvariantCulture)))];
                _aoVivo?.Atualizar(item.Id);
                return m;
            }

            case "inicio-rapido":
                return [GravarRegistro(item.Id, Colmeia.Maquina, AjustesExtras.ChaveInicioRapido, "HiberbootEnabled", ValorRegistro.DeDword(0))];
            case "trim":
                return [GravarRegistro(item.Id, Colmeia.Maquina, AjustesExtras.ChaveSistemaArquivos, "DisableDeleteNotification", ValorRegistro.DeDword(0))];
            case "usb" when _energia is not null:
            {
                if (await _energia.LerAsync(AjustesExtras.SubUsb, AjustesExtras.OpcaoSuspensaoUsb, ct).ConfigureAwait(false) is not var (ac, dc)
                    || !await _energia.GravarAsync(AjustesExtras.SubUsb, AjustesExtras.OpcaoSuspensaoUsb, 0, 0, ct).ConfigureAwait(false))
                {
                    return null;
                }

                return [new(item.Id, TipoMudanca.Energia, AjustesExtras.SubUsb + "|" + AjustesExtras.OpcaoSuspensaoUsb,
                    $"{ac}|{dc}", "0|0", _relogio.Agora)];
            }

            case var r when r.StartsWith("rede:", StringComparison.Ordinal):
            {
                var chave = r["rede:".Length..];
                var m = new List<MudancaFeita>();
                foreach (var nome in AjustesExtras.EconomiaRede)
                {
                    var v = _reg.Ler(Colmeia.Maquina, chave, nome);
                    if (AjustesExtras.Ligado(v))
                    {
                        m.Add(GravarRegistro(item.Id, Colmeia.Maquina, chave, nome, v!.Tipo == TipoValor.Dword ? ValorRegistro.DeDword(0) : ValorRegistro.DeTexto("0")));
                    }
                }

                if (_reg.Ler(Colmeia.Maquina, chave, "PnPCapabilities")?.ComoDword is null or 0)
                {
                    m.Add(GravarRegistro(item.Id, Colmeia.Maquina, chave, "PnPCapabilities", ValorRegistro.DeDword(AjustesExtras.PnpSemDesligar)));
                }

                _aoVivo?.Atualizar(item.Id);
                return m;
            }
            case "pesados" when _programas is not null:
            {
                var processos = foto.Pesados.Select(p => p.Processo).Where(p => p.Length > 0).ToList();
                return await _programas.FecharAsync(processos, ct).ConfigureAwait(false) > 0 ? [] : null;
            }

            case "janela":
                return [MesclarDx(item.Id, NomeGlobalDx, "SwapEffectUpgradeEnable", "1")];
            case "plano":
            {
                var (_, ativo) = await _planos.LerAsync(ct).ConfigureAwait(false);
                if (ativo is null || !await _planos.AtivarAsync(PlanoEquilibrado, ct).ConfigureAwait(false))
                {
                    return null;
                }

                return [new(item.Id, TipoMudanca.Plano, "plano", ativo.Value.ToString("D"), PlanoEquilibrado.ToString("D"), _relogio.Agora)];
            }

            case var m when m.StartsWith("monitor:", StringComparison.Ordinal):
            {
                var disp = m["monitor:".Length..];
                var mon = _monitores.Listar().FirstOrDefault(x => x.Dispositivo == disp);
                if (mon is null || !_monitores.DefinirHz(disp, mon.HzMaximo))
                {
                    return null;
                }

                return [new(item.Id, TipoMudanca.Monitor, disp, mon.HzAtual.ToString(CultureInfo.InvariantCulture),
                    mon.HzMaximo.ToString(CultureInfo.InvariantCulture), _relogio.Agora)];
            }

            default:
                return null;
        }
    }

    private MudancaFeita GravarRegistro(string id, Colmeia c, string chave, string nome, ValorRegistro novo)
    {
        var antes = _reg.Ler(c, chave, nome);
        _reg.Gravar(c, chave, nome, novo);
        return new(id, TipoMudanca.Registro, AlvoRegistro(c, chave, nome), antes?.Serializar(), novo.Serializar(), _relogio.Agora);
    }

    private MudancaFeita GravarNvidia(string id, string exe, uint ajuste, uint valor)
    {
        var nv = _nvidia ?? throw new InvalidOperationException("Driver NVIDIA indisponível.");
        var antes = nv.Ler(exe, ajuste);
        nv.Gravar(exe, ajuste, valor);
        if (nv.Ler(exe, ajuste) != valor)
        {
            throw new InvalidOperationException("O driver não confirmou a mudança.");
        }

        return new(id, TipoMudanca.Nvidia, exe + "|" + ajuste.ToString("X8", CultureInfo.InvariantCulture), antes?.ToString(CultureInfo.InvariantCulture),
            valor.ToString(CultureInfo.InvariantCulture), _relogio.Agora);
    }

    private MudancaFeita MesclarDx(string id, string nome, string campo, string valor)
    {
        var antes = _reg.Ler(Colmeia.Usuario, ChaveGpuPrefs, nome);
        var mapa = PreferenciasDx.Ler(antes?.Dados);
        mapa[campo] = valor;
        return GravarRegistro(id, Colmeia.Usuario, ChaveGpuPrefs, nome, ValorRegistro.DeTexto(PreferenciasDx.Escrever(mapa)));
    }

    internal static string AlvoRegistro(Colmeia c, string chave, string nome) => (c == Colmeia.Usuario ? "U|" : "M|") + chave + "|" + nome;

    private static (Colmeia C, string Chave, string Nome)? LerAlvo(string alvo)
    {
        var p = alvo.Split('|', 3);
        return p.Length == 3 && p[0] is "U" or "M" ? (p[0] == "U" ? Colmeia.Usuario : Colmeia.Maquina, p[1], p[2]) : null;
    }

    // ── Desfazer ──

    /// <summary>
    /// Volta cada mudança, da última para a primeira. Só volta o que ainda está como o app deixou;
    /// o que a pessoa mudou depois fica como está. O que voltou sai do diário.
    /// </summary>
    public Task<IReadOnlyList<ResultadoDesfeito>> DesfazerTudoAsync(DiarioOtimizacao diario, CancellationToken ct) =>
        DesfazerAsync(diario, _ => true, ct);

    /// <summary>Desfaz só as mudanças que passam no filtro (ex.: as de um jogo), da última para a primeira.</summary>
    public async Task<IReadOnlyList<ResultadoDesfeito>> DesfazerAsync(DiarioOtimizacao diario, Func<MudancaFeita, bool> filtro, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(diario);
        ArgumentNullException.ThrowIfNull(filtro);
        var resultados = new List<ResultadoDesfeito>();
        for (var i = diario.Mudancas.Count - 1; i >= 0; i--)
        {
            var m = diario.Mudancas[i];
            if (!filtro(m))
            {
                continue;
            }

            ResultadoDesfeito r;
            try
            {
                r = await DesfazerAsync(m, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException)
            {
                r = new(m, ResultadoDesfazer.PrecisaAdmin, "Precisa abrir o CataCarniça como administrador.");
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException)
            {
                r = new(m, ResultadoDesfazer.Falhou, "O Windows não deixou voltar este ajuste.");
            }

            resultados.Add(r);
            if (r.Resultado is ResultadoDesfazer.Voltou or ResultadoDesfazer.MudouDepois)
            {
                diario.Mudancas.RemoveAt(i);
            }
        }

        foreach (var id in resultados.Where(r => r.Resultado == ResultadoDesfazer.Voltou).Select(r => r.Mudanca.ItemId).Distinct(StringComparer.Ordinal)
            .Where(id => id is "mouse" or "teclas" || id.StartsWith("rede:", StringComparison.Ordinal)))
        {
            _aoVivo?.Atualizar(id);
        }

        return resultados;
    }

    private async Task<ResultadoDesfeito> DesfazerAsync(MudancaFeita m, CancellationToken ct)
    {
        switch (m.Tipo)
        {
            case TipoMudanca.Registro when LerAlvo(m.Alvo) is var (c, chave, nome):
            {
                if (_reg.Ler(c, chave, nome)?.Serializar() != m.Depois)
                {
                    return new(m, ResultadoDesfazer.MudouDepois, "Você mudou depois, então ficou como você deixou.");
                }

                if (ValorRegistro.Desserializar(m.Antes) is { } antes)
                {
                    _reg.Gravar(c, chave, nome, antes);
                }
                else
                {
                    _reg.Apagar(c, chave, nome);
                }

                return new(m, ResultadoDesfazer.Voltou, "Voltou como estava.");
            }

            case TipoMudanca.Monitor:
            {
                var mon = _monitores.Listar().FirstOrDefault(x => x.Dispositivo == m.Alvo);
                if (mon is null || mon.HzAtual.ToString(CultureInfo.InvariantCulture) != m.Depois)
                {
                    return new(m, ResultadoDesfazer.MudouDepois, "Você mudou depois, então ficou como você deixou.");
                }

                return int.TryParse(m.Antes, NumberStyles.Integer, CultureInfo.InvariantCulture, out var hz) && _monitores.DefinirHz(m.Alvo, hz)
                    ? new(m, ResultadoDesfazer.Voltou, "Voltou como estava.")
                    : new(m, ResultadoDesfazer.Falhou, "O Windows não deixou voltar este ajuste.");
            }

            case TipoMudanca.Plano:
            {
                var (_, ativo) = await _planos.LerAsync(ct).ConfigureAwait(false);
                if (ativo?.ToString("D") != m.Depois)
                {
                    return new(m, ResultadoDesfazer.MudouDepois, "Você mudou depois, então ficou como você deixou.");
                }

                return Guid.TryParse(m.Antes, out var g) && await _planos.AtivarAsync(g, ct).ConfigureAwait(false)
                    ? new(m, ResultadoDesfazer.Voltou, "Voltou como estava.")
                    : new(m, ResultadoDesfazer.Falhou, "O Windows não deixou voltar este ajuste.");
            }

            case TipoMudanca.Energia when _energia is not null && m.Alvo.Split('|') is [var sub, var opc]:
            {
                var atual = await _energia.LerAsync(sub, opc, ct).ConfigureAwait(false);
                if (atual is not var (ac, dc) || $"{ac}|{dc}" != m.Depois)
                {
                    return new(m, ResultadoDesfazer.MudouDepois, "Você mudou depois, então ficou como você deixou.");
                }

                return m.Antes?.Split('|') is [var a, var d]
                    && int.TryParse(a, NumberStyles.Integer, CultureInfo.InvariantCulture, out var va)
                    && int.TryParse(d, NumberStyles.Integer, CultureInfo.InvariantCulture, out var vd)
                    && await _energia.GravarAsync(sub, opc, va, vd, ct).ConfigureAwait(false)
                    ? new(m, ResultadoDesfazer.Voltou, "Voltou como estava.")
                    : new(m, ResultadoDesfazer.Falhou, "O Windows não deixou voltar este ajuste.");
            }

            case TipoMudanca.Nvidia when _nvidia is { Disponivel: true } nv
                && m.Alvo.LastIndexOf('|') is var bar and > 0
                && uint.TryParse(m.Alvo[(bar + 1)..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var ajuste):
            {
                var exe = m.Alvo[..bar];
                if (nv.Ler(exe, ajuste)?.ToString(CultureInfo.InvariantCulture) != m.Depois)
                {
                    return new(m, ResultadoDesfazer.MudouDepois, "Você mudou depois, então ficou como você deixou.");
                }

                var antes = uint.TryParse(m.Antes, NumberStyles.Integer, CultureInfo.InvariantCulture, out var a)
                    ? a
                    : nv.LerGlobal(ajuste) ?? AjustesNvidia.Padrao(ajuste);
                nv.Gravar(exe, ajuste, antes);
                return new(m, ResultadoDesfazer.Voltou, "Voltou como estava.");
            }

            default:
                return new(m, ResultadoDesfazer.Falhou, "Não deu para voltar este ajuste agora.");
        }
    }

    // ── Diário em disco ──

    public static string CaminhoDiario(CaminhosApp caminhos)
    {
        ArgumentNullException.ThrowIfNull(caminhos);
        return Path.Combine(caminhos.Raiz, "otimizacao-jogos.json");
    }

    public static async Task<DiarioOtimizacao> CarregarDiarioAsync(string caminho, CancellationToken ct = default) =>
        await ArquivoAtomico.CarregarJsonAsync(caminho, OtimizacaoJsonContext.Default.DiarioOtimizacao, ct).ConfigureAwait(false) ?? new DiarioOtimizacao([]);

    public static Task SalvarDiarioAsync(string caminho, DiarioOtimizacao diario, CancellationToken ct = default) =>
        ArquivoAtomico.SalvarJsonAsync(caminho, diario, OtimizacaoJsonContext.Default.DiarioOtimizacao, ct);
}

/// <summary>Texto "Chave=valor;Chave=valor;" usado pelo Windows em UserGpuPreferences.</summary>
public static class PreferenciasDx
{
    public static Dictionary<string, string> Ler(string? texto)
    {
        var mapa = new Dictionary<string, string>(StringComparer.Ordinal);
        if (string.IsNullOrEmpty(texto))
        {
            return mapa;
        }

        foreach (var par in texto.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var i = par.IndexOf('=', StringComparison.Ordinal);
            if (i > 0)
            {
                mapa[par[..i]] = par[(i + 1)..];
            }
        }

        return mapa;
    }

    public static string Escrever(Dictionary<string, string> mapa)
    {
        ArgumentNullException.ThrowIfNull(mapa);
        var sb = new StringBuilder();
        foreach (var (k, v) in mapa)
        {
            sb.Append(k).Append('=').Append(v).Append(';');
        }

        return sb.ToString();
    }
}
