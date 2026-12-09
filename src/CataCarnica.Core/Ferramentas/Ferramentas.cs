using System.Globalization;
using System.Text.RegularExpressions;

namespace CataCarnica.Core.Ferramentas;

// Ideias da demonstração do TogsBoost 2 (pedido do Dev, 09/12): consertos rápidos do Windows, pontos de restauração e
// drivers instalados. Só ideias; os comandos são os oficiais do Windows. Estados em docs/design/estados.md §9.

/// <summary>Um comando de um conserto (caminho completo dentro de System32 + argumentos fixos).</summary>
public sealed record PassoConserto(string Executavel, IReadOnlyList<string> Argumentos, TimeSpan Limite, string Texto);

public enum TipoConserto
{
    /// <summary>Roda os passos (comandos do Windows) em ordem.</summary>
    Comandos,

    /// <summary>Reinicia o Explorer (barra de tarefas, Iniciar, área de trabalho).</summary>
    Explorer,

    /// <summary>Win+Ctrl+Shift+B: o Windows reinicia o driver de vídeo.</summary>
    DriverVideo,
}

/// <param name="Aviso">Pergunta antes de rodar (o que pode incomodar); nulo = roda direto.</param>
public sealed record Conserto(
    string Id, string Titulo, string Problema, string OQueFaz, TipoConserto Tipo, IReadOnlyList<PassoConserto> Passos,
    string? Aviso, bool PedeReiniciar, string Feito)
{
    public bool Demorado => Passos.Sum(p => p.Limite.TotalMinutes) > 10;
}

public static class CatalogoConsertos
{
    private static string Sys(string exe) => Path.Combine(Environment.SystemDirectory.Length > 0 ? Environment.SystemDirectory : @"C:\Windows\System32", exe);

    private static string PowerShell => Path.Combine(Sys("WindowsPowerShell"), "v1.0", "powershell.exe");

    private static PassoConserto Ps(string comando, string texto) =>
        new(PowerShell, ["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", comando], TimeSpan.FromMinutes(2), texto);

