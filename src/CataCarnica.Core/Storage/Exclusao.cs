using CataCarnica.Core.Common;

namespace CataCarnica.Core.Storage;

public enum ModoExclusao
{
    Lixeira,
    Permanente,
}

public enum ResultadoExclusaoItem
{
    EnviadoParaLixeira,
    ExcluidoPermanentemente,
    ExcluidoPermanentementeInesperado,
    Ignorado,
    Cancelado,
    Falha,
    MudouDesdeAnalise,
}

public sealed record AlvoExclusao(string Caminho, bool EhPasta, long TamanhoEstimado, IdentidadeArquivo? Identidade, Recomendacao Recomendacao);

public sealed record ItemBloqueado(string Caminho, string Motivo);

public sealed record PreviaExclusao(
    ModoExclusao Modo,
    IReadOnlyList<AlvoExclusao> Alvos,
    IReadOnlyList<ItemBloqueado> Bloqueados,
    long BytesEstimados,
    IReadOnlyList<string> Volumes,
    string Consequencia);

public sealed record RegistroExclusao(string Caminho, ResultadoExclusaoItem Resultado, long Bytes, string? Detalhe);

public sealed record RelatorioExclusao(
    ModoExclusao Modo,
    IReadOnlyList<RegistroExclusao> Itens,
    IReadOnlyDictionary<string, long?> LivreAntes,
    IReadOnlyDictionary<string, long?> LivreDepois,
    DateTimeOffset Em)
{
    public long BytesParaLixeira => Itens.Where(i => i.Resultado == ResultadoExclusaoItem.EnviadoParaLixeira).Sum(i => i.Bytes);

    public long BytesExcluidos => Itens.Where(i => i.Resultado is ResultadoExclusaoItem.ExcluidoPermanentemente or ResultadoExclusaoItem.ExcluidoPermanentementeInesperado).Sum(i => i.Bytes);

    public long? SaldoMedido(string volume) =>
        LivreDepois.GetValueOrDefault(volume) - LivreAntes.GetValueOrDefault(volume);

    public bool HouveExclusaoPermanenteInesperada => Itens.Any(i => i.Resultado == ResultadoExclusaoItem.ExcluidoPermanentementeInesperado);
}

/// <summary>Envio à Lixeira (IFileOperation no Windows). Valida o resultado por item.</summary>
public interface IReciclagem
{
    /// <summary>Indica se o volume aceita Lixeira com segurança (local, fixo, NTFS/ReFS, Lixeira ativa) e por quê.</summary>
    (bool Elegivel, string Motivo) VolumeElegivel(string raizVolume);

    Task<IReadOnlyList<RegistroExclusao>> EnviarAsync(IReadOnlyList<AlvoExclusao> alvos, CancellationToken ct);
}

/// <summary>
/// Monta a prévia: seleção vazia por padrão, pai e filho contados uma vez, Protegido e "Gerenciar no app"
/// bloqueados, placeholders de nuvem bloqueados. Nunca seleciona nada sozinho.
/// </summary>
public static class PlanejadorExclusao
{
    public const int LimiteItensPorLote = 500;

