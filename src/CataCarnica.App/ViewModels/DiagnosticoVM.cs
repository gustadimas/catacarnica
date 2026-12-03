using System.Collections.ObjectModel;
using CataCarnica.Core.Common;
using CataCarnica.Core.Diagnostics;
using CataCarnica.Core.History;
using CataCarnica.Core.Scanning.Defender;
using CataCarnica.Windows.Seguranca;
using CataCarnica.Windows.Sistema;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;

namespace CataCarnica.App.ViewModels;

public sealed record AchadoVM(Achado Achado)
{
    public string Severidade => Achado.Severidade switch { Core.Diagnostics.Severidade.Importante => "Importante", Core.Diagnostics.Severidade.Atencao => "Atenção", _ => "Informação" };
    public string Quando => Formatos.DataHora(Achado.Em);
    public bool TemAcao => Achado.Acao != AcaoCompativel.Nenhuma;
    public string TextoAcao => Achado.Acao switch
    {
        AcaoCompativel.AbrirArmazenamento => "Abrir na aba Armazenamento",
        AcaoCompativel.AbrirLimpezaWindows => "Recomendações de limpeza do Windows",
        AcaoCompativel.AbrirGraficosWindows => "Configurações de gráficos",
        AcaoCompativel.AbrirAppsInicializacao => "Aplicativos de inicialização",
        AcaoCompativel.AbrirSegurancaWindows => "Abrir Segurança do Windows",
        AcaoCompativel.AbrirVisualizadorEventos => "Abrir Visualizador de Eventos",
        AcaoCompativel.VerReparoOficial => "Ver reparo oficial (DISM/SFC)",
        AcaoCompativel.AlternarPlanoEnergia => "Planos de energia",
        AcaoCompativel.AbrirSafetyScanner => "Microsoft Safety Scanner",
        AcaoCompativel.AbrirWindowsUpdate => "Abrir Windows Update",
        _ => string.Empty,
    };
}

public sealed partial class DiagnosticoVM : PaginaVM
{
    private readonly MainViewModel _main;
    private IReadOnlyList<Achado> _achados = [];

    public DiagnosticoVM(Servicos s, MainViewModel main)
        : base(s, "Problemas do Windows", "")
    {
        _main = main;
    }

    public override string Descricao => "Erros e travamentos recentes, explicados.";

    public ObservableCollection<AchadoVM> Achados { get; } = [];

    [RelayCommand]
    private async Task Executar()
    {
        Estado = EstadoAcao.EmAndamento;
        Mensagem = "Lendo inventário, eventos dos últimos 7 dias, espaço e estado do Defender…";
        try
        {
            var inv = S.UltimoInventario ?? (S.Demo ? Demonstracao.Inventario() : await S.Hardware.ColetarAsync(CancellationToken.None));
            S.UltimoInventario = inv;
            var ev = S.Demo ? Demonstracao.Eventos() : await S.Eventos.LerAsync(TimeSpan.FromDays(7), CancellationToken.None);
            var def = S.Demo ? null : InterpretadorDefender.Interpretar(await LeitorDefender.LerAsync(CancellationToken.None));
            S.UltimosEventos = ev;
            _achados = RegrasDiagnostico.Avaliar(new EntradaDiagnostico(inv, ev, S.Volumes.Listar(), def, DateTimeOffset.Now));
            Achados.Clear();
            foreach (var a in _achados)
            {
                Achados.Add(new AchadoVM(a));
            }

            Estado = ev.LogsSemAcesso.Count > 0 ? EstadoAcao.Parcial : EstadoAcao.Concluida;
            Mensagem = $"{_achados.Count} achados em {Formatos.DataHora(DateTimeOffset.Now)}. Cada achado mostra a fonte e a evidência; nenhum foi corrigido automaticamente.";
            await S.RegistrarAsync(TipoRegistro.Diagnostico, "Diagnóstico", Mensagem, Estado.ToString());
        }
        catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            Estado = EstadoAcao.Erro;
            Mensagem = ex.Message;
        }
    }

    [RelayCommand]
    private async Task ExecutarAcao(AchadoVM? a)
    {
        if (a is null)
        {
            return;
        }

        switch (a.Achado.Acao)
        {
            case AcaoCompativel.AbrirArmazenamento:
                _main.IrPara(_main.Armazenamento);
                if (a.Achado.Alvo is { } raiz)
                {
                    await _main.Armazenamento.AnalisarVolumeAsync(raiz);
                }

                break;
            case AcaoCompativel.AlternarPlanoEnergia:
                _main.IrPara(_main.Otimizar);
                _main.Otimizar.AtalhosAbertos = true;
                await _main.Acoes.AoEntrarAsync();
                break;
            case AcaoCompativel.AbrirVisualizadorEventos:
                AbridorWindows.AbrirVisualizadorEventos();
                break;
            case AcaoCompativel.VerReparoOficial:
                Informar(Core.Actions.RotasWindows.TextoReparoDismSfc);
                AbridorWindows.AbrirRota(Core.Actions.RotasWindows.ReparoSfc);
                break;
            default:
                var rota = a.Achado.Acao switch
                {
                    AcaoCompativel.AbrirLimpezaWindows => RotaLimpezaWindows,
                    AcaoCompativel.AbrirGraficosWindows => RotaGraficos,
                    AcaoCompativel.AbrirAppsInicializacao => RotaInicializacao,
                    AcaoCompativel.AbrirSegurancaWindows => RotaSeguranca,
                    AcaoCompativel.AbrirSafetyScanner => RotaSafetyScanner,
                    AcaoCompativel.AbrirWindowsUpdate => RotaWindowsUpdate,
                    _ => null,
                };
                if (rota is not null)
                {
                    AbridorWindows.AbrirRota(rota);
                }

                break;
        }
    }

    [RelayCommand]
    private async Task ExportarResumo()
    {
        if (_achados.Count == 0)
        {
            Informar("Execute o diagnóstico antes de exportar.");
            return;
        }

        var d = new SaveFileDialog { FileName = $"catacarnica-diagnostico-{DateTime.Now:yyyyMMdd-HHmm}.md", Filter = "Markdown (*.md)|*.md" };
        if (d.ShowDialog() == true)
        {
            await File.WriteAllTextAsync(d.FileName, RegrasDiagnostico.ResumoMarkdown(_achados, DateTimeOffset.Now));
            Mensagem = "Resumo salvo localmente em " + d.FileName + ". Revise antes de compartilhar.";
        }
    }
}
