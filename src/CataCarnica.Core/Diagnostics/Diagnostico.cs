using System.Text;
using CataCarnica.Core.Common;
using CataCarnica.Core.Hardware;
using CataCarnica.Core.Scanning.Defender;
using CataCarnica.Core.Storage;

namespace CataCarnica.Core.Diagnostics;

public sealed record EventoSistema(
    string Log,
    string Provedor,
    int Id,
    DateTimeOffset Em,
    string? Mensagem,
    string? ParametroChave);

public sealed record GrupoEventos(
    string Grupo,
    string Provedor,
    int Id,
    string? Chave,
    int Contagem,
    DateTimeOffset Primeiro,
    DateTimeOffset Ultimo,
    string? Exemplo);

public sealed record LeituraEventos(IReadOnlyList<EventoSistema> Eventos, IReadOnlyList<string> LogsSemAcesso, DateTimeOffset Em, TimeSpan Janela);

public interface IColetorEventos
{
    Task<LeituraEventos> LerAsync(TimeSpan janela, CancellationToken ct);
}

public enum Severidade
{
    Informacao,
    Atencao,
    Importante,
}

public enum AcaoCompativel
{
    Nenhuma,
    AbrirArmazenamento,
    AbrirLimpezaWindows,
    AbrirGraficosWindows,
    AbrirAppsInicializacao,
    AbrirSegurancaWindows,
    AbrirVisualizadorEventos,
    VerReparoOficial,
    AlternarPlanoEnergia,
    AbrirSafetyScanner,
    AbrirWindowsUpdate,
}

public sealed record Achado(
    string Componente,
    Severidade Severidade,
    string Titulo,
    string Evidencia,
    string Fonte,
    DateTimeOffset Em,
    AcaoCompativel Acao = AcaoCompativel.Nenhuma,
    string? Alvo = null);

/// <summary>Agrupamento e classificação dos eventos (docs/research/C §3.4).</summary>
public static class AgrupadorEventos
{
    public static string Grupo(EventoSistema e)
    {
        ArgumentNullException.ThrowIfNull(e);
        var p = e.Provedor;
        return (p, e.Id) switch
        {
            (_, 41) when p.Contains("Kernel-Power", StringComparison.OrdinalIgnoreCase) => "Desligamento inesperado",
            ("EventLog", 6008) => "Desligamento inesperado",
            (_, 1001) when p.Contains("BugCheck", StringComparison.OrdinalIgnoreCase) || p.Contains("SystemErrorReporting", StringComparison.OrdinalIgnoreCase) => "Tela azul",
            ("volmgr", 161) => "Tela azul",
            (_, 17 or 18 or 19 or 47) when p.Contains("WHEA", StringComparison.OrdinalIgnoreCase) => "Hardware (WHEA)",
            (_, 55 or 98) when p.Contains("Ntfs", StringComparison.OrdinalIgnoreCase) => "Sistema de arquivos",
            ("Display", 4101) => "Vídeo (driver reiniciado)",
            (_, 7 or 51 or 153) when e.Log == "System" => "Disco",
            ("Application Error", 1000) => "Aplicativos",
            ("Windows Error Reporting", 1001) => "Aplicativos",
            _ => "Outros",
        };
    }

    /// <summary>Grupos que contam como "travamento do Windows" na tela Início (aplicativos que fecham sozinhos ficam de fora).</summary>
    public static bool EhTravamento(string grupo) => grupo is "Tela azul" or "Desligamento inesperado" or "Vídeo (driver reiniciado)";

    /// <summary>
    /// Travamentos distintos: uma tela azul gera vários eventos (41, 1001, 6008) em poucos minutos; tudo dentro de 10 minutos conta uma vez.
    /// </summary>
    public static IReadOnlyList<EventoSistema> Travamentos(IEnumerable<EventoSistema> eventos)
    {
        ArgumentNullException.ThrowIfNull(eventos);
        var saida = new List<EventoSistema>();
        foreach (var e in eventos.Where(e => EhTravamento(Grupo(e))).OrderBy(e => e.Em))
        {
            if (saida.Count > 0 && e.Em - saida[^1].Em < TimeSpan.FromMinutes(10))
            {
                if (Grupo(e) == "Tela azul" && Grupo(saida[^1]) != "Tela azul")
                {
                    saida[^1] = e; // o mesmo travamento: fica o nome mais específico
                }

                continue;
            }

            saida.Add(e);
        }

        return saida;
    }

