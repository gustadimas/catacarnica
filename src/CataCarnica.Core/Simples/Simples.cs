using System.Globalization;
using CataCarnica.Core.Scanning;
using CataCarnica.Core.Storage;

namespace CataCarnica.Core.Simples;

public enum Tom
{
    Bom,
    Neutro,
    Atencao,
    Ruim,
}

/// <summary>Um número com uma palavra que diz o que ele significa (DESIGN.md: "todo número vem com significado").</summary>
public sealed record Leitura(string Palavra, Tom Tom);

/// <summary>Palavras simples para os medidores da tela Desempenho.</summary>
public static class PalavrasDesempenho
{
    public static Leitura Processador(double pct) => pct switch
    {
        < 50 => new("Tranquilo", Tom.Bom),
        < 85 => new("Ocupado", Tom.Atencao),
        _ => new("No limite", Tom.Ruim),
    };

    /// <summary>Placa de vídeo cheia durante um jogo é o esperado; fora de jogo é sinal de algo rodando.</summary>
    public static Leitura PlacaDeVideo(double pct, bool jogoAberto) => pct switch
    {
        < 50 => new("Tranquila", Tom.Bom),
        _ when jogoAberto => new("Normal em jogo", Tom.Bom),
        < 85 => new("Bem ocupada", Tom.Atencao),
        _ => new("No limite", Tom.Ruim),
    };

    public static Leitura Memoria(double fracaoUsada) => fracaoUsada switch
    {
        < 0.75 => new("Normal", Tom.Bom),
        < 0.9 => new("Quase cheia", Tom.Atencao),
        _ => new("Cheia: o PC pode travar", Tom.Ruim),
    };

    public static Leitura Disco(double pctAtivo) => pctAtivo switch
    {
        < 5 => new("Parado", Tom.Neutro),
        < 60 => new("Trabalhando", Tom.Bom),
        < 95 => new("Muito ocupado", Tom.Atencao),
        _ => new("No limite: o PC pode engasgar", Tom.Ruim),
    };
}

/// <summary>Explicações em palavras do dia a dia para o resultado de um arquivo (o detalhe técnico fica em "Detalhes").</summary>
public static class ExplicacaoVerificacao
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    public static string Etiqueta(EstadoItem e) => e switch
    {
        EstadoItem.DeteccaoLocal => "Vírus conhecido",
        EstadoItem.Suspeito => "Parece suspeito",
        _ => EstadoItemTexto.Rotulo(e),
    };

    /// <summary>Frases curtas por família de sinal heurístico ou de regra.</summary>
    public static string? Frase(string id, string? familia = null)
    {
        var f = familia ?? FamiliaDoId(id);
        return f switch
        {
            "empacotamento" => "esconde o próprio código (comprimido ou cifrado)",
            "estrutura" => "tem uma estrutura incomum para programas normais",
            "injecao" => "consegue escrever dentro de outros programas",
            "espionagem" => "consegue ler o que você digita",
            "cifragem" => "consegue cifrar e apagar muitos arquivos",
            "embutido" => "carrega outro programa escondido dentro dele",
            "engano" => "finge ser outro tipo de arquivo pelo nome ou pelo ícone",
            "contexto" => "não tem assinatura e veio da internet",
            "download-exec" => "baixa e executa coisas da internet",
            "ofuscacao" => "esconde o comando que vai executar",
            "carga-mem" => "roda código escondido direto na memória",
            "evasao" => "roda escondido, sem janela",
            "macro" => "é um documento com macro",
            "macro-exec" => "é um documento com macro que roda sozinha ao abrir",
            "sabotagem" => "apaga as cópias de segurança do Windows",
            _ => null,
        };
    }

    private static string? FamiliaDoId(string id) => id switch
    {
        "PE01" or "PE02" or "PE11" => "empacotamento",
        "PE00" or "PE03" or "PE04" or "PE05" or "PE06" or "PE10" or "PE15" => "estrutura",
        "PE07" => "injecao",
        "PE08" => "espionagem",
        "PE09" => "cifragem",
        "PE12" => "embutido",
        "PE13" or "LN02" => "engano",
        "PE14" => "contexto",
        "LN01" => "download-exec",
        "SC02" or "SC08" or "LN03" => "ofuscacao",
        "OF01" => "macro",
        _ => null,
    };

    /// <summary>Lê os identificadores "[ID, N pts]" dos motivos da heurística.</summary>
    public static IEnumerable<string> IdsDosMotivos(IEnumerable<string> motivos)
    {
        ArgumentNullException.ThrowIfNull(motivos);
        foreach (var m in motivos)
        {
            if (m.StartsWith('[') && m.IndexOf(',', StringComparison.Ordinal) is var v and > 1)
            {
                yield return m[1..v];
            }
        }
    }

    public static string Explicar(ResultadoItem r, IReadOnlyDictionary<string, string>? familiasDeRegras = null)
    {
        ArgumentNullException.ThrowIfNull(r);
        var achados = r.PorMotor ?? [];
        var hash = achados.FirstOrDefault(a => a.Motor == "Hash conhecido" && a.Veredito == VereditoMotor.Detectado);
        if (hash is not null)
        {
            return "Este arquivo é idêntico a um vírus de uma lista pública de vírus conhecidos.";
        }

        if (r.Assinatura?.Contains("EICAR", StringComparison.Ordinal) == true)
        {
            return "É o arquivo de teste de antivírus EICAR. Ele não faz mal; serve para testar se a verificação funciona.";
        }

        if (achados.Any(a => a.Motor == "AMSI" && a.Veredito == VereditoMotor.Detectado))
        {
            return "O antivírus do Windows disse que este conteúdo é perigoso.";
        }

        if (r.Estado == EstadoItem.DeteccaoLocal)
        {
            return "Bateu com uma regra de detecção do CataCarniça.";
        }

        var heur = achados.FirstOrDefault(a => a.Motor == "Heurística");
        if (heur is not null)
        {
            var frases = IdsDosMotivos(heur.Motivos)
                .Select(id => Frase(id, familiasDeRegras is not null && familiasDeRegras.TryGetValue(id, out var f) ? f : null))
                .OfType<string>()
                .Distinct()
                .Take(3)
                .ToList();
            if (frases.Count > 0)
            {
                return "Este arquivo " + Juntar(frases) + ". Programas legítimos às vezes fazem isso também.";
            }
        }

        return r.Motivo ?? string.Empty;
    }

    private static string Juntar(List<string> p) => p.Count switch
    {
        1 => p[0],
        2 => $"{p[0]} e {p[1]}",
        _ => string.Join(", ", p.Take(p.Count - 1)) + " e " + p[^1],
    };

    public static string Numero(long n) => n.ToString("N0", PtBr);
}

