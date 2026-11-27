using System.Text;
using CataCarnica.Core.Common;
using CataCarnica.Core.Hashing;
using CataCarnica.Core.Scanning;
using CataCarnica.Core.Scanning.ClamAv;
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

public class ClamscanTests
{
    [Theory]
    [InlineData(@"C:\Users\ana\Downloads\setup.exe: OK", TipoLinhaClamscan.Ok, @"C:\Users\ana\Downloads\setup.exe", null)]
    [InlineData(@"C:\a b\x.zip: Win.Test.EICAR_HDB-1 FOUND", TipoLinhaClamscan.Encontrado, @"C:\a b\x.zip", "Win.Test.EICAR_HDB-1")]
    [InlineData(@"C:\x\big.iso: Heuristics.Limits.Exceeded.MaxFileSize FOUND", TipoLinhaClamscan.Encontrado, @"C:\x\big.iso", "Heuristics.Limits.Exceeded.MaxFileSize")]
    [InlineData(@"C:\x\y.bin: Can't allocate memory ERROR", TipoLinhaClamscan.Erro, @"C:\x\y.bin", null)]
    [InlineData(@"C:\x\vazio.txt: Empty file", TipoLinhaClamscan.Vazio, @"C:\x\vazio.txt", null)]
    [InlineData(@"WARNING: Can't open file C:\x\y.dat: Permission denied", TipoLinhaClamscan.NaoAbriu, @"C:\x\y.dat", null)]
    [InlineData(@"C:\x\link: Symbolic link", TipoLinhaClamscan.Excluido, @"C:\x\link", null)]
    [InlineData("LibClamAV Warning: algo", TipoLinhaClamscan.AvisoLib, null, null)]
    [InlineData("----------- SCAN SUMMARY -----------", TipoLinhaClamscan.ResumoCabecalho, null, null)]
    [InlineData("linha estranha", TipoLinhaClamscan.NaoReconhecida, null, null)]
    public void Interpreta_linhas_literais(string linha, TipoLinhaClamscan tipo, string? caminho, string? sig)
    {
        var l = AnalisadorSaidaClamscan.Interpretar(linha);
        Assert.Equal(tipo, l.Tipo);
        Assert.Equal(caminho, l.Caminho);
        Assert.Equal(sig, l.Assinatura);
    }

    [Fact]
    public void Caminho_com_dois_pontos_e_ok_no_nome()
    {
        var l = AnalisadorSaidaClamscan.Interpretar(@"C:\pasta: OK\arquivo: OK.txt: OK");
        Assert.Equal(TipoLinhaClamscan.Ok, l.Tipo);
        Assert.Equal(@"C:\pasta: OK\arquivo: OK.txt", l.Caminho);
    }

    [Theory]
    [InlineData("Heuristics.Limits.Exceeded.MaxFileSize", ClasseAssinatura.LimiteExcedido)]
    [InlineData("Heuristics.Encrypted.Zip", ClasseAssinatura.Criptografado)]
    [InlineData("Heuristics.Phishing.Email", ClasseAssinatura.Suspeita)]
    [InlineData("Teste.Local.UNOFFICIAL", ClasseAssinatura.Teste)]
    [InlineData("Win.Trojan.Agent-123", ClasseAssinatura.Deteccao)]
    public void Classifica_assinatura(string sig, ClasseAssinatura esperado) =>
        Assert.Equal(esperado, AnalisadorSaidaClamscan.Classificar(sig));

    [Fact]
    public void Le_resumo_e_versao()
    {
        var resumo = AnalisadorSaidaClamscan.LerResumo([
            "x: OK", "----------- SCAN SUMMARY -----------", "Known viruses: 3627519", "Engine version: 1.5.5",
            "Scanned directories: 0", "Scanned files: 1200", "Infected files: 1", "Total errors: 2", "End Date:   2026:11:26 14:03:46"]);
        Assert.NotNull(resumo);
        Assert.Equal(1200, resumo.ArquivosVerificados);
        Assert.Equal(1, resumo.ArquivosInfectados);
        Assert.Equal(2, resumo.TotalErros);
        Assert.Equal("1.5.5", resumo.VersaoMotor);

        var v = LeitorVersaoClamAv.LerVersao("ClamAV 1.5.5/27830/Thu Nov  5 09:12:34 2026");
        Assert.NotNull(v);
        Assert.Equal(new Version(1, 5, 5), v.Motor);
        Assert.Equal(27830, v.VersaoBase);
        Assert.Equal(new DateTime(2026, 11, 5, 9, 12, 34), v.DataBase!.Value.DateTime);
        Assert.Null(LeitorVersaoClamAv.LerVersao("clamscan: comando inválido"));
        Assert.Equal(new Version(1, 4, 7), LeitorVersaoClamAv.LerVersao("ClamAV 1.4.7")!.Motor);
    }

