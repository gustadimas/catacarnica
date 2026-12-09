using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using CataCarnica.Core.Actions;
using CataCarnica.Core.Common;

namespace CataCarnica.Core.Otimizacao;

// Ideias vindas da comparação com outros otimizadores (pedido do Dev, 08/12): mouse, drivers além da NVIDIA, placa de rede,
// Modo partida temporário e "pronto para FACEIT, Gamers Club e Vanguard". Nada aqui mexe no jogo nem no antitrapaça.

/// <summary>Muda algo no Windows que só vale "ao vivo" depois de avisar o sistema (mouse) ou reiniciar a peça (placa de rede).</summary>
public interface ISistemaAoVivo
{
    /// <summary>Chamado depois de aplicar ou desfazer o item (ex.: "mouse", "rede:0001").</summary>
    void Atualizar(string itemId);
}

/// <summary>Uma opção do plano de energia atual (powercfg): subgrupo e configuração pelos GUIDs.</summary>
public interface IOpcaoEnergia
{
    /// <summary>(na tomada, na bateria) do plano atual; null se não deu para ler.</summary>
    Task<(int Ac, int Dc)?> LerAsync(string subgrupo, string opcao, CancellationToken ct);

    Task<bool> GravarAsync(string subgrupo, string opcao, int ac, int dc, CancellationToken ct);
}

/// <summary>Driver instalado (versão e quando foi instalado; o Windows não guarda a data de lançamento).</summary>
public sealed record DriverInstalado(string Versao, DateTime? InstaladoEm);

/// <summary>Placa de rede com cabo, ligada agora. <paramref name="ChaveClasse"/> é a chave dela em Control\Class (HKLM).</summary>
public sealed record PlacaRede(string Nome, string ChaveClasse, string? Instancia);

public static class AjustesExtras
{
    internal const string ChaveMouse = @"Control Panel\Mouse";

    /// <summary>Opções de economia de energia das placas de rede (palavras-chave padrão da Microsoft e as das Realtek/Intel mais comuns).</summary>
    internal static readonly string[] EconomiaRede =
    [
        "*EEE", "AdvancedEEE", "EEELinkAdvertisement", "EnableGreenEthernet", "GigaLite", "PowerSavingMode", "ReduceSpeedOnPowerDown", "ULPMode", "*SelectiveSuspend",
    ];

    /// <summary>"Permitir que o computador desligue este dispositivo para economizar energia" desmarcado.</summary>
    internal const int PnpSemDesligar = 24;

    /// <summary>Página de drivers da AMD (o app só abre; quem baixa é a pessoa).</summary>
    public const string UrlDriversAmd = RotasWindows.DriverAmd;

    public const string RotaOpcionais = RotasWindows.DriversOpcionais;

    internal const string ChaveAderencia = @"Control Panel\Accessibility\StickyKeys";

    /// <summary>SKF_HOTKEYACTIVE: o aviso que aparece ao apertar Shift 5 vezes.</summary>
    internal const int AtalhoAderencia = 0x4;

    internal const string ChaveInicioRapido = @"SYSTEM\CurrentControlSet\Control\Session Manager\Power";

    internal const string ChaveSistemaArquivos = @"SYSTEM\CurrentControlSet\Control\FileSystem";

    /// <summary>Configurações USB › Suspensão seletiva de USB.</summary>
    internal const string SubUsb = "2a737441-1930-4402-8d77-b2bebba308a3";
    internal const string OpcaoSuspensaoUsb = "48e6b7a6-50f5-4782-a5d4-53bb8f07e226";

    internal static bool Ligado(ValorRegistro? v) => v is not null && (v.Tipo == TipoValor.Dword ? v.ComoDword is not (null or 0) : v.Dados.Trim() is not ("" or "0"));
}

// ───────────────────────── Teste da taxa do mouse ─────────────────────────

public sealed record ResultadoTesteMouse(int? Hz, string Frase, bool Baixo);

/// <summary>Calcula quantas vezes por segundo o mouse manda a posição, a partir dos instantes em que ele se mexeu.</summary>
public static class TaxaMouse
{
    private static readonly int[] Padroes = [125, 250, 500, 1000, 2000, 4000, 8000];

