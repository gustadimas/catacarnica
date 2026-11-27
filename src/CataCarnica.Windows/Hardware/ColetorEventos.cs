using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.Runtime.Versioning;
using CataCarnica.Core.Diagnostics;

namespace CataCarnica.Windows.Hardware;

/// <summary>
/// Leitura limitada dos logs System e Application (usuário interativo tem leitura por padrão).
/// Consulta estruturada (QueryList) por janela de tempo; até 500 registros por log.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class ColetorEventos : IColetorEventos
{
    private const int LimitePorLog = 500;

    public Task<LeituraEventos> LerAsync(TimeSpan janela, CancellationToken ct) => Task.Run(() => Ler(janela, ct), ct);

    public static string MontarConsulta(TimeSpan janela)
    {
        var ms = ((long)janela.TotalMilliseconds).ToString(CultureInfo.InvariantCulture);
        var t = $"TimeCreated[timediff(@SystemTime) &lt;= {ms}]";
        return $"""
        <QueryList>
          <Query Id="0" Path="System">
            <Select Path="System">*[System[Provider[@Name='Microsoft-Windows-Kernel-Power'] and (EventID=41) and {t}]]</Select>
            <Select Path="System">*[System[Provider[@Name='EventLog'] and (EventID=6008) and {t}]]</Select>
            <Select Path="System">*[System[Provider[@Name='Microsoft-Windows-WHEA-Logger'] and (EventID=17 or EventID=18 or EventID=19 or EventID=47) and {t}]]</Select>
            <Select Path="System">*[System[(EventID=7 or EventID=51 or EventID=153) and {t}]]</Select>
            <Select Path="System">*[System[Provider[@Name='Ntfs' or @Name='Microsoft-Windows-Ntfs'] and (EventID=55 or EventID=98) and {t}]]</Select>
            <Select Path="System">*[System[Provider[@Name='volmgr'] and (EventID=161) and {t}]]</Select>
            <Select Path="System">*[System[Provider[@Name='Display'] and (EventID=4101) and {t}]]</Select>
            <Select Path="System">*[System[(EventID=1001) and Provider[@Name='Microsoft-Windows-WER-SystemErrorReporting' or @Name='BugCheck'] and {t}]]</Select>
          </Query>
          <Query Id="1" Path="Application">
            <Select Path="Application">*[System[Provider[@Name='Application Error' or @Name='Windows Error Reporting'] and (EventID=1000 or EventID=1001) and {t}]]</Select>
          </Query>
        </QueryList>
        """;
    }

    private static LeituraEventos Ler(TimeSpan janela, CancellationToken ct)
    {
        var eventos = new List<EventoSistema>();
        var semAcesso = new List<string>();
        try
        {
            var consulta = new EventLogQuery(null, PathType.LogName, MontarConsulta(janela)) { ReverseDirection = true };
            using var leitor = new EventLogReader(consulta);
            var porLog = new Dictionary<string, int>(StringComparer.Ordinal);
            for (var r = leitor.ReadEvent(); r is not null; r = leitor.ReadEvent())
            {
                using (r)
                {
                    if (ct.IsCancellationRequested)
                    {
                        break;
                    }

                    var log = r.LogName ?? "?";
                    porLog[log] = porLog.GetValueOrDefault(log) + 1;
                    if (porLog[log] > LimitePorLog)
                    {
                        continue;
                    }

                    string? msg;
                    try
                    {
                        msg = r.FormatDescription();
                    }
                    catch (EventLogException)
                    {
                        msg = null;
                    }

                    string? chave = null;
                    if (r.ProviderName == "Application Error" && r.Properties.Count > 0)
                    {
                        chave = r.Properties[0].Value?.ToString();
                    }

                    eventos.Add(new EventoSistema(log, r.ProviderName ?? "?", r.Id,
                        r.TimeCreated is { } tc ? new DateTimeOffset(tc) : DateTimeOffset.MinValue,
                        msg is null ? null : msg.Length > 400 ? msg[..400] + "…" : msg, chave));
                }
            }
        }
        catch (UnauthorizedAccessException)
        {
            semAcesso.Add("System/Application");
        }
        catch (EventLogException ex)
        {
            semAcesso.Add("System/Application (" + ex.Message + ")");
        }

        return new LeituraEventos(eventos, semAcesso, DateTimeOffset.Now, janela);
    }
}