    public static IReadOnlyList<GrupoEventos> Agrupar(IEnumerable<EventoSistema> eventos)
    {
        ArgumentNullException.ThrowIfNull(eventos);
        return eventos
            .GroupBy(e => (Grupo: Grupo(e), e.Provedor, e.Id, e.ParametroChave))
            .Select(g => new GrupoEventos(g.Key.Grupo, g.Key.Provedor, g.Key.Id, g.Key.ParametroChave, g.Count(),
                g.Min(x => x.Em), g.Max(x => x.Em), g.OrderByDescending(x => x.Em).First().Mensagem))
            .OrderByDescending(g => g.Ultimo)
            .ToList();
    }
}

public sealed record EntradaDiagnostico(
    InventarioHardware? Inventario,
    LeituraEventos? Eventos,
    IReadOnlyList<VolumeInfo> Volumes,
    EstadoDefender? Defender,
    DateTimeOffset Agora);

/// <summary>Regras de achados com fonte, horário, componente, evidência e ação compatível.</summary>
public static class RegrasDiagnostico
{
    public static IReadOnlyList<Achado> Avaliar(EntradaDiagnostico e)
    {
        ArgumentNullException.ThrowIfNull(e);
        var achados = new List<Achado>();

        foreach (var v in e.Volumes.Where(v => v.Pronto && v.Capacidade is > 0 && v.LivreParaUsuario is not null))
        {
            var livre = (double)v.LivreParaUsuario!.Value / v.Capacidade!.Value;
            if (livre < 0.05 || v.LivreParaUsuario < 5L * 1024 * 1024 * 1024)
            {
                achados.Add(new("Armazenamento", Severidade.Importante, $"Espaço crítico em {v.Nome}",
                    $"{Formatos.Bytes(v.LivreParaUsuario)} livres de {Formatos.Bytes(v.Capacidade)} ({Formatos.Percentual(livre)}).",
                    "Windows (espaço livre do volume)", e.Agora, AcaoCompativel.AbrirArmazenamento, v.Raiz));
            }
            else if (livre < 0.10)
            {
                achados.Add(new("Armazenamento", Severidade.Atencao, $"Pouco espaço em {v.Nome}",
                    $"{Formatos.Bytes(v.LivreParaUsuario)} livres ({Formatos.Percentual(livre)}).",
                    "Windows (espaço livre do volume)", e.Agora, AcaoCompativel.AbrirArmazenamento, v.Raiz));
            }
        }

        if (e.Defender is { } d)
        {
            var acao = d.Situacao is SituacaoDefender.Ativo ? AcaoCompativel.Nenhuma : AcaoCompativel.AbrirSegurancaWindows;
            var sev = d.Situacao switch
            {
                SituacaoDefender.Ativo when d.ProtecaoTempoReal == false => Severidade.Importante,
                SituacaoDefender.Ativo => d.AssinaturasVelhas ? Severidade.Atencao : Severidade.Informacao,
                SituacaoDefender.AcessoInsuficiente => Severidade.Atencao,
                _ => Severidade.Importante,
            };
            achados.Add(new("Proteção do Windows", sev, d.Titulo, d.Detalhe, "WMI root\\Microsoft\\Windows\\Defender", e.Agora, acao));
        }

        if (e.Inventario is { } inv)
        {
            if (inv.Windows is { } w)
            {
                var (sit, ok) = SuporteWindows.Avaliar(w.Build, w.Edicao, DateOnly.FromDateTime(e.Agora.Date));
                if (!ok)
                {
                    achados.Add(new("Windows", Severidade.Atencao, "Suporte do Windows a verificar", sit, "Registro + tabela de suporte embutida",
                        e.Agora, AcaoCompativel.AbrirWindowsUpdate));
                }
            }

            foreach (var disco in inv.Discos)
            {
                if (disco.Saude is "Aviso" or "Não saudável")
                {
                    achados.Add(new("Disco", Severidade.Importante, $"Saúde do disco: {disco.Saude}", $"{disco.Nome} ({disco.Midia}, {disco.Barramento}).",
                        "Storage (MSFT_PhysicalDisk.HealthStatus)", inv.Em, AcaoCompativel.AbrirVisualizadorEventos));
                }

                if (disco.DesgastePercentual is >= 80)
                {
                    achados.Add(new("Disco", Severidade.Atencao, $"Desgaste alto: {disco.DesgastePercentual}%", disco.Nome,
                        "Storage (MSFT_StorageReliabilityCounter.Wear)", inv.Em));
                }
            }

            foreach (var g in inv.Gpus.Where(g => !g.AdaptadorSoftware && g.DataDriver is { } dt && (e.Agora.UtcDateTime - dt).TotalDays > 540))
            {
                achados.Add(new("GPU", Severidade.Informacao, "Driver de vídeo antigo", $"{g.Nome}: driver {g.Driver} de {g.DataDriver:dd/MM/yyyy}.",
                    "WMI Win32_VideoController", inv.Em));
            }
        }

        if (e.Eventos is { } ev)
        {
            foreach (var log in ev.LogsSemAcesso)
            {
                achados.Add(new("Eventos", Severidade.Informacao, $"Sem acesso ao log {log}", "A conta atual não pôde ler este log; os demais foram lidos.", "Event Log", ev.Em));
            }

            foreach (var g in AgrupadorEventos.Agrupar(ev.Eventos).Where(g => g.Grupo != "Outros"))
            {
                var (sev, acao, nota) = g.Grupo switch
                {
                    "Desligamento inesperado" => (Severidade.Atencao, AcaoCompativel.AbrirVisualizadorEventos,
                        " Kernel-Power 41 registra reinício inesperado e, sozinho, não determina a causa."),
                    "Tela azul" => (Severidade.Importante, AcaoCompativel.AbrirVisualizadorEventos, string.Empty),
                    "Hardware (WHEA)" => (Severidade.Importante, AcaoCompativel.AbrirVisualizadorEventos, " Erros WHEA podem envolver CPU, RAM ou PCIe."),
                    "Disco" or "Sistema de arquivos" => (Severidade.Importante, AcaoCompativel.VerReparoOficial, string.Empty),
                    "Vídeo (driver reiniciado)" => (Severidade.Atencao, AcaoCompativel.AbrirVisualizadorEventos, string.Empty),
                    _ => (Severidade.Informacao, AcaoCompativel.AbrirVisualizadorEventos, string.Empty),
                };
                var quando = g.Contagem == 1
                    ? "em " + Formatos.DataHora(g.Ultimo)
                    : $"{g.Contagem} vezes entre {Formatos.DataHora(g.Primeiro)} e {Formatos.DataHora(g.Ultimo)}";
                achados.Add(new(g.Grupo, sev, $"{g.Grupo}: {g.Provedor} {g.Id}" + (g.Chave is null ? string.Empty : $" ({g.Chave})"),
                    $"Registrado {quando}." + nota, $"Log de eventos ({g.Provedor}, ID {g.Id})", g.Ultimo, acao));
            }
        }

        return achados.OrderByDescending(a => a.Severidade).ThenByDescending(a => a.Em).ToList();
    }

