using System.Buffers.Binary;
using System.Text;

namespace CataCarnica.Core.Scanning.Proprio;

/// <summary>Um motivo heurístico, com família (para o teto por família) e texto em linguagem simples.</summary>
public sealed record Sinal(string Id, string Familia, int Pontos, string Descricao);

public sealed record AvaliacaoHeuristica(IReadOnlyList<Sinal> Sinais, int Pontos, int Familias, bool Suspeito, bool Atencao, string? Redutor);

public enum EstadoAssinatura
{
    NaoVerificada,
    SemAssinatura,
    Valida,
    CatalogoWindows,
    Invalida,
    NaoConfiavel,
    Falha,
}

public sealed record ResultadoAssinatura(EstadoAssinatura Estado, string? Signatario, string Detalhe)
{
    public static readonly ResultadoAssinatura NaoVerificada = new(EstadoAssinatura.NaoVerificada, null, "Assinatura não verificada.");

    public bool Permitido => Estado is EstadoAssinatura.Valida or EstadoAssinatura.CatalogoWindows;
}

/// <summary>Verificação Authenticode/catálogo (implementada no projeto Windows com WinVerifyTrust).</summary>
public interface IVerificadorAssinatura
{
    ResultadoAssinatura Verificar(string caminho);
}

/// <summary>Pontuação heurística (docs/research/v2/V §6): teto de 40 por família; Suspeito com ≥ 60 pontos e ≥ 2 famílias.</summary>
public static class PontuacaoHeuristica
{
    public const int Limiar = 60;
    public const int LimiarAtencao = 35;
    public const int TetoFamilia = 40;
    public const int MinimoFamilias = 2;

    public static AvaliacaoHeuristica Avaliar(IEnumerable<Sinal> sinais, ResultadoAssinatura assinatura)
    {
        ArgumentNullException.ThrowIfNull(sinais);
        ArgumentNullException.ThrowIfNull(assinatura);
        var lista = sinais.GroupBy(s => s.Id).Select(g => g.First()).ToList();
        var porFamilia = lista.GroupBy(s => s.Familia).ToDictionary(g => g.Key, g => Math.Min(TetoFamilia, g.Sum(s => s.Pontos)));
        var total = porFamilia.Values.Sum();
        var familias = porFamilia.Count(kv => kv.Value > 0);
        string? redutor = null;
        if (assinatura.Estado == EstadoAssinatura.Valida)
        {
            total = Math.Min(40, (int)Math.Round(total * 0.4));
            redutor = $"assinatura digital válida{(assinatura.Signatario is { } s ? $" de {s}" : string.Empty)} (pontuação × 0,4, teto 40)";
        }

        return new AvaliacaoHeuristica(lista, total, familias, total >= Limiar && familias >= MinimoFamilias, total >= LimiarAtencao, redutor);
    }
}

/// <summary>Sinais estruturais de executáveis PE (PE01–PE15).</summary>
public static class HeuristicaPe
{
    private static readonly string[] SecoesPacker =
        ["UPX0", "UPX1", "UPX2", ".aspack", ".adata", ".themida", ".vmp0", ".vmp1", ".enigma1", ".enigma2", ".petite", "MPRESS1", "MPRESS2", ".nsp0", ".nsp1"];