    /// <param name="marcas">Instantes (Stopwatch) de cada movimento recebido.</param>
    /// <param name="frequencia">Stopwatch.Frequency.</param>
    public static ResultadoTesteMouse Calcular(IReadOnlyList<long> marcas, long frequencia)
    {
        ArgumentNullException.ThrowIfNull(marcas);
        if (marcas.Count < 50 || frequencia <= 0)
        {
            return new(null, "Não deu para medir: mexa o mouse sem parar durante o teste.", false);
        }

        // Trechos de movimento contínuo (pausas acima de 50 ms separam): eventos ÷ tempo de cada trecho.
        var pausa = frequencia / 20;
        long eventos = 0, tempo = 0;
        var inicio = marcas[0];
        var n = 0;
        for (var i = 1; i <= marcas.Count; i++)
        {
            if (i == marcas.Count || marcas[i] - marcas[i - 1] > pausa)
            {
                if (n >= 10)
                {
                    eventos += n;
                    tempo += marcas[i - 1] - inicio;
                }

                if (i < marcas.Count)
                {
                    inicio = marcas[i];
                }

                n = 0;
                continue;
            }

            n++;
        }

        if (eventos < 50 || tempo <= 0)
        {
            return new(null, "Não deu para medir: mexa o mouse sem parar durante o teste.", false);
        }

        var hz = eventos * (double)frequencia / tempo;
        var perto = Padroes.OrderBy(p => Math.Abs(p - hz)).First();
        var final = Math.Abs(perto - hz) / perto <= 0.2 ? perto : (int)Math.Round(hz / 10) * 10;
        return final <= 250
            ? new(final, $"Seu mouse manda {final.ToString("N0", CultureInfo.GetCultureInfo("pt-BR"))} atualizações por segundo. Está baixo: veja no programa do mouse se dá para pôr em 1000.", true)
            : new(final, $"Seu mouse manda {final.ToString("N0", CultureInfo.GetCultureInfo("pt-BR"))} atualizações por segundo.", false);
    }
}

// ───────────────────────── Modo partida: o que vale só durante o jogo ─────────────────────────

public sealed record OpcoesPartida(bool Energia, bool WindowsUpdate);

/// <summary>O que foi mudado ao começar a partida e precisa voltar quando ela acabar (fica em disco caso o app feche no meio).</summary>
public sealed record PendentePartida(string? PlanoAntes, string? PlanoDepois, Dictionary<string, string?>? WuAntes, string? WuAte);

[JsonSerializable(typeof(PendentePartida))]
internal sealed partial class PartidaJsonContext : JsonSerializerContext;

/// <summary>
/// Durante a partida: plano de energia Alto desempenho e Windows Update pausado (no máximo 1 dia, pelo mesmo lugar que as
/// Configurações do Windows usam). Quando o jogo fecha, volta como estava, se ainda estiver como o app deixou.
/// </summary>
public sealed class PartidaTemporaria(IPlanosEnergia planos, IRegistroAjustes registro, string arquivo, IRelogio? relogio = null)
{
    internal const string ChaveWu = @"SOFTWARE\Microsoft\WindowsUpdate\UX\Settings";

    internal static readonly string[] NomesWu =
    [
        "PauseUpdatesStartTime", "PauseUpdatesExpiryTime", "PauseFeatureUpdatesStartTime", "PauseFeatureUpdatesEndTime",
        "PauseQualityUpdatesStartTime", "PauseQualityUpdatesEndTime",
    ];

    public static readonly Guid AltoDesempenho = new("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c");
    public static readonly Guid DesempenhoMaximo = new("e9a42b02-d5df-448d-aa00-03f14749eb61");

    private readonly IRelogio _relogio = relogio ?? RelogioSistema.Instancia;

    public bool TemPendente => File.Exists(arquivo);

