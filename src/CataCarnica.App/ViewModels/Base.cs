using System.Windows;
using CataCarnica.Core.Actions;
using CataCarnica.Core.Common;
using CataCarnica.Windows.Sistema;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CataCarnica.App.ViewModels;

public abstract partial class PaginaVM : ObservableObject
{
    protected PaginaVM(Servicos servicos, string nome, string icone)
    {
        S = servicos;
        Nome = nome;
        Icone = icone;
    }

    protected Servicos S { get; }

    public string Nome { get; }

    /// <summary>Glifo da fonte Segoe Fluent Icons.</summary>
    public string Icone { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EstadoTexto), nameof(Ocupado))]
    public partial EstadoAcao Estado { get; set; } = EstadoAcao.Ociosa;

    [ObservableProperty]
    public partial string? Mensagem { get; set; }

    public string EstadoTexto => EstadoAcaoTexto.Rotulo(Estado);

    public bool Ocupado => Estado == EstadoAcao.EmAndamento;

    public bool Demo => S.Demo;

    /// <summary>Uma frase para o cartão em "Mais ferramentas".</summary>
    public virtual string Descricao => string.Empty;

    /// <summary>Linha divisória antes do item no menu lateral.</summary>
    public bool Separador { get; init; }

    public virtual Task AoEntrarAsync() => Task.CompletedTask;

    /// <summary>Chamado ao sair da página: serviços ao vivo param aqui (nada fica rodando em segundo plano).</summary>
    public virtual Task AoSairAsync() => Task.CompletedTask;

    [RelayCommand]
    private static void AbrirRota(string? uri)
    {
        if (uri is not null && !AbridorWindows.AbrirRota(uri))
        {
            MessageBox.Show("Não foi possível abrir: " + uri, "CataCarniça", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    protected static bool Confirmar(string texto, string titulo = "CataCarniça", MessageBoxImage icone = MessageBoxImage.Question) =>
        MessageBox.Show(Application.Current?.MainWindow!, texto, titulo, MessageBoxButton.YesNo, icone, MessageBoxResult.No) == MessageBoxResult.Yes;

    /// <summary>Reabre o app elevado (o Windows pede confirmação). Devolve falso se o usuário recusar.</summary>
    protected bool ReabrirElevado(string? pergunta, string? argumentos = null)
    {
        if (pergunta is not null && !Confirmar(pergunta))
        {
            return false;
        }

        try
        {
            using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!)
            {
                UseShellExecute = true,
                Verb = "runas",
                Arguments = argumentos ?? string.Empty,
            });
            if (Application.Current.MainWindow?.DataContext is MainViewModel main)
            {
                main.Sair();
            }
            else
            {
                Application.Current.Shutdown();
            }

            return true;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            Mensagem = "Elevação cancelada.";
            return false;
        }
    }

    protected static void Informar(string texto, MessageBoxImage icone = MessageBoxImage.Information) =>
        MessageBox.Show(Application.Current?.MainWindow!, texto, "CataCarniça", MessageBoxButton.OK, icone);

    public static string RotaSafetyScanner => RotasWindows.SafetyScanner;
    public static string RotaEset => RotasWindows.EsetOnline;
    public static string RotaSeguranca => RotasWindows.SegurancaWindows;
    public static string RotaHistoricoProtecao => RotasWindows.HistoricoProtecao;
    public static string RotaGuiaRemocao => RotasWindows.GuiaRemocaoMalware;
    public static string RotaLimpezaWindows => RotasWindows.RecomendacoesLimpeza;
    public static string RotaArmazenamentoWindows => RotasWindows.Armazenamento;
    public static string RotaGraficos => RotasWindows.Graficos;
    public static string RotaInicializacao => RotasWindows.AppsInicializacao;
    public static string RotaWindowsUpdate => RotasWindows.WindowsUpdate;
    public static string RotaReparo => RotasWindows.ReparoSfc;
}
