using CataCarnica.Core.Actions;
using CataCarnica.Core.Common;
using CataCarnica.Core.Diagnostics;
using CataCarnica.Core.Hardware;
using CataCarnica.Core.History;
using CataCarnica.Core.Scanning.Defender;
using CataCarnica.Core.Storage;

namespace CataCarnica.Tests;

public class HardwareTests
{
    private static readonly DateTimeOffset Agora = new(2026, 11, 26, 12, 0, 0, TimeSpan.Zero);

    private const string CpuZ = "CPU-Z TXT Report\n-------------------------------------------------------------------------\n\n" +
        "Binaries\n-------------------------------------------------------------------------\n\nCPU-Z version\t\t\t3.02.0.x64\n\n" +
        "Processors Information\n-------------------------------------------------------------------------\n\n" +
        "Socket 1\t\t\tID = 0\n\tNumber of cores\t\t8 (max 8)\n\tNumber of threads\t16 (max 16)\n\tName\t\t\tExemplo CPU 8-Core\n\n" +
        "Memory SPD\n-------------------------------------------------------------------------\n\n" +
        "DIMM #\t\t\t\t1\n\tMemory type\t\tDDR5\n\tSize\t\t\t16384 MBytes\n\n" +
        "Hardware Monitors\n-------------------------------------------------------------------------\n\n" +
        "Hardware monitor\t\tExemplo LPCIO\n\tVoltage 0\t1.10 Volts [0x45] (CPU VCORE)\n\tTemperature 0\t41 degC (105 degF) [0x29] (CPU)\n\tFan 0\t\t1150 RPM [0x47E] (CPU)\n\tTemperature 1\tnot available (SYSTIN)\n\n" +
        "Seção Futura\n-------------------------------------------------------------------------\n\nalgo\t\tvalor\n";

    [Fact]
    public void Importa_cpuz_sintetico()
    {
        var r = ImportadoresRelatorio.Importar(CpuZ, "rel.txt", Agora, Agora.AddMinutes(-5));
        Assert.Equal("CPU-Z", r.Ferramenta);
        var proc = r.Secoes.Single(s => s.Nome == "Processors Information");
        Assert.Contains(proc.Campos, c => c.Rotulo.EndsWith("Number of cores", StringComparison.Ordinal) && c.Valor == "8 (max 8)");
        Assert.Contains(r.Secoes.Single(s => s.Nome == "Memory SPD").Campos, c => c.Valor == "DDR5");
        Assert.Contains(r.Avisos, a => a.Contains("Seção Futura", StringComparison.Ordinal));
        var temp = r.Sensores.Single(s => s.Sensor == "Temperature 0");
        Assert.Equal(41, temp.Valor);
        Assert.Equal("°C", temp.Unidade);
        Assert.Equal("CPU", temp.Rotulo);
        var ausente = r.Sensores.Single(s => s.Sensor == "Temperature 1");
        Assert.Null(ausente.Valor);
        Assert.Equal(1150, r.Sensores.Single(s => s.Sensor == "Fan 0").Valor);
        Assert.Contains("Fotografia", r.Aviso, StringComparison.Ordinal);
    }

    [Fact]
    public void Sensores_com_min_max_e_virgula_decimal()
    {
        var l = ImportadoresRelatorio.LerBlocoSensores(["Placa X", "\tTemperature 2\t45,5 degC\t30,0 degC\t71,25 degC"]);
        var s = Assert.Single(l);
        Assert.Equal(45.5, s.Valor);
        Assert.Equal(30.0, s.Minimo);
        Assert.Equal(71.25, s.Maximo);
        Assert.Equal("Placa X", s.Dispositivo);
    }

    [Fact]
    public void Formato_desconhecido_e_recusado() =>
        Assert.Throws<InvalidDataException>(() => ImportadoresRelatorio.Importar("qualquer coisa", "x.txt", Agora, null));

