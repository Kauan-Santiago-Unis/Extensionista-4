using Microsoft.Maui.Graphics;
using static Aplicativo.Mobile.Views.Ui;
namespace Aplicativo.Mobile.Views;
internal sealed class ExpenseChart : VerticalStackLayout
{
    private static readonly Color[] Palette = [Blue, Green, Color.FromArgb("#DC9140"), Red, Color.FromArgb("#7964AB"), Color.FromArgb("#4A9FAF")];
    public ExpenseChart((string Label, decimal Value)[] values, Func<decimal, string> formatMoney)
    {
        var total = values.Sum(x => x.Value);
        var graph = new GraphicsView { HeightRequest = 200, WidthRequest = 200, HorizontalOptions = LayoutOptions.Center, Drawable = new Donut(values.Select(x => (float)(x.Value / total)).ToArray()) };
        Add(graph);
        for (var i = 0; i < values.Length; i++)
        {
            var (label, amount) = values[i];
            var row = new Grid { ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Star)], ColumnSpacing = 10 };
            row.Add(new BoxView { Color = Palette[i % Palette.Length], WidthRequest = 10, HeightRequest = 10, CornerRadius = 5, VerticalOptions = LayoutOptions.Center });
            row.Add(Text($"{label} • {formatMoney(amount)} • {amount / total:P1}", 14, bold: true), 1);
            Add(Card(row));
        }
    }
    private sealed class Donut(float[] parts) : IDrawable
    {
        public void Draw(ICanvas canvas, RectF bounds)
        {
            double start = 0;
            for (var i = 0; i < parts.Length; i++)
            {
                var end = start + parts[i] * Math.PI * 2; var path = new PathF(); path.MoveTo(100, 100);
                for (var a = start; a < end; a += 0.02) path.LineTo(100 + 90 * (float)Math.Cos(a), 100 + 90 * (float)Math.Sin(a));
                path.LineTo(100 + 90 * (float)Math.Cos(end), 100 + 90 * (float)Math.Sin(end)); path.Close(); canvas.FillColor = Palette[i % Palette.Length]; canvas.FillPath(path); start = end;
            }
            canvas.FillColor = Colors.White; canvas.FillCircle(100, 100, 48);
        }
    }
}
