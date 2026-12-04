using System.Buffers;
using System.Collections.Concurrent;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using CataCarnica.Core.Common;

namespace CataCarnica.Core.Scanning.Proprio;

public enum VereditoAmsi
{
    NaoDetectado,
    Detectado,
    BloqueadoAdmin,
    Falha,
}

public sealed record ResultadoAmsi(VereditoAmsi Veredito, int Codigo, string Detalhe);

/// <summary>Antimalware Scan Interface do Windows (provedor instalado, normalmente o Defender). Opcional e desligado por padrão.</summary>
public interface IScannerAmsi
{
    ResultadoAmsi Escanear(ReadOnlySpan<byte> conteudo, string nome);
}

public sealed record OpcoesMotorProprio
{
    public long LimiteConteudo { get; init; } = 64L << 20;

    public long LimiteHash { get; init; } = 512L << 20;

    public long LimiteScript { get; init; } = 2L << 20;

    public long LimiteOffice { get; init; } = 16L << 20;

    public int Paralelismo { get; init; } = Math.Clamp(Environment.ProcessorCount / 2, 1, 4);

    /// <summary>Downloads, Área de Trabalho, %TEMP%, AppData\Roaming (sinal PE14).</summary>
    public IReadOnlyList<string> PastasDeRisco { get; init; } = [];

    public bool AmsiAtivo { get; init; }

    /// <summary>Como abrir um arquivo para leitura (no Windows pode usar a leitura de backup como administrador). Nulo: abertura normal.</summary>
    public Func<string, Microsoft.Win32.SafeHandles.SafeFileHandle>? AbrirLeitura { get; init; }
}

/// <summary>
/// Motor de varredura próprio do CataCarniça (docs/research/v2/V): hash conhecido, assinatura digital, heurística,
/// regras próprias e AMSI opcional, com uma linha de resultado por motor. Somente leitura: nunca altera o arquivo.
/// </summary>
public sealed class MotorProprio : IMotorVarredura
{
    public const string NomeMotor = "CataCarniça";

    private static readonly string[] ExtOoxml = [".docm", ".dotm", ".xlsm", ".xltm", ".xlam", ".pptm", ".potm", ".ppsm", ".docx", ".xlsx", ".pptx"];

    private readonly PacoteRegras _regras;
    private readonly ColecaoBasesHashes? _bases;
    private readonly IVerificadorAssinatura? _assinatura;
    private readonly IScannerAmsi? _amsi;
    private readonly OpcoesMotorProprio _op;
    private readonly IRelogio _relogio;

    public MotorProprio(PacoteRegras regras, ColecaoBasesHashes? bases, IVerificadorAssinatura? assinatura, IScannerAmsi? amsi, OpcoesMotorProprio? opcoes = null, IRelogio? relogio = null)
    {
        ArgumentNullException.ThrowIfNull(regras);
        _regras = regras;
        _bases = bases;
        _assinatura = assinatura;
        _amsi = amsi;
        _op = opcoes ?? new OpcoesMotorProprio();
        _relogio = relogio ?? RelogioSistema.Instancia;
    }

    public string Nome => NomeMotor;

    public static string Versao => typeof(MotorProprio).Assembly.GetName().Version?.ToString(3) ?? "2.0.0";

    public string VersaoBase
    {
        get
        {
            var mb = _bases?.Estados(_relogio.Agora).FirstOrDefault(e => e.Fonte == ColecaoBasesHashes.FonteMalwareBazaar && e.Existe);
            return $"regras {_regras.Versao}" + (mb?.DataFonte is { } d ? $" · MalwareBazaar de {d.ToLocalTime():dd/MM/yyyy}" : " · sem lista de hashes");
        }
    }

