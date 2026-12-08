using CataCarnica.Core.Common;
using CataCarnica.Core.Diagnostics;
using CataCarnica.Core.Hardware;

namespace CataCarnica.App;

/// <summary>Dados sintéticos do modo de demonstração (--demo). Sempre acompanhados de aviso visível.</summary>
internal static class Demonstracao
{
    private const string Origem = "DEMONSTRAÇÃO (dados fictícios)";

    public static InventarioHardware Inventario()
    {
        var agora = DateTimeOffset.Now;
        CampoHardware C(string r, string v) => new(r, v, Origem, agora);
        return new InventarioHardware(
        [
            new SecaoHardware("Sistema", [C("Windows", "Windows 11 Pro"), C("Versão", "25H2 (build 26200.1)"), C("Arquitetura", "64 bits")]),
            new SecaoHardware("CPU", [C("Modelo", "Processador Exemplo 8 núcleos"), C("Núcleos / threads", "8 / 16"),
                new CampoHardware("Temperatura", null, "—", agora, Disponibilidade.NaoSuportado, "precisa de um driver que o app não instala")]),
            new SecaoHardware("GPU", [C("GPU 0 · Nome", "GPU Exemplo"), C("GPU 0 · Memória dedicada", "12 GiB")]),
            new SecaoHardware("Memória RAM", [C("Total instalado", "32 GiB"), C("Slot DIMM 1", "16 GiB DDR5 · 6000 MT/s")]),
            new SecaoHardware("Armazenamento", [C("SSD Exemplo", "SSD · NVMe · 1 TiB · saúde: Saudável"),
                new CampoHardware("SSD Exemplo · temperatura / desgaste", null, "Storage", agora, Disponibilidade.AcessoInsuficiente, "exige administrador")]),
        ],
        new VersaoWindows("Windows 11 Pro", "25H2", 26200, 1, "Professional", "64 bits"),
        [new GpuInfo("GPU Exemplo", "32.0.0.1", DateTime.Today.AddMonths(-2), 12L << 30, 16L << 30, false, "DXGI")],
        [new DiscoFisicoInfo("SSD Exemplo", "SSD", "NVMe", 1L << 40, "Saudável", null, null, "exige administrador")],
        ["Modo de demonstração: nenhum dado real foi lido."], agora);
    }

    public static LeituraEventos Eventos()
    {
        var agora = DateTimeOffset.Now;
        return new LeituraEventos(
        [
            new EventoSistema("System", "Microsoft-Windows-Kernel-Power", 41, agora.AddDays(-2), "Exemplo", null),
            new EventoSistema("Application", "Application Error", 1000, agora.AddHours(-5), "Exemplo", "jogo-exemplo.exe"),
        ], [], agora, TimeSpan.FromDays(7));
    }
}
