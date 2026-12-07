using System.Collections.ObjectModel;
using CataCarnica.Core.Common;
using CataCarnica.Core.Hardware;
using CataCarnica.Windows.Sensores;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;

namespace CataCarnica.App.ViewModels;

public sealed record LinhaSensor(string Dispositivo, string Sensor, string Valor, string MinMax, string Rotulo, string Origem);

public sealed partial class HardwareVM : PaginaVM
{
    public HardwareVM(Servicos s)
        : base(s, "Ficha do PC", "")
    {
    }

    public override string Descricao => "Processador, placa de vídeo, memória, discos e a temperatura agora.";

    public ObservableCollection<SecaoHardware> Secoes { get; } = [];

    public ObservableCollection<LinhaSensor> Sensores { get; } = [];

    public ObservableCollection<string> Avisos { get; } = [];

    [ObservableProperty]
    public partial string? AvisoRelatorio { get; set; }

    /// <summary>Linha de temperatura ao vivo (placas de vídeo e disco mais quente), só enquanto a ficha está aberta.</summary>
    [ObservableProperty]
    public partial string Temperatura { get; set; } = "Lendo…";

    private Core.Sensors.ServicoSensores? _sensores;
    private DateTime _inicioSensores;

    public override async Task AoEntrarAsync()
    {
        LigarSensores();
        if (Secoes.Count == 0 && !Ocupado)
        {
            await Coletar();
        }
    }

    public override Task AoSairAsync()
    {
        if (_sensores is not null)
        {
            _sensores.Atualizado -= AoAtualizarSensores;
            _sensores.Parar();
        }

        return Task.CompletedTask;
    }

    private void LigarSensores()
    {
        if (S.Demo)
        {
            Temperatura = "placa de vídeo 58 °C (máx 66 °C) · disco mais quente 39 °C";
            return;
        }

        _sensores ??= new Core.Sensors.ServicoSensores([new ProvedorNvml(), new ProvedorAdlx(), new ProvedorIgcl(), new ProvedorDiscos()]);
        _sensores.ZerarMinMax();
        _sensores.Atualizado += AoAtualizarSensores;
        _sensores.Iniciar();
        _inicioSensores = DateTime.UtcNow;
        Temperatura = "Lendo…";
    }

    private void AoAtualizarSensores(IReadOnlyList<Core.Sensors.LeituraSensor> leituras)
    {
        var linha = Core.Sensors.ResumoTemperatura.Linha(leituras);
        var esperou = (DateTime.UtcNow - _inicioSensores).TotalSeconds > 5;
        System.Windows.Application.Current?.Dispatcher.InvokeAsync(() =>
            Temperatura = linha ?? (esperou ? "O Windows não informou nenhuma temperatura." : "Lendo…"));
    }

    [RelayCommand]
    private async Task Coletar()
    {
        Estado = EstadoAcao.EmAndamento;
        Mensagem = "Lendo WMI, DXGI e Storage (sem elevação)…";
        try
        {
            var inv = S.Demo ? Demonstracao.Inventario() : await S.Hardware.ColetarAsync(CancellationToken.None);
            S.UltimoInventario = inv;
            Secoes.Clear();
            foreach (var s in inv.Secoes)
            {
                Secoes.Add(s);
            }

            Avisos.Clear();
            foreach (var a in inv.Avisos)
            {
                Avisos.Add(a);
            }

            var ausentes = inv.Secoes.SelectMany(x => x.Campos).Count(c => c.Disponibilidade != Disponibilidade.Disponivel);
            Estado = ausentes > 0 ? EstadoAcao.Parcial : EstadoAcao.Concluida;
            Mensagem = $"Coletado em {Formatos.DataHora(inv.Em)}." + (ausentes > 0 ? $" {ausentes} campos indisponíveis (motivo ao lado de cada um)." : string.Empty);
        }
        catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            Estado = EstadoAcao.Erro;
            Mensagem = ex.Message;
        }
    }

    [RelayCommand]
    private void ImportarRelatorio()
    {
        var d = new OpenFileDialog
        {
            Title = "Relatório TXT do CPU-Z (-txt=) ou arquivo salvo pelo HWMonitor (File → Save)",
            Filter = "Relatórios de texto (*.txt)|*.txt|Todos os arquivos (*.*)|*.*",
        };
        if (d.ShowDialog() != true)
        {
            return;
        }

        try
        {
            var r = ImportadoresRelatorio.Importar(d.FileName, DateTimeOffset.Now);
            foreach (var s in r.Secoes)
            {
                Secoes.Add(s with { Nome = $"{s.Nome} — {r.Ferramenta} ({r.Arquivo})" });
            }

            foreach (var x in r.Sensores)
            {
                Sensores.Add(new LinhaSensor(x.Dispositivo, x.Sensor,
                    x.Valor is { } v ? $"{v.ToString("0.##", Formatos.PtBr)} {x.Unidade}" : "Indisponível",
                    x.Minimo is { } mi && x.Maximo is { } ma ? $"{mi.ToString("0.##", Formatos.PtBr)} – {ma.ToString("0.##", Formatos.PtBr)} {x.Unidade}" : "—",
                    x.Rotulo ?? string.Empty, $"{r.Ferramenta}, {Formatos.DataHora(r.ArquivoModificadoEm)}"));
            }

            foreach (var a in r.Avisos)
            {
                Avisos.Add(a);
            }

            AvisoRelatorio = $"{r.Ferramenta}: {r.Aviso} Valores de fontes diferentes (ex.: CPU package × core, GPU hotspot × edge) são medições diferentes.";
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            Informar("Não foi possível importar: " + ex.Message, System.Windows.MessageBoxImage.Warning);
        }
    }
}