    public static IReadOnlyList<Conserto> Todos { get; } =
    [
        new("internet", "Internet com problema", "Site que não abre, jogo que não conecta, \"sem internet\" com o cabo ligado.",
            "Limpa o cache de DNS e pede um IP novo ao roteador.", TipoConserto.Comandos,
            [
                new(Sys("ipconfig.exe"), ["/flushdns"], TimeSpan.FromSeconds(30), "Limpando o cache de DNS…"),
                new(Sys("ipconfig.exe"), ["/release"], TimeSpan.FromMinutes(1), "Soltando o IP atual…"),
                new(Sys("ipconfig.exe"), ["/renew"], TimeSpan.FromMinutes(2), "Pedindo um IP novo ao roteador…"),
            ],
            "A internet cai por alguns segundos enquanto o IP é trocado. Continuar?", false,
            "Pronto: cache de DNS limpo e IP renovado."),
        new("rede", "Redefinir a rede", "Quando \"Internet com problema\" não resolveu.",
            "Volta as configurações de rede do Windows ao padrão (Winsock e TCP/IP).", TipoConserto.Comandos,
            [
                new(Sys("netsh.exe"), ["winsock", "reset"], TimeSpan.FromMinutes(1), "Redefinindo o Winsock…"),
                new(Sys("netsh.exe"), ["int", "ip", "reset"], TimeSpan.FromMinutes(1), "Redefinindo o TCP/IP…"),
            ],
            "Isso volta a rede do Windows ao padrão e só termina depois de reiniciar o PC. VPN e IP fixo configurados à mão podem precisar ser refeitos. Continuar?",
            true, "Pronto. Reinicie o PC para terminar."),
        new("som", "Sem som", "O som sumiu, o fone não aparece ou o áudio está picotando.",
            "Reinicia o serviço de áudio do Windows.", TipoConserto.Comandos,
            [Ps("Restart-Service -Name AudioEndpointBuilder -Force", "Reiniciando o áudio do Windows…")],
            "O som para por um ou dois segundos. Continuar?", false, "Pronto: o áudio do Windows foi reiniciado."),
        new("tela", "Tela piscando ou preta", "Imagem travada, piscando ou preta depois de sair de um jogo.",
            "Reinicia o driver de vídeo, como o atalho Win+Ctrl+Shift+B.", TipoConserto.DriverVideo, [],
            "A tela pisca e fica preta por um instante. Feche o jogo antes. Continuar?", false, "Pronto: o driver de vídeo foi reiniciado."),
        new("explorer", "Barra de tarefas ou Iniciar travados", "Barra de tarefas que não responde, Iniciar que não abre, ícones sumidos.",
            "Reinicia o Explorer do Windows. Os programas abertos continuam abertos.", TipoConserto.Explorer, [],
            "A barra de tarefas e as janelas de pastas somem por alguns segundos. Continuar?", false, "Pronto: o Explorer foi reiniciado."),
        new("bluetooth", "Bluetooth com problema", "Fone ou controle que não conecta ou cai.",
            "Reinicia o serviço de Bluetooth do Windows.", TipoConserto.Comandos,
            [Ps("Restart-Service -Name bthserv -Force", "Reiniciando o Bluetooth…")],
            "Os aparelhos Bluetooth desconectam por alguns segundos. Continuar?", false, "Pronto: o Bluetooth foi reiniciado."),
        new("arquivos", "Arquivos do Windows corrompidos", "Erros estranhos, telas azuis, recursos do Windows que não abrem.",
            "Usa o DISM para conferir a imagem do Windows e depois o SFC para consertar os arquivos do sistema.", TipoConserto.Comandos,
            [
                new(Sys("Dism.exe"), ["/Online", "/Cleanup-Image", "/RestoreHealth"], TimeSpan.FromMinutes(90), "Conferindo a imagem do Windows (DISM)…"),
                new(Sys("sfc.exe"), ["/scannow"], TimeSpan.FromMinutes(90), "Conferindo os arquivos do sistema (SFC)…"),
            ],
            "Leva de 15 a 40 minutos e usa bastante o disco. Dá para usar o PC enquanto isso, mas evite jogar. Continuar?", false,
            "Pronto: DISM e SFC terminaram."),
        new("disco", "Conferir o disco", "Arquivos que somem, erros ao copiar, PC lento depois de queda de energia.",
            "Confere o disco C sem mexer em nada (chkdsk /scan).", TipoConserto.Comandos,
            [new(Sys("chkdsk.exe"), ["C:", "/scan"], TimeSpan.FromMinutes(60), "Conferindo o disco C…")],
            null, false, "Pronto: disco conferido."),
    ];

    /// <summary>Porcentagem escrita pelo DISM ou pelo SFC numa linha ("[==  45.6% ]", "Verification 37% complete").</summary>
    public static double? Porcentagem(string linha)
    {
        ArgumentNullException.ThrowIfNull(linha);
        var m = Regex.Match(linha.Replace("\0", string.Empty, StringComparison.Ordinal), @"(\d{1,3}(?:[.,]\d)?)\s*%");
        return m.Success && double.TryParse(m.Groups[1].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var p) && p <= 100 ? p : null;
    }

