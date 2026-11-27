using System.Management;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using CataCarnica.Core.Common;
using CataCarnica.Core.Scanning;
using CataCarnica.Core.Scanning.Defender;

namespace CataCarnica.Windows.Seguranca;

/// <summary>Lê MSFT_MpComputerStatus e SecurityCenter2 por WMI, sem PowerShell e sem elevação.</summary>
[SupportedOSPlatform("windows")]
public static class LeitorDefender
{
    private static readonly System.Management.EnumerationOptions Opcoes = new() { Timeout = TimeSpan.FromSeconds(10), ReturnImmediately = false };

    public static Task<LeituraDefender> LerAsync(CancellationToken ct) => Task.Run(Ler, ct);

    public static LeituraDefender Ler()
    {
        var mp = LocalizarMpCmdRun();
        var avs = ListarAntivirus();
        try
        {
            using var s = new ManagementObjectSearcher(new ManagementScope(@"\\.\root\Microsoft\Windows\Defender"),
                new ObjectQuery("SELECT AMRunningMode, AMServiceEnabled, AntivirusEnabled, RealTimeProtectionEnabled, AntivirusSignatureVersion, AntivirusSignatureLastUpdated, AntivirusSignatureAge, DefenderSignaturesOutOfDate FROM MSFT_MpComputerStatus"),
                Opcoes);
            using var col = s.Get();
            foreach (ManagementObject o in col)
            {
                using (o)
                {
                    return new LeituraDefender(null,
                        Texto(o, "AMRunningMode"), Bool(o, "AMServiceEnabled"), Bool(o, "AntivirusEnabled"), Bool(o, "RealTimeProtectionEnabled"),
                        Texto(o, "AntivirusSignatureVersion"), Data(o, "AntivirusSignatureLastUpdated"), Uint(o, "AntivirusSignatureAge"),
                        Bool(o, "DefenderSignaturesOutOfDate"), mp is not null, avs);
                }
            }

            return LeituraDefender.ComErro(InterpretadorDefender.WbemInvalidClass, mp is not null) with { AntivirusRegistrados = avs };
        }
        catch (ManagementException ex)
        {
            return LeituraDefender.ComErro((int)ex.ErrorCode, mp is not null) with { AntivirusRegistrados = avs };
        }
        catch (COMException ex)
        {
            return LeituraDefender.ComErro(ex.HResult, mp is not null) with { AntivirusRegistrados = avs };
        }
        catch (UnauthorizedAccessException)
        {
            return LeituraDefender.ComErro(InterpretadorDefender.EAccessDenied, mp is not null) with { AntivirusRegistrados = avs };
        }
    }