    /// <summary>Resumo exportável localmente (Markdown). Sem caminhos pessoais além dos volumes.</summary>
    public static string ResumoMarkdown(IReadOnlyList<Achado> achados, DateTimeOffset em)
    {
        ArgumentNullException.ThrowIfNull(achados);
        var sb = new StringBuilder();
        sb.AppendLine("# CataCarniça — Resumo do diagnóstico");
        sb.AppendLine();
        sb.AppendLine("Gerado em " + Formatos.DataHora(em) + ". Arquivo local; revise antes de compartilhar.");
        sb.AppendLine();
        sb.AppendLine("| Severidade | Componente | Achado | Evidência | Fonte | Horário |");
        sb.AppendLine("|---|---|---|---|---|---|");
        foreach (var a in achados)
        {
            sb.Append("| ").Append(a.Severidade switch { Severidade.Importante => "Importante", Severidade.Atencao => "Atenção", _ => "Informação" })
              .Append(" | ").Append(Esc(a.Componente)).Append(" | ").Append(Esc(a.Titulo)).Append(" | ").Append(Esc(a.Evidencia))
              .Append(" | ").Append(Esc(a.Fonte)).Append(" | ").Append(Formatos.DataHora(a.Em)).AppendLine(" |");
        }

        return sb.ToString();

        static string Esc(string s) => s.Replace("|", "\\|", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal);
    }
}
