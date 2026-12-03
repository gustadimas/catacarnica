using System.Diagnostics;
using System.Text.Json;
using CataCarnica.Core.Scanning.Programas;
using Microsoft.Win32;

namespace CataCarnica.Windows.Seguranca.Programas;

/// <summary>Lê as extensões dos navegadores (só leitura) e as políticas que forçam instalação.</summary>
public static class ColetorExtensoes
{
    private sealed record Navegador(string Nome, string Dados, bool PerfilNaRaiz, string? Politica, string Exe, string PaginaExtensoes);

    private static IEnumerable<Navegador> Navegadores()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        yield return new("Chrome", Path.Combine(local, "Google", "Chrome", "User Data"), false, @"Google\Chrome", "chrome.exe", "chrome://extensions/");
        yield return new("Edge", Path.Combine(local, "Microsoft", "Edge", "User Data"), false, @"Microsoft\Edge", "msedge.exe", "edge://extensions/");
        yield return new("Brave", Path.Combine(local, "BraveSoftware", "Brave-Browser", "User Data"), false, @"BraveSoftware\Brave", "brave.exe", "brave://extensions/");
        yield return new("Vivaldi", Path.Combine(local, "Vivaldi", "User Data"), false, null, "vivaldi.exe", "vivaldi://extensions/");
        yield return new("Opera", Path.Combine(roaming, "Opera Software", "Opera Stable"), true, null, "opera.exe", "opera://extensions/");
        yield return new("Opera GX", Path.Combine(roaming, "Opera Software", "Opera GX Stable"), true, null, "opera.exe", "opera://extensions/");
    }

    public static IReadOnlyList<ExtensaoNavegador> Ler()
    {
        var saida = new List<ExtensaoNavegador>();
        foreach (var n in Navegadores())
        {
            var forcadas = Politicas(n.Politica);
            try
            {
                if (!Directory.Exists(n.Dados))
                {
                    continue;
                }

                var perfis = n.PerfilNaRaiz
                    ? [n.Dados]
                    : Directory.EnumerateDirectories(n.Dados).Where(d => Path.GetFileName(d) is "Default" || Path.GetFileName(d).StartsWith("Profile ", StringComparison.Ordinal)).ToList();
                foreach (var perfil in perfis)
                {
                    var nomePerfil = n.PerfilNaRaiz ? "Padrão" : NomePerfil(perfil);
                    var pastaExt = Path.Combine(perfil, "Extensions");
                    if (!Directory.Exists(pastaExt))
                    {
                        continue;
                    }

                    foreach (var pastaId in Directory.EnumerateDirectories(pastaExt))
                    {
                        var id = Path.GetFileName(pastaId);
                        if (id.Length != 32 || id == "Temp")
                        {
                            continue;
                        }

                        var versao = Directory.EnumerateDirectories(pastaId).OrderByDescending(d => File.GetLastWriteTimeUtc(d)).FirstOrDefault();
                        var manifesto = versao is null ? null : Path.Combine(versao, "manifest.json");
                        if (manifesto is null || !File.Exists(manifesto))
                        {
                            continue;
                        }

                        if (Ler(manifesto, 2 << 20) is not { } texto)
                        {
                            continue;
                        }

                        var e = LeitorExtensoes.Chromium(n.Nome, nomePerfil, id, texto, versao!, chave => Mensagem(versao!, texto, chave));
                        if (e is null)
                        {
                            continue;
                        }

                        var pol = forcadas.FirstOrDefault(f => f.Dados.StartsWith(id, StringComparison.OrdinalIgnoreCase));
                        saida.Add(pol is null ? e : e with { PorPolitica = true, Politica = pol });
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }

            // Forçadas por política que ainda não foram baixadas também contam.
            foreach (var f in forcadas)
            {
                var id = f.Dados.Split(';')[0].Trim();
                if (!saida.Any(s => s.Navegador == n.Nome && string.Equals(s.Id, id, StringComparison.OrdinalIgnoreCase)))
                {
                    saida.Add(new ExtensaoNavegador(n.Nome, "Todos", id, "Extensão forçada " + id, null, false, true, false, false, false, f.Chave) { Politica = f });
                }
            }
        }

        saida.AddRange(Firefox());
        return saida;
    }

    private static List<ExtensaoNavegador> Firefox()
    {
        var raiz = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Mozilla", "Firefox", "Profiles");
        var saida = new List<ExtensaoNavegador>();
        try
        {
            if (!Directory.Exists(raiz))
            {
                return saida;
            }

            foreach (var p in Directory.EnumerateDirectories(raiz))
            {
                var arq = Path.Combine(p, "extensions.json");
                if (Ler(arq, 32 << 20) is { } json)
                {
                    var nome = Path.GetFileName(p);
                    var ponto = nome.IndexOf('.', StringComparison.Ordinal);
                    saida.AddRange(LeitorExtensoes.Firefox(ponto >= 0 ? nome[(ponto + 1)..] : nome, json, p));
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        return saida;
    }

    /// <summary>Arquivo de outro programa: só lê se existir e for de tamanho razoável.</summary>
    private static string? Ler(string arquivo, long limite)
    {
        try
        {
            var fi = new FileInfo(arquivo);
            return fi.Exists && fi.Length <= limite ? File.ReadAllText(arquivo) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string NomePerfil(string perfil)
    {
        var nome = Path.GetFileName(perfil);
        return nome == "Default" ? "Perfil principal" : nome.Replace("Profile ", "Perfil ", StringComparison.Ordinal);
    }

    private static string? Mensagem(string pasta, string manifesto, string chave)
    {
        string? padrao = null;
        try
        {
            using var doc = JsonDocument.Parse(manifesto, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            if (doc.RootElement.TryGetProperty("default_locale", out var d) && d.ValueKind == JsonValueKind.String)
            {
                padrao = d.GetString();
            }
        }
        catch (JsonException)
        {
        }

        foreach (var idioma in new[] { "pt_BR", "pt_PT", "pt", padrao, "en", "en_US" })
        {
            if (idioma is null)
            {
                continue;
            }

            var arq = Path.Combine(pasta, "_locales", idioma, "messages.json");
            if (Ler(arq, 2 << 20) is { } msgs && LeitorExtensoes.Mensagem(msgs, chave) is { } m)
            {
                return m;
            }
        }

        return null;
    }

    private static List<PoliticaExtensao> Politicas(string? sub)
    {
        var saida = new List<PoliticaExtensao>();
        if (sub is null)
        {
            return saida;
        }

        foreach (var (raiz, rotulo) in new[] { (Registry.LocalMachine, "HKLM"), (Registry.CurrentUser, "HKCU") })
        {
            var caminho = $@"SOFTWARE\Policies\{sub}\ExtensionInstallForcelist";
            try
            {
                using var k = raiz.OpenSubKey(caminho);
                if (k is null)
                {
                    continue;
                }

                foreach (var v in k.GetValueNames())
                {
                    if (k.GetValue(v) is string dados && dados.Length > 0)
                    {
                        saida.Add(new PoliticaExtensao($@"{rotulo}\{caminho}", v, dados));
                    }
                }
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
            {
            }
        }

        return saida;
    }

    /// <summary>Apaga o valor da política que força a extensão. O navegador a remove sozinho na próxima vez que abrir.</summary>
    public static string? TirarPolitica(PoliticaExtensao p)
    {
        try
        {
            var (raiz, sub) = Dividir(p.Chave);
            using var k = raiz.OpenSubKey(sub, writable: true);
            k?.DeleteValue(p.Valor, throwOnMissingValue: false);
            return null;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return "O Windows não deixou mudar a política: " + ex.Message;
        }
    }

    public static string? DevolverPolitica(PoliticaExtensao p)
    {
        try
        {
            var (raiz, sub) = Dividir(p.Chave);
            using var k = raiz.CreateSubKey(sub, writable: true);
            k.SetValue(p.Valor, p.Dados, RegistryValueKind.String);
            return null;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return "O Windows não deixou devolver a política: " + ex.Message;
        }
    }

    private static (RegistryKey Raiz, string Sub) Dividir(string chave) =>
        chave.StartsWith(@"HKLM\", StringComparison.Ordinal) ? (Registry.LocalMachine, chave[5..]) : (Registry.CurrentUser, chave[5..]);

    /// <summary>Abre a página de extensões do navegador (ou a pasta, se não achar o navegador).</summary>
    public static void AbrirPagina(ExtensaoNavegador e)
    {
        var n = Navegadores().FirstOrDefault(x => x.Nome == e.Navegador);
        var (exe, pagina) = e.Navegador == "Firefox" ? ("firefox.exe", "about:addons") : (n?.Exe, n?.PaginaExtensoes);
        var caminho = exe is null ? null : CaminhoApp(exe);
        try
        {
            if (caminho is not null && pagina is not null)
            {
                Process.Start(new ProcessStartInfo(caminho, pagina) { UseShellExecute = false })?.Dispose();
                return;
            }

            if (Directory.Exists(e.Pasta))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{e.Pasta}\"") { UseShellExecute = false })?.Dispose();
            }
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
        }
    }

    private static string? CaminhoApp(string exe)
    {
        foreach (var raiz in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            try
            {
                using var k = raiz.OpenSubKey($@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\{exe}");
                if (k?.GetValue(null) is string c && File.Exists(c.Trim('"')))
                {
                    return c.Trim('"');
                }
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
            {
            }
        }

        var opera = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Opera", "launcher.exe");
        return exe == "opera.exe" && File.Exists(opera) ? opera : null;
    }
}
