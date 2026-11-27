using System.Text;
using CataCarnica.Core.Common;

namespace CataCarnica.Core.Scanning.ClamAv;

public sealed record InstalacaoClamAv(string Pasta, string Clamscan, string Freshclam, string Sigtool)
{
    public static InstalacaoClamAv? DaPasta(string pasta)
    {
        if (string.IsNullOrWhiteSpace(pasta) || !Path.IsPathFullyQualified(pasta))
        {
            return null;
        }

        var ext = OperatingSystem.IsWindows() ? ".exe" : string.Empty;
        var clamscan = Path.Combine(pasta, "clamscan" + ext);
        return File.Exists(clamscan)
            ? new InstalacaoClamAv(pasta, clamscan, Path.Combine(pasta, "freshclam" + ext), Path.Combine(pasta, "sigtool" + ext))
            : null;
    }

    /// <summary>Procura nas pastas candidatas (configurada pelo usuário, registro, Program Files) na ordem dada.</summary>
    public static InstalacaoClamAv? Localizar(IEnumerable<string?> candidatas)
    {
        ArgumentNullException.ThrowIfNull(candidatas);
        foreach (var c in candidatas)
        {
            if (c is not null && DaPasta(c) is { } i)
            {
                return i;
            }
        }

        return null;
    }
}

public sealed record OpcoesClamAv(
    string PastaBase,
    string PastaTemporaria,
    bool SomenteBasesOficiais = true,
    TimeSpan? TempoLimite = null)
{
    /// <summary>Conversão opcional para caminho curto 8.3 (Windows) quando a pasta tem caracteres não ASCII.</summary>
    public Func<string, string?>? CaminhoCurto { get; init; }
}

/// <summary>
/// Adaptador do clamscan: uma invocação por tarefa com --file-list (UTF-8 sem BOM), base privada,
/// alertas de limite e criptografia ligados e nenhuma ação de remoção, cópia ou movimentação.
/// </summary>
public sealed class MotorClamAv : IMotorVarredura
{
    private readonly InstalacaoClamAv? _instalacao;
    private readonly OpcoesClamAv _opcoes;
    private readonly IExecutorProcesso _executor;
    private readonly IRelogio _relogio;
    private EstadoMotor? _ultimoEstado;

    public MotorClamAv(InstalacaoClamAv? instalacao, OpcoesClamAv opcoes, IExecutorProcesso executor, IRelogio? relogio = null)
    {
        _instalacao = instalacao;
        _opcoes = opcoes ?? throw new ArgumentNullException(nameof(opcoes));
        _executor = executor ?? throw new ArgumentNullException(nameof(executor));
        _relogio = relogio ?? RelogioSistema.Instancia;
    }

    public string Nome => "ClamAV";

    public static IReadOnlyList<string> MontarArgumentos(string pastaBase, string lista, bool somenteOficiais)
    {
        var args = new List<string>
        {
            "--database=" + pastaBase,
            "--file-list=" + lista,
            "--alert-exceeds-max=yes",
            "--alert-encrypted=yes",
            "--follow-dir-symlinks=0",
            "--follow-file-symlinks=0",
        };
        if (somenteOficiais)
        {
            args.Add("--official-db-only=yes");
        }

        return args;
    }

    public async Task<EstadoMotor> ObterEstadoAsync(CancellationToken ct)
    {
        if (_instalacao is null)
        {
            return _ultimoEstado = EstadoMotor.Indisponivel(Nome,
                "ClamAV não encontrado. Instale o pacote oficial (MSI ou ZIP) e indique a pasta em Configurações.");
        }

        var versao = await _executor.ExecutarAsync(new PedidoProcesso(_instalacao.Clamscan, ["--version"], TimeSpan.FromSeconds(30)), ct);
        var lida = versao.Fim == FimProcesso.Encerrou ? LeitorVersaoClamAv.LerVersao(versao.LinhasSaida.Count > 0 ? versao.LinhasSaida[0] : null) : null;
        if (lida is null)
        {
            return _ultimoEstado = EstadoMotor.Indisponivel(Nome,
                "Não foi possível confirmar a versão do clamscan: " + (versao.MensagemFalha ?? string.Join(" ", versao.LinhasErro.Take(3))));
        }

        var bases = Directory.Exists(_opcoes.PastaBase)
            ? Directory.EnumerateFiles(_opcoes.PastaBase, "daily.c?d").ToList()
            : [];
        if (bases.Count == 0)
        {
            return _ultimoEstado = new EstadoMotor(Nome, false, lida.Motor.ToString(), null, null, EstadoBase.Ausente,
                "Base de assinaturas ausente. Use \"Atualizar base (freshclam)\" uma vez para baixar a base oficial.");
        }

        InfoSigtool? melhor = null;
        if (File.Exists(_instalacao.Sigtool))
        {
            foreach (var b in bases)
            {
                var r = await _executor.ExecutarAsync(new PedidoProcesso(_instalacao.Sigtool, ["--info=" + b], TimeSpan.FromSeconds(60)), ct);
                if (r.Fim != FimProcesso.Encerrou)
                {
                    continue;
                }

                var info = LeitorVersaoClamAv.LerSigtool(r.LinhasSaida);
                if (info.Versao is not null && (melhor?.Versao is null || info.Versao > melhor.Versao))
                {
                    melhor = info;
                }
            }
        }

        var estadoBase = LeitorVersaoClamAv.AvaliarIdade(melhor?.Construcao, _relogio.Agora);
        var aviso = lida.AvisoSuporte(_relogio.Agora);
        var msg = estadoBase switch
        {
            EstadoBase.Atualizada => "Base atualizada.",
            EstadoBase.Aviso => "Base com mais de 2 dias. Considere atualizar.",
            EstadoBase.Desatualizada => "Base desatualizada (mais de 7 dias). A varredura funciona, mas detecta menos.",
            _ => "Idade da base não verificada.",
        };
        return _ultimoEstado = new EstadoMotor(Nome, true, lida.Motor.ToString(), melhor?.Versao?.ToString(System.Globalization.CultureInfo.InvariantCulture),
            melhor?.Construcao, estadoBase, aviso is null ? msg : msg + " " + aviso);
    }

