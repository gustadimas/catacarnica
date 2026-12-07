using CataCarnica.Core.Sensors;

namespace CataCarnica.Tests;

public sealed class ResumoTemperaturaTests
{
    private static LeituraSensor L(string id, string grupo, string nome, double? valor, double? max = null, TipoSensor tipo = TipoSensor.Temperatura) =>
        new(id, grupo, nome, tipo, "°C", valor, valor, max ?? valor, EstadoSensor.Ok, null, "teste", null, []);

    [Fact]
    public void Placas_de_video_e_disco_mais_quente()
    {
        var l = new[]
        {
            L("nv/0/temp", "GPU — NVIDIA GeForce RTX 4060 Ti", "Temperatura", 61.6, 70.2),
            L("nv/0/hotspot", "GPU — NVIDIA GeForce RTX 4060 Ti", "Hotspot (ponto mais quente)", 75),
            L("nv/0/uso", "GPU — NVIDIA GeForce RTX 4060 Ti", "Uso", 40, tipo: TipoSensor.Carga),
            L("amd/0/temp", "GPU — AMD Radeon(TM) Graphics", "Temperatura", 48),
            L("disco/0/temp", "Disco 0", "Temperatura", 38),
            L("disco/1/temp", "Disco 1", "Temperatura", 44, 45),
            L("acpi/x", "Zonas térmicas ACPI", "x", 27.8),
        };
        Assert.Equal("RTX 4060 Ti 62 °C (máx 70 °C) · Radeon(TM) Graphics 48 °C · disco mais quente 44 °C (máx 45 °C)", ResumoTemperatura.Linha(l));
    }

    [Fact]
    public void Nada_lido_da_nulo()
    {
        Assert.Null(ResumoTemperatura.Linha([L("nv/0/temp", "GPU — X", "Temperatura", null), L("acpi/x", "Zonas térmicas ACPI", "x", 30)]));
    }

    [Fact]
    public void Sufixo_entre_parenteses_sai_do_nome()
    {
        Assert.Equal("Intel 0 50 °C", ResumoTemperatura.Linha([L("intel/0/temp", "GPU — Intel 0 (IGCL)", "Temperatura", 50)]));
    }
}