    public Task<EstadoMotor> ObterEstadoAsync(CancellationToken ct)
    {
        var estados = _bases?.Estados(_relogio.Agora) ?? [];
        var mb = estados.FirstOrDefault(e => e.Fonte == ColecaoBasesHashes.FonteMalwareBazaar);
        var msg = new StringBuilder($"{_regras.Regras.Count} regras próprias e heurística de executáveis, scripts, atalhos e macros sempre ativas. ");
        msg.Append(mb is { Existe: true }
            ? $"Lista de malware conhecido (MalwareBazaar): {mb.Mensagem}. "
            : "Lista de malware conhecido ainda não baixada: arquivos idênticos a amostras conhecidas não serão reconhecidos por hash. ");
        msg.Append(_assinatura is null ? "Verificação de assinatura digital indisponível. " : "Assinatura digital verificada pelo Windows (sem consulta de revogação online). ");
        msg.Append(_op.AmsiAtivo && _amsi is not null ? "AMSI ligado." : "AMSI desligado.");
        return Task.FromResult(new EstadoMotor(NomeMotor, true, Versao, VersaoBase, mb?.DataFonte, mb?.Estado ?? EstadoBase.Ausente, msg.ToString()));
    }

    public async Task<ResultadoMotor> VarrerAsync(IReadOnlyList<string> arquivos, IProgress<ResultadoItem>? progresso, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(arquivos);
        var resultados = new ConcurrentDictionary<int, ResultadoItem>();
        var cancelado = false;
        try
        {
            await Parallel.ForEachAsync(Enumerable.Range(0, arquivos.Count), new ParallelOptions { MaxDegreeOfParallelism = _op.Paralelismo, CancellationToken = ct }, (i, c) =>
            {
                var r = AnalisarSeguro(arquivos[i], c);
                resultados[i] = r;
                progresso?.Report(r);
                return ValueTask.CompletedTask;
            }).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            cancelado = true;
        }

        var itens = Enumerable.Range(0, arquivos.Count).Where(resultados.ContainsKey).Select(i => resultados[i]).ToList();
        return new ResultadoMotor(itens, cancelado, ScannerConfirmadoParado: true, null, null, []);
    }

    private ResultadoItem AnalisarSeguro(string caminho, CancellationToken ct)
    {
        try
        {
            return Analisar(caminho, ct);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return Item(caminho, EstadoItem.Falha, $"Erro interno ao analisar ({ex.GetType().Name}): {ex.Message}", null, null, []);
        }
    }

    private ResultadoItem Item(string caminho, EstadoItem estado, string motivo, string? assinatura, string? sha, IReadOnlyList<AchadoMotor> achados) =>
        new(caminho, estado, NomeMotor, Versao, VersaoBase, _relogio.Agora, motivo, assinatura, sha, achados);

    /// <summary>Analisa um arquivo (somente leitura; compartilha leitura/escrita/exclusão para não atrapalhar outros programas).</summary>
    public ResultadoItem Analisar(string caminho, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(caminho);
        FileStream fs;
        try
        {
            fs = _op.AbrirLeitura is { } abrir
                ? new FileStream(abrir(caminho), FileAccess.Read, 0)
                : new FileStream(caminho, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 0, FileOptions.SequentialScan);
        }
        catch (FileNotFoundException)
        {
            return Item(caminho, EstadoItem.Falha, "Arquivo não encontrado (removido durante a varredura?).", null, null, []);
        }
        catch (DirectoryNotFoundException)
        {
            return Item(caminho, EstadoItem.Falha, "Pasta não encontrada.", null, null, []);
        }
        catch (UnauthorizedAccessException)
        {
            return Item(caminho, EstadoItem.Falha, "Acesso negado a este arquivo.", null, null, []);
        }
        catch (IOException ex)
        {
            return Item(caminho, EstadoItem.Inconclusivo, "Arquivo bloqueado por outro programa: " + ex.Message, null, null, []);
        }

        using (fs)
        {
            return AnalisarAberto(caminho, fs, ct);
        }
    }

