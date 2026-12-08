using System.Collections.ObjectModel;
using System.Windows;
using CataCarnica.Core.Common;
using CataCarnica.Core.History;
using CataCarnica.Core.Reputation;
using CataCarnica.Core.Scanning.Programas;
using CataCarnica.Windows.Seguranca.Programas;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CataCarnica.App.ViewModels;

/// <summary>Uma linha de "Programas no PC".</summary>
public sealed partial class LinhaProgramaVM(LinhaPrograma l, bool aberto) : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Nome), nameof(Etiqueta), nameof(Frase), nameof(EhVirus), nameof(EhAtencao), nameof(EhBom), nameof(PodeFechar),
        nameof(PodeIgnorar), nameof(Uso), nameof(Detalhes), nameof(Onde))]
    public partial LinhaPrograma Linha { get; set; } = l;

    public bool Aberto { get; } = aberto;

    public string Nome => Linha.Quantidade > 1 ? $"{Linha.Nome} × {Linha.Quantidade}" : Linha.Nome;

    public string Etiqueta => Linha.Selo switch
    {
        SeloPrograma.Virus => "Vírus conhecido",
        SeloPrograma.Suspeito => "Suspeito",
        SeloPrograma.Desconhecido => "Desconhecido",
        SeloPrograma.Confiavel => "Confiável",
        _ => "Do Windows",
    };

    public string Frase => Linha.Frase;

    public string Onde => Linha.Onde;

    public bool EhVirus => Linha.Selo == SeloPrograma.Virus;

    public bool EhAtencao => Linha.Selo is SeloPrograma.Suspeito or SeloPrograma.Desconhecido;

    public bool EhBom => Linha.Selo is SeloPrograma.Confiavel or SeloPrograma.DoWindows;

    /// <summary>Programas do Windows nunca têm "Fechar" (fechar um deles pode travar o PC).</summary>
    public bool PodeFechar => Aberto && !Linha.Protegido && Linha.Selo is not (SeloPrograma.DoWindows or SeloPrograma.Confiavel);

    /// <summary>Antitrapaça nunca sai da inicialização por aqui (pedido do Dev, 03/12: o app não mexe neles).</summary>
    public bool PodeTirar => !Aberto && !Linha.Protegido && Linha.Selo != SeloPrograma.DoWindows;

    public bool PodeIgnorar => Linha.Selo is SeloPrograma.Suspeito or SeloPrograma.Desconhecido;

    public string Uso => Aberto ? $"{Linha.Cpu:0}% do processador · {Formatos.Bytes(Linha.Memoria)}" : Linha.Onde;

    public string Detalhes => string.Join(Environment.NewLine, Linha.Detalhes);

    [ObservableProperty]
    public partial bool PorqueAberto { get; set; }

    [ObservableProperty]
    public partial string? Aviso { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Livre))]
    public partial bool Ocupado { get; set; }

    public bool Livre => !Ocupado;
}

/// <summary>
/// "Programas no PC" (pedido do Dev, 03/12; mockup aprovado): o que está aberto e o que abre com o Windows, o que é e se é perigoso.
/// Nada é fechado nem tirado sem o clique dele.
/// </summary>
public sealed partial class ProgramasNoPcVM(Servicos s, MainViewModel main) : PaginaVM(s, "Programas no PC", "")
{
    private ResultadoInventario? _ultimo;
    private CancellationTokenSource? _cts;

    public ObservableCollection<LinhaProgramaVM> Linhas { get; } = [];