/// <summary>Resumo simples de uma análise de disco: o que dá para apagar sem risco e as pastas que mais pesam.</summary>
public static class ResumoEspaco
{
    /// <summary>Itens "candidato à limpeza" sem contar duas vezes o que está dentro de uma pasta já escolhida.</summary>
    public static IReadOnlyList<(ItemRanking Item, Recomendacao Rec)> SeguroParaApagar(IEnumerable<(ItemRanking Item, Recomendacao Rec)> itens) =>
        SemAninhados(itens.Where(i => i.Rec.Categoria == CategoriaLimpeza.CandidatoLimpeza));

    public static IReadOnlyList<(ItemRanking Item, Recomendacao Rec)> RevisarAntes(IEnumerable<(ItemRanking Item, Recomendacao Rec)> itens) =>
        SemAninhados(itens.Where(i => i.Rec.Categoria == CategoriaLimpeza.RevisarAntes));

    private static List<(ItemRanking Item, Recomendacao Rec)> SemAninhados(IEnumerable<(ItemRanking Item, Recomendacao Rec)> itens)
    {
        var escolhidos = new List<(ItemRanking, Recomendacao)>();
        foreach (var i in itens.OrderBy(i => i.Item.Caminho.Length))
        {
            if (!escolhidos.Any(e => Dentro(i.Item.Caminho, e.Item1.Caminho)))
            {
                escolhidos.Add(i);
            }
        }

        return escolhidos;
    }

    /// <summary>
    /// As pastas que explicam o espaço: ignora uma pasta quando um filho listado tem 70% ou mais do tamanho dela
    /// (ela só "contém" o filho) e não repete pasta dentro de outra já mostrada.
    /// </summary>
    public static IReadOnlyList<ItemRanking> PastasQueMaisOcupam(IReadOnlyList<ItemRanking> pastas, int quantidade = 5)
    {
        ArgumentNullException.ThrowIfNull(pastas);
        var candidatas = pastas
            .Where(p => !pastas.Any(f => f != p && Dentro(f.Caminho, p.Caminho) && f.TamanhoLogico >= p.TamanhoLogico * 0.7))
            .OrderByDescending(p => p.TamanhoLogico);
        var r = new List<ItemRanking>();
        foreach (var p in candidatas)
        {
            if (r.Any(x => Dentro(p.Caminho, x.Caminho) || Dentro(x.Caminho, p.Caminho)))
            {
                continue;
            }

            r.Add(p);
            if (r.Count == quantidade)
            {
                break;
            }
        }

        return r;
    }

