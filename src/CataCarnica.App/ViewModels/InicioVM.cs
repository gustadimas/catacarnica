using System.Collections.ObjectModel;
using CataCarnica.Core.Common;
using CataCarnica.Core.Scanning.Defender;
using CataCarnica.Core.Simples;
using CataCarnica.Windows.Seguranca;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CataCarnica.App.ViewModels;

/// <summary>Uma linha de estado: ponto colorido + frase + ação opcional (o rótulo sempre acompanha a cor).</summary>
public sealed record LinhaEstado(string Texto, Tom Tom, string? Acao = null, IRelayCommand? Comando = null);

/// <summary>Início: como o PC está, em 3 frases, e as 3 ações principais. Na primeira vez leva direto à verificação.</summary>
public sealed partial class InicioVM(Servicos s, MainViewModel main) : PaginaVM(s, "Início", "\uE80F")
{
    public ObservableCollection<LinhaEstado> Linhas { get; } = [];

    [ObservableProperty]
    public partial bool PrimeiraVez { get; set; }

    public override async Task AoEntrarAsync()
    {
        PrimeiraVez = S.Configuracoes.UltimaVerificacaoEm is null;
        var linhas = new List<LinhaEstado> { await LinhaAntivirusAsync() };
        if (S.Configuracoes.UltimaVerificacaoEm is { } em)
        {
            var achados = S.Configuracoes.UltimaVerificacaoAchados;
            var arquivos = ExplicacaoVerificacao.Numero(S.Configuracoes.UltimaVerificacaoArquivos);
            linhas.Add(achados == 0
                ? new($"Última procura por vírus: {Quando(em)}. Nada encontrado em {arquivos} arquivos.", Tom.Bom)
                : new($"Última procura por vírus: {Quando(em)}. {achados} arquivo(s) precisavam de atenção.", Tom.Atencao, "Ver", VerificarCommand));
        }
        else
        {
            linhas.Add(new("Você ainda não verificou este PC com o CataCarniça.", Tom.Neutro));
        }

        if (!PrimeiraVez && LinhaDisco() is { } d)
        {
            linhas.Add(d);
        }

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

    private async Task<LinhaEstado> LinhaAntivirusAsync()
    {
        if (S.Demo)
        {
            return new("O antivírus do Windows está ligado (demonstração).", Tom.Bom);
        }

        try
        {
            var d = InterpretadorDefender.Interpretar(await LeitorDefender.LerAsync(CancellationToken.None));
            S.UltimoDefender = d;
            return d.Situacao switch
            {
                SituacaoDefender.Ativo when d.ProtecaoTempoReal != false => new("O antivírus do Windows está ligado.", Tom.Bom),
                SituacaoDefender.Passivo => new("Outro antivírus está protegendo o PC.", Tom.Bom),
                SituacaoDefender.Ativo or SituacaoDefender.Inativo => new("O antivírus do Windows está desligado.", Tom.Atencao, "Abrir Segurança do Windows", AbrirSegurancaCommand),
                _ => new("Não deu para ver o estado do antivírus do Windows.", Tom.Neutro, "Abrir Segurança do Windows", AbrirSegurancaCommand),
            };
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
        {
            return new("Não deu para ver o estado do antivírus do Windows.", Tom.Neutro, "Abrir Segurança do Windows", AbrirSegurancaCommand);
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
    private void AbrirDesempenho() => main.IrPara(main.Desempenho);

    [RelayCommand]
    private void AbrirEspaco() => main.IrPara(main.Espaco);

    [RelayCommand]
    private void AbrirSeguranca() => AbrirRotaCommand.Execute(RotaSeguranca);
}
