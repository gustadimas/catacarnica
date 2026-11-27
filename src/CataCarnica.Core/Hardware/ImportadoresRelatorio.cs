using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using CataCarnica.Core.Common;

namespace CataCarnica.Core.Hardware;

public sealed record LeituraSensor(
    string Dispositivo,
    string Sensor,
    double? Valor,
    double? Minimo,
    double? Maximo,
    string? Unidade,
    string? Rotulo);

public sealed record RelatorioImportado(
    string Ferramenta,
    string Arquivo,
    DateTimeOffset ImportadoEm,
    DateTimeOffset? ArquivoModificadoEm,
    IReadOnlyList<SecaoHardware> Secoes,
    IReadOnlyList<LeituraSensor> Sensores,
    IReadOnlyList<string> Avisos)
{
    public string Aviso => "Fotografia do momento da exportação" + (ArquivoModificadoEm is { } d ? " (" + Formatos.DataHora(d) + ")" : string.Empty)
        + "; não são leituras ao vivo.";
}

/// <summary>
/// Importadores tolerantes de relatórios gerados pelo próprio usuário (CPU-Z -txt=, HWMonitor File → Save).
/// Seções desconhecidas são preservadas com aviso; o app nunca executa essas ferramentas.
/// </summary>
public static partial class ImportadoresRelatorio
{
    public const long TamanhoMaximo = 8 * 1024 * 1024;

    [GeneratedRegex(@"\t+| {2,}")]
    private static partial Regex Separador();

