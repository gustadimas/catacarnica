using System.Diagnostics;
using System.Windows;
using CataCarnica.Core.Common;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CataCarnica.App.ViewModels;

/// <summary>
/// "Registro do app" (pedido do Dev, 03/12): tudo o que o CataCarniça fez nos últimos 14 dias, para conferir e testar.
/// Só lê o arquivo; "Copiar registro" põe o texto (já sem o nome de usuário) na área de transferência.
/// </summary>
public sealed partial class RegistroVM(Servicos s) : PaginaVM(s, "Registro do app", "")
{
    private IReadOnlyList<string> _linhas = [];

    public override string Descricao => "Tudo o que o app fez, para conferir e testar.";

    [ObservableProperty]
    public partial string Texto { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Tudo))]
    public partial bool SoErros { get; set; }

    public bool Tudo
    {
        get => !SoErros;
        set => SoErros = !value;
    }

    partial void OnSoErrosChanged(bool value) => Filtrar();

    [ObservableProperty]
    public partial string TextoErros { get; set; } = "Só erros";

    [ObservableProperty]
    public partial string? Aviso { get; set; }

    public override Task AoEntrarAsync()
    {
        Carregar();
        return Task.CompletedTask;
    }

    [RelayCommand]
    private void Carregar()
    {
        _linhas = RegistroApp.Ler();
        TextoErros = $"Só erros ({RegistroFiltro.ContarErros(_linhas)})";
        Aviso = null;
        Filtrar();
    }

    private void Filtrar()
    {
        var l = SoErros ? RegistroFiltro.SoErros(_linhas) : _linhas;
        Texto = l.Count == 0 ? (SoErros ? "Nenhum erro nos últimos 14 dias." : "Nada registrado ainda.") : string.Join(Environment.NewLine, l);
    }

    [RelayCommand]
    private void Copiar()
    {
        var l = SoErros ? RegistroFiltro.SoErros(_linhas) : _linhas;
        var cabecalho = $"Registro do CataCarniça {MainViewModel.VersaoAtual.ToString(3)} (Windows {Environment.OSVersion.Version}), {l.Count} linhas, da mais antiga para a mais nova:";
        try
        {
            Clipboard.SetText(cabecalho + Environment.NewLine + string.Join(Environment.NewLine, l));
            Aviso = "Copiado. É só colar onde quiser (mensagem, e-mail, chamado de suporte).";
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            Aviso = "Outro programa está usando a área de transferência. Tente de novo.";
        }
    }

    [RelayCommand]
    private static void AbrirPasta()
    {
        if (RegistroApp.Pasta is { } p && Directory.Exists(p))
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{p}\"") { UseShellExecute = false })?.Dispose();
        }
    }
}
