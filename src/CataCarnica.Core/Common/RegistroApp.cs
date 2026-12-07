using System.Globalization;
using System.Text;

namespace CataCarnica.Core.Common;

public enum NivelRegistro
{
    Info,
    Aviso,
    Erro,
}

/// <summary>
/// Registro de tudo o que o app fez (pedido do Dev, 03/12), para conferir e testar: um arquivo por dia em logs\,
/// guardado por 14 dias. Caminhos com o nome do usuário viram %USERPROFILE%; chaves e senhas nunca são gravadas.
/// </summary>
public static class RegistroApp
{
    public const int DiasGuardados = 14;
    private static readonly Lock Trava = new();
    private static string? _pasta;
    private static string _perfil = string.Empty;
    private static string _usuario = string.Empty;
    private static string[] _segredos = [];

    public static string? Pasta => _pasta;

    public static void Iniciar(string pasta, string? perfil = null, string? usuario = null)
    {
        _pasta = pasta;
        _perfil = (perfil ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)).TrimEnd('\\', '/');
        _usuario = usuario ?? Environment.UserName;
        try
        {
            Directory.CreateDirectory(pasta);
            foreach (var f in Directory.EnumerateFiles(pasta, "catacarnica-*.log"))
            {
                if (File.GetLastWriteTimeUtc(f) < DateTime.UtcNow.AddDays(-DiasGuardados))
                {
                    File.Delete(f);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>Para de gravar (desinstalar apagando os dados: a pasta não pode voltar a existir).</summary>
    public static void Desligar() => _pasta = null;

    /// <summary>Valores que nunca podem aparecer no registro (chaves embutidas e a do usuário): viram "[segredo]".</summary>
    public static void Esconder(params string?[] segredos) =>
        _segredos = [.. _segredos.Concat(segredos.Where(x => x is { Length: >= 8 })!).Distinct(StringComparer.Ordinal)!];

    public static void Info(string texto) => Escrever(NivelRegistro.Info, texto, null);

    public static void Aviso(string texto) => Escrever(NivelRegistro.Aviso, texto, null);

    public static void Erro(string texto, Exception? ex = null) => Escrever(NivelRegistro.Erro, texto, ex);

    /// <summary>Troca o caminho do perfil e o nome do usuário por marcadores (dados sanitizados).</summary>
    public static string Sanitizar(string texto)
    {
        if (string.IsNullOrEmpty(texto))
        {
            return texto;
        }

        var t = texto;
        foreach (var segredo in _segredos)
        {
            t = t.Replace(segredo, "[segredo]", StringComparison.Ordinal);
        }

        t = System.Text.RegularExpressions.Regex.Replace(t, @"\b(gh[pousr]_[A-Za-z0-9]{20,}|github_pat_[A-Za-z0-9_]{20,})", "[segredo]");
        t = _perfil.Length > 3 ? t.Replace(_perfil, "%USERPROFILE%", StringComparison.OrdinalIgnoreCase) : t;
        if (_usuario.Length >= 3)
        {
            t = t.Replace("\\" + _usuario + "\\", "\\%USERNAME%\\", StringComparison.OrdinalIgnoreCase);
        }

        return t;
    }

    public static string Linha(DateTimeOffset em, NivelRegistro nivel, string texto) =>
        $"{em.ToLocalTime().ToString("dd/MM HH:mm:ss", CultureInfo.InvariantCulture)}  {Rotulo(nivel),-5} {texto}";

    private static string Rotulo(NivelRegistro n) => n switch
    {
        NivelRegistro.Aviso => "AVISO",
        NivelRegistro.Erro => "ERRO",
        _ => "INFO",
    };

    private static void Escrever(NivelRegistro nivel, string texto, Exception? ex)
    {
        if (_pasta is null)
        {
            return;
        }

        var sb = new StringBuilder(Linha(DateTimeOffset.Now, nivel, Sanitizar(texto.ReplaceLineEndings(" "))));
        if (ex is not null)
        {
            sb.Append(" | ").Append(ex.GetType().Name).Append(": ").Append(Sanitizar(ex.Message.ReplaceLineEndings(" ")));
            foreach (var l in (ex.StackTrace ?? string.Empty).Split('\n', StringSplitOptions.RemoveEmptyEntries).Take(12))
            {
                sb.Append(Environment.NewLine).Append("      ").Append(Sanitizar(l.Trim()));
            }
        }

        var arquivo = Path.Combine(_pasta, $"catacarnica-{DateTime.Now:yyyyMMdd}.log");
        lock (Trava)
        {
            try
            {
                File.AppendAllText(arquivo, sb.Append(Environment.NewLine).ToString(), Encoding.UTF8);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    /// <summary>As linhas dos últimos dias, da mais antiga para a mais nova (no máximo <paramref name="maximo"/>).</summary>
    public static IReadOnlyList<string> Ler(int maximo = 3000)
    {
        if (_pasta is null || !Directory.Exists(_pasta))
        {
            return [];
        }

        var linhas = new List<string>();
        lock (Trava)
        {
            foreach (var f in Directory.EnumerateFiles(_pasta, "catacarnica-*.log").Order(StringComparer.Ordinal))
            {
                try
                {
                    linhas.AddRange(File.ReadAllLines(f, Encoding.UTF8));
                }
                catch (IOException)
                {
                }
            }
        }

        return linhas.Count > maximo ? linhas[^maximo..] : linhas;
    }
}

/// <summary>Filtro "Só erros" da tela Registro do app: a linha de erro e as linhas da pilha logo abaixo dela.</summary>
public static class RegistroFiltro
{
    public static bool EhErro(string linha) => linha.Length > 16 && linha.AsSpan(16).TrimStart().StartsWith("ERRO", StringComparison.Ordinal);

    public static int ContarErros(IEnumerable<string> linhas) => linhas.Count(EhErro);

    public static IReadOnlyList<string> SoErros(IReadOnlyList<string> linhas)
    {
        var saida = new List<string>();
        var dentro = false;
        foreach (var l in linhas)
        {
            if (l.StartsWith(' '))
            {
                if (dentro)
                {
                    saida.Add(l);
                }

                continue;
            }

            dentro = EhErro(l);
            if (dentro)
            {
                saida.Add(l);
            }
        }

        return saida;
    }
}