    public static PreviaExclusao Planejar(ModoExclusao modo, IEnumerable<AlvoExclusao> selecionados, Func<string, (bool, string)>? elegibilidadeLixeira = null)
    {
        ArgumentNullException.ThrowIfNull(selecionados);
        var lista = selecionados
            .GroupBy(s => s.Caminho.TrimEnd('\\', '/'), StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .OrderBy(s => s.Caminho.Length)
            .ToList();
        var alvos = new List<AlvoExclusao>();
        var bloqueados = new List<ItemBloqueado>();
        foreach (var s in lista)
        {
            if (alvos.Any(a => a.EhPasta && ClassificadorLimpeza.Sob(s.Caminho, a.Caminho)))
            {
                bloqueados.Add(new(s.Caminho, "Já incluído pela pasta selecionada (contado uma vez)."));
                continue;
            }

            if (!s.Recomendacao.PermiteExclusao)
            {
                bloqueados.Add(new(s.Caminho, $"{Recomendacao.Rotulo(s.Recomendacao.Categoria)}: {s.Recomendacao.Regra}." +
                    (s.Recomendacao.RotaOficial is { } r ? " Rota: " + r : string.Empty)));
                continue;
            }

            if (s.Identidade is { } id && AtributosArquivo.EhPlaceholderNuvem(id.Atributos))
            {
                bloqueados.Add(new(s.Caminho, "Arquivo na nuvem: excluir aqui apagaria na nuvem."));
                continue;
            }

            if (modo == ModoExclusao.Lixeira && elegibilidadeLixeira is not null)
            {
                var raiz = Path.GetPathRoot(s.Caminho) ?? s.Caminho;
                var (ok, motivo) = elegibilidadeLixeira(raiz);
                if (!ok)
                {
                    bloqueados.Add(new(s.Caminho, "Lixeira indisponível neste volume: " + motivo));
                    continue;
                }
            }

            if (alvos.Count >= LimiteItensPorLote)
            {
                bloqueados.Add(new(s.Caminho, $"Lote limitado a {LimiteItensPorLote} itens."));
                continue;
            }

            alvos.Add(s);
        }

        var volumes = alvos.Select(a => Path.GetPathRoot(a.Caminho) ?? "?").Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var bytes = alvos.Sum(a => a.TamanhoEstimado);
        var consequencia = modo == ModoExclusao.Lixeira
            ? $"{alvos.Count} itens ({Formatos.Bytes(bytes)} estimados) irão para a Lixeira. Eles continuam ocupando o mesmo disco até a Lixeira ser esvaziada e podem ser restaurados por ela."
            : $"{alvos.Count} itens ({Formatos.Bytes(bytes)} estimados) serão EXCLUÍDOS DEFINITIVAMENTE, sem passar pela Lixeira. Não há como desfazer por este aplicativo.";
        return new PreviaExclusao(modo, alvos, bloqueados, bytes, volumes, consequencia);
    }
}

/// <summary>
/// Executa a exclusão confirmada: revalida identidade logo antes de agir, registra resultado por item,
/// mede espaço livre antes e depois por volume. Itens alterados são preservados.
/// </summary>
public sealed class ServicoLimpeza
{
    private readonly IEnumeradorDisco _identidades;
    private readonly IVolumes _volumes;
    private readonly IReciclagem? _reciclagem;

    public ServicoLimpeza(IEnumeradorDisco identidades, IVolumes volumes, IReciclagem? reciclagem)
    {
        _identidades = identidades ?? throw new ArgumentNullException(nameof(identidades));
        _volumes = volumes ?? throw new ArgumentNullException(nameof(volumes));
        _reciclagem = reciclagem;
    }

    public async Task<RelatorioExclusao> ExecutarAsync(PreviaExclusao previa, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(previa);
        var antes = previa.Volumes.ToDictionary(v => v, v => _volumes.Ler(v)?.LivreTotal, StringComparer.OrdinalIgnoreCase);
        var registros = new List<RegistroExclusao>();
        var validos = new List<AlvoExclusao>();
        foreach (var a in previa.Alvos)
        {
            if (ct.IsCancellationRequested)
            {
                registros.Add(new(a.Caminho, ResultadoExclusaoItem.Cancelado, 0, "Cancelado antes de agir; o item foi preservado."));
                continue;
            }

            var atual = _identidades.LerIdentidade(a.Caminho);
            if (atual is null)
            {
                registros.Add(new(a.Caminho, ResultadoExclusaoItem.MudouDesdeAnalise, 0, "O item não existe mais."));
            }
            else if (a.Identidade is not null && !a.Identidade.Corresponde(atual, a.EhPasta))
            {
                registros.Add(new(a.Caminho, ResultadoExclusaoItem.MudouDesdeAnalise, 0, "O item mudou desde a análise. Reanalise antes de excluir."));
            }
            else if (TemAncestralLink(a.Caminho))
            {
                registros.Add(new(a.Caminho, ResultadoExclusaoItem.MudouDesdeAnalise, 0, "Um ancestral virou link ou junção; ação recusada."));
            }
            else
            {
                validos.Add(a);
            }
        }

        if (validos.Count > 0)
        {
            if (previa.Modo == ModoExclusao.Lixeira)
            {
                if (_reciclagem is null)
                {
                    registros.AddRange(validos.Select(v => new RegistroExclusao(v.Caminho, ResultadoExclusaoItem.Ignorado, 0, "Lixeira indisponível nesta plataforma.")));
                }
                else
                {
                    registros.AddRange(await _reciclagem.EnviarAsync(validos, ct));
                }
            }
            else
            {
                foreach (var v in validos)
                {
                    registros.Add(ct.IsCancellationRequested
                        ? new(v.Caminho, ResultadoExclusaoItem.Cancelado, 0, "Cancelado; o item foi preservado.")
                        : ExclusaoPermanente.Excluir(v, ct));
                }
            }
        }

        var depois = previa.Volumes.ToDictionary(v => v, v => _volumes.Ler(v)?.LivreTotal, StringComparer.OrdinalIgnoreCase);
        return new RelatorioExclusao(previa.Modo, registros, antes, depois, DateTimeOffset.Now);
    }

