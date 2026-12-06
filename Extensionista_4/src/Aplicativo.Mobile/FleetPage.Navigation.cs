using static Aplicativo.Mobile.Views.Ui;

namespace Aplicativo.Mobile;

public partial class FleetPage
{
    private static readonly Color NavigationActive = Color.FromArgb("#1E4E8C");
    private static readonly Color NavigationInactive = Color.FromArgb("#4B5563");
    private static readonly Color NavigationDivider = Color.FromArgb("#E2E5EA");
    private readonly ContentView navigationBar = new();

    private string NavigationLabelsKey => session is { } account
        ? $"appearance.navigation.labels.user.{account.User.Id}"
        : $"appearance.navigation.labels.demo.{role}";

    private void UpdateNavigationBar()
    {
        var showLabels = Preferences.Default.Get(NavigationLabelsKey, true);
        var maintenanceInBar = TabAllowed(2);
        var tripsInBar = TabAllowed(6) && (!maintenanceInBar || !TabAllowed(1));
        // Glifos de lucide-static 1.86.0 (font/codepoints.json).
        var items = new[]
        {
            (Tab: 0, Label: "Início", Icon: "home", Glyph: "\uE1C1"),        // layout-dashboard
            (Tab: 1, Label: "Frota", Icon: "fleet", Glyph: "\uE194"),       // truck
            (Tab: 2, Label: "Manutenção", Icon: "maintenance", Glyph: "\uE1B1"), // wrench
            (Tab: 6, Label: "Viagens", Icon: "trips", Glyph: "\uE53E"),     // route
            (Tab: 4, Label: "Financeiro", Icon: "finance", Glyph: "\uE0B1"), // dollar-sign
            (Tab: 5, Label: "Perfil", Icon: "profile", Glyph: "\uE462")      // circle-user-round
        };
        var selectedTab = tab switch
        {
            3 or 7 => 1,
            6 when !tripsInBar => 1,
            8 or 9 or 10 => 4,
            11 => 5,
            _ => tab
        };

        var modules = new Grid { Padding = new Thickness(12, 6), MaximumWidthRequest = 760 };
        foreach (var item in items)
        {
            if (!TabAllowed(item.Tab) || (item.Tab == 6 && !tripsInBar))
                continue;

            var column = modules.ColumnDefinitions.Count;
            modules.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            var cell = NavigationItem(item.Label, item.Icon, item.Glyph, item.Tab == selectedTab, showLabels, () => Go(item.Tab));
            modules.Add(cell, column);
        }

        var surface = new Grid
        {
            BackgroundColor = Colors.White,
            MinimumHeightRequest = 68,
            RowDefinitions = [new(1), new(GridLength.Star)]
        };
        surface.Add(new BoxView { Color = NavigationDivider });
        surface.Add(modules, 0, 1);
        navigationBar.Content = surface;
    }

    private static View NavigationItem(string label, string icon, string glyph, bool selected, bool showLabel, Action open)
    {
        var tint = selected ? NavigationActive : NavigationInactive;
        const double iconSize = 26;
        var art = new Image
        {
            Source = new FontImageSource
            {
                FontFamily = "Lucide",
                Glyph = glyph,
                Size = iconSize,
                Color = tint,
                FontAutoScalingEnabled = false
            },
            WidthRequest = iconSize,
            HeightRequest = iconSize,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center
        };

        var visual = new VerticalStackLayout
        {
            Spacing = 4,
            VerticalOptions = LayoutOptions.Center,
            InputTransparent = true
        };
        visual.Add(art);
        if (showLabel)
        {
            var caption = Text(label, 11, tint, selected);
            caption.HorizontalTextAlignment = TextAlignment.Center;
            caption.LineBreakMode = LineBreakMode.TailTruncation;
            visual.Add(caption);
        }
        AutomationProperties.SetExcludedWithChildren(visual, true);

        // A área de toque continua focável pelo teclado e por leitores de tela.
        var target = new Button
        {
            AutomationId = $"navigation-{icon}",
            BackgroundColor = Colors.Transparent,
            BorderWidth = 0,
            CornerRadius = 0,
            MinimumHeightRequest = 48,
            MinimumWidthRequest = 0,
            Padding = 0
        };
        SemanticProperties.SetDescription(target, selected ? $"{label}, aba atual" : label);
        target.Clicked += (_, _) => open();

        return new Grid { Children = { visual, target } };
    }

    private View VisualSettingsCard()
    {
        var key = NavigationLabelsKey;
        const string setting = "Mostrar rótulos da navegação";
        var toggle = new Switch
        {
            AutomationId = "appearance-navigation-labels",
            IsToggled = Preferences.Default.Get(key, true),
            OnColor = Blue,
            VerticalOptions = LayoutOptions.Center
        };
        SemanticProperties.SetDescription(toggle, setting);
        var status = Text(toggle.IsToggled ? "Ativado" : "Desativado", 12, Muted);
        AutomationProperties.SetIsInAccessibleTree(status, false);
        toggle.ThumbColor = toggle.IsToggled ? Colors.White : NavigationInactive;
        toggle.Toggled += (_, args) =>
        {
            toggle.ThumbColor = args.Value ? Colors.White : NavigationInactive;
            status.Text = args.Value ? "Ativado" : "Desativado";
            Preferences.Default.Set(key, args.Value);
            UpdateNavigationBar();
        };

        var heading = Text("Configurações visuais", 16, bold: true);
        SemanticProperties.SetHeadingLevel(heading, SemanticHeadingLevel.Level2);
        var label = Text(setting, 13);
        AutomationProperties.SetIsInAccessibleTree(label, false);
        return Card(Stack(heading, Row(Stack(label, status), toggle)));
    }
}