    /// <summary>Aplica o que estiver ligado. Devolve os pedaços da frase ("energia no máximo", …).</summary>
    public async Task<IReadOnlyList<string>> ComecarAsync(OpcoesPartida opcoes, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(opcoes);
        var feito = new List<string>();
        var p = new PendentePartida(null, null, null, null);
        if (opcoes.Energia)
        {
            try
            {
                var (lista, ativo) = await planos.LerAsync(ct).ConfigureAwait(false);
                if (ativo == AltoDesempenho || ativo == DesempenhoMaximo)
                {
                    feito.Add("energia já estava no máximo");
                }
                else if (ativo is null || !lista.Any(x => x.Guid == AltoDesempenho))
                {
                    feito.Add("este PC não tem o plano Alto desempenho");
                }
                else if (await planos.AtivarAsync(AltoDesempenho, ct).ConfigureAwait(false))
                {
                    p = p with { PlanoAntes = ativo.Value.ToString("D"), PlanoDepois = AltoDesempenho.ToString("D") };
                    Salvar(p);
                    feito.Add("energia no máximo");
                }
                else
                {
                    feito.Add("o Windows não deixou mudar a energia");
                }
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException)
            {
                feito.Add("o Windows não deixou mudar a energia");
            }
        }

        if (opcoes.WindowsUpdate)
        {
            try
            {
                var agora = _relogio.Agora;
                if (LerData(registro.Ler(Colmeia.Maquina, ChaveWu, "PauseUpdatesExpiryTime")) is { } ate && ate > agora)
                {
                    feito.Add("o Windows Update já estava pausado");
                }
                else
                {
                    var antes = NomesWu.ToDictionary(n => n, n => registro.Ler(Colmeia.Maquina, ChaveWu, n)?.Serializar());
                    var fim = Iso(agora.AddDays(1));
                    p = p with { WuAntes = antes, WuAte = fim };
                    Salvar(p);
                    foreach (var n in NomesWu)
                    {
                        registro.Gravar(Colmeia.Maquina, ChaveWu, n, ValorRegistro.DeTexto(n.Contains("Start", StringComparison.Ordinal) ? Iso(agora) : fim));
                    }

                    feito.Add("Windows Update segurado");
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                feito.Add("o Windows não deixou segurar o Windows Update");
            }
        }

        if (p.PlanoAntes is null && p.WuAntes is null)
        {
            Apagar();
        }

        return feito;
    }

    /// <summary>Volta o que o app mudou (se ainda estiver como ele deixou). Nulo se não havia nada para voltar.</summary>
    public async Task<string?> TerminarAsync(CancellationToken ct)
    {
        if (Ler() is not { } p)
        {
            return null;
        }

        var falhas = 0;
        var mudouDepois = 0;
        if (p.PlanoAntes is not null && Guid.TryParse(p.PlanoAntes, out var antes))
        {
            try
            {
                var (_, ativo) = await planos.LerAsync(ct).ConfigureAwait(false);
                if (ativo?.ToString("D") != p.PlanoDepois)
                {
                    mudouDepois++;
                }
                else if (!await planos.AtivarAsync(antes, ct).ConfigureAwait(false))
                {
                    falhas++;
                }
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException)
            {
                falhas++;
            }
        }

        if (p.WuAntes is not null)
        {
            try
            {
                if (registro.Ler(Colmeia.Maquina, ChaveWu, "PauseUpdatesExpiryTime")?.Dados != p.WuAte)
                {
                    mudouDepois++;
                }
                else
                {
                    foreach (var (nome, valor) in p.WuAntes)
                    {
                        if (ValorRegistro.Desserializar(valor) is { } v)
                        {
                            registro.Gravar(Colmeia.Maquina, ChaveWu, nome, v);
                        }
                        else
                        {
                            registro.Apagar(Colmeia.Maquina, ChaveWu, nome);
                        }
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                falhas++;
            }
        }

        if (falhas == 0)
        {
            Apagar();
        }

        return falhas > 0
            ? "A partida acabou, mas não deu para voltar tudo agora. Tento de novo na próxima vez que o app abrir."
            : mudouDepois > 0
                ? "A partida acabou. O que você mudou durante o jogo ficou como você deixou."
                : "A partida acabou e tudo voltou como estava.";
    }

    internal static string Iso(DateTimeOffset d) => d.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    private static DateTimeOffset? LerData(ValorRegistro? v) =>
        v is not null && DateTimeOffset.TryParse(v.Dados, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var d) ? d : null;

    private PendentePartida? Ler()
    {
        try
        {
            return File.Exists(arquivo) ? JsonSerializer.Deserialize(File.ReadAllText(arquivo), PartidaJsonContext.Default.PendentePartida) : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private void Salvar(PendentePartida p)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(arquivo))!);
        var tmp = arquivo + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(p, PartidaJsonContext.Default.PendentePartida));
        File.Move(tmp, arquivo, overwrite: true);
    }

    private void Apagar()
    {
        try
        {
            File.Delete(arquivo);
        }
        catch (IOException)
        {
        }
    }
}

// ───────────────────────── Pronto para FACEIT, Gamers Club e Vanguard ─────────────────────────

public enum PlataformaAntitrapaca
{
    Faceit,
    GamersClub,
    Vanguard,
}

/// <summary>O que o Windows diz sobre a segurança exigida pelos antitrapaças (null = não deu para ver).</summary>
public sealed record EstadoSeguranca(
    int? BuildWindows, bool? Tpm20, bool? SecureBoot, bool? Uefi, bool? VbsRodando, bool? Iommu, string? FabricantePlaca, bool ProcessadorAmd);

public sealed record Requisito(string Nome, bool? Ok, string Frase, IReadOnlyList<string> Passos, bool Obrigatorio);

public sealed record ProntidaoPlataforma(PlataformaAntitrapaca Plataforma, string Nome, IReadOnlyList<Requisito> Requisitos, string Resumo, bool Pronto, string? Nota);

/// <summary>
/// Junta o que cada plataforma pede (fontes em docs/research/antitrapacas.md) com o que o PC tem. Só lê e explica:
/// o app nunca liga nem desliga nada disso.
/// </summary>
public static class RequisitosAntitrapaca
{
    /// <summary>FACEIT: Windows 11 obrigatório desde 14/10/2026 (fim do ESU do Windows 10).</summary>
    public static readonly DateTimeOffset FaceitWindows11 = new(2026, 10, 14, 0, 0, 0, TimeSpan.Zero);

