using System.Text;
using CataCarnica.Core.Common;
using CataCarnica.Core.Hashing;
using CataCarnica.Core.Scanning;
using CataCarnica.Core.Scanning.Defender;

namespace CataCarnica.Tests;

public class HashTests
{
    [Fact]
    public async Task Sha256_de_conteudo_conhecido()
    {
        using var t = new PastaTemporaria();
        var arq = t.Arquivo("abc.txt", conteudo: "abc");
        var r = await CalculadoraSha256.CalcularAsync(arq, null, CancellationToken.None);
        Assert.Equal(EstadoHash.Calculado, r.Estado);
        Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", r.Sha256Hex);
        Assert.Equal(3, r.BytesLidos);
    }

    [Fact]
    public async Task Cancelamento_devolve_estado_cancelado_sem_hash()
    {
        using var t = new PastaTemporaria();
        var arq = t.Arquivo("grande.bin", bytes: 8 * 1024 * 1024);
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        var r = await CalculadoraSha256.CalcularAsync(arq, null, cts.Token);
        Assert.Equal(EstadoHash.Cancelado, r.Estado);
        Assert.Null(r.Sha256Hex);
    }

    [Fact]
    public async Task Arquivo_inexistente_e_caminho_unicode()
    {
        using var t = new PastaTemporaria();
        var r = await CalculadoraSha256.CalcularAsync(Path.Combine(t.Caminho, "não-existe.bin"), null, CancellationToken.None);
        Assert.Equal(EstadoHash.NaoEncontrado, r.Estado);
        var uni = t.Arquivo("pasta çã 日本/arquivo ü.txt", conteudo: "");
        var r2 = await CalculadoraSha256.CalcularAsync(uni, null, CancellationToken.None);
        Assert.Equal("e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855", r2.Sha256Hex);
    }

    [Theory]
    [InlineData("e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855", true)]
    [InlineData("E3B0C44298FC1C149AFBF4C8996FB92427AE41E4649B934CA495991B7852B855", true)]
    [InlineData("e3b0", false)]
    [InlineData("zzb0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855", false)]
    public void Validacao_de_sha256(string valor, bool esperado) => Assert.Equal(esperado, CalculadoraSha256.EhSha256Hex(valor));
}

public class EnumeradorAlvosTests
{
    [Fact]
    public void Enumera_arquivos_e_nao_segue_links()
    {
        using var t = new PastaTemporaria();
        t.Arquivo("a/1.txt", 10);
        t.Arquivo("a/b/2.txt", 10);
        var fora = new PastaTemporaria();
        try
        {
            File.WriteAllText(Path.Combine(fora.Caminho, "fora.txt"), "x");
            var linkCriado = TentarLink(Path.Combine(t.Caminho, "a", "link"), fora.Caminho);
            var r = EnumeradorAlvos.Enumerar([Path.Combine(t.Caminho, "a")], new LimitesEnumeracao(), false, CancellationToken.None);
            Assert.Equal(2, r.Arquivos.Count);
            Assert.DoesNotContain(r.Arquivos, a => a.Contains("fora.txt", StringComparison.Ordinal));
            if (linkCriado)
            {
                Assert.Contains(r.Ignorados, i => i.Motivo.Contains("não seguido", StringComparison.Ordinal));
            }
        }
        finally
        {
            fora.Dispose();
        }
    }

    [Fact]
    public void Limite_de_arquivos_marca_cobertura_parcial()
    {
        using var t = new PastaTemporaria();
        for (var i = 0; i < 5; i++)
        {
            t.Arquivo($"f{i}.txt", 1);
        }

        var r = EnumeradorAlvos.Enumerar([t.Caminho], new LimitesEnumeracao(MaxArquivos: 3), false, CancellationToken.None);
        Assert.True(r.LimiteAtingido);
        Assert.Equal(3, r.Arquivos.Count);
    }

    [Fact]
    public void Caminho_de_dispositivo_e_raiz_sao_recusados()
    {
        var r = EnumeradorAlvos.Enumerar([@"\\.\PhysicalDrive0", Path.GetPathRoot(Path.GetTempPath())!], new LimitesEnumeracao(), false, CancellationToken.None);
        Assert.Empty(r.Arquivos);
        Assert.Equal(2, r.Ignorados.Count);
    }

    [Fact]
    public void Placeholder_de_nuvem_e_ignorado()
    {
        Assert.NotNull(EnumeradorAlvos.MotivoParaIgnorar((FileAttributes)0x0040_0000));
        Assert.NotNull(EnumeradorAlvos.MotivoParaIgnorar(FileAttributes.ReparsePoint));
        Assert.Null(EnumeradorAlvos.MotivoParaIgnorar(FileAttributes.Archive));
    }

    internal static bool TentarLink(string link, string alvo)
    {
        try
        {
            Directory.CreateSymbolicLink(link, alvo);
            return true;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }
}

public class DefenderTests
{
    private static LeituraDefender Leitura(string? modo, bool? svc, bool? av, bool? rt = true, uint? idade = 0) =>
        new(null, modo, svc, av, rt, "1.413.0.0", DateTimeOffset.Now, idade, false, true, []);