    public static List<Sinal> Avaliar(InfoPe pe, IFonteBytes fonte, bool instalador)
    {
        ArgumentNullException.ThrowIfNull(pe);
        ArgumentNullException.ThrowIfNull(fonte);
        var s = new List<Sinal>();
        if (pe.Problemas.Count > 0)
        {
            s.Add(new("PE00", "estrutura", 10, "Executável malformado: " + string.Join("; ", pe.Problemas.Take(3)) + "."));
        }

        if (pe.Secoes.Count == 0)
        {
            return s;
        }

        if (!instalador)
        {
            foreach (var sec in pe.Secoes.Where(x => x.Executavel && x.TamanhoBruto >= 4096))
            {
                var h = ParserPe.EntropiaTrecho(fonte, sec.PonteiroBruto, sec.TamanhoBruto);
                if (h >= 7.2)
                {
                    s.Add(new("PE01", "empacotamento", 20, $"Código da seção {sec.Nome} parece comprimido ou cifrado (entropia {h:0.00} de 8). Compressores legítimos como o UPX também fazem isso."));
                    break;
                }
            }
        }

        var packer = pe.Secoes.FirstOrDefault(x => SecoesPacker.Contains(x.Nome, StringComparer.OrdinalIgnoreCase));
        if (packer is not null)
        {
            s.Add(new("PE02", "empacotamento", 15, $"Seção com nome de empacotador conhecido ({packer.Nome})."));
        }

        var rwx = pe.Secoes.FirstOrDefault(x => x.Executavel && x.Gravavel);
        if (rwx is not null)
        {
            s.Add(new("PE03", "estrutura", 20, $"Seção {rwx.Nome} é ao mesmo tempo gravável e executável (comum em código que se modifica)."));
        }

        if (pe.PontoEntrada != 0)
        {
            var secEp = pe.SecaoDoPontoEntrada;
            if (secEp is null || !secEp.Executavel)
            {
                s.Add(new("PE04", "estrutura", 25, secEp is null ? "O ponto de entrada fica fora de todas as seções." : $"O ponto de entrada fica numa seção não executável ({secEp.Nome})."));
            }
            else if (pe.Secoes.Count > 1 && ReferenceEquals(secEp, pe.Secoes[^1]) && secEp.Nome is not (".text" or "CODE"))
            {
                s.Add(new("PE05", "estrutura", 10, $"O ponto de entrada fica na última seção ({secEp.Nome}), padrão de empacotadores."));
            }
        }

        if (pe.Importacoes.Count is > 0 and <= 4 && pe.ImportaPrefixo("LoadLibrary") && pe.Importa("GetProcAddress"))
        {
            s.Add(new("PE06", "estrutura", 15, "Importa quase nada além de LoadLibrary/GetProcAddress: as funções reais são resolvidas escondidas em tempo de execução."));
        }

        if (pe.Importa("VirtualAllocEx") && pe.Importa("WriteProcessMemory") && (pe.Importa("CreateRemoteThread") || pe.Importa("NtCreateThreadEx") || pe.Importa("QueueUserAPC")))
        {
            s.Add(new("PE07", "injecao", 25, "Importa funções para escrever e executar código em outro processo (VirtualAllocEx, WriteProcessMemory, CreateRemoteThread). Depuradores e anti-cheats também fazem isso."));
        }

        if ((pe.Importa("SetWindowsHookExA") || pe.Importa("SetWindowsHookExW")) && (pe.Importa("GetAsyncKeyState") || pe.Importa("GetKeyState") || pe.Importa("GetKeyboardState")))
        {
            s.Add(new("PE08", "espionagem", 15, "Combina gancho global de janelas com leitura de teclas (padrão de keylogger; também usado por atalhos globais)."));
        }

        if ((pe.Importa("CryptEncrypt") || pe.Importa("BCryptEncrypt")) && pe.ImportaPrefixo("FindFirstFile") && pe.ImportaPrefixo("FindNextFile")
            && (pe.ImportaPrefixo("MoveFileEx") || pe.ImportaPrefixo("DeleteFile")))
        {
            s.Add(new("PE09", "cifragem", 10, "Cifra dados, percorre pastas e move/apaga arquivos (padrão de ransomware; também de ferramentas de backup)."));
        }

        if (pe.TlsComCallbacks)
        {
            s.Add(new("PE10", "estrutura", 5, "Tem callbacks TLS, código que roda antes do ponto de entrada."));
        }

        var overlay = pe.Overlay(fonte.Tamanho);
        if (!instalador && overlay > fonte.Tamanho / 2 && overlay >= 4096)
        {
            var h = ParserPe.EntropiaTrecho(fonte, pe.FimDados, overlay);
            if (h >= 7.5)
            {
                s.Add(new("PE11", "empacotamento", 10, $"Mais da metade do arquivo são dados anexados depois do executável, comprimidos ou cifrados (entropia {h:0.00})."));
            }
        }

        if (!instalador)
        {
            Span<byte> mz = stackalloc byte[2];
            foreach (var r in pe.Rcdata.Where(r => r.Tamanho >= 32 * 1024))
            {
                if (fonte.Ler(r.Offset, mz) == 2 && ParserPe.PareceMz(mz))
                {
                    s.Add(new("PE12", "embutido", 15, $"Carrega outro executável inteiro escondido como recurso ({r.Tamanho / 1024} KiB)."));
                    break;
                }
            }
        }

        return s;
    }
}