    /// <summary>Vanguard no Windows 10: TPM 2.0 e Secure Boot de Ascendente para cima a partir de 11/12/2026 (patch 13.11).</summary>
    public static readonly DateTimeOffset VanguardWindows10 = new(2026, 12, 11, 0, 0, 0, TimeSpan.Zero);

    public static IReadOnlyList<ProntidaoPlataforma> Avaliar(EstadoSeguranca e, IEnumerable<PlataformaAntitrapaca> instaladas, DateTimeOffset hoje)
    {
        ArgumentNullException.ThrowIfNull(e);
        ArgumentNullException.ThrowIfNull(instaladas);
        var marca = PassosBios.Marca(e.FabricantePlaca);
        var win11 = e.BuildWindows is null ? (bool?)null : e.BuildWindows >= 22000;
        var lista = new List<ProntidaoPlataforma>();
        foreach (var p in instaladas.Distinct().OrderBy(x => x))
        {
            var r = new List<Requisito>();
            string? nota = null;
            switch (p)
            {
                case PlataformaAntitrapaca.Faceit:
                    r.Add(Windows11(win11, hoje >= FaceitWindows11, "O FACEIT exige Windows 11 desde 14/10/2026."));
                    r.Add(Tpm(e, marca, true));
                    r.Add(SecureBoot(e, marca, true));
                    r.Add(Vbs(e, marca, "O FACEIT está passando a exigir aos poucos (já vale para muita gente)."));
                    break;
                case PlataformaAntitrapaca.Vanguard:
                    var obrig = win11 == true;
                    r.Add(Tpm(e, marca, obrig));
                    r.Add(SecureBoot(e, marca, obrig));
                    if (win11 == false)
                    {
                        nota = hoje >= VanguardWindows10
                            ? "No Windows 10, a Riot exige TPM 2.0 e Secure Boot de Ascendente para cima."
                            : "No Windows 10, a Riot passa a exigir TPM 2.0 e Secure Boot de Ascendente para cima em 11/12/2026.";
                    }

                    break;
                case PlataformaAntitrapaca.GamersClub:
                    r.Add(Tpm(e, marca, false));
                    r.Add(SecureBoot(e, marca, false));
                    nota = "O Gamers Club não publica o que exige. TPM 2.0 e Secure Boot são o que a maioria dos antitrapaças pede.";
                    break;
            }

            // No FACEIT, VBS e IOMMU ainda estão chegando aos poucos: aparecem no detalhe, mas não decidem o "pronto".
            var faltam = r.Where(x => x.Ok == false && (x.Obrigatorio || p != PlataformaAntitrapaca.Faceit)).Select(x => x.Nome).ToList();
            var naoViu = r.Where(x => x.Ok is null && x.Obrigatorio).Select(x => x.Nome).ToList();
            var pronto = faltam.Count == 0 && naoViu.Count == 0;
            var nome = Nome(p);
            var resumo = faltam.Count > 0
                ? $"{nome}: falta {Juntar(faltam)}"
                : naoViu.Count > 0
                    ? $"{nome}: não deu para ver {Juntar(naoViu)}"
                    : $"{nome}: pronto";
            lista.Add(new(p, nome, r, resumo, pronto, nota));
        }

        return lista;
    }

