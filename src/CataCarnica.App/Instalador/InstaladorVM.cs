using System.Diagnostics;
using System.Windows;
using CataCarnica.Core.Common;
using CataCarnica.Core.History;
using CataCarnica.Core.Scanning.Proprio;
using CataCarnica.Windows.Seguranca.Proprio;
using CataCarnica.Windows.Sistema;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CataCarnica.App.Telas;

/// <summary>
/// Telas do instalador e do desinstalar (estados.md §7). O mesmo .exe: fora de Arquivos de Programas vira instalador;
/// com --desinstalar, desinstala. Um estado por vez, com no máximo dois botões.
/// </summary>
public sealed partial class InstaladorVM : ObservableObject
{
    private readonly string _exe;
    private readonly Version _versao;
    private readonly bool _desinstalar;
    private Action? _primario;
    private Action? _secundario;
    private int _postosDeLado;

    public InstaladorVM(string exe, Version versao, bool desinstalar)
    {
        _exe = exe;
        _versao = versao;
        _desinstalar = desinstalar;
        if (desinstalar)
        {
            Pergunta();
        }
        else
        {
            Comecar();
        }
    }

    public event Action? Fechar;

    [ObservableProperty]
    public partial string Titulo { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string? Texto { get; set; }

    [ObservableProperty]
    public partial string? Nota { get; set; }

    [ObservableProperty]
    public partial string? Aviso { get; set; }

    [ObservableProperty]
    public partial string? Pasta { get; set; }

    [ObservableProperty]
    public partial bool MostrarOpcoesInstalar { get; set; }

    [ObservableProperty]
    public partial bool IniciarComWindows { get; set; } = true;

    [ObservableProperty]
    public partial bool AtalhoAreaDeTrabalho { get; set; } = true;

    [ObservableProperty]
    public partial bool MostrarAbrirAgora { get; set; }

    [ObservableProperty]
    public partial bool AbrirAgora { get; set; } = true;

    [ObservableProperty]
    public partial bool MostrarManter { get; set; }

    [ObservableProperty]
    public partial bool Manter { get; set; } = true;

    partial void OnManterChanged(bool value) =>
        Aviso = !value && _postosDeLado > 0 ? $"{(_postosDeLado == 1 ? "O arquivo posto de lado será apagado" : $"Os {_postosDeLado} arquivos postos de lado serão apagados")} de vez." : null;

    [ObservableProperty]
    public partial bool Trabalhando { get; set; }

    [ObservableProperty]
    public partial int Progresso { get; set; }

    [ObservableProperty]
    public partial string? TextoPrimario { get; set; }

    [ObservableProperty]
    public partial string? TextoSecundario { get; set; }

    [ObservableProperty]
    public partial bool PrimarioHabilitado { get; set; } = true;

    private void Estado(string titulo, string? texto, string? primario, Action? acaoPrimaria, string? secundario = "Fechar", Action? acaoSecundaria = null)
    {
        Titulo = titulo;
        Texto = texto;
        Nota = null;
        Aviso = null;
        Pasta = null;
        MostrarOpcoesInstalar = MostrarAbrirAgora = MostrarManter = false;
        Trabalhando = false;
        PrimarioHabilitado = true;
        TextoPrimario = primario;
        _primario = acaoPrimaria;
        TextoSecundario = secundario;
        _secundario = acaoSecundaria ?? (() => Fechar?.Invoke());
    }

    [RelayCommand]
    private void Primario() => _primario?.Invoke();

    [RelayCommand]
    private void Secundario() => _secundario?.Invoke();

    // ───────── Instalar ─────────

    private void Comecar()
    {
        if (!AbridorWindows.EhAdministrador())
        {
            Estado("Precisa de administrador", "Sem a permissão de administrador o CataCarniça não instala.", "Tentar de novo", ReabrirComoAdministrador);
            return;
        }

        var (situacao, instalada) = Instalador.Situacao(_versao);
        switch (situacao)
        {
            case SituacaoInstalador.MesmaVersao:
                Estado($"Você já tem o CataCarniça {instalada!.ToString(3)}", "Ele se atualiza sozinho, não precisa instalar de novo.", "Abrir", AbrirInstalado);
                Nota = null;
                return;
            case SituacaoInstalador.VersaoMaisNova:
                Estado("Você já tem uma versão mais nova", $"Instalada: {instalada!.ToString(3)}. Este instalador é da {_versao.ToString(3)}.", "Abrir", AbrirInstalado);
                return;
        }

        var atualizar = situacao == SituacaoInstalador.Atualizar;
        Estado(atualizar ? "Atualizar o CataCarniça" : "Instalar o CataCarniça",
            atualizar ? $"Você tem a {instalada!.ToString(3)} e esta é a {_versao.ToString(3)}. Instala em:" : "Proteção, otimização para jogos e espaço em disco. Instala em:",
            atualizar ? "Atualizar" : "Instalar", () => _ = InstalarAsync(), "Cancelar");
        Pasta = Instalacao.Pasta;
        MostrarOpcoesInstalar = true;
        _atualizar = atualizar;
        Nota = atualizar ? "Se o CataCarniça estiver aberto, ele fecha e abre de novo no fim." : "O Windows já pediu a permissão de administrador e não vai perguntar de novo.";
    }

    private bool _atualizar;

    private async Task InstalarAsync()
    {
        if (Instalador.Falta(_exe) is { } falta)
        {
            Estado("Não deu para instalar", $"Faltam {Formatos.Bytes(falta)} no disco {Path.GetPathRoot(Instalacao.Pasta)?.TrimEnd('\\')}. Libere espaço e tente de novo.",
                "Tentar de novo", Comecar);
            return;
        }

        var op = new OpcoesInstalacao(IniciarComWindows, AtalhoAreaDeTrabalho);
        Estado("Instalando…", null, "Instalando…", null, null);
        PrimarioHabilitado = false;
        Trabalhando = true;
        Texto = "Copiando arquivos… 0%";
        var prog = new Progress<(int Pct, string Passo)>(p =>
        {
            Progresso = p.Pct;
            Texto = p.Passo == "Copiando arquivos…" ? $"Copiando arquivos… {p.Pct}%" : p.Passo;
        });
        try
        {
            if (_atualizar)
            {
                Texto = "Fechando o CataCarniça aberto…";
                await Task.Run(Instalador.FecharAbertos);
            }

            await Task.Run(() => Instalador.Instalar(_exe, _versao, op, prog, CancellationToken.None));
            await GuardarPreferenciaAsync(op.IniciarComWindows);
            RegistroApp.Info($"Instalador: instalado {_versao.ToString(3)} (iniciar com o Windows: {op.IniciarComWindows}; atalho na Área de Trabalho: {op.AtalhoAreaDeTrabalho})");
            Estado("CataCarniça instalado", "Ele fica perto do relógio e se atualiza sozinho.", "Concluir", Concluir, null);
            MostrarAbrirAgora = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            RegistroApp.Erro("Instalador: falhou", ex);
            Estado("Não deu para instalar", "Um arquivo ficou preso por outro programa ou o Windows não deixou gravar. Nada ficou pela metade: o que foi copiado foi desfeito.",
                "Tentar de novo", Comecar);
        }
    }

    /// <summary>"Iniciar com o Windows" escolhido no instalador vira a configuração do app (senão o app desfaria na primeira abertura).</summary>
    private static async Task GuardarPreferenciaAsync(bool iniciar)
    {
        try
        {
            var caminhos = CaminhosApp.Padrao();
            caminhos.GarantirPastas();
            using var repo = new RepositorioLocal(caminhos);
            var c = await repo.CarregarConfiguracoesAsync();
            await repo.SalvarConfiguracoesAsync(c with { IniciarComWindows = iniciar });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            RegistroApp.Aviso("Instalador: não deu para guardar a preferência de iniciar com o Windows · " + ex.Message);
        }
    }

    private void Concluir()
    {
        if (AbrirAgora)
        {
            AbrirInstalado();
            return;
        }

        Fechar?.Invoke();
    }

    private void AbrirInstalado()
    {
        try
        {
            Instalador.Abrir();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException)
        {
            RegistroApp.Erro("Instalador: não deu para abrir a cópia instalada", ex);
        }

        Fechar?.Invoke();
    }

    private void ReabrirComoAdministrador()
    {
        try
        {
            using var _ = Process.Start(new ProcessStartInfo(_exe)
            {
                UseShellExecute = true,
                Verb = "runas",
                Arguments = _desinstalar ? Instalador.ArgumentoDesinstalar : string.Empty,
            });
            Fechar?.Invoke();
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // disse "Não" de novo: continua na mesma tela
        }
    }

    // ───────── Desinstalar ─────────

    private void Pergunta()
    {
        if (!AbridorWindows.EhAdministrador())
        {
            Estado("Precisa de administrador", "Sem a permissão de administrador não dá para desinstalar.", "Tentar de novo", ReabrirComoAdministrador);
            return;
        }

        if (Instalador.AbertoEmOutraConta())
        {
            Estado("Feche o CataCarniça na outra conta", "Ele está aberto em outra conta do Windows. Feche lá e tente de novo.", "Tentar de novo", Pergunta);
            return;
        }

        try
        {
            _postosDeLado = new Quarentena(Path.Combine(CaminhosApp.Padrao().Raiz, "quarentena"), new ProtetorDpapi()).Listar().Count;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            _postosDeLado = 0;
        }

        Estado("Desinstalar o CataCarniça?", "Tira o app, os atalhos e o início com o Windows.", "Desinstalar", () => _ = DesinstalarAsync(), "Cancelar");
        MostrarManter = true;
        OnManterChanged(Manter);
    }

    private async Task DesinstalarAsync()
    {
        var manter = Manter;
        Estado("Desinstalando…", "Fechando o CataCarniça…", "Desinstalando…", null, null);
        PrimarioHabilitado = false;
        Trabalhando = true;
        var prog = new Progress<(int Pct, string Passo)>(p =>
        {
            Progresso = p.Pct;
            Texto = p.Passo;
        });
        RegistroApp.Info($"Desinstalar: começou (manter dados: {manter})");
        if (!manter)
        {
            RegistroApp.Desligar();
        }

        await Task.Run(() => Instalador.Desinstalar(manter, CaminhosApp.Padrao().Raiz, prog));
        Estado("CataCarniça removido", manter ? "Seu histórico ficou guardado: se instalar de novo, ele volta." : "Tudo foi apagado deste PC.", "Concluir", () => Fechar?.Invoke(), null);
    }
}