/// <summary>Sinais pelo nome e pelo lugar do arquivo (PE13, PE14).</summary>
public static class HeuristicaNome
{
    private static readonly string[] ExtExecutaveis = [".exe", ".scr", ".com", ".pif", ".bat", ".cmd", ".js", ".jse", ".vbs", ".vbe", ".wsf", ".hta", ".ps1", ".msi", ".lnk", ".cpl"];

    private static readonly string[] ExtDocumentos =
        [".pdf", ".doc", ".docx", ".xls", ".xlsx", ".ppt", ".pptx", ".txt", ".rtf", ".jpg", ".jpeg", ".png", ".gif", ".mp3", ".mp4", ".avi", ".zip", ".rar", ".csv", ".html"];

    public static bool Executavel(string caminho) => ExtExecutaveis.Contains(Path.GetExtension(caminho), StringComparer.OrdinalIgnoreCase);

    public static Sinal? Engano(string caminho)
    {
        var nome = Path.GetFileName(caminho);
        if (!Executavel(nome))
        {
            return null;
        }

        if (nome.Contains('‮', StringComparison.Ordinal))
        {
            return new("PE13", "engano", 30, "O nome usa um caractere invisível que inverte o texto (U+202E) para esconder a extensão real.");
        }

        var semExt = Path.GetFileNameWithoutExtension(nome);
        if (ExtDocumentos.Contains(Path.GetExtension(semExt), StringComparer.OrdinalIgnoreCase))
        {
            return new("PE13", "engano", 30, $"Extensão dupla: parece \"{semExt}\", mas é um {Path.GetExtension(nome)} executável.");
        }

        return semExt.EndsWith("     ", StringComparison.Ordinal)
            ? new("PE13", "engano", 30, "Muitos espaços antes da extensão para empurrá-la para fora da vista.")
            : null;
    }

