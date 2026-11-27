using CataCarnica.Core.Sensors;

namespace CataCarnica.Tests;

public class SensoresTests
{
    private sealed class ProvedorFalso(Func<int, double?> valor, bool falhar = false) : IProvedorSensores
    {
        private readonly List<SensorVivo> _s = [];
        private int _tick;
        public string Nome => "Falso";
        public TimeSpan Intervalo => TimeSpan.FromSeconds(1);
        public IReadOnlyList<SensorVivo> Sensores => _s;
        public bool Descartado { get; private set; }

        public void Inicializar() => _s.Add(new SensorVivo("f/temp", "Teste", "Temperatura", TipoSensor.Temperatura, "°C", "falso"));

        public void Atualizar()
        {
            if (falhar)
            {
                throw new InvalidOperationException("quebrou");
            }

            if (valor(_tick++) is { } v)
            {
                _s[0].Registrar(v);
            }
            else
            {
                _s[0].Marcar(EstadoSensor.NaoSuportado, "sem leitura");
            }
        }

        public void Dispose() => Descartado = true;
    }

    [Fact]
    public void Historico_circular_guarda_os_ultimos_em_ordem()
    {
        var h = new HistoricoCircular(3);
        foreach (var v in new double[] { 1, 2, 3, 4, 5 })
        {
            h.Adicionar(v);
        }

        Assert.Equal([3, 4, 5], h.Copiar());
        h.Limpar();
        Assert.Empty(h.Copiar());
    }

    [Fact]
    public void Min_max_e_ausente_nunca_vira_zero()
    {
        var s = new SensorVivo("x", "g", "n", TipoSensor.Temperatura, "°C", "o");
        Assert.Equal(EstadoSensor.Aguardando, s.Estado);
        s.Registrar(50);
        s.Registrar(40);
        s.Registrar(70);
        s.Marcar(EstadoSensor.NaoSuportado, "x");
        var f = s.Foto();
        Assert.Null(f.Valor);
        Assert.Equal(40, f.Minimo);
        Assert.Equal(70, f.Maximo);
        Assert.Equal("Não suportado", f.ValorTexto);
        Assert.Equal(3, f.Historico.Length);
        s.Registrar(double.NaN);
        Assert.Equal(EstadoSensor.Falhou, s.Estado);
    }

    [Fact]
    public void Servico_coleta_isola_falhas_e_entra_em_espera()
    {
        var agora = new DateTime(2026, 11, 26, 12, 0, 0, DateTimeKind.Utc);
        var bom = new ProvedorFalso(t => 40 + t);
        var ruim = new ProvedorFalso(_ => 0, falhar: true);
        using var svc = new ServicoSensores([bom, ruim], () => agora);
        for (var i = 0; i < 6; i++)
        {
            svc.Ciclo();
            agora = agora.AddSeconds(1);
        }

        var foto = svc.Foto();
        Assert.Equal(2, foto.Count);
        Assert.Equal(45, foto[0].Valor);
        Assert.Equal(40, foto[0].Minimo);
        Assert.Equal(EstadoSensor.Falhou, foto[1].Estado);
        Assert.Contains(svc.Diagnostico, d => d.Contains("5 falhas", StringComparison.Ordinal));
        svc.ZerarMinMax();
        Assert.Equal(45, svc.Foto()[0].Minimo);
    }

    [Fact]
    public void Servico_em_thread_publica_e_para()
    {
        var p = new ProvedorFalso(t => t);
        using var svc = new ServicoSensores([p]);
        var recebido = new ManualResetEventSlim();
        svc.Atualizado += _ => recebido.Set();
        svc.Iniciar(TimeSpan.FromMilliseconds(50));
        Assert.True(recebido.Wait(TimeSpan.FromSeconds(5)));
        svc.Parar();
        Assert.False(svc.Rodando);
        svc.Dispose();
        Assert.True(p.Descartado);
    }

    [Fact]
    public void Exportacao_txt_e_csv()
    {
        var s = new SensorVivo("x", "GPU 0 — Exemplo", "Temperatura", TipoSensor.Temperatura, "°C", "NVML");
        s.Registrar(61.5);
        s.Registrar(62);
        var txt = ExportacaoSensores.Texto([s.Foto()], DateTimeOffset.Now);
        Assert.Contains("GPU 0 — Exemplo", txt, StringComparison.Ordinal);
        Assert.Contains("62,0 °C", txt, StringComparison.Ordinal);
        var csv = ExportacaoSensores.Csv([s.Foto()]);
        Assert.Contains("GPU 0 — Exemplo;Temperatura;°C;1;62", csv, StringComparison.Ordinal);
    }

