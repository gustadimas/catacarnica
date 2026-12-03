using System.Windows;
using System.Windows.Interop;
using CataCarnica.App.ViewModels;

namespace CataCarnica.App;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) =>
        {
            if (DataContext is MainViewModel vm)
            {
                vm.Servicos.JanelaPrincipal = new WindowInteropHelper(this).Handle;
            }
        };
        Closing += async (_, e) =>
        {
            if (DataContext is not MainViewModel vm)
            {
                return;
            }

            // Fechar no X manda para perto do relógio; sair de vez é pelo menu do ícone.
            if (!vm.Saindo)
            {
                e.Cancel = true;
                Hide();
                vm.AoEsconderJanela();
                return;
            }

            await vm.EncerrarAsync();
        };
        SizeChanged += (_, e) =>
        {
            // Abaixo de ~900 DIP (1024×768 a 125–150 %), a navegação fica compacta: só ícones, com dica e nome de automação.
            var compacto = e.NewSize.Width < 900;
            Lateral.Width = compacto ? 64 : 232;
            NomeApp.Visibility = compacto ? Visibility.Collapsed : Visibility.Visible;
        };
    }
}