    public async Task<ResultadoMotor> VarrerAsync(IReadOnlyList<string> arquivos, IProgress<ResultadoItem>? progresso, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(arquivos);
        var estado = _ultimoEstado ?? await ObterEstadoAsync(ct);
        if (_instalacao is null || !estado.Disponivel)
        {
            return new ResultadoMotor([], false, true, estado.Mensagem, null, []);
        }

        if (arquivos.Count == 0)
        {
            return new ResultadoMotor([], false, true, null, null, []);
        }

        Directory.CreateDirectory(_opcoes.PastaTemporaria);
        var pastaBase = CaminhoAscii(_opcoes.PastaBase);
        var lista = Path.Combine(_opcoes.PastaTemporaria, $"lista-{Guid.NewGuid():N}.txt");
        var listaArg = CaminhoAscii(_opcoes.PastaTemporaria) is { } tmpAscii ? Path.Combine(tmpAscii, Path.GetFileName(lista)) : null;
        if (pastaBase is null || listaArg is null)
        {
            return new ResultadoMotor([], false, true,
                "A pasta de dados do app tem caracteres fora do ASCII e não há caminho curto disponível; o clamscan não recebe esse caminho pela linha de comando.", null, []);
        }

        await File.WriteAllLinesAsync(lista, arquivos, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), ct);
        var enviados = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in arquivos)
        {
            enviados.TryAdd(Normalizar(a), a);
        }

        var porItem = new Dictionary<string, ResultadoItem>(StringComparer.OrdinalIgnoreCase);
        var naoReconhecidas = new List<string>();
        var sincronia = new object();

        void Processar(string linha)
        {
            var l = AnalisadorSaidaClamscan.Interpretar(linha);
            if (l.Caminho is null)
            {
                if ((l.Tipo is TipoLinhaClamscan.NaoReconhecida or TipoLinhaClamscan.AvisoLib) && !string.IsNullOrWhiteSpace(linha))
                {
                    lock (sincronia)
                    {
                        naoReconhecidas.Add(linha);
                    }
                }

                return;
            }

            if (!enviados.TryGetValue(Normalizar(l.Caminho), out var original))
            {
                lock (sincronia)
                {
                    naoReconhecidas.Add(linha);
                }

                return;
            }

            var item = Mapear(l, original);
            lock (sincronia)
            {
                if (porItem.TryGetValue(original, out var anterior) && Gravidade(anterior.Estado) >= Gravidade(item.Estado))
                {
                    return;
                }

                porItem[original] = item;
            }

            progresso?.Report(item);
        }

        ResultadoProcesso r;
        try
        {
            r = await _executor.ExecutarAsync(
                new PedidoProcesso(_instalacao.Clamscan, MontarArgumentos(pastaBase, listaArg, _opcoes.SomenteBasesOficiais),
                    _opcoes.TempoLimite ?? TimeSpan.FromHours(6), _opcoes.PastaTemporaria)
                {
                    AoLerLinhaSaida = Processar,
                    AoLerLinhaErro = Processar,
                },
                ct);
        }
        finally
        {
            try
            {
                File.Delete(lista);
            }
            catch (IOException)
            {
            }
        }

        var cancelado = r.Fim == FimProcesso.Cancelado;
        string? falhaGlobal = r.Fim switch
        {
            FimProcesso.FalhaAoIniciar => r.MensagemFalha ?? "Falha ao iniciar o clamscan.",
            FimProcesso.TempoEsgotado => "Tempo-limite da varredura esgotado.",
            _ => null,
        };
        if (falhaGlobal is null && r.CodigoSaida == 2 && porItem.Count == 0)
        {
            falhaGlobal = "O clamscan encerrou com erro (código 2) sem resultado por arquivo: "
                + string.Join(" | ", r.LinhasErro.Where(e => !string.IsNullOrWhiteSpace(e)).Take(3));
        }

        if (falhaGlobal is null && r.CodigoSaida is { } cod && cod is not (0 or 1 or 2))
        {
            falhaGlobal = $"Código de saída inesperado do clamscan: {cod}.";
        }

        var resumo = AnalisadorSaidaClamscan.LerResumo(r.LinhasSaida);
        var itens = new List<ResultadoItem>(arquivos.Count);
        foreach (var a in arquivos)
        {
            if (porItem.TryGetValue(a, out var it))
            {
                itens.Add(it);
            }
            else
            {
                var motivo = cancelado ? "Não verificado: varredura cancelada"
                    : falhaGlobal is not null ? "Não verificado: " + falhaGlobal
                    : "O motor não reportou resultado para este item";
                itens.Add(Item(a, cancelado ? EstadoItem.Ignorado : EstadoItem.Inconclusivo, motivo));
            }
        }

        var deteccoesPorItem = itens.Count(i => i.Assinatura is not null);
        if (resumo?.ArquivosInfectados is { } inf && inf != deteccoesPorItem)
        {
            naoReconhecidas.Add($"Resumo do motor informa {inf} infectados; conferir itens inconclusivos.");
        }

        return new ResultadoMotor(itens, cancelado, r.ProcessoConfirmadoEncerrado, falhaGlobal, r.CodigoSaida, naoReconhecidas);

        ResultadoItem Item(string caminho, EstadoItem e, string? motivo = null, string? assinatura = null) =>
            new(caminho, e, Nome, estado.Versao, estado.VersaoBase, _relogio.Agora, motivo, assinatura);

        ResultadoItem Mapear(LinhaClamscan l, string caminho) => l.Tipo switch
        {
            TipoLinhaClamscan.Ok => Item(caminho, EstadoItem.SemDeteccaoLocal),
            TipoLinhaClamscan.Vazio => Item(caminho, EstadoItem.SemDeteccaoLocal, "Arquivo vazio"),
            TipoLinhaClamscan.Encontrado => AnalisadorSaidaClamscan.Classificar(l.Assinatura!) switch
            {
                ClasseAssinatura.LimiteExcedido => Item(caminho, EstadoItem.Inconclusivo, "Não verificado por completo: limite do motor excedido", l.Assinatura),
                ClasseAssinatura.Criptografado => Item(caminho, EstadoItem.Inconclusivo, "Conteúdo criptografado não verificado", l.Assinatura),
                ClasseAssinatura.Suspeita => Item(caminho, EstadoItem.DeteccaoLocal, "Alerta heurístico", l.Assinatura),
                ClasseAssinatura.Teste => Item(caminho, EstadoItem.DeteccaoLocal, "Assinatura não oficial/teste", l.Assinatura),
                _ => Item(caminho, EstadoItem.DeteccaoLocal, null, l.Assinatura),
            },
            TipoLinhaClamscan.Erro => Item(caminho, EstadoItem.Falha, l.Mensagem),
            TipoLinhaClamscan.NaoAbriu => Item(caminho, EstadoItem.Falha, "Não foi possível abrir: " + l.Mensagem),
            TipoLinhaClamscan.NaoSuportado => Item(caminho, EstadoItem.Inconclusivo, l.Mensagem),
            TipoLinhaClamscan.Excluido => Item(caminho, EstadoItem.Ignorado, l.Mensagem),
            _ => Item(caminho, EstadoItem.Inconclusivo, l.Mensagem),
        };
    }

    private static int Gravidade(EstadoItem e) => e switch
    {
        EstadoItem.DeteccaoLocal => 4,
        EstadoItem.Falha => 3,
        EstadoItem.Inconclusivo => 2,
        EstadoItem.Ignorado => 1,
        _ => 0,
    };

    internal static string Normalizar(string caminho)
    {
        var c = caminho.Trim();
        if (c.StartsWith(@"\\?\UNC\", StringComparison.Ordinal))
        {
            c = @"\\" + c[8..];
        }
        else if (c.StartsWith(@"\\?\", StringComparison.Ordinal))
        {
            c = c[4..];
        }

        return OperatingSystem.IsWindows() ? c.Replace('/', '\\') : c;
    }

    private string? CaminhoAscii(string caminho)
    {
        if (caminho.All(ch => ch < 128))
        {
            return caminho;
        }

        return _opcoes.CaminhoCurto?.Invoke(caminho) is { } curto && curto.All(ch => ch < 128) ? curto : null;
    }
}