    /// <summary>Resumo do resultado de cada comando pelo código de saída (o texto dele muda com o idioma do Windows).</summary>
    public static string? Problema(PassoConserto passo, int? codigo)
    {
        ArgumentNullException.ThrowIfNull(passo);
        var exe = Path.GetFileName(passo.Executavel).ToLowerInvariant();
        return (exe, codigo) switch
        {
            (_, null) => "O comando não terminou.",
            ("chkdsk.exe", 0) => null,
            ("chkdsk.exe", 1) => null,
            ("chkdsk.exe", _) => "O disco tem erros que só são consertados ao reiniciar. Rode \"chkdsk C: /f\" num Prompt de Comando como administrador e reinicie.",
            ("dism.exe", 0) => null,
            ("dism.exe", _) => $"O DISM não conseguiu consertar a imagem do Windows (código {codigo}). Confira a internet e tente de novo.",
            ("sfc.exe", 0) => null,
            ("sfc.exe", _) => "O SFC achou arquivos que não conseguiu consertar. Rode o conserto de novo depois de reiniciar.",
            ("ipconfig.exe", not 0) when passo.Argumentos.Contains("/release") => null, // sem IP para soltar (cabo ou Wi-Fi novo): segue
            (_, 0) => null,
            _ => $"O Windows não conseguiu terminar este passo (código {codigo}).",
        };
    }
}

// ───────────────────────── Drivers instalados ─────────────────────────

public sealed record DriverLido(string Classe, string Nome, string? Fabricante, string? Provedor, string? Versao, DateTime? Data);

public sealed record GrupoDrivers(string Titulo, IReadOnlyList<DriverLido> Drivers);

public static class DriversInstalados
{
    private static readonly (string Titulo, string[] Classes)[] Grupos =
    [
        ("Vídeo", ["DISPLAY"]),
        ("Áudio", ["MEDIA", "AUDIOENDPOINT"]),
        ("Rede", ["NET"]),
        ("Bluetooth", ["BLUETOOTH"]),
        ("Chipset e sistema", ["SYSTEM"]),
        ("Mouse, teclado e controles", ["MOUSE", "KEYBOARD", "HIDCLASS", "XNACOMPOSITE"]),
        ("Armazenamento", ["SCSIADAPTER", "HDC", "DISKDRIVE"]),
        ("USB", ["USB"]),
    ];

    /// <summary>Agrupa por tipo, tira os genéricos da Microsoft e os repetidos (mesmo nome e versão), e ordena por nome.</summary>
    public static IReadOnlyList<GrupoDrivers> Agrupar(IEnumerable<DriverLido> drivers)
    {
        ArgumentNullException.ThrowIfNull(drivers);
        var proprios = drivers
            .Where(d => !string.IsNullOrWhiteSpace(d.Nome) && !string.Equals(d.Provedor?.Trim(), "Microsoft", StringComparison.OrdinalIgnoreCase))
            .DistinctBy(d => (d.Nome.Trim().ToUpperInvariant(), d.Versao))
            .ToList();
        var lista = new List<GrupoDrivers>();
        foreach (var (titulo, classes) in Grupos)
        {
            var g = proprios.Where(d => classes.Contains(d.Classe.ToUpperInvariant())).OrderBy(d => d.Nome, StringComparer.CurrentCultureIgnoreCase).ToList();
            if (g.Count > 0)
            {
                lista.Add(new GrupoDrivers(titulo, g));
            }
        }

        return lista;
    }
}

// ───────────────────────── Pontos de restauração ─────────────────────────

public sealed record PontoLido(int Numero, string Descricao, DateTime? Criado);

public static class PontosRestauracao
{
    /// <summary>Frase depois de pedir um ponto novo: o Windows só cria um por dia (padrão) e às vezes responde "ok" sem criar.</summary>
    public static string DepoisDeCriar(IReadOnlyList<PontoLido> antes, IReadOnlyList<PontoLido> depois)
    {
        ArgumentNullException.ThrowIfNull(antes);
        ArgumentNullException.ThrowIfNull(depois);
        var maior = antes.Count == 0 ? -1 : antes.Max(p => p.Numero);
        if (depois.Any(p => p.Numero > maior))
        {
            return "Ponto de restauração criado.";
        }

        var ultimo = depois.OrderByDescending(p => p.Numero).FirstOrDefault();
        return ultimo?.Criado is { } c
            ? $"O Windows não criou um ponto novo: ele só cria um por dia, e o último é de {c:dd/MM 'às' HH:mm}."
            : "O Windows não criou o ponto. Confira se a Proteção do Sistema está ligada no disco C.";
    }
}