    public ObservableCollection<LinhaProgramaVM> DoWindows { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VendoInicio))]
    public partial bool VendoAbertos { get; set; } = true;

    public bool VendoInicio
    {
        get => !VendoAbertos;
        set => VendoAbertos = !value;
    }

    partial void OnVendoAbertosChanged(bool value) => Montar();

    [ObservableProperty]
    public partial string TextoAbertos { get; set; } = "Abertos agora";

    [ObservableProperty]
    public partial string TextoInicio { get; set; } = "Abrem com o Windows";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Pronto))]
    public partial bool Carregando { get; set; }

    public bool Pronto => !Carregando;

    [ObservableProperty]
    public partial string? TextoWindows { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TextoMostrarWindows))]
    public partial bool WindowsAbertos { get; set; }

    public string TextoMostrarWindows => WindowsAbertos ? "Esconder" : "Mostrar";

    [ObservableProperty]
    public partial string? Rodape { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TemDesfazer))]
    public partial string? DesfazerTexto { get; set; }

    public bool TemDesfazer => DesfazerTexto is not null;

    private Func<Task<string?>>? _desfazer;

    public override async Task AoEntrarAsync()
    {
        if (_ultimo is null || !Carregando)
        {
            await AtualizarAsync();
        }
    }

    public override Task AoSairAsync()
    {
        _cts?.Cancel();
        return Task.CompletedTask;
    }

    [RelayCommand]
    private Task Atualizar() => AtualizarAsync();

    private async Task AtualizarAsync()
    {
        if (S.Demo || Carregando)
        {
            return;
        }

        _cts?.Cancel();
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        Carregando = true;
        Rodape = "Lendo os programas…";
        try
        {
            _ultimo = await Task.Run(() => S.Programas.InventarioAsync(ct), ct);
            TextoAbertos = $"Abertos agora ({_ultimo.Abertos.Sum(l => l.Quantidade) + _ultimo.ProcessosDoSistema})";
            TextoInicio = $"Abrem com o Windows ({_ultimo.Inicio.Count})";
            Montar();
            var atencao = _ultimo.Abertos.Concat(_ultimo.Inicio).Count(l => l.Selo is SeloPrograma.Virus or SeloPrograma.Suspeito);
            RegistroApp.Info($"Programas no PC: {_ultimo.Abertos.Count} programas abertos, {_ultimo.Inicio.Count} na inicialização, {atencao} suspeitos ou vírus");
            Carregando = false;
            await PerguntarVirusTotalAsync(ct);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            RegistroApp.Erro("Programas no PC: não deu para ler", ex);
            Rodape = "Não deu para ler os programas: " + ex.Message;
        }
        finally
        {
            Carregando = false;
        }
    }

    private void Montar()
    {
        if (_ultimo is null)
        {
            return;
        }

        var aberto = VendoAbertos;
        var linhas = aberto ? _ultimo.Abertos : _ultimo.Inicio;
        Linhas.Clear();
        DoWindows.Clear();
        foreach (var l in linhas)
        {
            (l.Selo == SeloPrograma.DoWindows ? DoWindows : Linhas).Add(new LinhaProgramaVM(l, aberto));
        }

        var nWindows = aberto ? DoWindows.Sum(l => l.Linha.Quantidade) + _ultimo.ProcessosDoSistema : DoWindows.Count;
        TextoWindows = nWindows == 0 ? null : aberto ? $"{nWindows} programas do Windows" : $"{nWindows} {(nWindows == 1 ? "item" : "itens")} do Windows";
        Rodape = aberto && _ultimo.NaoDeuParaVer > 0
            ? $"{_ultimo.NaoDeuParaVer} {(_ultimo.NaoDeuParaVer == 1 ? "programa não deixou" : "programas não deixaram")} ver de onde abriram."
            : null;
    }

    /// <summary>Os desconhecidos vão para o VirusTotal sozinhos (até 20 por vez), e a linha muda conforme a resposta.</summary>
    private async Task PerguntarVirusTotalAsync(CancellationToken ct)
    {
        if (!S.TemVirusTotal || _ultimo is null)
        {
            return;
        }

        var duvidas = _ultimo.Abertos.Concat(_ultimo.Inicio)
            .Where(l => l.Sha256 is not null && l.Selo is SeloPrograma.Desconhecido or SeloPrograma.Suspeito && !l.Ignorado)
            .Select(l => l.Sha256!).Distinct(StringComparer.OrdinalIgnoreCase).Take(VerificacaoProgramas.MaximoVirusTotal).ToList();
        for (var i = 0; i < duvidas.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            Rodape = $"Perguntando ao VirusTotal sobre os desconhecidos: {i + 1} de {duvidas.Count}…";
            var r = await S.Reputacao.ConsultarAsync(duvidas[i], ct);
            Func<LinhaPrograma, LinhaPrograma>? mudar = r.Estado switch
            {
                EstadoReputacao.Deteccoes or EstadoReputacao.ZeroSinalizando => l => InventarioProgramas.ComVirusTotal(l, r.Maliciosos ?? 0, r.TotalMotores ?? 0),
                EstadoReputacao.Desconhecido => InventarioProgramas.NuncaVisto,
                _ => null,
            };
            if (mudar is null)
            {
                Rodape = r.Estado == EstadoReputacao.LimiteAtingido ? "O VirusTotal só deixa consultar um tanto por dia. O resto ele confere amanhã." : null;
                return;
            }

            var sha = duvidas[i];
            _ultimo = _ultimo with
            {
                Abertos = Reordenar(_ultimo.Abertos.Select(l => string.Equals(l.Sha256, sha, StringComparison.OrdinalIgnoreCase) ? mudar(l) : l)),
                Inicio = Reordenar(_ultimo.Inicio.Select(l => string.Equals(l.Sha256, sha, StringComparison.OrdinalIgnoreCase) ? mudar(l) : l)),
            };
            foreach (var vm in Linhas.Where(v => string.Equals(v.Linha.Sha256, sha, StringComparison.OrdinalIgnoreCase)))
            {
                vm.Linha = mudar(vm.Linha);
                if (vm.Linha.Selo == SeloPrograma.Virus)
                {
                    RegistroApp.Aviso($"Programas no PC: o VirusTotal acusa {vm.Linha.Nome} ({vm.Linha.Frase})");
                }
            }
        }

        Rodape = VendoAbertos && _ultimo.NaoDeuParaVer > 0 ? $"{_ultimo.NaoDeuParaVer} programas não deixaram ver de onde abriram." : null;
    }

    private static List<LinhaPrograma> Reordenar(IEnumerable<LinhaPrograma> l) => [.. l.OrderBy(x => x.Selo).ThenByDescending(x => x.Cpu)];

    [RelayCommand]
    private void AlternarWindows() => WindowsAbertos = !WindowsAbertos;

    [RelayCommand]
    private static void AlternarPorque(LinhaProgramaVM? l)
    {
        if (l is not null)
        {
            l.PorqueAberto = !l.PorqueAberto;
        }
    }

    [RelayCommand]
    private void Voltar() => main.IrPara(main.Protecao);

    [RelayCommand]
    private async Task Fechar(LinhaProgramaVM? l)
    {
        if (l?.Linha.Caminho is not { } caminho || l.Ocupado)
        {
            return;
        }

        var extra = l.Linha.NomeDoWindows ? "\n\nO nome é de um programa do Windows, mas este está fora da pasta do Windows. Fechar não desliga o PC." : string.Empty;
        if (!Confirmar($"Fechar \"{l.Nome}\"?{extra}\n\nSe for um programa seu, o que não estiver salvo nele se perde."))
        {
            return;
        }

        l.Ocupado = true;
        try
        {
            var r = await Task.Run(() => AcoesProgramas.Fechar(l.Linha.Pids, caminho));
            l.Aviso = r switch
            {
                ResultadoFechar.SemPermissao => "O Windows não deixou fechar este programa.",
                ResultadoFechar.JaFechou => "Este programa já fechou.",
                ResultadoFechar.Falhou => "Não deu para fechar.",
                _ => null,
            };
            if (r is ResultadoFechar.Fechado or ResultadoFechar.JaFechou)
            {
                await S.RegistrarAsync(TipoRegistro.Varredura, "Programa fechado (Programas no PC)", l.Linha.Nome, "Concluída", new() { ["caminho"] = caminho });
                Linhas.Remove(l);
                DesfazerTexto = $"\"{l.Linha.Nome}\" foi fechado.";
                _desfazer = null;
                OnPropertyChanged(nameof(PodeDesfazer));
            }
        }
        finally
        {
            l.Ocupado = false;
        }
    }

    [RelayCommand]
    private async Task TirarDaInicializacao(LinhaProgramaVM? l)
    {
        if (l?.Linha.Inicializacao is not { } item || l.Ocupado)
        {
            return;
        }

        var aviso = l.Linha.AntiTrapacaDe is { } jogo
            ? $"\n\nAtenção: isto é um antitrapaça. Sem ele abrindo com o Windows, {jogo} não abre."
            : string.Empty;
        if (!Confirmar($"Tirar \"{l.Linha.Nome}\" da inicialização?\n\nO programa continua instalado, só não abre mais sozinho quando o Windows liga. Dá para desfazer.{aviso}",
                icone: aviso.Length > 0 ? MessageBoxImage.Warning : MessageBoxImage.Question))
        {
            return;
        }

        l.Ocupado = true;
        try
        {
            var (feito, erro) = await Task.Run(() => AcoesProgramas.Tirar(item, S.PastaInicializacaoGuardada));
            if (feito is null)
            {
                l.Aviso = erro;
                return;
            }

            await S.DiarioInicializacao.AdicionarAsync(feito);
            await S.RegistrarAsync(TipoRegistro.Varredura, "Tirado da inicialização (Programas no PC)", l.Linha.Nome, "Concluída", new() { ["origem"] = item.Origem });
            var indice = Linhas.IndexOf(l);
            Linhas.Remove(l);
            DesfazerTexto = $"\"{l.Linha.Nome}\" não abre mais com o Windows.";
            _desfazer = async () =>
            {
                var e = await Task.Run(() => AcoesProgramas.Devolver(feito));
                if (e is null)
                {
                    await S.DiarioInicializacao.RemoverAsync(feito.Id);
                    Linhas.Insert(Math.Min(Math.Max(indice, 0), Linhas.Count), l);
                    RegistroApp.Info($"Devolvido à inicialização: {l.Linha.Nome}");
                }

                return e;
            };
            OnPropertyChanged(nameof(PodeDesfazer));
        }
        finally
        {
            l.Ocupado = false;
        }
    }

    [RelayCommand]
    private async Task Ignorar(LinhaProgramaVM? l)
    {
        if (l is null)
        {
            return;
        }

        if (l.EhVirus && !Confirmar($"Ignorar um vírus conhecido?\n\n\"{l.Linha.Nome}\" está na lista de vírus. Ignorando, o app não avisa mais sobre ele, mas ele continua no PC.", icone: MessageBoxImage.Warning))
        {
            return;
        }

        var tipo = l.Aberto ? TipoAlvo.ProgramaAberto : TipoAlvo.Inicializacao;
        var item = new ItemIgnorado(tipo, l.Linha.Chave, l.Linha.Nome, l.Linha.Onde, DateTimeOffset.Now);
        await S.Ignorados.AdicionarAsync(item);
        RegistroApp.Info($"Ignorado pelo usuário: {l.Linha.Nome}");
        var antes = l.Linha;
        l.Linha = antes with { Selo = SeloPrograma.Confiavel, Frase = antes.Frase + " Você mandou ignorar.", Ignorado = true };
        DesfazerTexto = $"\"{antes.Nome}\" foi ignorado.";
        _desfazer = async () =>
        {
            await S.Ignorados.RemoverAsync(item.Chave);
            l.Linha = antes;
            return null;
        };
        OnPropertyChanged(nameof(PodeDesfazer));
    }

    public bool PodeDesfazer => _desfazer is not null;

    [RelayCommand]
    private async Task Desfazer()
    {
        if (_desfazer is not { } d)
        {
            DesfazerTexto = null;
            return;
        }

        _desfazer = null;
        DesfazerTexto = await d();
        OnPropertyChanged(nameof(PodeDesfazer));
    }
}
