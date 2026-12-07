using System.Windows;
using System.Windows.Media;

namespace CataCarnica.App.Controls;

/// <summary>Uma fatia da barra do disco (fração do disco inteiro e a cor da categoria).</summary>
public sealed record Fatia(double Fracao, Brush Pincel);

/// <summary>Barra do disco dividida por categoria (como o Armazenamento do Windows). O resto (livre) fica no fundo.</summary>
public sealed class BarraCategorias : FrameworkElement
{
    public static readonly DependencyProperty FatiasProperty = DependencyProperty.Register(nameof(Fatias), typeof(IReadOnlyList<Fatia>), typeof(BarraCategorias),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty FundoProperty = DependencyProperty.Register(nameof(Fundo), typeof(Brush), typeof(BarraCategorias),
        new FrameworkPropertyMetadata(Brushes.LightGray, FrameworkPropertyMetadataOptions.AffectsRender));

    public IReadOnlyList<Fatia>? Fatias
    {
        get => (IReadOnlyList<Fatia>?)GetValue(FatiasProperty);
        set => SetValue(FatiasProperty, value);
    }

    public Brush Fundo
    {
        get => (Brush)GetValue(FundoProperty);
        set => SetValue(FundoProperty, value);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        ArgumentNullException.ThrowIfNull(drawingContext);
        var w = ActualWidth;
        var h = ActualHeight;
        if (w < 4 || h < 2)
        {
            return;
        }

        var raio = h / 2;
        drawingContext.PushClip(new RectangleGeometry(new Rect(0, 0, w, h), raio, raio));
        drawingContext.DrawRectangle(Fundo, null, new Rect(0, 0, w, h));
        double x = 0;
        foreach (var f in Fatias ?? [])
        {
            var largura = Math.Max(0, Math.Min(w - x, f.Fracao * w));
            if (largura < 0.5)
            {
                continue;
            }

            drawingContext.DrawRectangle(f.Pincel, null, new Rect(x, 0, largura, h));
            x += largura;
            if (x < w - 2)
            {
                x += 2; // separador entre as cores
            }
        }

        drawingContext.Pop();
    }
}
