using System.Collections.ObjectModel;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Media;
using CataCarnica.App.Controls;
using CataCarnica.Core.Common;
using CataCarnica.Core.History;
using CataCarnica.Core.Simples;
using CataCarnica.Core.Storage;
using CataCarnica.Windows.Armazenamento;
using CataCarnica.Windows.Sistema;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CataCarnica.App.ViewModels;

public sealed record LegendaVM(string Nome, string Tamanho, Brush Pincel);

/// <summary>Um disco com a barra por categorias (estados.md §4b).</summary>
public sealed partial class DiscoVM(string nome, string detalhe, bool quaseCheio) : ObservableObject
{
    public string Nome { get; } = nome;

    [ObservableProperty]
    public partial string Detalhe { get; set; } = detalhe;

    public bool QuaseCheio { get; } = quaseCheio;

    [ObservableProperty]
    public partial IReadOnlyList<Fatia> Fatias { get; set; } = [];

    public ObservableCollection<LegendaVM> Legenda { get; } = [];

    [ObservableProperty]
    public partial string? Aviso { get; set; }
}

public sealed partial class SugestaoVM(ContagemSugestao c) : ObservableObject
{
    public ContagemSugestao Contagem { get; } = c;

    public string Nome => Contagem.Sugestao.Nome;

    /// <summary>Onde fica; quando tem variável (%TEMP%), mostra também o caminho de verdade.</summary>
    public string Onde => Contagem.Sugestao.Onde.Contains('%', StringComparison.Ordinal)
        ? $"{Contagem.Sugestao.Onde} ({Environment.ExpandEnvironmentVariables(Contagem.Sugestao.Onde)})"
        : Contagem.Sugestao.Onde;

    public string? Nota => Contagem.Sugestao.Nota;

    public bool TemNota => Nota is not null;

    [ObservableProperty]
    public partial string Tamanho { get; set; } = Formatos.Bytes(c.Bytes);

    [ObservableProperty]
    public partial bool Marcado { get; set; } = c.Sugestao.Marcado;

    [ObservableProperty]
    public partial string? Aviso { get; set; }

    [ObservableProperty]
    public partial bool PorqueAberto { get; set; }

    public string PorQue => $"O que é: {Contagem.Sugestao.OQueE}\nSe apagar: {Contagem.Sugestao.SeApagar}\nDe onde vem a regra: {Contagem.Sugestao.Fonte}";

    public Action? AoMudar { get; set; }

    partial void OnMarcadoChanged(bool value) => AoMudar?.Invoke();

    public void Atualizar() => Tamanho = Formatos.Bytes(Contagem.Bytes);
}

public sealed partial class InstaladoVM(ItemInstalado i) : ObservableObject
{
    public ItemInstalado Item { get; private set; } = i;

    public string Nome => Item.Nome;

    public string Origem => Item.Origem;

    public string Tamanho => Formatos.Bytes(Item.Tamanho);

    public string Uso => Item.UltimoUsoUtc is not { } u ? "não sei quando foi usado"
        : (DateTime.UtcNow - u).TotalDays < 1 ? "usado hoje"
        : (DateTime.UtcNow - u).TotalDays < 2 ? "usado ontem"
        : (DateTime.UtcNow - u).TotalDays < 60 ? $"usado há {(int)(DateTime.UtcNow - u).TotalDays} dias"
        : $"usado há {(int)((DateTime.UtcNow - u).TotalDays / 30)} meses";

    [ObservableProperty]
    public partial string? Aviso { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Livre))]
    public partial bool Ocupado { get; set; }

    public bool Livre => !Ocupado;
}

public sealed partial class CopiaVM(string caminho, bool fica) : ObservableObject
{
    public string Caminho { get; } = caminho;

    [ObservableProperty]
    public partial bool Fica { get; set; } = fica;
}

public sealed partial class RepetidoVM(GrupoRepetido g) : ObservableObject
{
    public GrupoRepetido Grupo { get; } = g;

    /// <summary>Nome do grupo dos botões de opção (único, para dois grupos de mesmo nome não se misturarem).</summary>
    public string IdGrupo { get; } = Guid.NewGuid().ToString("N");

