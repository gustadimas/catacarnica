using System.Windows;
using Forms = System.Windows.Forms;

namespace CataCarnica.App;

/// <summary>
/// Ícone perto do relógio (DESIGN.md 02/12): clique abre a janela; menu com Abrir, Verificar agora, Verificar atualizações, Proteção em tempo real e Sair.
/// Avisos da proteção em tempo real saem como balão do Windows; o clique no balão abre a Proteção no item.
/// </summary>
public sealed class Bandeja : IDisposable
{
    private readonly Forms.NotifyIcon _icone;
    private readonly Forms.ToolStripMenuItem _tempoReal;
    private Action? _aoClicarAviso;

    public Bandeja(Action abrir, Action verificar, Action atualizacoes, Action<bool> tempoReal, Action sair)
    {
        _icone = new Forms.NotifyIcon
        {
            Text = "CataCarniça",
            Icon = Environment.ProcessPath is { } exe ? System.Drawing.Icon.ExtractAssociatedIcon(exe) : System.Drawing.SystemIcons.Shield,
            Visible = true,
        };
        _tempoReal = new Forms.ToolStripMenuItem("Proteção em tempo real") { CheckOnClick = true };
        _tempoReal.Click += (_, _) => tempoReal(_tempoReal.Checked);
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add(new Forms.ToolStripMenuItem("Abrir CataCarniça", null, (_, _) => abrir()) { Font = new System.Drawing.Font(menu.Font, System.Drawing.FontStyle.Bold) });
        menu.Items.Add(new Forms.ToolStripMenuItem("Verificar agora", null, (_, _) => verificar()));
        menu.Items.Add(new Forms.ToolStripMenuItem("Verificar atualizações", null, (_, _) => atualizacoes()));
        menu.Items.Add(_tempoReal);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(new Forms.ToolStripMenuItem("Sair", null, (_, _) => sair()));
        _icone.ContextMenuStrip = menu;
        _icone.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left)
            {
                abrir();
            }
        };
        _icone.BalloonTipClicked += (_, _) =>
        {
            var a = _aoClicarAviso;
            _aoClicarAviso = null;
            (a ?? abrir)();
        };
    }

    public bool TempoReal
    {
        set => _tempoReal.Checked = value;
    }

    /// <summary>Dica do ícone (ex.: "CataCarniça · Verificando… 40%"). O Windows corta em 63 letras.</summary>
    public string Dica
    {
        set => _icone.Text = value.Length > 63 ? value[..63] : value;
    }

    public void Avisar(string titulo, string texto, bool alerta, Action? aoClicar)
    {
        _aoClicarAviso = aoClicar;
        _icone.ShowBalloonTip(8000, titulo, texto, alerta ? Forms.ToolTipIcon.Warning : Forms.ToolTipIcon.Info);
    }

    public void Dispose()
    {
        _icone.Visible = false;
        _icone.ContextMenuStrip?.Dispose();
        _icone.Dispose();
    }
}

/// <summary>Uma instância só: a segunda abertura só mostra a janela da primeira.</summary>
public sealed class InstanciaUnica : IDisposable
{
    private const string NomeTrava = @"Local\CataCarnica.Instancia";
    private const string NomeSinal = @"Local\CataCarnica.Mostrar";
    private readonly Mutex _trava;
    private readonly EventWaitHandle _sinal;
    private readonly bool _dona;
    private RegisteredWaitHandle? _espera;

    /// <param name="esperar">Ao reabrir como administrador ou depois de atualizar, a instância anterior ainda está fechando: espera um pouco.</param>
    public InstanciaUnica(TimeSpan esperar)
    {
        _trava = new Mutex(false, NomeTrava);
        _sinal = new EventWaitHandle(false, EventResetMode.AutoReset, NomeSinal);
        try
        {
            _dona = _trava.WaitOne(esperar);
        }
        catch (AbandonedMutexException)
        {
            _dona = true;
        }
    }

    public bool Primeira => _dona;

    public void AvisarPrimeira() => _sinal.Set();

    public void AoPedirParaMostrar(Action acao) =>
        _espera = ThreadPool.RegisterWaitForSingleObject(_sinal, (_, _) => Application.Current?.Dispatcher.InvokeAsync(acao), null, Timeout.Infinite, executeOnlyOnce: false);

    public void Dispose()
    {
        _espera?.Unregister(null);
        if (_dona)
        {
            _trava.ReleaseMutex();
        }

        _trava.Dispose();
        _sinal.Dispose();
    }
}
