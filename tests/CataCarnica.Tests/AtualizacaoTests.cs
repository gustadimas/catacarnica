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
        public List<string?> Pedidos { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Pedidos.Add(request.Headers.Authorization?.ToString());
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
    public async Task Repositorio_privado_usa_endereco_da_api_e_manda_o_acesso_so_para_a_api()
    {
        var ct = TestContext.Current.CancellationToken;
        var zip = ZipComExe();
        var hash = Convert.ToHexStringLower(SHA256.HashData(zip));
        var json = $$"""
            { "tag_name": "v0.1.21", "draft": false, "prerelease": false, "assets": [
              { "name": "CataCarnica-0.1.21-win-x64.zip", "size": {{zip.Length}}, "url": "https://api.github.com/repos/{{Repo}}/releases/assets/111", "browser_download_url": "https://github.com/{{Repo}}/releases/download/v0.1.21/CataCarnica-0.1.21-win-x64.zip" },
              { "name": "CataCarnica-0.1.21-win-x64.zip.sha256", "size": 90, "url": "https://api.github.com/repos/{{Repo}}/releases/assets/112" } ] }
            """;
        var srv = new Servidor(new()
        {
            [$"/repos/{Repo}/releases/latest"] = System.Text.Encoding.UTF8.GetBytes(json),
            [$"/repos/{Repo}/releases/assets/111"] = zip,
            [$"/repos/{Repo}/releases/assets/112"] = System.Text.Encoding.ASCII.GetBytes(hash + "  x.zip"),
        });
        using var http = new HttpClient(srv);
        var s = new ServicoAtualizacao(http, Repo, () => "segredo-de-leitura");
        var v = await s.ProcurarAsync(new Version(0, 1, 19), ct);
        Assert.NotNull(v);
        Assert.Equal("api.github.com", v.Zip.Host);
        using var pasta = new PastaTemporaria();
        Assert.True(File.Exists(Path.Combine(await s.BaixarAsync(v, pasta.Caminho, null, ct), "CataCarnica.exe")));
        Assert.All(srv.Pedidos, p => Assert.Equal("Bearer segredo-de-leitura", p));
        Assert.False(LeitorVersao.UrlConfiavel(new Uri($"https://api.github.com/repos/{Repo}/releases/assets/1/../../x"), Repo));
        Assert.False(LeitorVersao.UrlConfiavel(new Uri("https://api.github.com/repos/outro/repo/releases/assets/1"), Repo));
    }

    [Fact]
    public async Task Sem_release_publicada_nao_ha_atualizacao()
    {
        using var http = new HttpClient(new Servidor([]));
        Assert.Null(await new ServicoAtualizacao(http, Repo).ProcurarAsync(new Version(0, 1, 1), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Com_chave_so_aceita_versao_assinada_por_ela()
    {
        var ct = TestContext.Current.CancellationToken;
        using var chave = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var outra = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var publica = chave.ExportSubjectPublicKeyInfo();
        var zip = ZipComExe();
        var hash = Convert.ToHexStringLower(SHA256.HashData(zip));
        var json = $$"""
            { "tag_name": "v0.1.30", "draft": false, "prerelease": false, "assets": [
              { "name": "CataCarnica-0.1.30-win-x64.zip", "size": {{zip.Length}}, "url": "https://api.github.com/repos/{{Repo}}/releases/assets/201" },
              { "name": "CataCarnica-0.1.30-win-x64.zip.sha256", "size": 90, "url": "https://api.github.com/repos/{{Repo}}/releases/assets/202" },
              { "name": "CataCarnica-0.1.30-win-x64.zip.sig", "size": 90, "url": "https://api.github.com/repos/{{Repo}}/releases/assets/203" } ] }
            """;
        var respostas = new Dictionary<string, byte[]>
        {
            [$"/repos/{Repo}/releases/latest"] = System.Text.Encoding.UTF8.GetBytes(json),
            [$"/repos/{Repo}/releases/assets/201"] = zip,
            [$"/repos/{Repo}/releases/assets/202"] = System.Text.Encoding.ASCII.GetBytes(hash + "  x.zip"),
            [$"/repos/{Repo}/releases/assets/203"] = System.Text.Encoding.ASCII.GetBytes(Convert.ToBase64String(chave.SignData(zip, HashAlgorithmName.SHA256))),
        };
        using var http = new HttpClient(new Servidor(respostas));
        var s = new ServicoAtualizacao(http, Repo, chavePublica: publica);
        var v = await s.ProcurarAsync(new Version(0, 1, 29), ct);
        Assert.NotNull(v?.Assinatura);
        using var pasta = new PastaTemporaria();
        Assert.True(File.Exists(Path.Combine(await s.BaixarAsync(v, pasta.Caminho, null, ct), "CataCarnica.exe")));

        // Assinada por outra chave (ex.: alguém com acesso à conta publicou): recusa.
        respostas[$"/repos/{Repo}/releases/assets/203"] = System.Text.Encoding.ASCII.GetBytes(Convert.ToBase64String(outra.SignData(zip, HashAlgorithmName.SHA256)));
        var e = await Assert.ThrowsAsync<InvalidDataException>(() => s.BaixarAsync(v, pasta.Caminho, null, ct));
        Assert.Contains("não confere", e.Message, StringComparison.Ordinal);

        // Sem assinatura: recusa.
        var semSig = v with { Assinatura = null };
        Assert.Contains("não tem assinatura", (await Assert.ThrowsAsync<InvalidDataException>(() => s.BaixarAsync(semSig, pasta.Caminho, null, ct))).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Zip_seguro_ignora_caminhos_e_nomes_estranhos_e_limita_o_tamanho()
    {
        using var pasta = new PastaTemporaria();
        var zip = Path.Combine(pasta.Caminho, "p.zip");
        using (var z = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            foreach (var nome in new[] { "CataCarnica.exe", "../fora.exe", "sub/CataCarnica.exe", "extra.dll" })
            {
                using var w = new StreamWriter(z.CreateEntry(nome).Open());
                w.Write(new string('x', 1000));
            }
        }

        var destino = Path.Combine(pasta.Caminho, "d");
        var feitos = CataCarnica.Core.Common.ZipSeguro.Extrair(zip, destino, ["CataCarnica.exe"], 10_000);
        Assert.Equal([Path.Combine(destino, "CataCarnica.exe")], feitos);
        Assert.False(File.Exists(Path.Combine(pasta.Caminho, "fora.exe")));
        Assert.Single(Directory.GetFiles(destino));
        Assert.Throws<InvalidDataException>(() => CataCarnica.Core.Common.ZipSeguro.Extrair(zip, destino, ["CataCarnica.exe"], 2_000));
    }

    [Fact]
    public void Chave_publica_do_app_e_p256()
    {
        var chave = AssinaturaVersao.ChavePadrao;
        Assert.NotNull(chave);
        using var ec = ECDsa.Create();
        ec.ImportSubjectPublicKeyInfo(chave, out _);
        Assert.Equal(256, ec.KeySize);
    }
}