    public static IReadOnlyList<string> ListarAntivirus()
    {
        try
        {
            using var s = new ManagementObjectSearcher(new ManagementScope(@"\\.\root\SecurityCenter2"),
                new ObjectQuery("SELECT displayName, productState FROM AntiVirusProduct"), Opcoes);
            using var col = s.Get();
            var lista = new List<string>();
            foreach (ManagementObject o in col)
            {
                using (o)
                {
                    var nome = Texto(o, "displayName") ?? "?";
                    var estado = Uint(o, "productState");
                    if (estado is { } st)
                    {
                        var (ligado, emDia) = InterpretadorDefender.DecodificarProductState(st);
                        nome += ligado ? " (ligado" : " (desligado";
                        nome += emDia ? ", em dia)" : ", desatualizado)";
                    }

                    lista.Add(nome);
                }
            }

            return lista;
        }
        catch (Exception ex) when (ex is ManagementException or COMException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>Platform\&lt;versão&gt;\MpCmdRun.exe mais recente; depois Program Files.</summary>
    public static string? LocalizarMpCmdRun()
    {
        var plataforma = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Microsoft", "Windows Defender", "Platform");
        try
        {
            if (Directory.Exists(plataforma))
            {
                var melhor = Directory.EnumerateDirectories(plataforma)
                    .Select(d => (Dir: d, Ver: Version.TryParse(Path.GetFileName(d).Split('-')[0], out var v) ? v : null))
                    .Where(x => x.Ver is not null && File.Exists(Path.Combine(x.Dir, "MpCmdRun.exe")))
                    .OrderByDescending(x => x.Ver)
                    .FirstOrDefault();
                if (melhor.Dir is not null)
                {
                    return Path.Combine(melhor.Dir, "MpCmdRun.exe");
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        var pf = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Windows Defender", "MpCmdRun.exe");
        return File.Exists(pf) ? pf : null;
    }

    private static string? Texto(ManagementBaseObject o, string p) => Prop(o, p)?.ToString();

    private static bool? Bool(ManagementBaseObject o, string p) => Prop(o, p) is bool b ? b : null;

    private static uint? Uint(ManagementBaseObject o, string p) => Prop(o, p) switch
    {
        uint u => u,
        int i when i >= 0 => (uint)i,
        ushort s => s,
        _ => null,
    };

    private static DateTimeOffset? Data(ManagementBaseObject o, string p)
    {
        if (Prop(o, p) is not string s || string.IsNullOrWhiteSpace(s))
        {
            return null;
        }

        try
        {
            return new DateTimeOffset(ManagementDateTimeConverter.ToDateTime(s));
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    internal static object? Prop(ManagementBaseObject o, string p)
    {
        try
        {
            return o.Properties[p]?.Value;
        }
        catch (ManagementException)
        {
            return null;
        }
    }
}

/// <summary>
/// Segunda opinião opcional e serial com MpCmdRun -Scan -ScanType 3 -File -DisableRemediation -ReturnHR.
/// Nenhuma remediação iniciada por este app. Cancelar encerra o processo; a parada do motor pode não ser confirmável.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class MotorDefender(string mpCmdRun, IExecutorProcesso executor) : IMotorVarredura
{
    public string Nome => "Microsoft Defender (MpCmdRun)";

    public async Task<EstadoMotor> ObterEstadoAsync(CancellationToken ct)
    {
        var e = InterpretadorDefender.Interpretar(await LeitorDefender.LerAsync(ct));
        return e.SegundaOpiniaoDisponivel
            ? new EstadoMotor(Nome, true, null, e.VersaoAssinaturas, e.AssinaturasAtualizadasEm, e.AssinaturasVelhas ? EstadoBase.Desatualizada : EstadoBase.Atualizada, e.Detalhe)
            : EstadoMotor.Indisponivel(Nome, e.Titulo + ". " + e.Detalhe);
    }

    public async Task<ResultadoMotor> VarrerAsync(IReadOnlyList<string> arquivos, IProgress<ResultadoItem>? progresso, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(arquivos);
        var itens = new List<ResultadoItem>();
        var parado = true;
        foreach (var a in arquivos)
        {
            if (ct.IsCancellationRequested)
            {
                itens.Add(new ResultadoItem(a, EstadoItem.Ignorado, Nome, null, null, DateTimeOffset.Now, "Não verificado: cancelado"));
                continue;
            }

            var r = await executor.ExecutarAsync(new PedidoProcesso(mpCmdRun, ["-Scan", "-ScanType", "3", "-File", a, "-DisableRemediation", "-ReturnHR"], TimeSpan.FromMinutes(30)), ct);
            if (r.Fim == FimProcesso.Cancelado)
            {
                parado = r.ProcessoConfirmadoEncerrado;
                itens.Add(new ResultadoItem(a, EstadoItem.Ignorado, Nome, null, null, DateTimeOffset.Now,
                    "Cancelado: o processo do app foi encerrado; o Defender pode concluir a análise internamente."));
                continue;
            }

            var l = AnalisadorMpCmdRun.Interpretar(r.CodigoSaida, r.LinhasSaida.Concat(r.LinhasErro));
            var item = l.Resultado switch
            {
                ResultadoMpCmdRun.AmeacaEncontrada => new ResultadoItem(a, EstadoItem.DeteccaoLocal, Nome, null, null, DateTimeOffset.Now, l.Detalhe, string.Join(", ", l.Ameacas)),
                ResultadoMpCmdRun.SemAmeacas => new ResultadoItem(a, EstadoItem.SemDeteccaoLocal, Nome, null, null, DateTimeOffset.Now),
                ResultadoMpCmdRun.AcessoInsuficiente => new ResultadoItem(a, EstadoItem.Falha, Nome, null, null, DateTimeOffset.Now, l.Detalhe),
                _ => new ResultadoItem(a, EstadoItem.Inconclusivo, Nome, null, null, DateTimeOffset.Now, l.Detalhe),
            };
            itens.Add(item);
            progresso?.Report(item);
        }

        return new ResultadoMotor(itens, ct.IsCancellationRequested, parado, null, null, []);
    }
}