    private bool TemAncestralLink(string caminho)
    {
        var pai = Path.GetDirectoryName(caminho);
        var raiz = Path.GetPathRoot(caminho);
        while (pai is not null && !string.Equals(pai, raiz, StringComparison.OrdinalIgnoreCase))
        {
            var id = _identidades.LerIdentidade(pai);
            if (id is null || AtributosArquivo.EhLink(id.Atributos))
            {
                return true;
            }

            pai = Path.GetDirectoryName(pai);
        }

        return false;
    }
}

/// <summary>
/// Exclusão permanente restrita: arquivos com File.Delete e pastas vazias com Directory.Delete não recursivo,
/// em pós-ordem própria, sem seguir links. Somente-leitura, em uso e placeholders são pulados, nunca forçados.
/// </summary>
public static class ExclusaoPermanente
{
    public static RegistroExclusao Excluir(AlvoExclusao alvo, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(alvo);
        long bytes = 0;
        var falhas = new List<string>();
        try
        {
            if (!alvo.EhPasta)
            {
                var fi = new FileInfo(alvo.Caminho);
                if ((fi.Attributes & FileAttributes.ReadOnly) != 0)
                {
                    return new(alvo.Caminho, ResultadoExclusaoItem.Ignorado, 0, "Somente leitura: preservado.");
                }

                var tamanho = fi.Length;
                fi.Delete();
                return new(alvo.Caminho, ResultadoExclusaoItem.ExcluidoPermanentemente, tamanho, null);
            }

            var pilha = new Stack<(DirectoryInfo Dir, bool Expandido)>();
            pilha.Push((new DirectoryInfo(alvo.Caminho), false));
            while (pilha.Count > 0)
            {
                if (ct.IsCancellationRequested)
                {
                    falhas.Add("Cancelado no meio do lote; o restante foi preservado.");
                    break;
                }

                var (dir, expandido) = pilha.Pop();
                if (!expandido)
                {
                    pilha.Push((dir, true));
                    foreach (var filho in dir.EnumerateFileSystemInfos("*", new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false }))
                    {
                        var at = (uint)filho.Attributes;
                        if (AtributosArquivo.EhLink(at))
                        {
                            // Remove só o link, nunca o alvo.
                            TentarExcluirLink(filho, falhas);
                        }
                        else if (filho is DirectoryInfo sub)
                        {
                            pilha.Push((sub, false));
                        }
                        else if (filho is FileInfo arq)
                        {
                            if (AtributosArquivo.EhPlaceholderNuvem(at))
                            {
                                falhas.Add(arq.FullName + ": arquivo na nuvem preservado");
                            }
                            else if ((arq.Attributes & FileAttributes.ReadOnly) != 0)
                            {
                                falhas.Add(arq.FullName + ": somente leitura preservado");
                            }
                            else
                            {
                                try
                                {
                                    var t = arq.Length;
                                    arq.Delete();
                                    bytes += t;
                                }
                                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                                {
                                    falhas.Add(arq.FullName + ": " + ex.Message);
                                }
                            }
                        }
                    }
                }
                else
                {
                    try
                    {
                        dir.Delete(recursive: false);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        falhas.Add(dir.FullName + ": pasta não vazia ou em uso preservada");
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new(alvo.Caminho, ResultadoExclusaoItem.Falha, bytes, ex.Message);
        }

        return falhas.Count == 0
            ? new(alvo.Caminho, ResultadoExclusaoItem.ExcluidoPermanentemente, bytes, null)
            : new(alvo.Caminho, ResultadoExclusaoItem.Falha, bytes, $"Parcial: {falhas.Count} itens preservados. " + string.Join("; ", falhas.Take(5)));
    }

    private static void TentarExcluirLink(FileSystemInfo link, List<string> falhas)
    {
        try
        {
            if (link is DirectoryInfo d)
            {
                d.Delete(recursive: false);
            }
            else
            {
                link.Delete();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            falhas.Add(link.FullName + ": link preservado (" + ex.Message + ")");
        }
    }
}
