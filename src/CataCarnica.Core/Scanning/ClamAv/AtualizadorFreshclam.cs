using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using CataCarnica.Core.Common;

namespace CataCarnica.Core.Scanning.ClamAv;

public enum EstadoAtualizacao
{
    Atualizada,
    JaEstavaAtualizada,
    LimitadoOuBloqueado,
    EmEspera,
    BloqueadoPeloCdn,
    IntervaloMinimo,
    Falha,
    Indisponivel,
    Cancelada,
}

public sealed record ResultadoAtualizacao(EstadoAtualizacao Estado, string Mensagem, DateTimeOffset? EsperarAte = null, bool MotorDesatualizado = false);

/// <summary>
/// Executa o freshclam uma vez, a pedido, separado da varredura, com freshclam.conf próprio.
/// No máximo uma tentativa por hora; respeita cool-down do CDN; sem novas tentativas automáticas.
/// </summary>
public static partial class AtualizadorFreshclam
{
    public static readonly TimeSpan IntervaloMinimo = TimeSpan.FromHours(1);

    [GeneratedRegex(@"received error code (?<code>429|403)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex ReCodigo();

    [GeneratedRegex(@"on cool-down until after: (?<ts>\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2})", RegexOptions.CultureInvariant)]
    private static partial Regex ReCooldown();

    public static string GerarConfiguracao(string pastaBase)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Gerado pelo CataCarniça. Somente atualização sob demanda da base oficial.");
        sb.Append("DatabaseDirectory ").AppendLine(pastaBase);
        sb.AppendLine("DatabaseMirror database.clamav.net");
        return sb.ToString();
    }

    public static ResultadoAtualizacao Interpretar(int? codigoSaida, IEnumerable<string> linhas)
    {
        ArgumentNullException.ThrowIfNull(linhas);
        var lista = linhas.ToList();
        var desatualizado = lista.Any(l => l.Contains("installation is OUTDATED", StringComparison.OrdinalIgnoreCase));
        foreach (var l in lista)
        {
            var m = ReCooldown().Match(l);
            if (m.Success && DateTime.TryParseExact(m.Groups["ts"].Value, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var ate))
            {
                return new(EstadoAtualizacao.EmEspera, "O servidor de assinaturas pediu espera até " + Formatos.DataHora(new DateTimeOffset(ate)) + ".", new DateTimeOffset(ate), desatualizado);
            }
        }

        if (lista.Any(l => l.Contains("Blocked by CDN", StringComparison.OrdinalIgnoreCase)))
        {
            return new(EstadoAtualizacao.BloqueadoPeloCdn, "O CDN do ClamAV bloqueou o download (versão fora de suporte ou bloqueio de IP).", null, desatualizado);
        }

        if (lista.Select(l => ReCodigo().Match(l)).FirstOrDefault(m => m.Success) is { } c)
        {
            return new(EstadoAtualizacao.LimitadoOuBloqueado, $"O servidor respondeu {c.Groups["code"].Value}. Tente mais tarde; não há novas tentativas automáticas.", null, desatualizado);
        }

        if (codigoSaida == 0)
        {
            var nada = lista.Any(l => l.Contains("is up-to-date", StringComparison.OrdinalIgnoreCase) || l.Contains("is up to date", StringComparison.OrdinalIgnoreCase))
                && !lista.Any(l => l.Contains("updated (version", StringComparison.OrdinalIgnoreCase));
            var msg = nada ? "A base já estava atualizada." : "Base atualizada.";
            if (desatualizado)
            {
                msg += " O motor ClamAV instalado está desatualizado; atualize pelo pacote oficial.";
            }

            return new(nada ? EstadoAtualizacao.JaEstavaAtualizada : EstadoAtualizacao.Atualizada, msg, null, desatualizado);
        }

        var ultima = lista.LastOrDefault(l => l.Contains("ERROR", StringComparison.Ordinal) || l.Contains("WARNING", StringComparison.Ordinal)) ?? "sem mensagem";
        return new(EstadoAtualizacao.Falha, $"freshclam encerrou com código {codigoSaida?.ToString(CultureInfo.InvariantCulture) ?? "desconhecido"}: {ultima}", null, desatualizado);
    }

    public static async Task<ResultadoAtualizacao> AtualizarAsync(
        InstalacaoClamAv? instalacao,
        string pastaBase,
        string arquivoConfig,
        DateTimeOffset? ultimaTentativa,
        IExecutorProcesso executor,
        IRelogio relogio,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(executor);
        ArgumentNullException.ThrowIfNull(relogio);
        if (instalacao is null || !File.Exists(instalacao.Freshclam))
        {
            return new(EstadoAtualizacao.Indisponivel, "freshclam não encontrado na instalação do ClamAV.");
        }

        if (ultimaTentativa is { } u && relogio.Agora - u < IntervaloMinimo)
        {
            return new(EstadoAtualizacao.IntervaloMinimo,
                "A última tentativa foi há menos de 1 hora. Aguarde para não sobrecarregar o servidor oficial.", u + IntervaloMinimo);
        }

        Directory.CreateDirectory(pastaBase);
        Directory.CreateDirectory(Path.GetDirectoryName(arquivoConfig)!);
        await File.WriteAllTextAsync(arquivoConfig, GerarConfiguracao(pastaBase), new UTF8Encoding(false), ct);
        var r = await executor.ExecutarAsync(
            new PedidoProcesso(instalacao.Freshclam, ["--config-file=" + arquivoConfig, "--stdout"], TimeSpan.FromMinutes(20)), ct);
        return r.Fim switch
        {
            FimProcesso.Cancelado => new(EstadoAtualizacao.Cancelada, "Atualização cancelada."),
            FimProcesso.TempoEsgotado => new(EstadoAtualizacao.Falha, "Tempo-limite de 20 minutos esgotado."),
            FimProcesso.FalhaAoIniciar => new(EstadoAtualizacao.Falha, r.MensagemFalha ?? "Falha ao iniciar o freshclam."),
            _ => Interpretar(r.CodigoSaida, r.LinhasSaida.Concat(r.LinhasErro)),
        };
    }
}
