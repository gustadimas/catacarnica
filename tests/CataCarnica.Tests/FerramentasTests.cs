using CataCarnica.Core.Ferramentas;
using CataCarnica.Core.Otimizacao;
using Xunit;

namespace CataCarnica.Tests;

internal sealed class EnergiaFalsa : IOpcaoEnergia
{
    public Dictionary<string, (int, int)> Valores { get; } = [];

    public Task<(int Ac, int Dc)?> LerAsync(string subgrupo, string opcao, CancellationToken ct) =>
        Task.FromResult<(int, int)?>(Valores.TryGetValue(subgrupo + "|" + opcao, out var v) ? v : null);

    public Task<bool> GravarAsync(string subgrupo, string opcao, int ac, int dc, CancellationToken ct)
    {
        Valores[subgrupo + "|" + opcao] = (ac, dc);
        return Task.FromResult(true);
    }
}

public sealed class FerramentasTests
{
    [Theory]
    [InlineData("[==========                 45.6%                ]", 45.6)]
    [InlineData("Verificação 37% concluída.", 37.0)]
    [InlineData("V\0e\0r\0i\0f\0i\0c\0a\0t\0i\0o\0n\0 \08\00\0%\0", 80.0)]
    [InlineData("Nada aqui", null)]
    public void Porcentagem_do_DISM_e_do_SFC(string linha, double? esperado) => Assert.Equal(esperado, CatalogoConsertos.Porcentagem(linha));

    [Fact]
    public void Consertos_so_usam_comandos_do_Windows_com_avisos_onde_incomoda()
    {
        Assert.Equal(["internet", "rede", "som", "tela", "explorer", "bluetooth", "arquivos", "disco"], CatalogoConsertos.Todos.Select(c => c.Id));
        Assert.All(CatalogoConsertos.Todos.SelectMany(c => c.Passos), p => Assert.Contains("System32", p.Executavel, StringComparison.OrdinalIgnoreCase));
        Assert.All(CatalogoConsertos.Todos.Where(c => c.Id != "disco"), c => Assert.NotNull(c.Aviso));
        Assert.True(Assert.Single(CatalogoConsertos.Todos, c => c.Id == "rede").PedeReiniciar);
        Assert.True(Assert.Single(CatalogoConsertos.Todos, c => c.Id == "arquivos").Demorado);
    }

    [Fact]
    public void Codigos_de_saida_viram_frases()
    {
        var chk = Assert.Single(Assert.Single(CatalogoConsertos.Todos, c => c.Id == "disco").Passos);
        Assert.Null(CatalogoConsertos.Problema(chk, 0));
        Assert.Contains("chkdsk C: /f", CatalogoConsertos.Problema(chk, 3), StringComparison.Ordinal);
        var release = Assert.Single(CatalogoConsertos.Todos, c => c.Id == "internet").Passos[1];
        Assert.Null(CatalogoConsertos.Problema(release, 1));
        Assert.Equal("O comando não terminou.", CatalogoConsertos.Problema(release, null));
    }

    [Fact]
    public void Drivers_agrupados_sem_os_genericos_da_Microsoft()
    {
        DriverLido D(string c, string n, string p, string v = "1.0") => new(c, n, p, p, v, null);
        var g = DriversInstalados.Agrupar(
        [
            D("DISPLAY", "NVIDIA GeForce RTX 4060 Ti", "NVIDIA", "32.0.15.8180"),
            D("NET", "Realtek PCIe GbE Family Controller", "Realtek"),
            D("NET", "WAN Miniport (IP)", "Microsoft"),
            D("SYSTEM", "AMD GPIO Controller", "Advanced Micro Devices, Inc"),
            D("SYSTEM", "AMD GPIO Controller", "Advanced Micro Devices, Inc"),
            D("MEDIA", "Realtek High Definition Audio", "Realtek"),
            D("PRINTER", "Impressora", "HP"),
        ]);
        Assert.Equal(["Vídeo", "Áudio", "Rede", "Chipset e sistema"], g.Select(x => x.Titulo));
        Assert.Single(Assert.Single(g, x => x.Titulo == "Chipset e sistema").Drivers);
        Assert.Single(Assert.Single(g, x => x.Titulo == "Rede").Drivers);
    }