    public static Sinal? Contexto(string caminho, IReadOnlyList<string> pastasDeRisco, ResultadoAssinatura assinatura)
    {
        ArgumentNullException.ThrowIfNull(pastasDeRisco);
        ArgumentNullException.ThrowIfNull(assinatura);
        if (assinatura.Estado != EstadoAssinatura.SemAssinatura)
        {
            return null;
        }

        var p = Path.GetFullPath(caminho);
        return pastasDeRisco.Any(r => p.StartsWith(r.TrimEnd('\\', '/') + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            ? new("PE14", "contexto", 5, "Executável sem assinatura numa pasta onde chegam downloads ou arquivos temporários.")
            : null;
    }
}

/// <summary>Sinais de scripts que não cabem em cadeias simples (SC02, SC08) e decodificação de -EncodedCommand.</summary>
public static class HeuristicaScript
{
    public static readonly string[] Extensoes = [".ps1", ".psm1", ".vbs", ".vbe", ".js", ".jse", ".wsf", ".hta", ".bat", ".cmd"];

    public static bool EhScript(string caminho) => Extensoes.Contains(Path.GetExtension(caminho), StringComparer.OrdinalIgnoreCase);

    /// <summary>Decodifica texto (BOM UTF-8/UTF-16; senão UTF-8 com recuo para Latin-1).</summary>
    public static string Decodificar(ReadOnlySpan<byte> d)
    {
        if (d.Length >= 2 && d[0] == 0xFF && d[1] == 0xFE)
        {
            return Encoding.Unicode.GetString(d[2..]);
        }

        if (d.Length >= 2 && d[0] == 0xFE && d[1] == 0xFF)
        {
            return Encoding.BigEndianUnicode.GetString(d[2..]);
        }

        if (d.Length >= 3 && d[0] == 0xEF && d[1] == 0xBB && d[2] == 0xBF)
        {
            d = d[3..];
        }

        try
        {
            return new UTF8Encoding(false, true).GetString(d);
        }
        catch (DecoderFallbackException)
        {
            return Encoding.Latin1.GetString(d);
        }
    }

    /// <summary>Remove truques de ofuscação simples (crase, circunflexo, concatenação "+") antes de casar regras.</summary>
    public static string Normalizar(string texto)
    {
        ArgumentNullException.ThrowIfNull(texto);
        var sb = new StringBuilder(texto.Length);
        for (var i = 0; i < texto.Length; i++)
        {
            var c = texto[i];
            if (c is '`' or '^')
            {
                continue;
            }

            if (c is '"' or '\'' && i + 2 < texto.Length && texto[i + 1] == '+' && texto[i + 2] == c)
            {
                i += 2;
                continue;
            }

            sb.Append(c);
        }

        return sb.ToString();
    }

    /// <summary>Procura -EncodedCommand/-enc/-e seguido de base64 longo; devolve o comando decodificado (UTF-16LE).</summary>
    public static string? ComandoCodificado(string texto, int minimo = 200)
    {
        ArgumentNullException.ThrowIfNull(texto);
        var t = texto.AsSpan();
        for (var i = 0; i < t.Length - 3; i++)
        {
            if (t[i] != '-' || (i > 0 && !char.IsWhiteSpace(t[i - 1])))
            {
                continue;
            }

            var j = i + 1;
            while (j < t.Length && char.IsAsciiLetter(t[j]))
            {
                j++;
            }

            var opcao = t[(i + 1)..j];
            var valida = opcao.Equals("ec", StringComparison.OrdinalIgnoreCase)
                || (opcao.Length > 0 && "encodedcommand".AsSpan().StartsWith(opcao, StringComparison.OrdinalIgnoreCase));
            if (!valida)
            {
                continue;
            }

            while (j < t.Length && (char.IsWhiteSpace(t[j]) || t[j] is '"' or '\''))
            {
                j++;
            }

            var k = j;
            while (k < t.Length && (char.IsAsciiLetterOrDigit(t[k]) || t[k] is '+' or '/' or '='))
            {
                k++;
            }

            if (k - j >= minimo)
            {
                var b64 = t[j..k].ToString();
                try
                {
                    var bytes = Convert.FromBase64String(b64.PadRight(b64.Length + ((4 - (b64.Length % 4)) % 4), '='));
                    return Encoding.Unicode.GetString(bytes);
                }
                catch (FormatException)
                {
                    return null;
                }
            }
        }

        return null;
    }

    public static List<Sinal> Avaliar(string texto)
    {
        ArgumentNullException.ThrowIfNull(texto);
        var s = new List<Sinal>();
        if (ComandoCodificado(texto) is not null)
        {
            s.Add(new("SC02", "ofuscacao", 25, "Passa um comando PowerShell longo codificado em base64 (-EncodedCommand), escondendo o que será executado."));
        }

        var kib = Math.Max(1, texto.Length / 1024.0);
        var truques = texto.Count(c => c is '`' or '^') + CountOcorrencias(texto, "\"+\"") + CountOcorrencias(texto, "'+'");
        if (truques / kib > 30 || MaiorBlocoBase64(texto) >= 1024)
        {
            s.Add(new("SC08", "ofuscacao", 10, "Texto com muitos caracteres de ofuscação ou bloco base64 grande."));
        }

        return s;
    }

    private static int CountOcorrencias(string t, string p)
    {
        int n = 0, i = 0;
        while ((i = t.IndexOf(p, i, StringComparison.Ordinal)) >= 0)
        {
            n++;
            i += p.Length;
        }

        return n;
    }

    private static int MaiorBlocoBase64(string t)
    {
        int maior = 0, atual = 0;
        foreach (var c in t)
        {
            if (char.IsAsciiLetterOrDigit(c) || c is '+' or '/' or '=')
            {
                atual++;
                maior = Math.Max(maior, atual);
            }
            else
            {
                atual = 0;
            }
        }

        return maior;
    }
}

public sealed record InfoLnk(string? Alvo, string? Argumentos, string? Icone, string? DadosIdList);

/// <summary>Leitor próprio de atalhos .lnk (MS-SHLLINK) e sinais LN01–LN03.</summary>
public static class HeuristicaLnk
{
    private static readonly byte[] Clsid = [0x01, 0x14, 0x02, 0x00, 0x00, 0x00, 0x00, 0x00, 0xC0, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x46];
    private static readonly string[] Shells = ["powershell", "pwsh", "cmd.exe", "mshta", "wscript", "cscript", "rundll32", "regsvr32", "conhost"];

    public static bool PareceLnk(ReadOnlySpan<byte> d) => d.Length >= 76 && BinaryPrimitives.ReadUInt32LittleEndian(d) == 0x4C && d.Slice(4, 16).SequenceEqual(Clsid);

    public static InfoLnk? Ler(ReadOnlySpan<byte> d)
    {
        if (!PareceLnk(d))
        {
            return null;
        }

        var flags = BinaryPrimitives.ReadUInt32LittleEndian(d[20..]);
        var unicode = (flags & 0x80) != 0;
        var pos = 76;
        string? idList = null;
        if ((flags & 0x1) != 0)
        {
            if (pos + 2 > d.Length)
            {
                return new InfoLnk(null, null, null, null);
            }

            var tam = BinaryPrimitives.ReadUInt16LittleEndian(d[pos..]);
            var fimId = Math.Min(d.Length, pos + 2 + tam);
            var bloco = d[(pos + 2)..fimId];
            idList = Encoding.Latin1.GetString(bloco) + " " + Encoding.Unicode.GetString(bloco[..(bloco.Length & ~1)]);
            pos = fimId;
        }

        string? alvo = null;
        if ((flags & 0x2) != 0 && pos + 28 <= d.Length)
        {
            var info = d[pos..];
            var tam = (int)BinaryPrimitives.ReadUInt32LittleEndian(info);
            var infoFlags = BinaryPrimitives.ReadUInt32LittleEndian(info[8..]);
            var offBase = (int)BinaryPrimitives.ReadUInt32LittleEndian(info[16..]);
            if ((infoFlags & 1) != 0 && offBase > 0 && offBase < Math.Min(tam, info.Length))
            {
                var resto = info[offBase..Math.Min(tam, info.Length)];
                var z = resto.IndexOf((byte)0);
                alvo = Encoding.Latin1.GetString(z >= 0 ? resto[..z] : resto);
            }

            pos += Math.Max(tam, 4);
        }

        Proxima(d, flags, 0x4, unicode, ref pos); // nome
        var relativo = Proxima(d, flags, 0x8, unicode, ref pos);
        Proxima(d, flags, 0x10, unicode, ref pos); // pasta de trabalho
        var args = Proxima(d, flags, 0x20, unicode, ref pos);
        var icone = Proxima(d, flags, 0x40, unicode, ref pos);
        return new InfoLnk(alvo ?? relativo, args, icone, idList);
    }

    private static string? Proxima(ReadOnlySpan<byte> d, uint flags, uint bit, bool unicode, ref int pos)
    {
        if ((flags & bit) == 0 || pos + 2 > d.Length)
        {
            return null;
        }

        var n = BinaryPrimitives.ReadUInt16LittleEndian(d[pos..]);
        pos += 2;
        var bytes = unicode ? n * 2 : n;
        if (pos + bytes > d.Length)
        {
            pos = d.Length;
            return null;
        }

        var s = unicode ? Encoding.Unicode.GetString(d.Slice(pos, bytes)) : Encoding.Latin1.GetString(d.Slice(pos, bytes));
        pos += bytes;
        return s;
    }

    public static bool AlvoShell(InfoLnk lnk)
    {
        ArgumentNullException.ThrowIfNull(lnk);
        var texto = (lnk.Alvo ?? string.Empty) + " " + (lnk.DadosIdList ?? string.Empty);
        return Shells.Any(s => texto.Contains(s, StringComparison.OrdinalIgnoreCase));
    }

    public static List<Sinal> Avaliar(InfoLnk lnk)
    {
        ArgumentNullException.ThrowIfNull(lnk);
        var s = new List<Sinal>();
        var shell = AlvoShell(lnk);
        var a = lnk.Argumentos ?? string.Empty;
        if (shell && (a.Contains("-enc", StringComparison.OrdinalIgnoreCase) || a.Contains("iex", StringComparison.OrdinalIgnoreCase)
            || a.Contains("http", StringComparison.OrdinalIgnoreCase) || a.Contains("frombase64", StringComparison.OrdinalIgnoreCase)))
        {
            s.Add(new("LN01", "download-exec", 35, "Atalho que abre PowerShell/cmd/mshta com comando que baixa ou decodifica algo."));
        }

        var ic = lnk.Icone ?? string.Empty;
        if (shell && (ic.Contains(".pdf", StringComparison.OrdinalIgnoreCase) || ic.Contains(".doc", StringComparison.OrdinalIgnoreCase)
            || ic.Contains(".xls", StringComparison.OrdinalIgnoreCase) || ic.Contains(".jpg", StringComparison.OrdinalIgnoreCase)
            || ic.Contains("shell32", StringComparison.OrdinalIgnoreCase) || ic.Contains("imageres", StringComparison.OrdinalIgnoreCase)))
        {
            s.Add(new("LN02", "engano", 15, "Atalho com ícone de documento ou pasta, mas que abre um interpretador de comandos."));
        }

        if (a.Length > 260 || a.Contains(new string(' ', 20), StringComparison.Ordinal))
        {
            s.Add(new("LN03", "ofuscacao", 10, "Argumentos do atalho muito longos ou com espaços de preenchimento para esconder o comando."));
        }

        return s;
    }
}

/// <summary>Detecção de macros VBA (OOXML e OLE) e descompressão MS-OVBA própria, em modo "melhor esforço".</summary>
public static class HeuristicaOffice
{
    public static bool PareceOle(ReadOnlySpan<byte> d) => d.Length >= 8 && d[..8].SequenceEqual(new byte[] { 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1 });

    public static bool PareceZip(ReadOnlySpan<byte> d) => d.Length >= 4 && d[..4].SequenceEqual("PK\x03\x04"u8);

    /// <summary>"_VBA_PROJECT" em UTF-16LE: nome de stream presente em todo projeto VBA.</summary>
    public static bool TemProjetoVba(ReadOnlySpan<byte> d) => d.IndexOf(Encoding.Unicode.GetBytes("_VBA_PROJECT")) >= 0;

    /// <summary>Procura contêineres comprimidos que começam com "Attribute" (início de todo módulo) e os descomprime.</summary>
    public static string ExtrairCodigoVba(ReadOnlySpan<byte> d, int limite = 1 << 20)
    {
        var sb = new StringBuilder();
        var marca = "\0Attribut"u8;
        var pos = 0;
        while (sb.Length < limite)
        {
            var i = d[pos..].IndexOf(marca);
            if (i < 0)
            {
                break;
            }

            var p = pos + i;
            if (p >= 3 && d[p - 3] == 0x01 && (d[p - 1] & 0xF0) == 0xB0)
            {
                sb.Append(Descomprimir(d[(p - 3)..], limite - sb.Length)).Append('\n');
            }

            pos = p + marca.Length;
        }

        return sb.ToString();
    }

    /// <summary>Descompressão MS-OVBA 2.4.1 (contêiner que começa com 0x01). Para no primeiro erro.</summary>
    public static string Descomprimir(ReadOnlySpan<byte> c, int limite = 1 << 20)
    {
        if (c.IsEmpty || c[0] != 0x01)
        {
            return string.Empty;
        }

        var saida = new List<byte>(4096);
        var pos = 1;
        while (pos + 2 <= c.Length && saida.Count < limite)
        {
            var cab = BinaryPrimitives.ReadUInt16LittleEndian(c[pos..]);
            var tamanho = (cab & 0x0FFF) + 3;
            var comprimido = (cab & 0x8000) != 0;
            if (((cab >> 12) & 0x7) != 0b011)
            {
                break;
            }

            var fimChunk = Math.Min(c.Length, pos + tamanho);
            pos += 2;
            var inicioChunk = saida.Count;
            if (!comprimido)
            {
                var n = Math.Min(4096, fimChunk - pos);
                for (var k = 0; k < n; k++)
                {
                    saida.Add(c[pos + k]);
                }

                pos = fimChunk;
                continue;
            }

            while (pos < fimChunk)
            {
                var flag = c[pos++];
                for (var bit = 0; bit < 8 && pos < fimChunk; bit++)
                {
                    if ((flag & (1 << bit)) == 0)
                    {
                        saida.Add(c[pos++]);
                        continue;
                    }

                    if (pos + 2 > fimChunk)
                    {
                        return Encoding.Latin1.GetString(saida.ToArray());
                    }

                    var token = BinaryPrimitives.ReadUInt16LittleEndian(c[pos..]);
                    pos += 2;
                    var dif = saida.Count - inicioChunk;
                    var bits = 4;
                    while ((1 << bits) < dif)
                    {
                        bits++;
                    }

                    bits = Math.Min(bits, 12);
                    var mascara = 0xFFFF >> bits;
                    var len = (token & mascara) + 3;
                    var off = (token >> (16 - bits)) + 1;
                    var origem = saida.Count - off;
                    if (origem < inicioChunk)
                    {
                        return Encoding.Latin1.GetString(saida.ToArray());
                    }

                    for (var k = 0; k < len; k++)
                    {
                        saida.Add(saida[origem + k]);
                    }
                }
            }

            pos = fimChunk;
        }

        return Encoding.Latin1.GetString(saida.ToArray());
    }
}
