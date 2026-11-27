using System.Windows;
using System.Windows.Media;

namespace CataCarnica.App.Controls;

/// <summary>Minigráfico da série recente de um sensor (escala automática; desenhado com StreamGeometry).</summary>
public sealed class Sparkline : FrameworkElement
{
    public static readonly DependencyProperty ValoresProperty = DependencyProperty.Register(nameof(Valores), typeof(IReadOnlyList<double>), typeof(Sparkline),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly Pen Caneta = CriarCaneta();

    public IReadOnlyList<double>? Valores
    {
        get => (IReadOnlyList<double>?)GetValue(ValoresProperty);
        set => SetValue(ValoresProperty, value);
    }

    private static Pen CriarCaneta()
    {
        var p = new Pen(new SolidColorBrush(Color.FromRgb(0x0E, 0x6E, 0x73)), 1.2);
        p.Freeze();
        return p;
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        ArgumentNullException.ThrowIfNull(drawingContext);
        var v = Valores;
        var w = ActualWidth;
        var h = ActualHeight;
        if (v is not { Count: > 1 } || w < 4 || h < 4)
        {
            return;
        }

        var min = v.Min();
        var max = v.Max();
        if (max - min < 1e-9)
        {
            max = min + 1;
        }

        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            for (var i = 0; i < v.Count; i++)
            {
                var p = new Point(i * (w - 1) / (v.Count - 1), h - 1 - ((v[i] - min) / (max - min) * (h - 2)));
                if (i == 0)
                {
                    ctx.BeginFigure(p, false, false);
                }
                else
                {
                    ctx.LineTo(p, true, false);
                }
            }
        }

        g.Freeze();
        drawingContext.DrawGeometry(null, Caneta, g);
    }
}
