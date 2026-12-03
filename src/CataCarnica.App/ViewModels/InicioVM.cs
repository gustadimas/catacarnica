using System.Collections.ObjectModel;
using CataCarnica.Core.Common;
using CataCarnica.Core.Diagnostics;
using CataCarnica.Core.Simples;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CataCarnica.App.ViewModels;

/// <summary>Uma linha de estado: ponto colorido + frase + ação opcional (o rótulo sempre acompanha a cor).</summary>
public sealed record LinhaEstado(string Texto, Tom Tom, string? Acao = null, IRelayCommand? Comando = null);

/// <summary>Início: como o PC está, em poucas frases, e as 3 ações principais (Verificar agora, Otimizar PC, Espaço em disco). Na primeira vez leva direto à verificação.</summary>
public sealed partial class InicioVM(Servicos s, MainViewModel main) : PaginaVM(s, "Início", "\uE80F")
{
    public ObservableCollection<LinhaEstado> Linhas { get; } = [];

    [ObservableProperty]
    public partial bool PrimeiraVez { get; set; }

    public override async Task AoEntrarAsync()
    {
        PrimeiraVez = S.Configuracoes.UltimaVerificacaoEm is null;
        var linhas = new List<LinhaEstado> { LinhaProtecao() };
        if (S.Configuracoes.UltimaVerificacaoEm is { } em)
        {
            var c = S.Configuracoes;
            var achados = c.UltimaVerificacaoAchados;
            var quando = Quando(em) + (c.UltimaVerificacaoAutomatica ? " (automática)" : string.Empty);
            linhas.Add(achados == 0
                ? new($"Última procura por vírus: {quando}. Nada encontrado.", Tom.Bom)
                : new($"Última procura por vírus: {quando}. {achados} {(achados == 1 ? "coisa precisava" : "coisas precisavam")} de atenção.", Tom.Atencao, "Ver", VerificarCommand));
        }
        else
        {
            linhas.Add(new("Você ainda não verificou este PC com o CataCarniça.", Tom.Neutro));
        }

        if (!PrimeiraVez && LinhaDisco() is { } d)
        {
            linhas.Add(d);
        }

        Mostrar(linhas);

        // Travamentos da semana: ler os eventos demora um pouco, então a linha entra depois.
        if (!PrimeiraVez && await LinhaTravamentosAsync() is { } t)
        {
            linhas.Insert(Math.Min(2, linhas.Count), t);
            Mostrar(linhas);
        }
    }

    private void Mostrar(List<LinhaEstado> linhas)
    {
        Linhas.Clear();
        foreach (var l in linhas)
        {
            Linhas.Add(l);
        }
    }

    private static string Quando(DateTimeOffset em)
    {
        var local = em.ToLocalTime();
        var dia = local.Date == DateTime.Today ? "hoje" : local.Date == DateTime.Today.AddDays(-1) ? "ontem" : local.ToString("dd/MM", Formatos.PtBr);
        return $"{dia}, {local:HH}h{local:mm}";
    }

    /// <summary>Proteção do próprio CataCarniça (o Dev não usa o antivírus do Windows): tempo real + idade da lista.</summary>
    private LinhaEstado LinhaProtecao()
    {
        var p = main.Protecao;
        if (!p.TempoReal)
        {
            return new("Proteção em tempo real desligada.", Tom.Atencao, "Ligar", LigarTempoRealCommand);
        }

        if (S.Listas.Estado.ListaGerada is not { } g)
        {
            return new("Proteção em tempo real ligada · a lista de vírus ainda não foi baixada.", Tom.Neutro, "Ver", VerificarCommand);
        }

        if (p.ListaVelha)
        {
            return new($"Proteção em tempo real ligada · lista de vírus desatualizada (é de {g.ToLocalTime():dd/MM}).", Tom.Atencao, "Atualizar", AtualizarListaCommand);
        }

        var l = g.ToLocalTime().Date;
        var idade = l == DateTime.Today ? "de hoje" : l == DateTime.Today.AddDays(-1) ? "de ontem" : "de " + l.ToString("dd/MM", Formatos.PtBr);
        return new($"Proteção em tempo real ligada · lista de vírus {idade}.", Tom.Bom);
    }

    private async Task<LinhaEstado?> LinhaTravamentosAsync()
    {
        if (S.Demo)
        {
            return null;
        }

        try
        {
            var ev = S.UltimosEventos is { } u && DateTimeOffset.Now - u.Em < TimeSpan.FromMinutes(30) && u.Janela >= TimeSpan.FromDays(7)
                ? u
                : await S.Eventos.LerAsync(TimeSpan.FromDays(7), CancellationToken.None);
            S.UltimosEventos = ev;
            var n = AgrupadorEventos.Travamentos(ev.Eventos).Count;
            return n == 0 ? null : new($"{n} {(n == 1 ? "travamento" : "travamentos")} do Windows nesta semana.", Tom.Atencao, "Ver", VerTravamentosCommand);
        }
        catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            RegistroApp.Aviso("Início: não deu para ler os eventos do Windows · " + ex.Message);
            return null;
        }
    }

    private LinhaEstado? LinhaDisco()
    {
        var sistema = Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";
        var v = S.Volumes.Listar().FirstOrDefault(x => string.Equals(x.Raiz, sistema, StringComparison.OrdinalIgnoreCase) && x.Pronto);
        if (v?.FracaoUsada is not { } f || v.Capacidade is not { } cap || v.LivreParaUsuario is not { } livre)
        {
            return null;
        }

        var letra = sistema.TrimEnd('\\', ':');
        return f >= 0.9
            ? new($"Disco {letra} quase cheio: sobram {Formatos.Bytes(livre)} de {Formatos.Bytes(cap)}.", Tom.Atencao, "Liberar espaço", AbrirEspacoCommand)
            : new($"Disco {letra}: sobram {Formatos.Bytes(livre)} de {Formatos.Bytes(cap)}.", Tom.Bom);
    }

    [RelayCommand]
    private async Task VerificarAgora()
    {
        main.IrPara(main.Protecao);
        await main.Protecao.VerificarAgoraCommand.ExecuteAsync(null);
    }

    [RelayCommand]
    private void Verificar() => main.IrPara(main.Protecao);

    [RelayCommand]
    private void AbrirOtimizar() => main.IrPara(main.Otimizar);

    [RelayCommand]
    private void LigarTempoReal()
    {
        main.Protecao.TempoReal = true;
        _ = AoEntrarAsync();
    }

    [RelayCommand]
    private async Task AtualizarLista()
    {
        main.IrPara(main.Protecao);
        await main.Protecao.ListaAcaoCommand.ExecuteAsync(null);
    }

    [RelayCommand]
    private async Task VerTravamentos()
    {
        main.IrPara(main.Otimizar);
        await main.Otimizar.AbrirTravamentosAsync();
    }

    [RelayCommand]
    private void AbrirEspaco() => main.IrPara(main.Espaco);

}
