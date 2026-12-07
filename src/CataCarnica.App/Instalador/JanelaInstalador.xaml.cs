using System.Windows;

namespace CataCarnica.App.Telas;

public partial class JanelaInstalador : Window
{
    public JanelaInstalador(InstaladorVM vm)
    {
        ArgumentNullException.ThrowIfNull(vm);
        InitializeComponent();
        DataContext = vm;
        vm.Fechar += Close;
        Closing += (_, e) =>
        {
            // No meio da cópia ou da remoção, fechar deixaria tudo pela metade.
            if (vm.Trabalhando)
            {
                e.Cancel = true;
            }
        };
    }
}
