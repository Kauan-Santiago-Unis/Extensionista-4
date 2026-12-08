using Microsoft.Maui.Graphics;
using static Aplicativo.Mobile.Views.Ui;
namespace Aplicativo.Mobile.Views;
internal sealed class ExpenseChart : VerticalStackLayout
{
    private static readonly Color[] Palette = [Blue, Green, Color.FromArgb("#DC9140"), Red, Color.FromArgb("#7964AB"), Color.FromArgb("#4A9FAF")];
    public ExpenseChart((string Label, decimal Value)[] values, Func<decimal, string> formatMoney,
        Action<string, decimal, decimal> showDetails)
    {
        var total = values.Sum(x => x.Value);
        var graph = new GraphicsView { HeightRequest = 200, WidthRequest = 200, HorizontalOptions = LayoutOptions.Center, Drawable = new Donut(values.Select(x => (float)(x.Value / total)).ToArray()) };
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, args) =>
        {
            var point = args.GetPosition(graph);
            if (point is null) return;
            var dx = point.Value.X - graph.Width / 2;
            var dy = point.Value.Y - graph.Height / 2;
            var radius = Math.Sqrt(dx * dx + dy * dy);
            if (radius < 48 || radius > 90) return;
            var angle = Math.Atan2(dy, dx);
            if (angle < 0) angle += Math.PI * 2;
            var cumulative = 0m;
            foreach (var (label, value) in values)
            {
                cumulative += value / total;
                if (angle <= (double)cumulative * Math.PI * 2)
                {
                    showDetails(label, value, value / total);
                    break;
                }
            }
        };
        graph.GestureRecognizers.Add(tap);
        SemanticProperties.SetDescription(graph, "Gráfico por categoria. Toque em uma fatia ou na legenda para ver o valor.");
        Add(graph);
        for (var i = 0; i < values.Length; i++)
        {
            var (label, amount) = values[i];
            var row = new Grid { ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Star)], ColumnSpacing = 10 };
            row.Add(new BoxView { Color = Palette[i % Palette.Length], WidthRequest = 10, HeightRequest = 10, CornerRadius = 5, VerticalOptions = LayoutOptions.Center });
            row.Add(Text($"{label} • {formatMoney(amount)} • {amount / total:P1}", 14, bold: true), 1);
            var legend = Card(row);
            legend.GestureRecognizers.Add(new TapGestureRecognizer
            {
                Command = new Command(() => showDetails(label, amount, amount / total))
            });
            Add(legend);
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
