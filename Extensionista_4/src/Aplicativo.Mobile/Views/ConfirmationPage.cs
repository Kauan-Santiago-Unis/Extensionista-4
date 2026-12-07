using static Aplicativo.Mobile.Views.Ui;

namespace Aplicativo.Mobile.Views;

internal sealed class ConfirmationPage : ContentPage
{
    private readonly TaskCompletionSource<bool> result = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool closing;

    private ConfirmationPage(string title, string message, string confirmLabel, string iconLabel, string note)
    {
        BackgroundColor = Ui.Background;
        var icon = Text(iconLabel, 18, Blue, true);
        icon.HorizontalTextAlignment = TextAlignment.Center;
        var mark = Card(icon, Color.FromArgb("#EDF5FF"), new Thickness(12, 8));
        mark.WidthRequest = 54;
        var heading = Text(title, 20, Ink, true);
        heading.LineBreakMode = LineBreakMode.NoWrap;
        var header = new Grid
        {
            ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Star)],
            ColumnSpacing = 10
        };
        header.Add(mark);
        header.Add(heading, 1);
        header.SizeChanged += (_, _) =>
        {
            if (header.Width <= 0) return;
            var titleWidth = heading.Measure(double.PositiveInfinity, double.PositiveInfinity).Width;
            var showMark = header.Width >= titleWidth + mark.WidthRequest + 10;
            mark.IsVisible = showMark;
            header.ColumnSpacing = showMark ? 10 : 0;
        };
        var card = Card(Stack(header,
            Text(message, 16),
            Text(note, 13, Muted),
            Button(confirmLabel, async () => await CloseAsync(true)),
            Button("Cancelar", async () => await CloseAsync(false), true)));
        card.MaximumWidthRequest = 440;
        card.HorizontalOptions = LayoutOptions.Fill;
        var layout = new Grid { Padding = new Thickness(24) };
        layout.Add(card);
        card.VerticalOptions = LayoutOptions.Center;
        Content = layout;
    }

    public static async Task<bool> ShowAsync(Page owner, string title, string message, string confirmLabel,
        string iconLabel = "R$", string note = "O pagamento será registrado com a data de hoje.")
    {
        var page = new ConfirmationPage(title, message, confirmLabel, iconLabel, note);
        await owner.Navigation.PushModalAsync(page);
        return await page.result.Task;
    }

    private async Task CloseAsync(bool confirmed)
    {
        if (closing) return;
        closing = true;
        await Navigation.PopModalAsync();
        result.TrySetResult(confirmed);
    }

    protected override bool OnBackButtonPressed()
    {
        _ = CloseAsync(false);
        return true;
    }

    protected override void OnDisappearing()
    {
        if (!closing) result.TrySetResult(false);
        base.OnDisappearing();
    }
}