    public string Titulo => $"\"{Path.GetFileName(Grupo.Copias[0].Caminho)}\" · {Grupo.Copias.Count} lugares · {Formatos.Bytes(Grupo.Tamanho)} cada";

    public ObservableCollection<CopiaVM> Copias { get; } = [.. g.Copias.Select((c, i) => new CopiaVM(c.Caminho, i == 0))];

    public string TextoBotao => Grupo.Copias.Count == 2 ? "Mandar 1 cópia para a Lixeira" : $"Mandar {Grupo.Copias.Count - 1} cópias para a Lixeira";

    [ObservableProperty]
    public partial string? Aviso { get; set; }
}

public sealed record EsquecidoVM(string Nome, string Caminho, string Tamanho, string Quando);

public sealed record PastaGrandeVM(string Nome, string Tamanho, string Caminho);

public enum FaseEspaco
{
    Antes,
    Analisando,
    Resultado,
}

/// <summary>
/// Espaço em disco 2 (DESIGN.md 07/12, estados.md §4b): do que cada disco é feito, o que dá para limpar sem risco (com
/// nome e caminho), jogos e programas por tamanho e último uso, repetidos e esquecidos. Lê todos os discos, pela MFT
/// quando é NTFS. Acesso total: privilégios de backup/restauração, limpadores do Windows e "apaga ao reiniciar".
/// </summary>
public sealed partial class EspacoVM : PaginaVM
{
    private static readonly CategoriaDisco[] OrdemBarra = Enum.GetValues<CategoriaDisco>();
    private readonly MainViewModel _main;
    private CancellationTokenSource? _cts;
    private AgregadorEspaco? _agregador;
    private List<InstaladoVM> _todosInstalados = [];

    public EspacoVM(Servicos s, MainViewModel main)
        : base(s, "Espaço em disco", "\uEDA2")
    {
        _main = main;
    }

