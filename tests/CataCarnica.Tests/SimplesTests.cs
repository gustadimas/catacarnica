using CataCarnica.Core.Scanning;
using CataCarnica.Core.Simples;
using CataCarnica.Core.Storage;

namespace CataCarnica.Tests;

public class SimplesTests
{
    [Theory]
    [InlineData(23, "Tranquilo")]
    [InlineData(60, "Ocupado")]
    [InlineData(97, "No limite")]
    public void Processador_em_palavras(double pct, string palavra) => Assert.Equal(palavra, PalavrasDesempenho.Processador(pct).Palavra);

    [Fact]
    public void Placa_de_video_cheia_em_jogo_e_normal()
    {
        Assert.Equal("Normal em jogo", PalavrasDesempenho.PlacaDeVideo(87, jogoAberto: true).Palavra);
        Assert.Equal("No limite", PalavrasDesempenho.PlacaDeVideo(97, jogoAberto: false).Palavra);
        Assert.Equal(Tom.Ruim, PalavrasDesempenho.Memoria(0.95).Tom);
        Assert.Equal("Parado", PalavrasDesempenho.Disco(2).Palavra);
    }

    private static ResultadoItem Item(EstadoItem e, string? assinatura, params AchadoMotor[] a) =>
        new("x.exe", e, "CataCarniça", "2", "b", DateTimeOffset.Now, "motivo técnico", assinatura, "ab", a);

    [Fact]
    public void Explicacao_sem_jargao()
    {
        var hash = Item(EstadoItem.DeteccaoLocal, "Malware conhecido", new AchadoMotor("Hash conhecido", VereditoMotor.Detectado, 0, ["x"]));
        Assert.Contains("lista pública", ExplicacaoVerificacao.Explicar(hash), StringComparison.Ordinal);

        var heur = Item(EstadoItem.Suspeito, null, new AchadoMotor("Heurística", VereditoMotor.Suspeito, 80,
            ["[PE01, 20 pts] entropia 7,9", "[PE02, 15 pts] UPX0", "[PE07, 25 pts] VirtualAllocEx", "[CC.Script.PS.Oculto, 15 pts] x", "Redutor: nada."]));
        var t = ExplicacaoVerificacao.Explicar(heur, new Dictionary<string, string> { ["CC.Script.PS.Oculto"] = "evasao" });
        Assert.Equal("Este arquivo esconde o próprio código (comprimido ou cifrado), consegue escrever dentro de outros programas e roda escondido, sem janela. Programas legítimos às vezes fazem isso também.", t);
        Assert.DoesNotContain("PE0", t, StringComparison.Ordinal);
        Assert.Equal("Parece suspeito", ExplicacaoVerificacao.Etiqueta(EstadoItem.Suspeito));
    }

    private static (ItemRanking, Recomendacao) R(string c, long t, CategoriaLimpeza cat) =>
        (new ItemRanking(c, true, t, null, DateTime.MinValue, 0, 1, null), new Recomendacao(cat, "r", "e"));

    [Fact]
    public void Seguro_para_apagar_nao_conta_duas_vezes()
    {
        var itens = new[]
        {
            R(@"C:\Users\d\AppData\Local\Temp", 4_000, CategoriaLimpeza.CandidatoLimpeza),
            R(@"C:\Users\d\AppData\Local\Temp\x", 3_000, CategoriaLimpeza.CandidatoLimpeza),
            R(@"C:\Users\d\AppData\Local\TempX", 10, CategoriaLimpeza.CandidatoLimpeza),
            R(@"C:\Users\d\Downloads", 9_000, CategoriaLimpeza.RevisarAntes),
        };
        var s = ResumoEspaco.SeguroParaApagar(itens);
        Assert.Equal(2, s.Count);
        Assert.Equal(4_010, s.Sum(i => i.Item.TamanhoLogico));
        Assert.Single(ResumoEspaco.RevisarAntes(itens));
    }

    [Fact]
    public void Pastas_que_mais_ocupam_pulam_pastas_que_so_contem_um_filho()
    {
        ItemRanking P(string c, long t) => new(c, true, t, null, DateTime.MinValue, 0, 1, null);
        var pastas = new[]
        {
            P(@"C:\Program Files (x86)", 230), P(@"C:\Program Files (x86)\Steam", 220), P(@"C:\Program Files (x86)\Steam\steamapps\common", 212),
            P(@"C:\Users", 90), P(@"C:\Users\d", 88), P(@"C:\Users\d\Downloads", 38), P(@"C:\Users\d\Videos", 27), P(@"C:\Windows", 30),
        };
        var r = ResumoEspaco.PastasQueMaisOcupam(pastas, 4).Select(p => p.Caminho).ToList();
        Assert.Equal([@"C:\Program Files (x86)\Steam\steamapps\common", @"C:\Users\d", @"C:\Windows"], r.Take(3));
        Assert.Equal(@"Downloads", ResumoEspaco.Amigavel(@"C:\Users\d\Downloads", @"C:\Users\d\"));
    }
}
