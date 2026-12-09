using System.Windows;
using System.Windows.Threading;
using CataCarnica.App.ViewModels;
using CataCarnica.Core.Common;

namespace CataCarnica.App;

public partial class App : Application
{
    private Servicos? _servicos;
    private InstanciaUnica? _instancia;

#if EXE_UNICO
    private const bool ExeUnico = true;
#else
    private const bool ExeUnico = false;
#endif

    protected override async void OnStartup(StartupEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnStartup(e);
        RegistroApp.Iniciar(Path.Combine(CaminhosApp.Padrao().Raiz, "logs"));
        Themes.TemaCores.Iniciar(this);
        DispatcherUnhandledException += AoErroNaoTratado;
        AppDomain.CurrentDomain.UnhandledException += (_, a) => RegistroApp.Erro("Erro fatal (o app ia fechar)", a.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, a) =>
        {
            RegistroApp.Erro("Erro numa tarefa em segundo plano", a.Exception.InnerException ?? a.Exception);
            a.SetObserved();
        };
        RegistroApp.Info($"App aberto · versão {typeof(App).Assembly.GetName().Version?.ToString(3)} · {(CataCarnica.Windows.Sistema.AbridorWindows.EhAdministrador() ? "administrador" : "SEM administrador")} · Windows {Environment.OSVersion.Version} · argumentos: {(e.Args.Length == 0 ? "nenhum" : string.Join(' ', e.Args))}");

        // Versão antiga em pasta (até 0.1.19): limpa os arquivos soltos que ela deixou e reabre o .exe único.
        if (CataCarnica.Windows.Sistema.LimpezaVersaoAntiga.AgendarSePreciso(ExeUnico, e.Args))
        {
            Shutdown();
            return;
        }

        // Instalador próprio (estados.md §7): o mesmo .exe, fora de Arquivos de Programas, é o instalador; com
        // --desinstalar, desinstala. Quem já tem o app atualiza por dentro dele e se registra em "Aplicativos instalados".
#if EXE_UNICO
        if (!e.Args.Contains("--demo", StringComparer.OrdinalIgnoreCase) && Environment.ProcessPath is { } exeAtual)
        {
            var desinstalar = e.Args.Contains(CataCarnica.Windows.Sistema.Instalador.ArgumentoDesinstalar, StringComparer.OrdinalIgnoreCase);
            if (desinstalar)
            {
                string? copia = null;
                try
                {
                    copia = CataCarnica.Windows.Sistema.Instalador.CopiaParaDesinstalar(exeAtual);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    RegistroApp.Aviso("Desinstalar: não deu para copiar para a pasta temporária; segue daqui · " + ex.Message);
                }

                if (copia is not null)
                {
                    using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(copia)
                    {
                        UseShellExecute = false,
                        Arguments = CataCarnica.Windows.Sistema.Instalador.ArgumentoDesinstalar,
                        WorkingDirectory = Path.GetTempPath(),
                    });
                    Shutdown();
                    return;
                }
            }

            if (desinstalar || !CataCarnica.Windows.Sistema.Instalacao.RodandoInstalado(exeAtual))
            {
                ShutdownMode = ShutdownMode.OnMainWindowClose;
                var janelaInstalador = new Telas.JanelaInstalador(new Telas.InstaladorVM(exeAtual, MainViewModel.VersaoAtual, desinstalar));
                MainWindow = janelaInstalador;
                janelaInstalador.Show();
                return;
            }

            var novo = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(CataCarnica.Windows.Sistema.Instalador.ChaveDesinstalar) is not { } k || k.GetValue("DisplayVersion") is null;
            if (CataCarnica.Windows.Sistema.Instalador.Registrar(MainViewModel.VersaoAtual) && novo)
            {
                RegistroApp.Info("Registrado em \"Aplicativos instalados\" do Windows");
            }
        }
#endif

        // Uma instância só; ao reabrir (administrador, atualização) espera a anterior fechar.
        _instancia = new InstanciaUnica(e.Args.Length > 0 && !e.Args.Contains(CataCarnica.Windows.Sistema.InicioComWindows.Argumento) ? TimeSpan.FromSeconds(15) : TimeSpan.Zero);
        if (!_instancia.Primeira)
        {
            _instancia.AvisarPrimeira();
            Shutdown();
            return;
        }

        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var demo = e.Args.Any(a => string.Equals(a, "--demo", StringComparison.OrdinalIgnoreCase));
        var escondido = e.Args.Any(a => string.Equals(a, CataCarnica.Windows.Sistema.InicioComWindows.Argumento, StringComparison.OrdinalIgnoreCase));
        _servicos = await Servicos.CriarAsync(demo);
        var main = new MainViewModel(_servicos);
        var janela = new MainWindow { DataContext = main };
        MainWindow = janela;
        main.IniciarBandeja(janela);
        _instancia.AoPedirParaMostrar(() =>
        {
            main.MostrarJanela();
            _ = main.VerificarPedidosAsync();
        });
        if (!escondido)
        {
            janela.Show();
        }

        if (!demo && Environment.ProcessPath is { } exeMenu && CataCarnica.Windows.Sistema.AbridorWindows.EhAdministrador())
        {
            // O item do botão direito abre o app pela tarefa agendada, que só existe como administrador.
            CataCarnica.Windows.Sistema.MenuVerificar.Aplicar(exeMenu);
        }

        _ = main.VerificarPedidosAsync();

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
        _instancia?.Dispose();
        RegistroApp.Info("App fechado");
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
        RegistroApp.Erro("Erro inesperado na tela", e.Exception);
        MessageBox.Show("Ocorreu um erro inesperado e a ação foi interrompida:\n\n" + e.Exception.Message, "CataCarniça",
            MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }
}