    private ResultadoItem AnalisarAberto(string caminho, FileStream fs, CancellationToken ct)
    {
        var tamanho = fs.Length;
        if (tamanho > _op.LimiteHash)
        {
            return Item(caminho, EstadoItem.Ignorado, $"Maior que {_op.LimiteHash >> 20} MiB: não verificado (limite de tamanho).", null, null, []);
        }

        var achados = new List<AchadoMotor>();
        var handle = fs.SafeFileHandle;
        var fonte = new FonteArquivo(handle, tamanho);
        var analisarConteudo = tamanho <= _op.LimiteConteudo;
        var aval = analisarConteudo ? new AvaliadorRegras(_regras) : null;
        var inicio = new byte[(int)Math.Min(tamanho, 65536)];
        var buf = ArrayPool<byte>.Shared.Rent(1 << 20);
        Hash256 hash;
        long lidos = 0;
        try
        {
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                var n = RandomAccess.Read(handle, buf.AsSpan(0, 1 << 20), lidos);
                if (n <= 0)
                {
                    break;
                }

                var bloco = buf.AsSpan(0, n);
                sha.AppendData(bloco);
                if (lidos < inicio.Length)
                {
                    bloco[..(int)Math.Min(n, inicio.Length - lidos)].CopyTo(inicio.AsSpan((int)lidos));
                }

                if (aval is not null && lidos < _op.LimiteConteudo)
                {
                    aval.Alimentar(bloco, lidos);
                }

                lidos += n;
                if (lidos > _op.LimiteHash)
                {
                    break;
                }
            }

            Span<byte> h = stackalloc byte[32];
            sha.GetHashAndReset(h);
            hash = Hash256.De(h);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buf);
        }

        var parcial = lidos != tamanho;
        var hex = hash.Hex;

        // 1. Hash conhecido
        (string Fonte, DateTimeOffset Data)? hashLista = _bases?.Procurar(hash);
        achados.Add(hashLista is { } hl
            ? new AchadoMotor("Hash conhecido", VereditoMotor.Detectado, 0, [$"O SHA-256 consta na lista {hl.Fonte} (base de {hl.Data.ToLocalTime():dd/MM/yyyy})."])
            : _bases is null || _bases.Estados(_relogio.Agora).All(e => !e.Existe)
                ? new AchadoMotor("Hash conhecido", VereditoMotor.Indisponivel, 0, ["Nenhuma lista de hashes baixada."])
                : new AchadoMotor("Hash conhecido", VereditoMotor.SemAchado, 0, []));

        if (!analisarConteudo)
        {
            achados.Add(new AchadoMotor("Conteúdo", VereditoMotor.Ignorado, 0, [$"Maior que {_op.LimiteConteudo >> 20} MiB: só o hash foi verificado."]));
            return Agregar(caminho, hex, achados, hashLista, ResultadoAssinatura.NaoVerificada, [], null, parcial);
        }

        var ext = Path.GetExtension(caminho).ToLowerInvariant();
        var ehPe = ParserPe.PareceMz(inicio);
        var categorias = new HashSet<string>(StringComparer.Ordinal);
        if (ext.Length > 1)
        {
            categorias.Add(ext[1..]);
        }

        if (ehPe)
        {
            categorias.Add("pe");
        }

        if (HeuristicaScript.EhScript(caminho))
        {
            categorias.Add("script");
        }

        if (!ehPe && PareceTexto(inicio))
        {
            categorias.Add("texto");
        }

        // 2. Assinatura digital
        var assinatura = ResultadoAssinatura.NaoVerificada;
        if (_assinatura is not null && (ehPe || ext is ".ps1" or ".psm1" or ".msi"))
        {
            assinatura = _assinatura.Verificar(caminho);
            achados.Add(new AchadoMotor("Assinatura digital",
                assinatura.Permitido ? VereditoMotor.Permitido : assinatura.Estado == EstadoAssinatura.Falha ? VereditoMotor.Falha : VereditoMotor.SemAchado, 0, [assinatura.Detalhe]));

            // Arquivo da Microsoft com assinatura válida não é vírus (pedido do Dev). Listas às vezes trazem programas do
            // Windows que golpistas usam (ex.: cmstp.exe no ThreatFox): isso não vira aviso.
            if (DaMicrosoft(assinatura))
            {
                return Item(caminho, EstadoItem.SemDeteccaoLocal, "Arquivo da Microsoft com assinatura válida.", null, hex, achados);
            }

            // Antitrapaça de jogo (Vanguard, FACEIT, Gamers Club…) assinado pela própria empresa: o app não mexe (pedido do Dev, 03/12).
            if (assinatura.Estado == EstadoAssinatura.Valida && Programas.Antitrapacas.De(caminho, true, assinatura.Signatario) is { } ac)
            {
                return Item(caminho, EstadoItem.SemDeteccaoLocal, $"Antitrapaça ({ac.Nome}) com assinatura válida: o app não mexe nele.", null, hex, achados);
            }
        }

        // 3. Regras (passagem bruta) + conteúdos derivados
        var acertos = aval!.Concluir(fonte, categorias, inicio).ToDictionary(a => a.Regra.Id);
        var sinais = new List<Sinal>();
        var payloadsAmsi = new List<(byte[] Dados, string Nome)>();

        void Derivado(string texto, string categoria, string nome)
        {
            var bytes = Encoding.UTF8.GetBytes(texto);
            foreach (var a in AvaliadorRegras.AvaliarMemoria(_regras, bytes, new HashSet<string>(StringComparer.Ordinal) { categoria }))
            {
                acertos.TryAdd(a.Regra.Id, a);
            }

            if (bytes.Length <= _op.LimiteScript)
            {
                payloadsAmsi.Add((Encoding.Unicode.GetBytes(texto), nome));
            }
        }

        if (ehPe)
        {
            if (ParserPe.Ler(fonte) is { } pe && assinatura.Estado != EstadoAssinatura.CatalogoWindows)
            {
                sinais.AddRange(HeuristicaPe.Avaliar(pe, fonte, Instalador(fonte, pe)));
                if (assinatura.Estado == EstadoAssinatura.Invalida)
                {
                    sinais.Add(new("PE15", "estrutura", 20, "Tem assinatura digital, mas o conteúdo foi alterado depois de assinado."));
                }
            }

            if (HeuristicaNome.Contexto(caminho, _op.PastasDeRisco, assinatura) is { } ctx)
            {
                sinais.Add(ctx);
            }
        }
        else if (HeuristicaLnk.PareceLnk(inicio) && tamanho <= 1 << 20)
        {
            var dados = LerTudo(fonte);
            if (HeuristicaLnk.Ler(dados) is { } lnk)
            {
                sinais.AddRange(HeuristicaLnk.Avaliar(lnk));
                if (lnk.Argumentos is { Length: > 0 } args)
                {
                    Derivado(HeuristicaScript.Normalizar(args), "lnk-args", caminho + " (argumentos)");
                    if (HeuristicaScript.ComandoCodificado(args, 16) is { } dec)
                    {
                        Derivado(HeuristicaScript.Normalizar(dec), "decodificado", caminho + " (comando decodificado)");
                    }
                }
            }
        }
        else if (categorias.Contains("script") && tamanho <= _op.LimiteScript)
        {
            var dados = LerTudo(fonte);
            var texto = HeuristicaScript.Decodificar(dados);
            sinais.AddRange(HeuristicaScript.Avaliar(texto));
            var norm = HeuristicaScript.Normalizar(texto);
            foreach (var a in AvaliadorRegras.AvaliarMemoria(_regras, Encoding.UTF8.GetBytes(norm), categorias))
            {
                acertos.TryAdd(a.Regra.Id, a);
            }

            payloadsAmsi.Add((dados, caminho));
            if (HeuristicaScript.ComandoCodificado(texto) is { } dec)
            {
                Derivado(HeuristicaScript.Normalizar(dec), "decodificado", caminho + " (comando decodificado)");
            }
        }
        else if (HeuristicaOffice.PareceZip(inicio) && ExtOoxml.Contains(ext) && tamanho <= _op.LimiteOffice)
        {
            var vba = VbaDeOoxml(fs);
            if (vba is not null)
            {
                sinais.Add(new("OF01", "macro", 10, "Documento contém macros VBA."));
                var codigo = HeuristicaOffice.ExtrairCodigoVba(vba);
                if (codigo.Length > 0)
                {
                    Derivado(codigo, "vba", caminho + " (macro)");
                }
            }
        }
        else if (HeuristicaOffice.PareceOle(inicio) && tamanho <= _op.LimiteOffice)
        {
            var dados = LerTudo(fonte);
            if (HeuristicaOffice.TemProjetoVba(dados))
            {
                sinais.Add(new("OF01", "macro", 10, "Documento contém macros VBA."));
                var codigo = HeuristicaOffice.ExtrairCodigoVba(dados);
                if (codigo.Length > 0)
                {
                    Derivado(codigo, "vba", caminho + " (macro)");
                }
            }
        }

        if (HeuristicaNome.Engano(caminho) is { } engano)
        {
            sinais.Add(engano);
        }

        var deteccoesRegra = new List<string>();
        foreach (var a in acertos.Values)
        {
            if (a.Regra.Efeito == EfeitoRegra.Deteccao)
            {
                deteccoesRegra.Add($"{a.Regra.Rotulo} (regra {a.Regra.Id})");
            }
            else
            {
                sinais.Add(new(a.Regra.Id, a.Regra.Familia, a.Regra.Pontos, a.Regra.Descricao + "."));
            }
        }

        achados.Add(deteccoesRegra.Count > 0
            ? new AchadoMotor("Regras próprias", VereditoMotor.Detectado, 0, deteccoesRegra)
            : new AchadoMotor("Regras próprias", VereditoMotor.SemAchado, 0, []));

        // 4. Heurística
        AvaliacaoHeuristica? heur = null;
        if (assinatura.Estado == EstadoAssinatura.CatalogoWindows)
        {
            achados.Add(new AchadoMotor("Heurística", VereditoMotor.NaoAplicavel, 0, ["Arquivo do próprio Windows (catálogo assinado pela Microsoft)."]));
        }
        else
        {
            heur = PontuacaoHeuristica.Avaliar(sinais, assinatura);
            var motivos = heur.Sinais.Select(s => $"[{s.Id}, {s.Pontos} pts] {s.Descricao}").ToList();
            if (heur.Redutor is { } red)
            {
                motivos.Add("Redutor: " + red + ".");
            }

            achados.Add(new AchadoMotor("Heurística",
                heur.Suspeito ? VereditoMotor.Suspeito : heur.Atencao ? VereditoMotor.Atencao : VereditoMotor.SemAchado, heur.Pontos, motivos));
        }

        // 5. AMSI (opcional)
        string? amsiDet = null;
        if (_op.AmsiAtivo && _amsi is not null && payloadsAmsi.Count > 0)
        {
            var motivos = new List<string>();
            var veredito = VereditoMotor.SemAchado;
            foreach (var (dados, nome) in payloadsAmsi)
            {
                var r = _amsi.Escanear(dados, nome);
                switch (r.Veredito)
                {
                    case VereditoAmsi.Detectado:
                        veredito = VereditoMotor.Detectado;
                        amsiDet ??= "AMSI: o provedor antimalware do Windows sinalizou o conteúdo";
                        motivos.Add(r.Detalhe);
                        break;
                    case VereditoAmsi.Falha when veredito != VereditoMotor.Detectado:
                        veredito = VereditoMotor.Falha;
                        motivos.Add(r.Detalhe);
                        break;
                    case VereditoAmsi.BloqueadoAdmin:
                        motivos.Add(r.Detalhe);
                        break;
                }
            }

            achados.Add(new AchadoMotor("AMSI", veredito, 0, motivos));
        }

        if (amsiDet is not null)
        {
            deteccoesRegra.Add(amsiDet);
        }

        return Agregar(caminho, hex, achados, hashLista, assinatura, deteccoesRegra, heur, parcial);
    }

    /// <summary>Regras do agregador (docs/research/v2/V §3), na ordem.</summary>
    private ResultadoItem Agregar(string caminho, string sha, List<AchadoMotor> achados, (string Fonte, DateTimeOffset Data)? hashLista,
        ResultadoAssinatura assinatura, List<string> deteccoes, AvaliacaoHeuristica? heur, bool parcial)
    {
        if (hashLista is { } hl && assinatura.Permitido)
        {
            return Item(caminho, EstadoItem.Suspeito,
                $"Está na lista de vírus ({hl.Fonte}), mas tem assinatura válida de {assinatura.Signatario ?? "uma empresa"}. Pode ser certificado roubado ou erro da lista.",
                $"Lista {hl.Fonte}", sha, achados);
        }

        if (hashLista is { } h2)
        {
            return Item(caminho, EstadoItem.DeteccaoLocal, $"SHA-256 idêntico a uma amostra de malware conhecida (lista {h2.Fonte}).", $"Malware conhecido ({h2.Fonte})", sha, achados);
        }

        if (deteccoes.Count > 0)
        {
            return Item(caminho, EstadoItem.DeteccaoLocal, string.Join("; ", deteccoes) + ".", deteccoes[0], sha, achados);
        }

        if (heur is { Suspeito: true })
        {
            var familias = heur.Sinais.Select(s => s.Familia).Distinct().Count();
            return Item(caminho, EstadoItem.Suspeito,
                $"Heurística: {heur.Pontos} pontos em {familias} famílias de sinais. Isso não confirma infecção; veja os motivos e peça uma segunda opinião.",
                "Suspeito (heurística)", sha, achados);
        }

        // Falha ao conferir a assinatura não quer dizer que o arquivo não foi lido: ele segue como "sem assinatura confirmada".
        if (achados.Any(a => a.Veredito == VereditoMotor.Falha && a.Motor is not ("AMSI" or "Assinatura digital")))
        {
            return Item(caminho, EstadoItem.Falha, "Um dos motores falhou: " + string.Join(" ", achados.Where(a => a.Veredito == VereditoMotor.Falha).Select(a => a.Motor)) + ".", null, sha, achados);
        }

        if (parcial)
        {
            return Item(caminho, EstadoItem.Inconclusivo, "O arquivo mudou de tamanho durante a leitura (ainda sendo gravado?).", null, sha, achados);
        }

        var atencao = heur is { Atencao: true } ? $" Atenção: {heur.Pontos} pontos de heurística (abaixo do limiar; veja os detalhes)." : string.Empty;
        return Item(caminho, EstadoItem.SemDeteccaoLocal, "Nenhum motor local encontrou algo. Malware novo, empacotado ou que só age na memória pode passar." + atencao, null, sha, achados);
    }

    /// <summary>Assinado pela Microsoft: catálogo do Windows ou Authenticode válido em nome da Microsoft.</summary>
    public static bool DaMicrosoft(ResultadoAssinatura a) =>
        a.Estado == EstadoAssinatura.CatalogoWindows
        || (a.Estado == EstadoAssinatura.Valida && a.Signatario is { } s && s.StartsWith("Microsoft ", StringComparison.Ordinal));

    private static byte[] LerTudo(FonteArquivo f)
    {
        var d = new byte[f.Tamanho];
        var n = f.Ler(0, d);
        return n == d.Length ? d : d[..n];
    }

    private static bool PareceTexto(ReadOnlySpan<byte> d)
    {
        var amostra = d[..Math.Min(d.Length, 4096)];
        if (amostra.IsEmpty)
        {
            return false;
        }

        var controle = 0;
        foreach (var b in amostra)
        {
            if (b == 0)
            {
                return amostra.Length >= 2 && amostra[0] == 0xFF && amostra[1] == 0xFE; // UTF-16LE com BOM
            }

            if (b < 0x09 || (b > 0x0D && b < 0x20 && b != 0x1A && b != 0x1B))
            {
                controle++;
            }
        }

        return controle * 100 < amostra.Length;
    }

    /// <summary>Marcadores de instaladores conhecidos no início dos dados anexados (NSIS, Inno Setup).</summary>
    private static bool Instalador(FonteArquivo f, InfoPe pe)
    {
        if (pe.Overlay(f.Tamanho) < 16)
        {
            return false;
        }

        var amostra = new byte[(int)Math.Min(65536, f.Tamanho - pe.FimDados)];
        var n = f.Ler(pe.FimDados, amostra);
        var s = amostra.AsSpan(0, n);
        return s.IndexOf("NullsoftInst"u8) >= 0 || s.IndexOf("Inno Setup Setup Data"u8) >= 0 || s.IndexOf("zlb\x1a"u8) >= 0;
    }

    private static byte[]? VbaDeOoxml(FileStream fs)
    {
        try
        {
            fs.Position = 0;
            using var zip = new ZipArchive(fs, ZipArchiveMode.Read, leaveOpen: true);
            var e = zip.Entries.FirstOrDefault(x => x.Name.Equals("vbaProject.bin", StringComparison.OrdinalIgnoreCase));
            if (e is null || e.Length > 16 << 20)
            {
                return null;
            }

            using var s = e.Open();
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            return ms.ToArray();
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }
}
