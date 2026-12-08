using Microsoft.Maui.Controls.Shapes;
using static Aplicativo.Mobile.Views.Ui;

namespace Aplicativo.Mobile.Views;

internal sealed class SelectionPage : ContentPage
{
    private readonly TaskCompletionSource<int?> result = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool closing;

    private SelectionPage(string title, IReadOnlyList<string> options, int selectedIndex, bool showSelection)
    {
        BackgroundColor = Ui.Background;
        var content = new VerticalStackLayout
        {
            Padding = new Thickness(20, 24),
            Spacing = 14,
            MaximumWidthRequest = 620,
            HorizontalOptions = LayoutOptions.Fill
        };
        var close = Button("", Cancel, true);
        close.ImageSource = LucideIcon("\uE1B2");
        close.WidthRequest = close.HeightRequest = 48;
        close.Padding = 0;
        SemanticProperties.SetDescription(close, "Fechar");
        content.Add(Row(Text(title, 23, Ink, true), close));
        content.Add(Text(showSelection ? "Escolha uma opção" : "O que deseja fazer?", 13, Muted));

        for (var i = 0; i < options.Count; i++)
        {
            var index = i;
            var selected = showSelection && index == selectedIndex;
            var option = new Grid
            {
                ColumnDefinitions = showSelection
                    ? [new(GridLength.Auto), new(GridLength.Star)]
                    : [new(GridLength.Star), new(GridLength.Auto)],
                ColumnSpacing = 14,
                MinimumHeightRequest = 54
            };
            if (showSelection)
            {
                option.Add(new Border
                {
                    WidthRequest = 24,
                    HeightRequest = 24,
                    Stroke = new SolidColorBrush(selected ? Blue : Muted),
                    StrokeThickness = selected ? 2 : 1.5,
                    StrokeShape = new Ellipse(),
                    BackgroundColor = selected ? Blue : Colors.Transparent
                });
                option.Add(Text(options[i], 15, selected ? Blue : Ink, selected), 1);
            }
            else
            {
                option.Add(Text(options[i], 15, Ink, true));
                option.Add(Text("›", 24, Blue), 1);
            }
            var card = Card(option, selected ? Color.FromArgb("#EDF5FF") : Colors.White);
            card.Stroke = new SolidColorBrush(selected ? Blue : Ui.Line);
            card.GestureRecognizers.Add(new TapGestureRecognizer
            {
                Command = new Command(async () => await ChooseAsync(index))
            });
            SemanticProperties.SetDescription(card, options[i] + (selected ? ", selecionado" : ", selecionar"));
            content.Add(card);
        }

        Content = new ScrollView { Content = content };
    }

    public static async Task<int?> ShowAsync(Page owner, string title, IReadOnlyList<string> options, int selectedIndex,
        bool showSelection = true)
    {
        if (options.Count == 0) return null;
        var page = new SelectionPage(title, options, selectedIndex, showSelection);
        await owner.Navigation.PushModalAsync(page);
        return await page.result.Task;
    }

    private async Task ChooseAsync(int index)
    {
        if (closing) return;
        closing = true;
        await Navigation.PopModalAsync();
        result.TrySetResult(index);
    }

    private async void Cancel()
    {
        if (closing) return;
        closing = true;
        await Navigation.PopModalAsync();
        result.TrySetResult(null);
    }

    protected override bool OnBackButtonPressed()
    {
        Cancel();
        return true;
    }

    protected override void OnDisappearing()
    {
        if (!closing) result.TrySetResult(null);
        base.OnDisappearing();
    }
}