    public static string Nome(PlataformaAntitrapaca p) => p switch
    {
        PlataformaAntitrapaca.Faceit => "FACEIT",
        PlataformaAntitrapaca.GamersClub => "Gamers Club",
        _ => "Vanguard (Valorant)",
    };

    private static string Juntar(List<string> l) => l.Count == 1 ? l[0] : string.Join(", ", l.Take(l.Count - 1)) + " e " + l[^1];

    private static Requisito Windows11(bool? ok, bool obrigatorio, string frase) =>
        new("Windows 11", ok, ok == true ? "Este PC está no Windows 11." : ok == false ? frase : "Não deu para ver a versão do Windows.",
            ok == false
                ? ["Abra Configurações › Atualização e segurança › Windows Update e veja se o Windows 11 aparece para instalar.",
                   "Ele só aparece com TPM 2.0 e Secure Boot ligados. Faça esses dois antes."]
                : [], obrigatorio);

    private static Requisito Tpm(EstadoSeguranca e, string marca, bool obrigatorio) =>
        new("TPM 2.0", e.Tpm20, e.Tpm20 switch
        {
            true => "Ligado.",
            false => "Desligado. Ele fica no processador (fTPM no AMD, PTT no Intel) e liga na BIOS.",
            _ => "Não deu para ver.",
        }, e.Tpm20 == false ? [PassosBios.Entrar(marca), .. PassosBios.Tpm(marca, e.ProcessadorAmd), PassosBios.Salvar] : [], obrigatorio);

    private static Requisito SecureBoot(EstadoSeguranca e, string marca, bool obrigatorio)
    {
        if (e.SecureBoot == true)
        {
            return new("Secure Boot", true, "Ligado.", [], obrigatorio);
        }

        if (e.Uefi == false)
        {
            return new("Secure Boot", false,
                "Desligado, e o Windows está instalado no modo antigo (Legacy). Antes de ligar o Secure Boot, o disco precisa ser convertido para GPT; ligar sem isso faz o Windows não iniciar.",
                ["Faça um backup dos seus arquivos importantes.",
                 "Converta o disco com a ferramenta MBR2GPT da Microsoft (Prompt de Comando como administrador: mbr2gpt /validate /allowFullOS e depois mbr2gpt /convert /allowFullOS).",
                 PassosBios.Entrar(marca), .. PassosBios.SecureBoot(marca), PassosBios.Salvar], obrigatorio);
        }

        return new("Secure Boot", e.SecureBoot, e.SecureBoot == false ? "Desligado. Ele liga na BIOS." : "Não deu para ver.",
            e.SecureBoot == false ? [PassosBios.Entrar(marca), .. PassosBios.SecureBoot(marca), PassosBios.Salvar] : [], obrigatorio);
    }

    private static Requisito Vbs(EstadoSeguranca e, string marca, string frase)
    {
        var ok = e.VbsRodando is null || e.Iommu is null ? (bool?)null : e.VbsRodando == true && e.Iommu == true;
        return new("VBS e IOMMU", ok, ok switch
        {
            true => "Ligados.",
            false => frase + " Pode custar um pouco de FPS em PCs mais antigos.",
            _ => "Não deu para ver.",
        }, ok == false ? [PassosBios.Entrar(marca), .. PassosBios.Iommu(e.ProcessadorAmd), PassosBios.Salvar,
            "No Windows: Segurança do Windows › Segurança do dispositivo › Isolamento de núcleo › ligue a Integridade da memória e reinicie."] : [], false);
    }
}

/// <summary>Caminhos na BIOS por marca de placa-mãe, tirados das páginas de suporte de cada fabricante (AM4/AM5 e Intel).</summary>
public static class PassosBios
{
    public const string Salvar = "Aperte F10 para salvar e reiniciar.";