    [GeneratedRegex(@"^(?<v>-?\d+(?:[.,]\d+)?)\s*(?<u>Volts|V|degC|°C|RPM|W|MHz|GHz|%|A|KB/s|MB/s)?", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex NumeroComUnidade();

    [GeneratedRegex(@"\((?<rotulo>[^()]*)\)\s*$")]
    private static partial Regex RotuloFinal();

    public static string LerTexto(string caminho)
    {
        var info = new FileInfo(caminho);
        if (info.Length > TamanhoMaximo)
        {
            throw new InvalidDataException($"Relatório maior que {TamanhoMaximo / (1024 * 1024)} MiB.");
        }

        var bytes = File.ReadAllBytes(caminho);
        try
        {
            return new UTF8Encoding(false, true).GetString(bytes).TrimStart('﻿');
        }
        catch (DecoderFallbackException)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(1252).GetString(bytes);
        }
    }

    public static RelatorioImportado Importar(string caminho, DateTimeOffset agora)
    {
        var texto = LerTexto(caminho);
        var mod = File.GetLastWriteTime(caminho);
        return Importar(texto, Path.GetFileName(caminho), agora, new DateTimeOffset(mod));
    }

    public static RelatorioImportado Importar(string texto, string arquivo, DateTimeOffset agora, DateTimeOffset? modificado)
    {
        ArgumentNullException.ThrowIfNull(texto);
        var primeira = texto.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? string.Empty;
        if (primeira.StartsWith("CPU-Z TXT Report", StringComparison.OrdinalIgnoreCase))
        {
            return ImportarCpuZ(texto, arquivo, agora, modificado);
        }

        if (texto.Contains("HWMonitor", StringComparison.OrdinalIgnoreCase) || texto.Contains("Hardware monitor", StringComparison.OrdinalIgnoreCase))
        {
            return ImportarHwMonitor(texto, arquivo, agora, modificado);
        }

        throw new InvalidDataException("Formato não reconhecido. Use o relatório TXT do CPU-Z (-txt=) ou o arquivo salvo pelo HWMonitor (File → Save).");
    }

    private static List<(string Secao, List<string> Linhas)> Secoes(string texto)
    {
        var linhas = texto.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var resultado = new List<(string, List<string>)>();
        var atual = ("(início)", new List<string>());
        for (var i = 0; i < linhas.Length; i++)
        {
            var l = linhas[i];
            var prox = i + 1 < linhas.Length ? linhas[i + 1].Trim() : string.Empty;
            if (l.Length > 0 && !char.IsWhiteSpace(l[0]) && prox.Length >= 10 && prox.All(c => c == '-'))
            {
                resultado.Add(atual);
                atual = (l.Trim(), new List<string>());
                i++;
                continue;
            }

            atual.Item2.Add(l);
        }

        resultado.Add(atual);
        return resultado.Where(s => s.Item2.Any(x => !string.IsNullOrWhiteSpace(x))).ToList();
    }

    public static RelatorioImportado ImportarCpuZ(string texto, string arquivo, DateTimeOffset agora, DateTimeOffset? modificado)
    {
        var origem = "CPU-Z (relatório importado)";
        var conhecidas = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Binaries", "Processors", "Processors Information", "Chipset", "Memory SPD", "Monitoring", "Hardware Monitors",
            "DMI", "Graphics", "Display Adapters", "Software", "Loading Times", "Thread dumps", "(início)",
        };
        var interesse = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Processors Information", "Chipset", "Memory SPD", "Display Adapters", "DMI", "Software", "Binaries",
        };
        var secoesHw = new List<SecaoHardware>();
        var sensores = new List<LeituraSensor>();
        var avisos = new List<string>();
        foreach (var (nome, linhas) in Secoes(texto))
        {
            if (!conhecidas.Contains(nome))
            {
                avisos.Add($"Seção desconhecida ignorada: \"{nome}\".");
                continue;
            }

            if (nome.Equals("Hardware Monitors", StringComparison.OrdinalIgnoreCase) || nome.Equals("Monitoring", StringComparison.OrdinalIgnoreCase))
            {
                sensores.AddRange(LerBlocoSensores(linhas));
                continue;
            }

            if (!interesse.Contains(nome))
            {
                continue;
            }

            var campos = new List<CampoHardware>();
            var prefixo = string.Empty;
            foreach (var l in linhas)
            {
                if (string.IsNullOrWhiteSpace(l))
                {
                    continue;
                }

                var indentado = l.StartsWith('\t') || l.StartsWith("  ", StringComparison.Ordinal);
                var partes = Separador().Split(l.Trim(), 2);
                var chave = partes[0].Trim();
                var valor = partes.Length > 1 ? partes[1].Trim() : string.Empty;
                if (!indentado)
                {
                    prefixo = string.IsNullOrEmpty(valor) ? chave : $"{chave} {valor}";
                    if (string.IsNullOrEmpty(valor) || chave.EndsWith('#') || chave.StartsWith("Socket", StringComparison.OrdinalIgnoreCase)
                        || chave.StartsWith("Display adapter", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    prefixo = string.Empty;
                }

                if (campos.Count < 200)
                {
                    campos.Add(new CampoHardware(string.IsNullOrEmpty(prefixo) ? chave : $"{prefixo} · {chave}", valor, origem, modificado ?? agora));
                }
            }

            if (campos.Count > 0)
            {
                secoesHw.Add(new SecaoHardware(nome, campos));
            }
        }

        if (secoesHw.Count == 0 && sensores.Count == 0)
        {
            avisos.Add("Nenhuma seção reconhecida no relatório.");
        }

        return new RelatorioImportado("CPU-Z", arquivo, agora, modificado, secoesHw, sensores, avisos);
    }

    public static RelatorioImportado ImportarHwMonitor(string texto, string arquivo, DateTimeOffset agora, DateTimeOffset? modificado)
    {
        var linhas = texto.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n').ToList();
        var sensores = LerBlocoSensores(linhas);
        var avisos = new List<string>();
        if (sensores.Count == 0)
        {
            avisos.Add("Nenhuma leitura de sensor reconhecida. O layout do TXT do HWMonitor ainda não foi confirmado com arquivo real (teste C-T10).");
        }

        return new RelatorioImportado("HWMonitor", arquivo, agora, modificado, [], sensores, avisos);
    }

    /// <summary>
    /// Linhas como "\tTemperature 0\t41 degC (105 degF) [0x29] (CPU)" ou com três valores (Value/Min/Max).
    /// Valor ausente fica nulo — nunca 0 °C.
    /// </summary>
    public static List<LeituraSensor> LerBlocoSensores(IEnumerable<string> linhas)
    {
        ArgumentNullException.ThrowIfNull(linhas);
        var lista = new List<LeituraSensor>();
        var dispositivo = "Desconhecido";
        foreach (var bruta in linhas)
        {
            if (string.IsNullOrWhiteSpace(bruta))
            {
                continue;
            }

            var indentado = bruta.StartsWith('\t') || bruta.StartsWith("  ", StringComparison.Ordinal);
            var partes = Separador().Split(bruta.Trim()).Where(p => p.Length > 0).ToArray();
            if (!indentado)
            {
                dispositivo = partes.Length > 1 ? partes[^1] : partes[0];
                continue;
            }

            if (partes.Length < 2)
            {
                continue;
            }

            var sensor = partes[0];
            if (!EhNomeSensor(sensor))
            {
                continue;
            }

            var valores = new List<(double V, string? U)>();
            foreach (var p in partes.Skip(1))
            {
                var m = NumeroComUnidade().Match(p.Trim());
                if (m.Success && double.TryParse(m.Groups["v"].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v))
                {
                    valores.Add((v, m.Groups["u"].Success ? Normalizar(m.Groups["u"].Value) : null));
                }
            }

            var rotulo = RotuloFinal().Match(bruta.Trim()) is { Success: true } r ? r.Groups["rotulo"].Value : null;
            if (rotulo is not null && rotulo.Contains("degF", StringComparison.OrdinalIgnoreCase))
            {
                rotulo = null;
            }

            if (valores.Count == 0)
            {
                lista.Add(new LeituraSensor(dispositivo, sensor, null, null, null, null, rotulo));
                continue;
            }

            var unidade = valores[0].U ?? UnidadePorNome(sensor);
            if (valores.Count >= 3 && valores[1].U is not null)
            {
                lista.Add(new LeituraSensor(dispositivo, sensor, valores[0].V, valores[1].V, valores[2].V, unidade, rotulo));
            }
            else
            {
                lista.Add(new LeituraSensor(dispositivo, sensor, valores[0].V, null, null, unidade, rotulo));
            }
        }

        return lista;
    }

    private static bool EhNomeSensor(string s) =>
        s.StartsWith("Temperature", StringComparison.OrdinalIgnoreCase) || s.StartsWith("Voltage", StringComparison.OrdinalIgnoreCase)
        || s.StartsWith("Fan", StringComparison.OrdinalIgnoreCase) || s.StartsWith("Power", StringComparison.OrdinalIgnoreCase)
        || s.StartsWith("Clock", StringComparison.OrdinalIgnoreCase) || s.StartsWith("Utilization", StringComparison.OrdinalIgnoreCase)
        || s.StartsWith("Current", StringComparison.OrdinalIgnoreCase) || s.StartsWith("Speed", StringComparison.OrdinalIgnoreCase);

    private static string? UnidadePorNome(string s) =>
        s.StartsWith("Temperature", StringComparison.OrdinalIgnoreCase) ? "°C"
        : s.StartsWith("Voltage", StringComparison.OrdinalIgnoreCase) ? "V"
        : s.StartsWith("Fan", StringComparison.OrdinalIgnoreCase) ? "RPM"
        : s.StartsWith("Power", StringComparison.OrdinalIgnoreCase) ? "W"
        : null;

    private static string Normalizar(string u) => u.ToUpperInvariant() switch
    {
        "VOLTS" or "V" => "V",
        "DEGC" or "°C" => "°C",
        "RPM" => "RPM",
        "W" => "W",
        "MHZ" => "MHz",
        "GHZ" => "GHz",
        _ => u,
    };
}