    [Fact]
    public void Cinco_estados_distintos()
    {
        Assert.Equal(SituacaoDefender.AcessoInsuficiente, InterpretadorDefender.Interpretar(LeituraDefender.ComErro(InterpretadorDefender.WbemAccessDenied)).Situacao);
        Assert.Equal(SituacaoDefender.Indisponivel, InterpretadorDefender.Interpretar(LeituraDefender.ComErro(InterpretadorDefender.WbemInvalidNamespace)).Situacao);
        Assert.Equal(SituacaoDefender.Inativo, InterpretadorDefender.Interpretar(LeituraDefender.ComErro(InterpretadorDefender.DefenderServicoDesativado)).Situacao);
        Assert.Equal(SituacaoDefender.Inativo, InterpretadorDefender.Interpretar(Leitura("Normal", false, false)).Situacao);
        Assert.Equal(SituacaoDefender.Passivo, InterpretadorDefender.Interpretar(Leitura("SxS Passive Mode", true, true)).Situacao);
        Assert.Equal(SituacaoDefender.Passivo, InterpretadorDefender.Interpretar(Leitura("EDR Block Mode", true, true)).Situacao);
        var ativo = InterpretadorDefender.Interpretar(Leitura("Normal", true, true));
        Assert.Equal(SituacaoDefender.Ativo, ativo.Situacao);
        Assert.True(ativo.SegundaOpiniaoDisponivel);
    }

    [Fact]
    public void Erro_de_consulta_nao_afirma_ausencia_de_protecao()
    {
        var e = InterpretadorDefender.Interpretar(LeituraDefender.ComErro(unchecked((int)0x80041001)));
        Assert.Equal(SituacaoDefender.Indisponivel, e.Situacao);
        Assert.Contains("não pôde ser verificado", e.Detalhe, StringComparison.Ordinal);
    }

    [Fact]
    public void Tempo_real_desligado_e_assinaturas_velhas_aparecem()
    {
        var e = InterpretadorDefender.Interpretar(Leitura("Normal", true, true, rt: false, idade: 10));
        Assert.Contains("DESLIGADA", e.Detalhe, StringComparison.Ordinal);
        Assert.True(e.AssinaturasVelhas);
        Assert.False(InterpretadorDefender.Interpretar(Leitura("Normal", true, true, idade: 65535)).AssinaturasVelhas);
    }

    [Fact]
    public void ProductState_decodificacao_comunitaria()
    {
        Assert.Equal((true, true), InterpretadorDefender.DecodificarProductState(397568));
        Assert.Equal((false, true), InterpretadorDefender.DecodificarProductState(393472));
    }

    [Fact]
    public void Saida_do_MpCmdRun()
    {
        Assert.Equal(ResultadoMpCmdRun.SemAmeacas, AnalisadorMpCmdRun.Interpretar(0, ["Scan starting...", "Scan finished.", @"Scanning C:\t\x found no threats."]).Resultado);
        var a = AnalisadorMpCmdRun.Interpretar(2, [@"Scanning C:\t\x found 1 threats.", "Threat                  : Virus:DOS/EICAR_Test_File"]);
        Assert.Equal(ResultadoMpCmdRun.AmeacaEncontrada, a.Resultado);
        Assert.Equal("Virus:DOS/EICAR_Test_File", Assert.Single(a.Ameacas));
        Assert.Equal(ResultadoMpCmdRun.Inconclusivo, AnalisadorMpCmdRun.Interpretar(2, ["Verificação iniciada..."]).Resultado);
        Assert.Equal(ResultadoMpCmdRun.AcessoInsuficiente, AnalisadorMpCmdRun.Interpretar(unchecked((int)0x80070005), []).Resultado);
    }
}

public class ExecutorProcessoTests
{
    [Fact]
    public async Task Executavel_relativo_ou_inexistente_nao_inicia()
    {
        var exec = new ExecutorProcesso();
        var r = await exec.ExecutarAsync(new PedidoProcesso("clamscan", [], TimeSpan.FromSeconds(1)), CancellationToken.None);
        Assert.Equal(FimProcesso.FalhaAoIniciar, r.Fim);
    }

    [Fact]
    public async Task Executa_com_argumentos_literais_e_tempo_limite()
    {
        if (OperatingSystem.IsWindows())
        {
            var cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");
            var r = await new ExecutorProcesso().ExecutarAsync(new PedidoProcesso(cmd, ["/c", "echo", "olá; rm -rf"], TimeSpan.FromSeconds(10)), CancellationToken.None);
            Assert.Equal(0, r.CodigoSaida);
            return;
        }

        var echo = File.Exists("/bin/echo") ? "/bin/echo" : "/usr/bin/echo";
        var ok = await new ExecutorProcesso().ExecutarAsync(new PedidoProcesso(echo, ["olá; $(whoami)", "x"], TimeSpan.FromSeconds(10)), CancellationToken.None);
        Assert.Equal(FimProcesso.Encerrou, ok.Fim);
        Assert.Equal("olá; $(whoami) x", Assert.Single(ok.LinhasSaida));

        var sleep = File.Exists("/bin/sleep") ? "/bin/sleep" : "/usr/bin/sleep";
        var lento = await new ExecutorProcesso().ExecutarAsync(new PedidoProcesso(sleep, ["30"], TimeSpan.FromMilliseconds(300)), CancellationToken.None);
        Assert.Equal(FimProcesso.TempoEsgotado, lento.Fim);
        Assert.True(lento.ProcessoConfirmadoEncerrado);
    }

    [Fact]
    public void Decodificador_tenta_utf8_e_cai_para_reserva()
    {
        var d = new DecodificadorLinhas(Encoding.Latin1);
        Assert.Equal("ação", d.Decodificar(Encoding.UTF8.GetBytes("ação\r")));
        Assert.Equal("ação", d.Decodificar(Encoding.Latin1.GetBytes("ação")));
    }
}