    [Fact]
    public void Le_sigtool_e_avalia_idade()
    {
        var info = LeitorVersaoClamAv.LerSigtool(["File: daily.cld", "Build time: 25 Nov 2026 09:12 -0500", "Version: 27831", "Signatures: 2045123", "Verification OK."]);
        Assert.Equal(27831, info.Versao);
        Assert.Equal(new DateTimeOffset(2026, 11, 25, 9, 12, 0, TimeSpan.FromHours(-5)), info.Construcao);
        Assert.True(info.VerificacaoOk);
        var agora = new DateTimeOffset(2026, 11, 26, 12, 0, 0, TimeSpan.Zero);
        Assert.Equal(EstadoBase.Atualizada, LeitorVersaoClamAv.AvaliarIdade(info.Construcao, agora));
        Assert.Equal(EstadoBase.Aviso, LeitorVersaoClamAv.AvaliarIdade(agora.AddDays(-5), agora));
        Assert.Equal(EstadoBase.Desatualizada, LeitorVersaoClamAv.AvaliarIdade(agora.AddDays(-30), agora));
        Assert.Equal(EstadoBase.IdadeIndisponivel, LeitorVersaoClamAv.AvaliarIdade(null, agora));
    }

    [Fact]
    public void Aviso_de_suporte_da_lts()
    {
        var v = new VersaoClamAv(new Version(1, 4, 7), null, null);
        Assert.Contains("15/08/2027", v.AvisoSuporte(new DateTimeOffset(2026, 11, 26, 0, 0, 0, TimeSpan.Zero)), StringComparison.Ordinal);
        Assert.Null(new VersaoClamAv(new Version(1, 5, 5), null, null).AvisoSuporte(DateTimeOffset.Now));
        Assert.NotNull(new VersaoClamAv(new Version(0, 103, 0), null, null).AvisoSuporte(DateTimeOffset.Now));
    }

    [Fact]
    public void Argumentos_nunca_removem_movem_ou_copiam()
    {
        var args = MotorClamAv.MontarArgumentos(@"C:\db", @"C:\tmp\l.txt", true);
        Assert.DoesNotContain(args, a => a.StartsWith("--remove", StringComparison.Ordinal) || a.StartsWith("--move", StringComparison.Ordinal) || a.StartsWith("--copy", StringComparison.Ordinal));
        Assert.Contains("--alert-exceeds-max=yes", args);
        Assert.Contains("--alert-encrypted=yes", args);
        Assert.Contains("--file-list=" + @"C:\tmp\l.txt", args);
        Assert.Contains("--official-db-only=yes", args);
    }

    private static (MotorClamAv Motor, ExecutorSimulado Exec, PastaTemporaria Pasta, List<string> Arquivos, List<string> ListasLidas) Preparar(
        Func<IReadOnlyList<string>, ResultadoProcesso> varredura)
    {
        var t = new PastaTemporaria();
        var bin = t.Pasta("clamav");
        var ext = OperatingSystem.IsWindows() ? ".exe" : string.Empty;
        File.WriteAllText(Path.Combine(bin, "clamscan" + ext), "");
        File.WriteAllText(Path.Combine(bin, "sigtool" + ext), "");
        var db = t.Pasta("db");
        File.WriteAllText(Path.Combine(db, "daily.cld"), "x");
        var arquivos = new List<string> { t.Arquivo("alvo/a.txt", 1), t.Arquivo("alvo/b ç.txt", 1), t.Arquivo("alvo/c.zip", 1), t.Arquivo("alvo/d.iso", 1) };
        var listas = new List<string>();
        var exec = new ExecutorSimulado(p =>
        {
            if (p.Argumentos.Contains("--version"))
            {
                return ExecutorSimulado.Ok(0, "ClamAV 1.5.5/27831/Wed Nov 25 09:12:34 2026");
            }

            if (p.Argumentos.Any(a => a.StartsWith("--info=", StringComparison.Ordinal)))
            {
                return ExecutorSimulado.Ok(0, "Build time: 25 Nov 2026 09:12 -0500", "Version: 27831");
            }

            var lista = p.Argumentos.First(a => a.StartsWith("--file-list=", StringComparison.Ordinal))["--file-list=".Length..];
            var bytes = File.ReadAllBytes(lista);
            Assert.False(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF, "A lista não pode ter BOM.");
            var linhas = File.ReadAllLines(lista, Encoding.UTF8);
            listas.AddRange(linhas);
            return varredura(linhas);
        });
        var motor = new MotorClamAv(InstalacaoClamAv.DaPasta(bin), new OpcoesClamAv(db, t.Pasta("tmp")), exec,
            new RelogioFixo(new DateTimeOffset(2026, 11, 26, 12, 0, 0, TimeSpan.Zero)));
        return (motor, exec, t, arquivos, listas);
    }