    [Fact]
    public void Vram_acima_de_4GiB_e_sentinela()
    {
        Assert.Equal((12L * 1024 * 1024 * 1024, "DXGI"), MapeamentoHardware.EscolherVram(12L * 1024 * 1024 * 1024, null, null, 0xFFF00000));
        Assert.Equal("Registro (qwMemorySize)", MapeamentoHardware.EscolherVram(null, 8L << 30, null, null).Origem);
        Assert.Null(MapeamentoHardware.EscolherVram(null, null, null, 0xFFF00000).Bytes);
        Assert.Equal(2L << 30, MapeamentoHardware.EscolherVram(null, null, null, 2u << 30).Bytes);
    }

    [Fact]
    public void Mapeamentos_e_sentinelas()
    {
        Assert.Equal("NVMe", MapeamentoHardware.Barramento(17));
        Assert.Equal("SSD", MapeamentoHardware.Midia(4));
        Assert.Equal("Não saudável", MapeamentoHardware.Saude(2));
        Assert.True(MapeamentoHardware.EhNaoInformado("To be filled by O.E.M."));
        Assert.True(MapeamentoHardware.EhNaoInformado("  "));
        Assert.False(MapeamentoHardware.EhNaoInformado("ROG STRIX B650"));
        Assert.Equal("DDR5", MapeamentoHardware.TipoMemoriaSmbios(34));
        Assert.True(MapeamentoHardware.BarramentoSemSmartProvavel(7));
    }

    [Fact]
    public void Tabela_de_suporte_do_windows()
    {
        var hoje = new DateOnly(2026, 11, 26);
        Assert.True(SuporteWindows.Avaliar(26200, "Professional", hoje).Suportado);
        Assert.False(SuporteWindows.Avaliar(26100, "Core", hoje).Suportado);
        Assert.True(SuporteWindows.Avaliar(26100, "Enterprise", hoje).Suportado);
        Assert.False(SuporteWindows.Avaliar(19045, "Professional", hoje).Suportado);
        Assert.False(SuporteWindows.Avaliar(null, null, hoje).Suportado);
    }
}

public class DiagnosticoTests
{
    private static readonly DateTimeOffset Agora = new(2026, 11, 26, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Agrupa_eventos_sem_perder_horario_e_frequencia()
    {
        var ev = new List<EventoSistema>
        {
            new("System", "Microsoft-Windows-Kernel-Power", 41, Agora.AddDays(-3), "m", null),
            new("System", "Microsoft-Windows-Kernel-Power", 41, Agora.AddDays(-1), "m", null),
            new("System", "Microsoft-Windows-WHEA-Logger", 19, Agora.AddHours(-2), "w", null),
            new("Application", "Application Error", 1000, Agora.AddHours(-1), "a", "jogo.exe"),
            new("System", "Service Control Manager", 7036, Agora, "x", null),
        };
        var g = AgrupadorEventos.Agrupar(ev);
        var kp = g.Single(x => x.Id == 41);
        Assert.Equal(2, kp.Contagem);
        Assert.Equal(Agora.AddDays(-3), kp.Primeiro);
        Assert.Equal(Agora.AddDays(-1), kp.Ultimo);
        Assert.Equal("Desligamento inesperado", kp.Grupo);
        Assert.Equal("Hardware (WHEA)", g.Single(x => x.Id == 19).Grupo);
        Assert.Equal("Aplicativos", g.Single(x => x.Id == 1000).Grupo);

        var achados = RegrasDiagnostico.Avaliar(new EntradaDiagnostico(null, new LeituraEventos(ev, ["Security"], Agora, TimeSpan.FromDays(7)), [], null, Agora));
        var a41 = achados.Single(a => a.Titulo.Contains("41", StringComparison.Ordinal));
        Assert.Contains("não determina a causa", a41.Evidencia, StringComparison.Ordinal);
        Assert.Contains("2 vezes", a41.Evidencia, StringComparison.Ordinal);
        Assert.DoesNotContain(achados, a => a.Titulo.Contains("7036", StringComparison.Ordinal));
        Assert.Contains(achados, a => a.Titulo.Contains("Security", StringComparison.Ordinal));
    }

    [Fact]
    public void Espaco_critico_defender_e_disco()
    {
        var vol = new VolumeInfo("C:\\", "Sistema", "NTFS", "Fixa", true, 500L << 30, 3L << 30, 3L << 30);
        var def = InterpretadorDefender.Interpretar(LeituraDefender.ComErro(InterpretadorDefender.WbemInvalidNamespace));
        var inv = new InventarioHardware([], new VersaoWindows("Windows 11 Pro", "24H2", 26100, 1, "Professional", "64 bits"), [],
            [new DiscoFisicoInfo("SSD X", "SSD", "NVMe", 1L << 40, "Aviso", null, 85, null)], [], Agora);
        var achados = RegrasDiagnostico.Avaliar(new EntradaDiagnostico(inv, null, [vol], def, Agora));
        var espaco = achados.Single(a => a.Componente == "Armazenamento");
        Assert.Equal(Severidade.Importante, espaco.Severidade);
        Assert.Equal(AcaoCompativel.AbrirArmazenamento, espaco.Acao);
        Assert.Equal("C:\\", espaco.Alvo);
        Assert.Contains(achados, a => a.Componente == "Proteção do Windows" && a.Acao == AcaoCompativel.AbrirSegurancaWindows);
        Assert.Contains(achados, a => a.Componente == "Windows");
        Assert.Contains(achados, a => a.Titulo.Contains("Desgaste", StringComparison.Ordinal));
        var md = RegrasDiagnostico.ResumoMarkdown(achados, Agora);
        Assert.Contains("| Severidade |", md, StringComparison.Ordinal);
    }
}

public class AcoesTests
{
    private const string ListaPt = """
    Esquemas de Energia Existentes (* Ativo)
    -----------------------------------
    GUID do Esquema de Energia: 381b4222-f694-41f0-9685-ff5bb260df2e  (Equilibrado) *
    GUID do Esquema de Energia: 8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c  (Alto desempenho)
    """;

