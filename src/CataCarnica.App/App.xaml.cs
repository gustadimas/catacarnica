using System.Windows;
using System.Windows.Threading;
using CataCarnica.App.ViewModels;

namespace CataCarnica.App;

public partial class App : Application
{
    private Servicos? _servicos;

    protected override async void OnStartup(StartupEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnStartup(e);
        DispatcherUnhandledException += AoErroNaoTratado;
        var demo = e.Args.Any(a => string.Equals(a, "--demo", StringComparison.OrdinalIgnoreCase));
        _servicos = await Servicos.CriarAsync(demo);
        var main = new MainViewModel(_servicos);
        var janela = new MainWindow { DataContext = main };
        MainWindow = janela;
        janela.Show();
        _ = main.ProcurarAtualizacaoAsync();
        if (e.Args.Any(a => string.Equals(a, ProtecaoVM.ArgumentoVerificarPc, StringComparison.OrdinalIgnoreCase)))
        {
            // Reaberto como administrador a partir de "Verificar o PC inteiro": continua de onde o usuário pediu.
            main.IrPara(main.Protecao);
            await main.Protecao.VerificarPcInteiroCommand.ExecuteAsync(null);
        }

        if (e.Args.Any(a => string.Equals(a, ProtecaoVM.ArgumentoVerificarAgora, StringComparison.OrdinalIgnoreCase)))
        {
            // Reaberto como administrador para ver os programas abertos que faltaram.
            main.IrPara(main.Protecao);
            await main.Protecao.VerificarAgoraCommand.ExecuteAsync(null);
        }

        if (e.Args.FirstOrDefault(a => a.StartsWith(OtimizarJogosVM.Argumento, StringComparison.OrdinalIgnoreCase)) is { } jogos)
        {
            // Reaberto como administrador a partir de "Otimizar jogos": continua o que a pessoa pediu.
            main.IrPara(main.OtimizarJogos);
            await main.OtimizarJogos.ContinuarAsync(jogos[OtimizarJogosVM.Argumento.Length..]);
        }

        if (e.Args.FirstOrDefault(a => a.StartsWith(OtimizarVM.ArgumentoOtimizar, StringComparison.OrdinalIgnoreCase)) is { } otimizar)
        {
            // Reaberto como administrador a partir de "Otimizar para jogos": aplica (ou desfaz) o que a pessoa já tinha pedido.
            main.IrPara(main.Otimizar);
            var resto = otimizar[OtimizarVM.ArgumentoOtimizar.Length..];
            if (resto == OtimizarVM.ArgumentoDesfazer)
            {
                await main.Otimizar.AoEntrarAsync();
                await main.Otimizar.DesfazerTudoCommand.ExecuteAsync(null);
            }
            else
            {
                await main.Otimizar.VerificarEAplicarAsync(resto.Split(',', StringSplitOptions.RemoveEmptyEntries));
            }
        }
    }

    protected override async void OnExit(ExitEventArgs e)
    {
        if (_servicos is not null)
        {
            await _servicos.SalvarEstadoAsync();
            _servicos.Caminhos.LimparTemporarios();
            _servicos.Dispose();
        }

        base.OnExit(e);
    }

    private static void AoErroNaoTratado(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        MessageBox.Show("Ocorreu um erro inesperado e a ação foi interrompida:\n\n" + e.Exception.Message, "CataCarniça",
            MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }
}