    [Fact]
    public async Task Lote_com_deteccao_e_erro_e_limite_mapeia_por_item()
    {
        var (motor, _, pasta, arquivos, listas) = Preparar(l => new ResultadoProcesso(FimProcesso.Encerrou, 1,
            [$"{l[0]}: OK", $"{l[1]}: Teste.Local.UNOFFICIAL FOUND", $"{l[3]}: Heuristics.Limits.Exceeded.MaxFileSize FOUND",
             "----------- SCAN SUMMARY -----------", "Scanned files: 4", "Infected files: 2", "Total errors: 1"],
            [$"WARNING: Can't open file {l[2]}: Permission denied"], true));
        using (pasta)
        {
            var estado = await motor.ObterEstadoAsync(CancellationToken.None);
            Assert.True(estado.Disponivel);
            Assert.Equal(EstadoBase.Atualizada, estado.EstadoBase);
            var r = await motor.VarrerAsync(arquivos, null, CancellationToken.None);
            Assert.Equal(arquivos, listas);
            Assert.Null(r.FalhaGlobal);
            Assert.Equal(EstadoItem.SemDeteccaoLocal, r.Itens[0].Estado);
            Assert.Equal(EstadoItem.DeteccaoLocal, r.Itens[1].Estado);
            Assert.Equal(EstadoItem.Falha, r.Itens[2].Estado);
            Assert.Equal(EstadoItem.Inconclusivo, r.Itens[3].Estado);
            Assert.All(r.Itens, i => Assert.Equal("1.5.5", i.VersaoMotor));
            Assert.Empty(Directory.GetFiles(Path.Combine(pasta.Caminho, "tmp")));

            var resumo = ResumoVarredura.Calcular("ClamAV", "1.5.5", "27831", EstadoBase.Atualizada, arquivos.Count, [], r);
            Assert.Equal(EstadoAcaoParcial(), resumo.Estado);
            Assert.DoesNotContain("Sem detecções", resumo.Frase, StringComparison.Ordinal);
        }

        static Core.Common.EstadoAcao EstadoAcaoParcial() => Core.Common.EstadoAcao.Parcial;
    }

