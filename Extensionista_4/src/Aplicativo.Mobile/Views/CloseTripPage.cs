using System.Globalization;
using Aplicativo.Core.Models;
using static Aplicativo.Mobile.Views.Ui;

namespace Aplicativo.Mobile.Views;

internal sealed class CloseTripPage : ContentPage
{
    private readonly TaskCompletionSource<int?> result = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool closing;

    private CloseTripPage(Trip trip, string route)
    {
        BackgroundColor = Ui.Background;
        var endMileage = new Entry
        {
            Placeholder = "Ex.: 123456",
            Keyboard = Keyboard.Numeric,
            MaxLength = 10,
            FontSize = 18,
            TextColor = Ink,
            PlaceholderColor = Muted
        };
        var feedback = Text("Informe o hodômetro final para calcular a distância.", 13, Muted);
        var distance = Text("Distância percorrida: —", 15, Blue, true);
        Button finish = null!;
        finish = Button("Concluir viagem", async () =>
        {
            if (int.TryParse(endMileage.Text?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var value)
                && value > trip.InitialMileage)
                await CloseAsync(value);
        });
        finish.IsEnabled = false;
        endMileage.TextChanged += (_, _) =>
        {
            var text = endMileage.Text?.Trim() ?? "";
            var valid = int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var final)
                && final > trip.InitialMileage;
            finish.IsEnabled = valid;
            feedback.Text = text.Length == 0 ? "Informe o hodômetro final para calcular a distância."
                : valid ? "A viagem será marcada como concluída."
                : $"Informe um número inteiro maior que {trip.InitialMileage.ToString("N0", CultureInfo.GetCultureInfo("pt-BR"))} km.";
            feedback.TextColor = text.Length > 0 && !valid ? Red : Muted;
            distance.Text = valid
                ? $"Distância percorrida: {(final - trip.InitialMileage).ToString("N0", CultureInfo.GetCultureInfo("pt-BR"))} km"
                : "Distância percorrida: —";
        };

        var content = Stack(
            BackHeading(Text("Fechar viagem", 23, Ink, true), () => _ = CloseAsync(null)),
            Card(Stack(Text(trip.Plate, 20, Blue, true), Text(route, 15),
                Text($"Hodômetro inicial: {trip.InitialMileage.ToString("N0", CultureInfo.GetCultureInfo("pt-BR"))} km", 13, Muted))),
            Card(Stack(Text("Hodômetro final (km)", 14, Ink, true), endMileage, feedback, distance)),
            finish,
            Button("Cancelar", () => _ = CloseAsync(null), true));
        content.Padding = new Thickness(20, 24);
        content.Spacing = 18;
        content.MaximumWidthRequest = 620;
        content.HorizontalOptions = LayoutOptions.Fill;
        Content = new ScrollView { Content = content };
    }

    public static async Task<int?> ShowAsync(Page owner, Trip trip, string route)
    {
        var page = new CloseTripPage(trip, route);
        await owner.Navigation.PushModalAsync(page);
        return await page.result.Task;
    }

    private async Task CloseAsync(int? mileage)
    {
        if (closing) return;
        closing = true;
        await Navigation.PopModalAsync();
        result.TrySetResult(mileage);
    }

    protected override bool OnBackButtonPressed()
    {
        _ = CloseAsync(null);
        return true;
    }

    protected override void OnDisappearing()
    {
        if (!closing) result.TrySetResult(null);
        base.OnDisappearing();
    }
}