    [Fact]
    public void Interpreta_powercfg_independente_do_idioma()
    {
        var planos = ServicoPlanoEnergia.InterpretarLista(ListaPt.Split('\n'));
        Assert.Equal(2, planos.Count);
        Assert.True(planos[0].Ativo);
        Assert.Equal("Alto desempenho", planos[1].Nome);
        Assert.Equal(Guid.Parse("381b4222-f694-41f0-9685-ff5bb260df2e"),
            ServicoPlanoEnergia.InterpretarAtivo(["Power Scheme GUID: 381b4222-f694-41f0-9685-ff5bb260df2e  (Balanced)"]));
    }

    [Fact]
    public async Task Alternar_reler_reverter_e_conflito()
    {
        using var t = new PastaTemporaria();
        var powercfg = t.Arquivo("powercfg.exe", 1);
        var ativo = Guid.Parse("381b4222-f694-41f0-9685-ff5bb260df2e");
        var exec = new ExecutorSimulado(p =>
        {
            if (p.Argumentos[0] == "/setactive")
            {
                ativo = Guid.Parse(p.Argumentos[1]);
                return ExecutorSimulado.Ok(0);
            }

            if (p.Argumentos[0] == "/getactivescheme")
            {
                return ExecutorSimulado.Ok(0, $"GUID do Esquema de Energia: {ativo}  (x)");
            }

            var linhas = ListaPt.Split('\n').Select(l => l.Replace(" *", "", StringComparison.Ordinal)).ToArray();
            return ExecutorSimulado.Ok(0, linhas);
        });
        var svc = new ServicoPlanoEnergia(exec, powercfg);
        var (planos, erro) = await svc.ListarAsync(CancellationToken.None);
        Assert.Null(erro);
        var equilibrado = planos[0];
        var alto = planos[1];
        var r = await svc.AlternarAsync(equilibrado, alto, false, CancellationToken.None);
        Assert.Equal(EstadoAcaoMaquina.Aplicada, r.Estado);
        Assert.Equal("Equilibrado", r.ValorAnterior);
        Assert.Equal("Alto desempenho", r.ValorRelido);
        Assert.NotNull(r.PlanoRetorno);
        Assert.All(exec.Pedidos, p => Assert.Equal(powercfg, p.Executavel));

        var conflito = await svc.AlternarAsync(equilibrado, alto, false, CancellationToken.None);
        Assert.Equal(EstadoAcaoMaquina.Conflito, conflito.Estado);

        var volta = await svc.AlternarAsync(alto, equilibrado, true, CancellationToken.None);
        Assert.Equal(EstadoAcaoMaquina.Revertida, volta.Estado);
    }

