using System.Globalization;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using CataCarnica.Core.Games;

namespace CataCarnica.App.Controls;

/// <summary>
/// Gráfico de frametime desenhado com StreamGeometry congelada e decimação min/max por pixel (preserva picos).
/// As métricas são sempre calculadas com a série integral, nunca com a decimada.
/// </summary>
public sealed class GraficoFrametime : FrameworkElement
{
    public static readonly DependencyProperty SerieAProperty = DependencyProperty.Register(nameof(SerieA), typeof(IReadOnlyList<double>), typeof(GraficoFrametime),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SerieBProperty = DependencyProperty.Register(nameof(SerieB), typeof(IReadOnlyList<double>), typeof(GraficoFrametime),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty TextoVazioProperty = DependencyProperty.Register(nameof(TextoVazio), typeof(string), typeof(GraficoFrametime),
        new FrameworkPropertyMetadata("Importe capturas e clique em Comparar para ver o frametime.", FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty MostrarRotulosProperty = DependencyProperty.Register(nameof(MostrarRotulos), typeof(bool), typeof(GraficoFrametime),
        new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly Brush CorA = Congelar(new SolidColorBrush(Color.FromRgb(0x0E, 0x6E, 0x73)));
    private static readonly Brush CorB = Congelar(new SolidColorBrush(Color.FromRgb(0xC2, 0x5A, 0x12)));
    private static readonly Pen Grade = Congelar(new Pen(new SolidColorBrush(Color.FromArgb(0x55, 0x80, 0x80, 0x80)), 1) { DashStyle = DashStyles.Dash });

    public IReadOnlyList<double>? SerieA
    {
        get => (IReadOnlyList<double>?)GetValue(SerieAProperty);
        set => SetValue(SerieAProperty, value);
    }

    public IReadOnlyList<double>? SerieB
    {
        get => (IReadOnlyList<double>?)GetValue(SerieBProperty);
        set => SetValue(SerieBProperty, value);
    }

    public string TextoVazio
    {
        get => (string)GetValue(TextoVazioProperty);
        set => SetValue(TextoVazioProperty, value);
    }

    /// <summary>Mostra as letras A/B das séries (desligado no gráfico ao vivo, que só tem uma série).</summary>
    public bool MostrarRotulos
    {
        get => (bool)GetValue(MostrarRotulosProperty);
        set => SetValue(MostrarRotulosProperty, value);
    }

    private static T Congelar<T>(T f)
        where T : Freezable
    {
        f.Freeze();
        return f;
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        ArgumentNullException.ThrowIfNull(drawingContext);
        var dc = drawingContext;
        var w = ActualWidth;
        var h = ActualHeight;
        const double margemE = 48, margemB = 22;
        var texto = GetValue(TextElement.ForegroundProperty) as Brush ?? (Brush?)TryFindResource(SystemColors.ControlTextBrushKey) ?? Brushes.Gray;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));
        if (SerieA is not { Count: > 1 } && SerieB is not { Count: > 1 })
        {
            Texto(dc, TextoVazio, new Point(margemE, h / 2 - 10), texto);
            return;
        }

        var largura = Math.Max(10, w - margemE - 8);
        var altura = Math.Max(10, h - margemB - 8);
        var todas = (SerieA ?? []).Concat(SerieB ?? []).ToArray();
        Array.Sort(todas);
        var p995 = CalculadoraMetricas.PercentilR8(todas, 0.995);
        var yMax = Math.Max(20, Math.Min(todas[^1], p995 * 1.6));
        var tempoMax = Math.Max(Soma(SerieA), Soma(SerieB)) / 1000.0;

        foreach (var refMs in new[] { 16.67, 33.33 })
        {
            if (refMs < yMax)
            {
                var y = 8 + altura - (refMs / yMax * altura);
                dc.DrawLine(Grade, new Point(margemE, y), new Point(margemE + largura, y));
                Texto(dc, refMs.ToString("0.##", CultureInfo.GetCultureInfo("pt-BR")) + " ms", new Point(2, y - 8), texto);
            }
        }

        Texto(dc, yMax.ToString("0", CultureInfo.InvariantCulture) + " ms", new Point(2, 2), texto);
        Texto(dc, "0", new Point(margemE - 10, 8 + altura - 8), texto);
        Texto(dc, tempoMax.ToString("0.#", CultureInfo.GetCultureInfo("pt-BR")) + " s", new Point(margemE + largura - 40, 8 + altura + 4), texto);
        Desenhar(dc, SerieA, CorA, largura, altura, yMax, tempoMax, margemE);
        Desenhar(dc, SerieB, CorB, largura, altura, yMax, tempoMax, margemE);
        if (!MostrarRotulos)
        {
            return;
        }

        Texto(dc, "A", new Point(margemE + 6, 10), CorA);
        if (SerieB is { Count: > 1 })
        {
            Texto(dc, "B", new Point(margemE + 22, 10), CorB);
        }
    }

    private static double Soma(IReadOnlyList<double>? s) => s?.Sum() ?? 0;

    private static void Desenhar(DrawingContext dc, IReadOnlyList<double>? serie, Brush cor, double largura, double altura, double yMax, double tempoMax, double margemE)
    {
        if (serie is not { Count: > 1 } || tempoMax <= 0)
        {
            return;
        }

        var pontos = DecimadorMinMax.Decimar(serie, (int)largura);
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            var primeiro = true;
            foreach (var (x, y) in pontos)
            {
                var p = new Point(margemE + (x / tempoMax * largura), 8 + altura - (Math.Min(y, yMax) / yMax * altura));
                if (primeiro)
                {
                    ctx.BeginFigure(p, false, false);
                    primeiro = false;
                }
                else
                {
                    ctx.LineTo(p, true, false);
                }
            }
        }

        g.Freeze();
        var pen = new Pen(cor, 1);
        pen.Freeze();
        dc.DrawGeometry(null, pen, g);
    }

    private void Texto(DrawingContext dc, string s, Point p, Brush cor)
    {
        var ft = new FormattedText(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 11, cor,
            VisualTreeHelper.GetDpi(this).PixelsPerDip);
        dc.DrawText(ft, p);
    }
}