    public static bool Dentro(string filho, string pai)
    {
        ArgumentNullException.ThrowIfNull(filho);
        ArgumentNullException.ThrowIfNull(pai);
        var p = pai.TrimEnd('\\', '/');
        return filho.Length > p.Length + 1 && filho.StartsWith(p, StringComparison.OrdinalIgnoreCase) && filho[p.Length] is '\\' or '/';
    }

    /// <summary>Caminho curto para mostrar: relativo à pasta do usuário quando possível.</summary>
    public static string Amigavel(string caminho, string? perfil)
    {
        ArgumentNullException.ThrowIfNull(caminho);
        return perfil is { Length: > 0 } && Dentro(caminho, perfil) ? caminho[(perfil.TrimEnd('\\', '/').Length + 1)..] : caminho;
    }
}

/// <summary>Verificação do PC inteiro: quais discos entram, como dividir em etapas e como falar do tempo.</summary>
public static class VerificacaoCompleta
{
    /// <summary>Arquivos do próprio Windows que ficam sempre em uso e não têm conteúdo de programa (memória virtual, hibernação).</summary>
    private static readonly string[] ArquivosDeSistema = ["pagefile.sys", "hiberfil.sys", "swapfile.sys", "DumpStack.log.tmp", "DumpStack.log"];

    /// <summary>Discos internos prontos (pen drives e rede ficam de fora).</summary>
    public static IReadOnlyList<string> Discos(IEnumerable<VolumeInfo> volumes) =>
        volumes.Where(v => v.Pronto && v.Tipo == "Fixa").Select(v => v.Raiz).Order(StringComparer.OrdinalIgnoreCase).ToList();

    public static bool Ignorar(string caminho, string? pastaDoApp)
    {
        ArgumentNullException.ThrowIfNull(caminho);
        // Separadores tratados à mão para o mesmo resultado no Windows e nos testes em Linux.
        var corte = caminho.LastIndexOfAny(['\\', '/']);
        var nome = caminho[(corte + 1)..];
        var pasta = corte < 0 ? string.Empty : caminho[..corte].TrimEnd('\\', '/');
        var naRaiz = pasta.Length == 2 && pasta[1] == ':';
        return (naRaiz && ArquivosDeSistema.Contains(nome, StringComparer.OrdinalIgnoreCase))
            || (pastaDoApp is { Length: > 0 } && ResumoEspaco.Dentro(caminho, pastaDoApp))
            || PastaSoDaMicrosoft(caminho);
    }

    /// <summary>
    /// Pastas que só a Microsoft (TrustedInstaller) grava: cópias de componentes do Windows, atualizações e apps da Loja.
    /// Ficam de fora da verificação do PC inteiro (pedido do Dev: ignorar arquivos da Microsoft).
    /// </summary>
    private static readonly string[] PastasMicrosoft =
    [
        @"\Windows\WinSxS\", @"\Windows\servicing\", @"\Windows\SoftwareDistribution\", @"\Windows\assembly\",
        @"\Windows\Installer\$PatchCache$\", @"\Windows\SystemApps\", @"\Program Files\WindowsApps\",
        @"\ProgramData\Microsoft\Windows Defender\", @"\ProgramData\Microsoft\Windows Defender Advanced Threat Protection\",
        @"\Program Files\Windows Defender Advanced Threat Protection\", @"\System Volume Information\",
        @"\Windows\System32\config\", @"\Windows\System32\catroot2\", @"\Windows\System32\LogFiles\", @"\Windows\CSC\",
        @"\Windows\ServiceProfiles\", @"\ProgramData\Microsoft\Crypto\",
    ];

    public static bool PastaSoDaMicrosoft(string caminho)
    {
        var c = caminho.Replace('/', '\\');
        return PastasMicrosoft.Any(p => c.Contains(p, StringComparison.OrdinalIgnoreCase));
    }

    public static string Duracao(TimeSpan t)
    {
        if (t.TotalSeconds < 90)
        {
            var s = Math.Max(1, (int)Math.Round(t.TotalSeconds));
            return s == 1 ? "1 segundo" : $"{s} segundos";
        }

        if (t.TotalMinutes < 60)
        {
            var m = (int)Math.Round(t.TotalMinutes);
            return $"{m} minutos";
        }

        return $"{(int)t.TotalHours} h {t.Minutes:00} min";
    }

    public static string Discos(IReadOnlyList<string> raizes)
    {
        ArgumentNullException.ThrowIfNull(raizes);
        var letras = raizes.Select(r => r.TrimEnd('\\', '/')).ToList();
        return letras.Count switch
        {
            0 => "nenhum disco",
            1 => "o disco " + letras[0],
            _ => "os discos " + string.Join(", ", letras.Take(letras.Count - 1)) + " e " + letras[^1],
        };
    }
}