    [Fact]
    public async Task Cobertura_completa_permite_frase_sem_deteccoes()
    {
        var (motor, _, pasta, arquivos, _) = Preparar(l => new ResultadoProcesso(FimProcesso.Encerrou, 0, [.. l.Select(x => x + ": OK")], [], true));
        using (pasta)
        {
            var r = await motor.VarrerAsync(arquivos, null, CancellationToken.None);
            var resumo = ResumoVarredura.Calcular("ClamAV", "1.5.5", "27831", EstadoBase.Atualizada, arquivos.Count, [], r);
            Assert.True(resumo.CoberturaCompleta);
            Assert.Equal("Sem detecções nesta varredura.", resumo.Frase);

            var parcial = ResumoVarredura.Calcular("ClamAV", "1.5.5", "27831", EstadoBase.Atualizada, arquivos.Count, [new AlvoIgnorado("x", "Acesso negado")], r);
            Assert.False(parcial.CoberturaCompleta);
            Assert.Contains("cobertura parcial", parcial.Frase, StringComparison.Ordinal);

            var velha = ResumoVarredura.Calcular("ClamAV", "1.5.5", "1", EstadoBase.Desatualizada, arquivos.Count, [], r);
            Assert.DoesNotContain("Sem detecções", velha.Frase, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Erro_global_sem_linhas_e_cancelamento()
    {
        var (motor, _, pasta, arquivos, _) = Preparar(_ => new ResultadoProcesso(FimProcesso.Encerrou, 2, [], ["ERROR: Can't open database"], true));
        using (pasta)
        {
            var r = await motor.VarrerAsync(arquivos, null, CancellationToken.None);
            Assert.NotNull(r.FalhaGlobal);
            Assert.All(r.Itens, i => Assert.Equal(EstadoItem.Inconclusivo, i.Estado));
            var resumo = ResumoVarredura.Calcular("ClamAV", null, null, EstadoBase.Atualizada, arquivos.Count, [], r);
            Assert.Equal(Core.Common.EstadoAcao.Erro, resumo.Estado);
            Assert.Equal(0, resumo.Verificados);
        }

        var (motor2, _, pasta2, arquivos2, _) = Preparar(l => new ResultadoProcesso(FimProcesso.Cancelado, null, [l[0] + ": OK"], [], false));
        using (pasta2)
        {
            var r = await motor2.VarrerAsync(arquivos2, null, CancellationToken.None);
            Assert.True(r.Cancelado);
            Assert.False(r.ScannerConfirmadoParado);
            Assert.Equal(EstadoItem.SemDeteccaoLocal, r.Itens[0].Estado);
            Assert.Equal(EstadoItem.Ignorado, r.Itens[1].Estado);
        }
    }

    [Fact]
    public async Task Motor_ausente_ou_base_ausente()
    {
        var exec = new ExecutorSimulado(_ => ExecutorSimulado.Ok(0, "ClamAV 1.5.5"));
        var semMotor = new MotorClamAv(null, new OpcoesClamAv("/nao/existe", Path.GetTempPath()), exec);
        Assert.False((await semMotor.ObterEstadoAsync(CancellationToken.None)).Disponivel);

        using var t = new PastaTemporaria();
        var bin = t.Pasta("bin");
        File.WriteAllText(Path.Combine(bin, "clamscan" + (OperatingSystem.IsWindows() ? ".exe" : "")), "");
        var semBase = new MotorClamAv(InstalacaoClamAv.DaPasta(bin), new OpcoesClamAv(t.Pasta("db"), t.Pasta("tmp")), exec);
        var e = await semBase.ObterEstadoAsync(CancellationToken.None);
        Assert.False(e.Disponivel);
        Assert.Equal(EstadoBase.Ausente, e.EstadoBase);
    }

    [Fact]
    public void Freshclam_estados()
    {
        Assert.Equal(EstadoAtualizacao.EmEspera, AtualizadorFreshclam.Interpretar(1, ["WARNING: You are on cool-down until after: 2026-11-27 03:00:00"]).Estado);
        Assert.Equal(EstadoAtualizacao.LimitadoOuBloqueado, AtualizadorFreshclam.Interpretar(1, ["WARNING: FreshClam received error code 429 from the ClamAV Content Delivery Network (CDN)."]).Estado);
        Assert.Equal(EstadoAtualizacao.BloqueadoPeloCdn, AtualizadorFreshclam.Interpretar(1, ["Forbidden; Blocked by CDN"]).Estado);
        var ok = AtualizadorFreshclam.Interpretar(0, ["daily.cld updated (version: 27831, sigs: 2045123)", "WARNING: Your ClamAV installation is OUTDATED!"]);
        Assert.Equal(EstadoAtualizacao.Atualizada, ok.Estado);
        Assert.True(ok.MotorDesatualizado);
        Assert.Equal(EstadoAtualizacao.JaEstavaAtualizada, AtualizadorFreshclam.Interpretar(0, ["daily.cld database is up-to-date (version: 27831)"]).Estado);
        Assert.Contains("DatabaseDirectory C:\\db", AtualizadorFreshclam.GerarConfiguracao("C:\\db"), StringComparison.Ordinal);
        Assert.DoesNotContain("Example", AtualizadorFreshclam.GerarConfiguracao("C:\\db"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Freshclam_respeita_intervalo_minimo()
    {
        using var t = new PastaTemporaria();
        var bin = t.Pasta("bin");
        var ext = OperatingSystem.IsWindows() ? ".exe" : "";
        File.WriteAllText(Path.Combine(bin, "clamscan" + ext), "");
        File.WriteAllText(Path.Combine(bin, "freshclam" + ext), "");
        var exec = new ExecutorSimulado(_ => ExecutorSimulado.Ok(0, "daily.cld updated (version: 1)"));
        var agora = new DateTimeOffset(2026, 11, 26, 12, 0, 0, TimeSpan.Zero);
        var r = await AtualizadorFreshclam.AtualizarAsync(InstalacaoClamAv.DaPasta(bin), t.Pasta("db"), Path.Combine(t.Caminho, "f.conf"), agora.AddMinutes(-10), exec, new RelogioFixo(agora), CancellationToken.None);
        Assert.Equal(EstadoAtualizacao.IntervaloMinimo, r.Estado);
        Assert.Empty(exec.Pedidos);
        var r2 = await AtualizadorFreshclam.AtualizarAsync(InstalacaoClamAv.DaPasta(bin), t.Pasta("db"), Path.Combine(t.Caminho, "f.conf"), agora.AddHours(-2), exec, new RelogioFixo(agora), CancellationToken.None);
        Assert.Equal(EstadoAtualizacao.Atualizada, r2.Estado);
        Assert.Contains(exec.Pedidos[0].Argumentos, a => a.StartsWith("--config-file=", StringComparison.Ordinal));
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
