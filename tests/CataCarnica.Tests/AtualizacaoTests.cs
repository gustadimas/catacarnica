using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using CataCarnica.Core.Atualizacao;
using Xunit;

namespace CataCarnica.Tests;

public sealed class AtualizacaoTests
{
    private const string Repo = "gustadimas/catacarnica-releases";

    private static string Release(string tag, string host = "github.com", bool prerelease = false) => $$"""
        {
          "tag_name": "{{tag}}", "draft": false, "prerelease": {{(prerelease ? "true" : "false")}}, "body": "Notas",
          "assets": [
            { "name": "CataCarnica-0.1.20-win-x64.zip", "size": 1234, "browser_download_url": "https://{{host}}/{{Repo}}/releases/download/{{tag}}/CataCarnica-0.1.20-win-x64.zip" },
            { "name": "CataCarnica-0.1.20-win-x64.zip.sha256", "size": 90, "browser_download_url": "https://{{host}}/{{Repo}}/releases/download/{{tag}}/CataCarnica-0.1.20-win-x64.zip.sha256" }
          ]
        }
        """;

    [Theory]
    [InlineData("v0.1.20", "0.1.20")]
    [InlineData("0.1.7", "0.1.7")]
    [InlineData("v1.2", null)]
    [InlineData("nada", null)]
    public void Tag(string tag, string? esperado) => Assert.Equal(esperado, LeitorVersao.DaTag(tag)?.ToString(3));

    [Fact]
    public void Compara_ignorando_a_quarta_parte()
    {
        Assert.True(LeitorVersao.EhMaisNova(new Version(0, 1, 20), new Version(0, 1, 13, 0)));
        Assert.False(LeitorVersao.EhMaisNova(new Version(0, 1, 13), new Version(0, 1, 13, 0)));
        Assert.False(LeitorVersao.EhMaisNova(new Version(0, 1, 9), new Version(0, 1, 13)));
    }

    [Fact]
    public void Le_release_e_recusa_host_estranho_e_prerelease()
    {
        var v = LeitorVersao.Ler(Release("v0.1.20"), Repo);
        Assert.NotNull(v);
        Assert.Equal(new Version(0, 1, 20), v.Versao);
        Assert.EndsWith(".zip", v.Zip.AbsolutePath, StringComparison.Ordinal);
        Assert.EndsWith(".sha256", v.Sha256.AbsolutePath, StringComparison.Ordinal);
        Assert.Null(LeitorVersao.Ler(Release("v0.1.20", host: "evil.example"), Repo));
        Assert.Null(LeitorVersao.Ler(Release("v0.1.20", prerelease: true), Repo));
    }

    [Fact]
    public void Hash_esperado()
    {
        var h = new string('a', 64);
        Assert.Equal(h, LeitorVersao.HashEsperado($"{h.ToUpperInvariant()}  CataCarnica-0.1.20-win-x64.zip\r\n"));
        Assert.Null(LeitorVersao.HashEsperado("nao-e-hash arquivo.zip"));
    }

    private sealed class Servidor(Dictionary<string, byte[]> respostas) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var chave = request.RequestUri!.AbsolutePath;
            return Task.FromResult(respostas.TryGetValue(chave, out var b)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(b) }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    private static byte[] ZipComExe()
    {
        using var ms = new MemoryStream();
        using (var z = new ZipArchive(ms, ZipArchiveMode.Create, true))
        {
            using var w = new StreamWriter(z.CreateEntry("CataCarnica.exe").Open());
            w.Write("exe falso");
        }

        return ms.ToArray();
    }

    [Fact]
    public async Task Procura_baixa_confere_e_extrai_e_recusa_hash_errado()
    {
        var ct = TestContext.Current.CancellationToken;
        var zip = ZipComExe();
        var hash = Convert.ToHexStringLower(SHA256.HashData(zip));
        var baseUrl = $"/{Repo}/releases/download/v0.1.20/CataCarnica-0.1.20-win-x64.zip";
        var respostas = new Dictionary<string, byte[]>
        {
            [$"/repos/{Repo}/releases/latest"] = System.Text.Encoding.UTF8.GetBytes(Release("v0.1.20")),
            [baseUrl] = zip,
            [baseUrl + ".sha256"] = System.Text.Encoding.ASCII.GetBytes(hash + "  CataCarnica-0.1.20-win-x64.zip"),
        };
        using var http = new HttpClient(new Servidor(respostas));
        var s = new ServicoAtualizacao(http, Repo);

        Assert.Null(await s.ProcurarAsync(new Version(0, 1, 20), ct));
        var v = await s.ProcurarAsync(new Version(0, 1, 13), ct);
        Assert.NotNull(v);

        using var pasta = new PastaTemporaria();
        var extraida = await s.BaixarAsync(v, pasta.Caminho, null, ct);
        Assert.True(File.Exists(Path.Combine(extraida, "CataCarnica.exe")));

        respostas[baseUrl + ".sha256"] = System.Text.Encoding.ASCII.GetBytes(new string('0', 64) + "  x.zip");
        await Assert.ThrowsAsync<InvalidDataException>(() => s.BaixarAsync(v, pasta.Caminho, null, ct));
    }

    [Fact]
    public async Task Sem_release_publicada_nao_ha_atualizacao()
    {
        using var http = new HttpClient(new Servidor([]));
        Assert.Null(await new ServicoAtualizacao(http, Repo).ProcurarAsync(new Version(0, 1, 1), TestContext.Current.CancellationToken));
    }
}