    public ObservableCollection<DiscoVM> Discos { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EmAntes), nameof(EmAnalisando), nameof(EmResultado))]
    public partial FaseEspaco Fase { get; set; } = FaseEspaco.Antes;

    public bool EmAntes => Fase == FaseEspaco.Antes;
    public bool EmAnalisando => Fase == FaseEspaco.Analisando;
    public bool EmResultado => Fase == FaseEspaco.Resultado;

    [ObservableProperty]
    public partial string? ProgressoTexto { get; set; }

    [ObservableProperty]
    public partial bool Demorando { get; set; }

    [ObservableProperty]
    public partial string? ParouTexto { get; set; }

    // Cartões
    [ObservableProperty]
    public partial string CartaoLimpar { get; set; } = "—";

    [ObservableProperty]
    public partial string CartaoJogos { get; set; } = "—";

    [ObservableProperty]
    public partial string CartaoJogosTexto { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string CartaoRepetidos { get; set; } = "procurando…";

    [ObservableProperty]
    public partial string CartaoRepetidosTexto { get; set; } = string.Empty;

    // Limpar sem risco
    public ObservableCollection<SugestaoVM> Sugestoes { get; } = [];

    [ObservableProperty]
    public partial string TextoLimpar { get; set; } = "Limpar";

    [ObservableProperty]
    public partial string? MarcadosTexto { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PodeLimpar))]
    public partial bool Limpando { get; set; }

    public bool PodeLimpar => !Limpando && Sugestoes.Any(s => s.Marcado && s.Contagem.Bytes > 0);

    public bool NadaParaLimpar => EmResultado && Sugestoes.All(s => s.Contagem.Bytes == 0);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TemResultadoLimpeza))]
    public partial string? ResultadoTitulo { get; set; }

    [ObservableProperty]
    public partial string? ResultadoTexto { get; set; }

    public bool TemResultadoLimpeza => ResultadoTitulo is not null;

    public ObservableCollection<string> EmUso { get; } = [];

    [ObservableProperty]
    public partial bool EmUsoAberto { get; set; }

    public bool TemEmUso => EmUso.Count > 0;

    // Jogos e programas
    public ObservableCollection<InstaladoVM> Instalados { get; } = [];

    [ObservableProperty]
    public partial string? MostrarTodosTexto { get; set; }

    // Repetidos e esquecidos
    public ObservableCollection<RepetidoVM> Repetidos { get; } = [];

    [ObservableProperty]
    public partial string? RepetidosTitulo { get; set; }

    /// <summary>"Procurando…" enquanto compara; "nenhuma" quando acabou sem achar; nulo quando há repetidos.</summary>
    [ObservableProperty]
    public partial string? RepetidosEstado { get; set; }

    [ObservableProperty]
    public partial bool RepetidosAbertos { get; set; }

    public ObservableCollection<EsquecidoVM> Esquecidos { get; } = [];

    [ObservableProperty]
    public partial string? EsquecidosTitulo { get; set; }

    [ObservableProperty]
    public partial bool EsquecidosAbertos { get; set; }

    public ObservableCollection<PastaGrandeVM> Pastas { get; } = [];

    [ObservableProperty]
    public partial bool PastasAbertas { get; set; }

    public override Task AoEntrarAsync()
    {
        if (Fase != FaseEspaco.Resultado)
        {
            CarregarDiscos(null);
        }

        return Task.CompletedTask;
    }

    private static IEnumerable<DriveInfo> DiscosFixos() =>
        DriveInfo.GetDrives().Where(d => d is { DriveType: DriveType.Fixed or DriveType.Removable, IsReady: true });

    private static Brush Pincel(CategoriaDisco c)
    {
        var chave = c switch
        {
            CategoriaDisco.Jogos => "GraficoJogos",
            CategoriaDisco.Programas => "GraficoProgramas",
            CategoriaDisco.SeusArquivos => "Verde",
            CategoriaDisco.Temporarios => "Atencao",
            CategoriaDisco.Lixeira => "GraficoLixeira",
            _ => null,
        };
        return chave is not null && Application.Current?.TryFindResource(chave) is Brush b ? b : c == CategoriaDisco.Sistema ? Brushes.SlateGray : Brushes.Silver;
    }

    public static string NomeCategoria(CategoriaDisco c) => c switch
    {
        CategoriaDisco.Jogos => "Jogos",
        CategoriaDisco.Programas => "Programas",
        CategoriaDisco.SeusArquivos => "Seus arquivos",
        CategoriaDisco.Sistema => "Windows e sistema",
        CategoriaDisco.Temporarios => "Temporários e cache",
        CategoriaDisco.Lixeira => "Lixeira",
        _ => "Outros",
    };

    /// <summary>Barras dos discos: antes da análise só usado/livre; depois, por categoria.</summary>
    private void CarregarDiscos(AgregadorEspaco? a)
    {
        Discos.Clear();
        foreach (var d in DiscosFixos())
        {
            long cap, livre;
            try
            {
                cap = d.TotalSize;
                livre = d.AvailableFreeSpace;
            }
            catch (IOException)
            {
                continue;
            }

            var usado = cap - livre;
            var cheio = cap > 0 && (double)usado / cap >= 0.9;
            var letra = d.Name.TrimEnd('\\');
            var rotulo = string.IsNullOrWhiteSpace(d.VolumeLabel) ? "Disco" : d.VolumeLabel;
            var vm = new DiscoVM($"{rotulo} ({letra})", $"usados {Formatos.Bytes(usado)} de {Formatos.Bytes(cap)} · sobram {Formatos.Bytes(livre)}", cheio)
            {
                Aviso = cheio ? $"O disco {letra.TrimEnd(':')} está quase cheio: sobram {Formatos.Bytes(livre)} de {Formatos.Bytes(cap)}." : null,
            };
            if (a?.PorDisco.TryGetValue(letra.ToUpperInvariant(), out var lido) == true && cap > 0)
            {
                // "Outros" absorve o que o sistema de arquivos usa e não aparece como arquivo (MFT, metadados); nada passa do usado.
                var (cat, excesso) = AgregadorEspaco.AjustarAoUsado(lido, usado);
                if (excesso > 1L << 30)
                {
                    RegistroApp.Aviso($"Espaço em disco: a soma lida em {letra} passou do usado em {Formatos.Bytes(excesso)} (usado {Formatos.Bytes(usado)}) · "
                        + string.Join(", ", OrdemBarra.Select(c => $"{NomeCategoria(c)} {Formatos.Bytes(lido[(int)c])}"))
                        + " · pastas maiores: " + string.Join(", ", a.PrimeirosNiveis.Where(p => p.Key.StartsWith(letra, StringComparison.OrdinalIgnoreCase))
                            .OrderByDescending(p => p.Value).Take(5).Select(p => $"{p.Key} {Formatos.Bytes(p.Value)}")));
                }

                vm.Fatias = [.. OrdemBarra.Select(c => new Fatia((double)cat[(int)c] / cap, Pincel(c)))];
                foreach (var c in OrdemBarra)
                {
                    var b = cat[(int)c];
                    if (b >= 100L << 20)
                    {
                        vm.Legenda.Add(new LegendaVM(NomeCategoria(c), Formatos.Bytes(b), Pincel(c)));
                    }
                }
            }
            else
            {
                vm.Fatias = [new Fatia(cap > 0 ? (double)usado / cap : 0, Brushes.SlateGray)];
            }

            if (!string.Equals(d.DriveFormat, "NTFS", StringComparison.OrdinalIgnoreCase) && a is not null)
            {
                vm.Aviso ??= $"{rotulo} ({letra}) não é NTFS: a leitura foi pasta a pasta, mais lenta.";
            }

            Discos.Add(vm);
        }
    }

    private static string Expandir(string p) => Environment.ExpandEnvironmentVariables(p);

    [RelayCommand]
    private async Task Analisar()
    {
        if (Fase == FaseEspaco.Analisando || S.Demo)
        {
            return;
        }

        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        Fase = FaseEspaco.Analisando;
        ParouTexto = null;
        ResultadoTitulo = null;
        Demorando = false;
        ProgressoTexto = "Procurando jogos e programas…";
        var relogio = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        relogio.Tick += (_, _) =>
        {
            relogio.Stop();
            Demorando = Fase == FaseEspaco.Analisando;
        };
        relogio.Start();
        RegistroApp.Info("Espaço em disco: análise começou");
        var inicio = DateTime.UtcNow;
        try
        {
            Privilegios.LigarBackupERestauracao();
            var instalados = await JogosEProgramas.ListarAsync(ct);
            var pastas = PastasConhecidas(instalados);
            var a = new AgregadorEspaco(pastas, CatalogoLimpeza.Todas, Expandir, [.. instalados.Select(i => i.Pasta)], DateTime.UtcNow);
            foreach (var d in DiscosFixos().ToList())
            {
                var letra = d.Name;
                var prog = new Progress<long>(n => ProgressoTexto = $"Lendo o disco {letra.TrimEnd('\\')}… {ExplicacaoVerificacao.Numero(n)} arquivos");
                IReadOnlyList<ArquivoLido> arquivos;
                try
                {
                    arquivos = string.Equals(d.DriveFormat, "NTFS", StringComparison.OrdinalIgnoreCase)
                        ? await Task.Run(() => LeitorMft.Ler(letra, prog, ct), ct)
                        : await Task.Run(() => LeitorPastas.Ler(letra, prog, ct), ct);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or System.ComponentModel.Win32Exception)
                {
                    RegistroApp.Aviso($"Espaço em disco: MFT de {letra} não deu ({ex.Message}); lendo pasta a pasta");
                    arquivos = await Task.Run(() => LeitorPastas.Ler(letra, prog, ct), ct);
                }

                await Task.Run(() =>
                {
                    foreach (var x in arquivos)
                    {
                        a.Adicionar(x);
                    }
                }, ct);
            }

            _agregador = a;
            MontarResultado(a, instalados);
            RegistroApp.Info($"Espaço em disco: {a.Arquivos} arquivos lidos em {(int)(DateTime.UtcNow - inicio).TotalSeconds}s; dá para limpar {Formatos.Bytes(Sugestoes.Where(s => s.Marcado).Sum(s => s.Contagem.Bytes))}");
            _ = CompletarAsync(a, ct);
        }
        catch (OperationCanceledException)
        {
            ParouTexto = "Parou no meio. Clique em \"Ver do que o disco é feito\" para começar de novo.";
            Fase = FaseEspaco.Antes;
        }
        finally
        {
            relogio.Stop();
            Demorando = false;
        }
    }

    private static PastasConhecidas PastasConhecidas(IReadOnlyList<ItemInstalado> instalados)
    {
        string E(Environment.SpecialFolder f) => Environment.GetFolderPath(f);
        var perfil = E(Environment.SpecialFolder.UserProfile);
        var jogos = instalados.Where(i => i.Origem != "programa").Select(i => i.Pasta)
            .Concat(DriveInfo.GetDrives().Where(d => d.IsReady).SelectMany(d => new[] { Path.Combine(d.Name, "SteamLibrary"), Path.Combine(d.Name, "Riot Games"), Path.Combine(d.Name, "Epic Games") }))
            .Append(Path.Combine(E(Environment.SpecialFolder.ProgramFilesX86), "Steam", "steamapps", "common"))
            .Append(Path.Combine(E(Environment.SpecialFolder.ProgramFiles), "Epic Games"))
            .Append(@"C:\Riot Games");
        var temporarios = CatalogoLimpeza.Todas.Where(s => s.Id is not ("instaladores" or "prefetch" or "lixeira"))
            .SelectMany(s => s.Pastas).Where(p => !p.Contains('*', StringComparison.Ordinal)).Select(Expandir);
        return new PastasConhecidas(
            E(Environment.SpecialFolder.Windows),
            [E(Environment.SpecialFolder.ProgramFiles), E(Environment.SpecialFolder.ProgramFilesX86), E(Environment.SpecialFolder.CommonApplicationData),
             E(Environment.SpecialFolder.LocalApplicationData), E(Environment.SpecialFolder.ApplicationData)],
            [Path.Combine(perfil, "Desktop"), Path.Combine(perfil, "Documents"), Path.Combine(perfil, "Downloads"), Path.Combine(perfil, "Pictures"),
             Path.Combine(perfil, "Videos"), Path.Combine(perfil, "Music"), Path.Combine(perfil, "OneDrive"), E(Environment.SpecialFolder.MyDocuments),
             E(Environment.SpecialFolder.DesktopDirectory), E(Environment.SpecialFolder.MyPictures), E(Environment.SpecialFolder.MyVideos), E(Environment.SpecialFolder.MyMusic)],
            [.. temporarios],
            [.. jogos]);
    }

    private void MontarResultado(AgregadorEspaco a, IReadOnlyList<ItemInstalado> instalados)
    {
        CarregarDiscos(a);
        Sugestoes.Clear();
        foreach (var c in a.Sugestoes)
        {
            if (c.Sugestao.SoSeTiver && c.Bytes == 0)
            {
                continue;
            }

            var vm = new SugestaoVM(c) { AoMudar = AtualizarBotao };
            var abertos = LimpezaEspaco.AbertosQuePrendem(c.Sugestao);
            if (abertos.Count > 0 && c.Sugestao.SoFechado)
            {
                vm.Marcado = false;
                vm.Aviso = $"Feche o {c.Sugestao.Programa ?? abertos[0]} para limpar.";
            }
            else if (abertos.Count > 0)
            {
                vm.Aviso = $"{string.Join(", ", abertos)} {(abertos.Count == 1 ? "está aberto" : "estão abertos")}: o que estiver em uso sai no próximo reinício.";
            }

            Sugestoes.Add(vm);
        }

        _todosInstalados = [.. instalados.Select(i => new InstaladoVM(i with { Tamanho = a.TamanhoPastas.GetValueOrDefault(i.Pasta) }))
            .Where(i => i.Item.Tamanho >= 50L << 20).OrderByDescending(i => i.Item.Tamanho)];
        Instalados.Clear();
        foreach (var i in _todosInstalados.Take(5))
        {
            Instalados.Add(i);
        }

        MostrarTodosTexto = _todosInstalados.Count > 5 ? $"Mostrar todos ({_todosInstalados.Count})" : null;
        var parados = _todosInstalados.Where(i => i.Item.UltimoUsoUtc is not { } u || (DateTime.UtcNow - u).TotalDays >= 90).ToList();
        CartaoJogos = Formatos.Bytes(parados.Sum(i => i.Item.Tamanho));
        CartaoJogosTexto = parados.Count == 1 ? "1 sem uso há 3 meses ou mais" : $"{parados.Count} sem uso há 3 meses ou mais";

        Esquecidos.Clear();
        foreach (var e in a.Esquecidos.OrderByDescending(e => e.Tamanho).Take(50))
        {
            var ultimo = e.AcessoUtc > e.EscritaUtc ? e.AcessoUtc : e.EscritaUtc;
            Esquecidos.Add(new EsquecidoVM(Path.GetFileName(e.Caminho), e.Caminho, Formatos.Bytes(e.Tamanho), $"sem abrir desde {ultimo.ToLocalTime():MM/yyyy}"));
        }

        EsquecidosTitulo = Esquecidos.Count == 0 ? null
            : $"{Esquecidos.Count} {(Esquecidos.Count == 1 ? "arquivo grande" : "arquivos grandes")} sem abrir há mais de 6 meses · {Formatos.Bytes(a.Esquecidos.Sum(e => e.Tamanho))}";

        var perfil = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        Pastas.Clear();
        foreach (var (p, b) in a.PastasMaiores(10))
        {
            Pastas.Add(new PastaGrandeVM(p.StartsWith(perfil, StringComparison.OrdinalIgnoreCase) ? "Sua pasta" + p[perfil.Length..] : p, Formatos.Bytes(b), p));
        }

        Repetidos.Clear();
        RepetidosTitulo = null;
        RepetidosEstado = "Procurando arquivos repetidos…";
        EmUso.Clear();
        OnPropertyChanged(nameof(TemEmUso));
        CartaoRepetidos = "procurando…";
        CartaoRepetidosTexto = "comparando arquivos iguais";
        Fase = FaseEspaco.Resultado;
        AtualizarBotao();
        OnPropertyChanged(nameof(NadaParaLimpar));
    }

    /// <summary>Depois de mostrar o resultado: tamanho dos limpadores do Windows, da Lixeira e os repetidos (mais demorados).</summary>
    private async Task CompletarAsync(AgregadorEspaco a, CancellationToken ct)
    {
        try
        {
            foreach (var vm in Sugestoes)
            {
                var s = vm.Contagem.Sugestao;
                if (s.Destino == DestinoLimpeza.LimpadorWindows && s.LimpadoresWindows.Count > 0)
                {
                    vm.Tamanho = "calculando…";
                    var b = await Task.Run(() => LimpezaEspaco.TamanhoLimpadores(s.LimpadoresWindows, "C:\\"), ct);
                    if (b is { } bytes)
                    {
                        vm.Contagem.SomarLimpadorWindows(bytes);
                    }

                    vm.Atualizar();
                }
                else if (s.Destino == DestinoLimpeza.EsvaziarLixeira)
                {
                    if (LimpezaEspaco.TamanhoLixeira() is { } lx)
                    {
                        vm.Contagem.Definir(lx.Bytes, (int)lx.Itens);
                    }

                    vm.Atualizar();
                }
            }

            AtualizarBotao();
            OnPropertyChanged(nameof(NadaParaLimpar));

            var grupos = a.GruposPorTamanho();
            var achados = await Task.Run(() => AchadorRepetidos.Achar(grupos, HashParcial, HashCompleto, ct), ct);
            foreach (var g in achados.Take(100))
            {
                Repetidos.Add(new RepetidoVM(g));
            }

            var copias = achados.Sum(g => g.Copias.Count - 1);
            var sobra = achados.Sum(g => g.Sobra) + a.Esquecidos.Sum(e => e.Tamanho);
            CartaoRepetidos = Formatos.Bytes(sobra);
            CartaoRepetidosTexto = $"{copias} {(copias == 1 ? "cópia" : "cópias")} e {a.Esquecidos.Count} {(a.Esquecidos.Count == 1 ? "arquivo grande" : "arquivos grandes")}";
            RepetidosTitulo = achados.Count == 0 ? null : $"{copias} {(copias == 1 ? "cópia repetida" : "cópias repetidas")} · {Formatos.Bytes(achados.Sum(g => g.Sobra))}";
            RepetidosEstado = achados.Count == 0 ? "Nenhum arquivo repetido nas suas pastas." : null;
        }
        catch (OperationCanceledException)
        {
            RepetidosEstado = null;
        }
    }

    private static string? HashParcial(string caminho)
    {
        try
        {
            using var f = new FileStream(caminho, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.None);
            var buf = new byte[32 * 1024];
            var n = f.Read(buf, 0, 16 * 1024);
            if (f.Length > 32 * 1024)
            {
                f.Seek(-16 * 1024, SeekOrigin.End);
                n += f.Read(buf, n, 16 * 1024);
            }

            return Convert.ToHexString(SHA256.HashData(buf.AsSpan(0, n)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string? HashCompleto(string caminho)
    {
        try
        {
            using var f = new FileStream(caminho, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 20, FileOptions.SequentialScan);
            return Convert.ToHexString(SHA256.HashData(f));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private void AtualizarBotao()
    {
        var marcadas = Sugestoes.Where(s => s.Marcado).ToList();
        var total = marcadas.Sum(s => s.Contagem.Bytes);
        TextoLimpar = $"Limpar {Formatos.Bytes(total)}";
        MarcadosTexto = $"{marcadas.Count} de {Sugestoes.Count} marcados";
        CartaoLimpar = Formatos.Bytes(Sugestoes.Where(s => s.Contagem.Sugestao.Marcado).Sum(s => s.Contagem.Bytes));
        OnPropertyChanged(nameof(PodeLimpar));
    }

    [RelayCommand]
    private void Parar() => _cts?.Cancel();

    [RelayCommand]
    private async Task Limpar()
    {
        var marcadas = Sugestoes.Where(s => s.Marcado && s.Contagem.Bytes > 0).ToList();
        if (marcadas.Count == 0 || Limpando)
        {
            return;
        }

        var total = marcadas.Sum(s => s.Contagem.Bytes);
        var lixeira = marcadas.Where(s => s.Contagem.Sugestao.Destino == DestinoLimpeza.Lixeira).Sum(s => s.Contagem.Bytes);
        var esvaziar = marcadas.Any(s => s.Contagem.Sugestao.Destino == DestinoLimpeza.EsvaziarLixeira);
        var texto = $"Limpar {Formatos.Bytes(total)}?\n\nTemporários e cache são apagados de vez, e os programas criam de novo quando precisarem."
                    + (lixeira > 0 ? $"\n{Formatos.Bytes(lixeira)} de instaladores vão para a Lixeira." : string.Empty)
                    + (esvaziar ? "\nA Lixeira será esvaziada: o que está nela não volta mais." : string.Empty)
                    + "\n\nO que estiver em uso sai no próximo reinício.";
        if (!Confirmar(texto))
        {
            return;
        }

        Limpando = true;
        EmUso.Clear();
        var prog = new Progress<int>(n => TextoLimpar = $"Limpando… {n + 1} de {marcadas.Count}");
        TextoLimpar = $"Limpando… 1 de {marcadas.Count}";
        try
        {
            var r = await LimpezaEspaco.LimparAsync([.. marcadas.Select(m => m.Contagem)], Expandir, S.Reciclagem, prog, CancellationToken.None);
            var agora = r.Liberado + r.ParaLixeira;
            ResultadoTitulo = $"Liberei {Formatos.Bytes(agora + r.AoReiniciar)}";
            ResultadoTexto = (r.AoReiniciar > 0 ? $"{Formatos.Bytes(r.AoReiniciar)} estavam em uso e somem quando o PC reiniciar. " : string.Empty)
                             + (r.ParaLixeira > 0 ? $"{Formatos.Bytes(r.ParaLixeira)} foram para a Lixeira. " : string.Empty)
                             + "Temporários e cache foram apagados de vez. Os programas criam de novo quando precisarem.";
            foreach (var u in r.EmUso)
            {
                EmUso.Add(u);
            }

            OnPropertyChanged(nameof(TemEmUso));

            foreach (var m in marcadas)
            {
                m.Contagem.Definir(0, 0);
                m.Atualizar();
                m.Marcado = false;
            }

            RegistroApp.Info($"Espaço em disco: limpeza liberou {Formatos.Bytes(agora)} agora, {Formatos.Bytes(r.AoReiniciar)} no próximo reinício ({r.ArquivosAoReiniciar} arquivos)");
            await S.RegistrarAsync(TipoRegistro.Limpeza, "Limpar sem risco", ResultadoTitulo, "Concluída");
            CarregarDiscos(_agregador);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            RegistroApp.Erro("Espaço em disco: limpeza falhou", ex);
            ResultadoTitulo = "A limpeza parou no meio";
            ResultadoTexto = "O que já tinha sido apagado ficou apagado. Tente de novo.";
        }
        finally
        {
            Limpando = false;
            AtualizarBotao();
            OnPropertyChanged(nameof(NadaParaLimpar));
        }
    }

    [RelayCommand]
    private void AlternarEmUso() => EmUsoAberto = !EmUsoAberto;

    [RelayCommand]
    private static void AlternarPorque(SugestaoVM? s)
    {
        if (s is not null)
        {
            s.PorqueAberto = !s.PorqueAberto;
        }
    }

    [RelayCommand]
    private void MostrarTodos()
    {
        Instalados.Clear();
        foreach (var i in _todosInstalados)
        {
            Instalados.Add(i);
        }

        MostrarTodosTexto = null;
    }

    [RelayCommand]
    private async Task Desinstalar(InstaladoVM? i)
    {
        if (i is null || i.Ocupado)
        {
            return;
        }

        if (!Confirmar($"Desinstalar \"{i.Nome}\"?\n\nVou abrir o desinstalador da {(i.Origem == "programa" ? "próprio programa" : i.Origem)}. Quando ele terminar, confiro de novo."))
        {
            return;
        }

        i.Ocupado = true;
        i.Aviso = $"Esperando o desinstalador {(i.Origem == "programa" ? "" : "da " + i.Origem + " ")}terminar…";
        try
        {
            var r = await JogosEProgramas.DesinstalarAsync(i.Item, CancellationToken.None);
            i.Aviso = r switch
            {
                true => $"Desinstalado. Liberou {i.Tamanho}.",
                false => "Ainda instalado.",
                _ => $"Abri a {i.Origem}: desinstale por lá.",
            };
            if (r == true)
            {
                await S.RegistrarAsync(TipoRegistro.Limpeza, "Desinstalado (Espaço em disco)", i.Nome, "Concluída");
            }
        }
        finally
        {
            i.Ocupado = false;
        }
    }

    [RelayCommand]
    private void AlternarRepetidos() => RepetidosAbertos = !RepetidosAbertos;

    [RelayCommand]
    private void AlternarEsquecidos() => EsquecidosAbertos = !EsquecidosAbertos;

    [RelayCommand]
    private void AlternarPastas() => PastasAbertas = !PastasAbertas;

    [RelayCommand]
    private async Task MandarCopias(RepetidoVM? g)
    {
        if (g is null)
        {
            return;
        }

        var sair = g.Copias.Where(c => !c.Fica).Select(c => c.Caminho).Where(File.Exists).ToList();
        if (sair.Count == 0)
        {
            return;
        }

        var r = await S.Reciclagem.EnviarAsync([.. sair.Select(p => new AlvoExclusao(p, false, new FileInfo(p).Length, null,
            new Recomendacao(CategoriaLimpeza.RevisarAntes, "Cópia repetida", "Mesmo conteúdo, byte a byte")))], CancellationToken.None);
        var foram = r.Count(x => x.Resultado == ResultadoExclusaoItem.EnviadoParaLixeira);
        g.Aviso = foram == sair.Count ? $"{foram} {(foram == 1 ? "cópia foi" : "cópias foram")} para a Lixeira." : "Algumas cópias ficaram: verifique a Lixeira.";
        await S.RegistrarAsync(TipoRegistro.Limpeza, "Cópias repetidas para a Lixeira", g.Titulo, "Concluída");
    }

    [RelayCommand]
    private async Task EsquecidoParaLixeira(EsquecidoVM? e)
    {
        if (e is null || !File.Exists(e.Caminho) || !Confirmar($"Mandar \"{e.Nome}\" ({e.Tamanho}) para a Lixeira?\n\nDá para devolver pela Lixeira."))
        {
            return;
        }

        await S.Reciclagem.EnviarAsync([new AlvoExclusao(e.Caminho, false, new FileInfo(e.Caminho).Length, null,
            new Recomendacao(CategoriaLimpeza.RevisarAntes, "Arquivo esquecido", "Grande e sem abrir há meses"))], CancellationToken.None);
        Esquecidos.Remove(e);
    }

    [RelayCommand]
    private static void AbrirPasta(string? caminho)
    {
        if (caminho is not null)
        {
            AbridorWindows.MostrarNoExplorador(caminho);
        }
    }
}
