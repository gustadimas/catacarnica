using System.Management;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace CataCarnica.Windows.Sistema;

public enum ResultadoPontoRestauracao
{
    Criado,
    PrecisaAdmin,
    ProtecaoDesligada,
    Falhou,
}

/// <summary>
/// Ponto de restauração do Windows (WMI root\default:SystemRestore.CreateRestorePoint, tipo MODIFY_SETTINGS).
/// O Windows cria no máximo um por dia por padrão; nesse caso ele responde sucesso e reaproveita o último.
/// </summary>
[SupportedOSPlatform("windows")]
public static class PontoRestauracao
{
    private const uint ModificarConfiguracoes = 12;
    private const uint InicioMudanca = 100;

    public static Task<ResultadoPontoRestauracao> CriarAsync(string descricao, CancellationToken ct) =>
        Task.Run(() => Criar(descricao), ct);

    private static ResultadoPontoRestauracao Criar(string descricao)
    {
        if (!AbridorWindows.EhAdministrador())
        {
            return ResultadoPontoRestauracao.PrecisaAdmin;
        }

        try
        {
            using var classe = new ManagementClass(new ManagementScope(@"\\.\root\default"), new ManagementPath("SystemRestore"), null);
            using var entrada = classe.GetMethodParameters("CreateRestorePoint");
            entrada["Description"] = descricao;
            entrada["RestorePointType"] = ModificarConfiguracoes;
            entrada["EventType"] = InicioMudanca;
            using var saida = classe.InvokeMethod("CreateRestorePoint", entrada, null);
            var codigo = Convert.ToUInt32(saida?["ReturnValue"] ?? 1u, System.Globalization.CultureInfo.InvariantCulture);
            return codigo == 0 ? ResultadoPontoRestauracao.Criado : ResultadoPontoRestauracao.ProtecaoDesligada;
        }
        catch (ManagementException ex) when (ex.ErrorCode == ManagementStatus.AccessDenied)
        {
            return ResultadoPontoRestauracao.PrecisaAdmin;
        }
        catch (Exception ex) when (ex is ManagementException or COMException or UnauthorizedAccessException or InvalidCastException or FormatException)
        {
            return ResultadoPontoRestauracao.Falhou;
        }
    }
}