    [Fact]
    public void Instancias_pdh_de_gpu_e_nucleo()
    {
        var itens = new[]
        {
            ("pid_100_luid_0x00000000_0x0000D1B5_phys_0_eng_0_engtype_3D", 30.0),
            ("pid_200_luid_0x00000000_0x0000D1B5_phys_0_eng_0_engtype_3D", 25.0),
            ("pid_100_luid_0x00000000_0x0000D1B5_phys_0_eng_3_engtype_VideoDecode", 70.0),
            ("pid_300_luid_0x00000001_0x00000010_phys_0_eng_0_engtype_3D", 5.0),
        };
        var r = InstanciasPdh.UsoGpu(itens);
        Assert.Equal(70, r[0xD1B5].Total);
        Assert.Equal(55, r[0xD1B5].PorTipo["3D"]);
        Assert.Equal(5, r[(1L << 32) | 0x10].Total);
        Assert.Equal((0, 3), InstanciasPdh.Nucleo("0,3"));
        Assert.Null(InstanciasPdh.Nucleo("_Total"));
        Assert.Null(InstanciasPdh.Nucleo("0,_Total"));
    }

    [Fact]
    public void Cpuid_decodifica_familia_modelo_e_texto()
    {
        // Família 6, modelo estendido 0xB, modelo 7, stepping 1 (ex.: 0x000B0671).
        Assert.Equal((6, 0xB7, 1), LeitorCpuId.DecodificarFolha1(0x000B0671));
        // Família 0xF + extFamília 0xA = 0x19, modelo 0x61, stepping 2 (ex.: 0x00A60F12).
        Assert.Equal((0x19, 0x61, 2), LeitorCpuId.DecodificarFolha1(0x00A60F12));
        Assert.Equal("GenuineIntel", LeitorCpuId.Texto(0x756E6547, 0x49656E69, 0x6C65746E));
    }

    [Fact]
    public void Smbios_tipo17_le_modulo_sem_serial()
    {
        // Estrutura tipo 17 sintética (Length 0x28) + strings, depois tipo 127 (fim).
        var f = new byte[0x28];
        f[0] = 17;
        f[1] = 0x28;
        BitConverter.TryWriteBytes(f.AsSpan(0x0C), (ushort)16384); // 16 GiB em MB
        f[0x0E] = 0x09;
        f[0x10] = 1;  // Device Locator
        f[0x12] = 0x22; // DDR5
        BitConverter.TryWriteBytes(f.AsSpan(0x15), (ushort)5600);
        f[0x17] = 2;  // fabricante
        f[0x18] = 3;  // serial (não deve aparecer)
        f[0x1A] = 4;  // part number
        BitConverter.TryWriteBytes(f.AsSpan(0x20), (ushort)6000);
        BitConverter.TryWriteBytes(f.AsSpan(0x26), (ushort)1350);
        var strings = System.Text.Encoding.ASCII.GetBytes("DIMM_A1\0Fabricante X\0SERIAL123\0PN-5600-16G\0\0");
        var fim = new byte[] { 127, 4, 0, 0, 0, 0 };
        var dados = f.Concat(strings).Concat(fim).ToArray();
        var rsmb = new byte[8 + dados.Length];
        BitConverter.TryWriteBytes(rsmb.AsSpan(4), (uint)dados.Length);
        dados.CopyTo(rsmb, 8);

        var m = Assert.Single(LeitorSmbios.Memoria(rsmb));
        Assert.Equal("DIMM_A1", m.Slot);
        Assert.Equal(16384L * 1024 * 1024, m.TamanhoBytes);
        Assert.Equal("DDR5", m.Tipo);
        Assert.Equal(5600, m.VelocidadeMaxima);
        Assert.Equal(6000, m.VelocidadeConfigurada);
        Assert.Equal("Fabricante X", m.Fabricante);
        Assert.Equal("PN-5600-16G", m.PartNumber);
        Assert.Equal(1350, m.TensaoMv);
        Assert.Equal("DIMM", m.Formato);
    }
}