    [Fact]
    public void Ponto_de_restauracao_avisa_quando_o_Windows_nao_cria()
    {
        PontoLido P(int n, int dia) => new(n, "x", new DateTime(2026, 12, dia, 14, 30, 0));
        Assert.Equal("Ponto de restauração criado.", PontosRestauracao.DepoisDeCriar([P(1, 8)], [P(2, 9), P(1, 8)]));
        Assert.Equal("O Windows não criou um ponto novo: ele só cria um por dia, e o último é de 09/12 às 14:30.",
            PontosRestauracao.DepoisDeCriar([P(2, 9)], [P(2, 9)]));
    }

    private static FotoJogo Foto() => new([], [new(@"\\.\DISPLAY1", "Monitor", 1920, 1080, 75, 75, true)], 3200, 2, null, [], DateTimeOffset.Now);

    [Fact]
    public async Task Teclas_USB_inicio_rapido_e_TRIM_corrigem_e_desfazem()
    {
        var reg = new RegistroFalso();
        reg.Por(Colmeia.Usuario, AjustesExtras.ChaveAderencia, "Flags", ValorRegistro.DeTexto("510"));
        reg.Por(Colmeia.Maquina, AjustesExtras.ChaveInicioRapido, "HiberbootEnabled", ValorRegistro.DeDword(1));
        reg.Por(Colmeia.Maquina, AjustesExtras.ChaveSistemaArquivos, "DisableDeleteNotification", ValorRegistro.DeDword(1));
        var energia = new EnergiaFalsa();
        energia.Valores[AjustesExtras.SubUsb + "|" + AjustesExtras.OpcaoSuspensaoUsb] = (1, 1);
        var vivo = new AoVivoFalso();
        var o = new OtimizadorJogos(reg, new MonitoresFalsos(), new PlanosFalsos(), aoVivo: vivo, energia: energia);
        var v = await o.VerificarAsync(Foto(), TestContext.Current.CancellationToken);
        string[] ids = ["teclas", "usb", "inicio-rapido", "trim"];
        Assert.All(ids, id => Assert.Equal(GrupoItem.Corrigir, Assert.Single(v.Itens, i => i.Id == id).Grupo));

        var diario = new DiarioOtimizacao([]);
        var r = await o.AplicarAsync(ids, Foto(), diario, null, TestContext.Current.CancellationToken);
        Assert.All(r, x => Assert.Equal(ResultadoAplicar.Aplicado, x.Resultado));
        Assert.Equal("506", reg.Ler(Colmeia.Usuario, AjustesExtras.ChaveAderencia, "Flags")!.Dados);
        Assert.Equal((0, 0), energia.Valores[AjustesExtras.SubUsb + "|" + AjustesExtras.OpcaoSuspensaoUsb]);
        Assert.Equal(0, reg.Ler(Colmeia.Maquina, AjustesExtras.ChaveInicioRapido, "HiberbootEnabled")!.ComoDword);
        Assert.Contains("teclas", vivo.Chamados);

        await o.DesfazerTudoAsync(diario, TestContext.Current.CancellationToken);
        Assert.Equal("510", reg.Ler(Colmeia.Usuario, AjustesExtras.ChaveAderencia, "Flags")!.Dados);
        Assert.Equal((1, 1), energia.Valores[AjustesExtras.SubUsb + "|" + AjustesExtras.OpcaoSuspensaoUsb]);
        Assert.Equal(1, reg.Ler(Colmeia.Maquina, AjustesExtras.ChaveSistemaArquivos, "DisableDeleteNotification")!.ComoDword);
    }
}