    public static string Marca(string? fabricante) => (fabricante ?? string.Empty).ToUpperInvariant() switch
    {
        var f when f.Contains("ASUS", StringComparison.Ordinal) => "ASUS",
        var f when f.Contains("MICRO-STAR", StringComparison.Ordinal) || f.Contains("MSI", StringComparison.Ordinal) => "MSI",
        var f when f.Contains("GIGABYTE", StringComparison.Ordinal) => "Gigabyte",
        var f when f.Contains("ASROCK", StringComparison.Ordinal) => "ASRock",
        _ => string.Empty,
    };

    public static string Entrar(string marca) => marca switch
    {
        "ASRock" => "Reinicie o PC e aperte F2 (ou Delete) na tela da ASRock para entrar na BIOS. Se aparecer o modo simples, aperte F6 para o modo avançado.",
        "ASUS" => "Reinicie o PC e aperte Delete na tela da ASUS para entrar na BIOS. Aperte F7 para o modo avançado.",
        "MSI" => "Reinicie o PC e aperte Delete na tela da MSI para entrar na BIOS. Aperte F7 para o modo avançado.",
        "Gigabyte" => "Reinicie o PC e aperte Delete na tela da Gigabyte para entrar na BIOS. Aperte F2 para o modo avançado.",
        _ => "Reinicie o PC e aperte Delete (ou F2) na primeira tela para entrar na BIOS. Se houver modo avançado, entre nele.",
    };

    public static IReadOnlyList<string> Tpm(string marca, bool amd) => marca switch
    {
        "ASUS" => [amd ? "Vá em Advanced › AMD fTPM configuration e ponha Firmware TPM em Enabled." : "Vá em Advanced › PCH-FW Configuration e ligue o PTT."],
        "MSI" => [$"Vá em Settings › Security › Trusted Computing, ponha Security Device Support em Enable e escolha {(amd ? "AMD CPU fTPM" : "PTT")}."],
        "Gigabyte" => [$"Vá em Settings › Miscellaneous e ligue {(amd ? "AMD CPU fTPM" : "Intel Platform Trust Technology (PTT)")}."],
        "ASRock" => [$"Vá em Security e ponha {(amd ? "AMD fTPM switch em AMD CPU fTPM" : "Intel Platform Trust Technology em Enabled")}."],
        _ => [$"Procure {(amd ? "fTPM" : "PTT")} (às vezes \"TPM\" ou \"Security Device\") em Security, Advanced ou Settings e ligue."],
    };

    public static IReadOnlyList<string> SecureBoot(string marca) => marca switch
    {
        "ASUS" => ["Vá em Boot › Secure Boot, ponha OS Type em Windows UEFI mode e Secure Boot Mode em Standard."],
        "MSI" => ["Em Settings › Advanced › Windows OS Configuration, ponha o modo da BIOS em UEFI.",
                  "Vá em Settings › Security › Secure Boot e ponha em Enabled. Se pedir, escolha Enroll all Factory Default keys."],
        "Gigabyte" => ["Vá em Boot e ponha CSM Support em Disabled. Salve e entre na BIOS de novo.",
                       "Vá em Boot › Secure Boot e ponha em Enabled (se pedir, instale as chaves de fábrica)."],
        "ASRock" => ["Vá em Boot › CSM e ponha em Disabled. Salve e entre na BIOS de novo.",
                     "Vá em Security › Secure Boot, ponha Secure Boot Mode em Standard e Secure Boot em Enabled."],
        _ => ["Desligue o CSM (às vezes \"Legacy\") na aba Boot. Salve e entre na BIOS de novo.",
              "Ligue o Secure Boot na aba Boot ou Security (se pedir, instale as chaves de fábrica)."],
    };

    public static IReadOnlyList<string> Iommu(bool amd) => amd
        ? ["Procure IOMMU e ponha em Enabled (costuma ficar em Advanced › AMD CBS › NBIO Common Options).",
           "Procure SVM Mode (virtualização) e ponha em Enabled (costuma ficar nas opções do processador)."]
        : ["Procure Intel VT-d e Intel Virtualization Technology (VT-x) e ponha os dois em Enabled."];
}
