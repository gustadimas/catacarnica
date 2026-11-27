using System.Collections.ObjectModel;
using CataCarnica.Core.Common;
using CataCarnica.Core.Scanning.Defender;
using CataCarnica.Core.Storage;
using CataCarnica.Windows.Seguranca;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CataCarnica.App.ViewModels;

public sealed partial class CartaoVolume(VolumeInfo v) : ObservableObject
{
    public VolumeInfo Volume { get; } = v;
    public string Nome => Volume.Nome;
    public string Detalhe => Volume.Pronto
        ? $"{Formatos.Bytes(Volume.LivreParaUsuario)} livres de {Formatos.Bytes(Volume.Capacidade)} · {Volume.SistemaArquivos} · {Volume.Tipo}"
        : $"{Volume.Tipo} · não está pronta";
    public double Ocupacao => (Volume.FracaoUsada ?? 0) * 100;
    public string OcupacaoTexto => Volume.FracaoUsada is { } f ? Formatos.Percentual(f, 0) + " usado" : "—";
}

public sealed partial class VisaoGeralVM : PaginaVM
{
    private readonly MainViewModel _main;

    public VisaoGeralVM(Servicos s, MainViewModel main)
        : base(s, "Visão geral", "")
    {
        _main = main;
    }

    public ObservableCollection<CartaoVolume> Volumes { get; } = [];

    [ObservableProperty]
    public partial string? ProtecaoTitulo { get; set; }

    [ObservableProperty]
    public partial string? ProtecaoDetalhe { get; set; }

    [ObservableProperty]
    public partial string? CapacidadeVarredura { get; set; }

    [ObservableProperty]
    public partial string? UltimaVarredura { get; set; }

    [ObservableProperty]
    public partial string? UltimaComparacao { get; set; }

    public override async Task AoEntrarAsync()
    {
        Volumes.Clear();
        foreach (var v in S.Volumes.Listar())
        {
            Volumes.Add(new CartaoVolume(v));
        }

        UltimaVarredura = S.UltimaVarredura is { } u ? $"{u.Motor} {u.VersaoMotor} · {u.Frase}" : null;
        UltimaComparacao = S.UltimaComparacaoJogo;
        var motor = await S.MotorClamAv.ObterEstadoAsync(CancellationToken.None);
        CapacidadeVarredura = motor.Disponivel
            ? $"Varredura eventual disponível: ClamAV {motor.Versao}, base {motor.VersaoBase ?? "?"} — {motor.Mensagem}"
            : "Varredura eventual indisponível: " + motor.Mensagem + " O cálculo de hash e a consulta de reputação continuam disponíveis.";

        if (S.Demo)
        {
            ProtecaoTitulo = "Defender ativo (DEMONSTRAÇÃO)";
            ProtecaoDetalhe = "Dados fictícios do modo de demonstração.";
            return;
        }

        try
        {
            var d = InterpretadorDefender.Interpretar(await LeitorDefender.LerAsync(CancellationToken.None));
            S.UltimoDefender = d;
            ProtecaoTitulo = "Proteção em tempo real do Windows: " + d.Titulo;
            ProtecaoDetalhe = d.Detalhe + (d.VersaoAssinaturas is { } va ? $" Assinaturas {va} ({Formatos.DataHora(d.AssinaturasAtualizadasEm)})." : string.Empty);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            ProtecaoTitulo = "Verificação do Defender indisponível";
            ProtecaoDetalhe = ex.Message;
        }
    }

    [RelayCommand]
    private void VerificarArquivos() => _main.IrPara(_main.Varredura);

    [RelayCommand]
    private async Task DiagnosticarPC()
    {
        _main.IrPara(_main.Diagnostico);
        await _main.Diagnostico.ExecutarCommand.ExecuteAsync(null);
    }

    [RelayCommand]
    private void AnalisarDiscos() => _main.IrPara(_main.Armazenamento);

    [RelayCommand]
    private async Task AbrirVolume(CartaoVolume? c)
    {
        if (c is null)
        {
            return;
        }

        _main.IrPara(_main.Armazenamento);
        await _main.Armazenamento.AnalisarVolumeAsync(c.Volume.Raiz);
    }
}