    [Fact]
    public void Somente_rotas_fixas_sao_permitidas()
    {
        Assert.True(RotasWindows.EhPermitida(RotasWindows.RecomendacoesLimpeza));
        Assert.False(RotasWindows.EhPermitida("cmd.exe /c del"));
        Assert.False(RotasWindows.EhPermitida("https://exemplo.invalid"));
    }
}

public class PersistenciaTests
{
    [Fact]
    public async Task Gravacoes_simultaneas_de_configuracao_nao_falham()
    {
        // 0.1.16: ao abrir, cada jogo marcado salvava as configurações ao mesmo tempo e o File.Replace falhava.
        using var t = new PastaTemporaria();
        var caminhos = new CaminhosApp(t.Caminho);
        caminhos.GarantirPastas();
        using var repo = new RepositorioLocal(caminhos);
        await repo.SalvarConfiguracoesAsync(new Configuracoes());

        await Task.WhenAll(Enumerable.Range(1, 40).Select(i => Task.Run(() => repo.SalvarConfiguracoesAsync(new Configuracoes { DiasTemporario = i }))));

        var lida = await repo.CarregarConfiguracoesAsync();
        Assert.InRange(lida.DiasTemporario, 1, 40);
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(caminhos.Configuracoes)!, "*.tmp"));
    }

    [Fact]
    public async Task Configuracoes_e_historico_com_retencao()
    {
        using var t = new PastaTemporaria();
        var caminhos = new CaminhosApp(t.Caminho);
        caminhos.GarantirPastas();
        var relogio = new RelogioFixo(new DateTimeOffset(2026, 11, 26, 12, 0, 0, TimeSpan.Zero));
        using var repo = new RepositorioLocal(caminhos, relogio);
        Assert.Equal(90, (await repo.CarregarConfiguracoesAsync()).RetencaoHistoricoDias);
        await repo.SalvarConfiguracoesAsync(new Configuracoes { DiasTemporario = 3, ReputacaoAtivada = true });
        await repo.SalvarConfiguracoesAsync(new Configuracoes { DiasTemporario = 5 });
        Assert.Equal(5, (await repo.CarregarConfiguracoesAsync()).DiasTemporario);
        Assert.True(File.Exists(caminhos.Configuracoes + ".bak"));

        await File.WriteAllTextAsync(caminhos.Configuracoes, "{corrompido");
        Assert.Equal(3, (await repo.CarregarConfiguracoesAsync()).DiasTemporario);

        await repo.RegistrarAsync(new EntradaHistorico(Guid.NewGuid(), TipoRegistro.Varredura, relogio.Agora.AddDays(-100), "velha", "r", null), 30);
        await repo.RegistrarAsync(new EntradaHistorico(Guid.NewGuid(), TipoRegistro.Limpeza, relogio.Agora, "nova", "r", "Concluída"), 30);
        var h = await repo.CarregarHistoricoAsync(30);
        Assert.Equal("nova", Assert.Single(h.Entradas).Titulo);

        await repo.LimparHistoricoAsync();
        Assert.Empty((await repo.CarregarHistoricoAsync(30)).Entradas);
    }

    [Fact]
    public void Medida_ausente_nunca_vira_zero()
    {
        var m = Medida<double>.Sem("HWMonitor", DateTimeOffset.Now, Disponibilidade.Ausente);
        Assert.False(m.TemValor);
        Assert.Equal("Indisponível", m.ToString());
        Assert.Equal("1,5 GiB", Formatos.Bytes(1536L * 1024 * 1024));
    }
}
