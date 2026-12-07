using static Aplicativo.Mobile.Views.Ui;

namespace Aplicativo.Mobile;

public partial class FleetPage
{
    private static readonly Color NavigationActive = Color.FromArgb("#1E4E8C");
    private static readonly Color NavigationAccentSurface = Color.FromArgb("#E3EFFD");
    private static readonly Color NavigationInactive = Color.FromArgb("#4B5563");
    private static readonly Color NavigationDivider = Color.FromArgb("#E2E5EA");
    private readonly ContentView navigationBar = new();

    private View ModuleMenu(params (string Label, int Tab)[] entries)
    {
        var grid = new Grid { ColumnDefinitions = [new(GridLength.Star)], ColumnSpacing = 8, RowSpacing = 8 };
        for (int i = 0; i < entries.Length; i++)
        {
            var entry = entries[i];
            var button = Button(entry.Label, () => Go(entry.Tab), true);
            if (entries.Length == 1) button.HorizontalOptions = LayoutOptions.Start;
            button.ImageSource = LucideIcon(entry.Tab switch
            {
                2 => "\uE1B1", 3 => "\uE2AF", 6 => "\uE194", 7 => "\uE53E",
                8 => "\uE35C", 9 => "\uE0AA", 10 => "\uE23A", _ => "\uE1C1"
            });
            button.ContentLayout = new(Microsoft.Maui.Controls.Button.ButtonContentLayout.ImagePosition.Left, 8);
            grid.RowDefinitions.Add(new(GridLength.Auto));
            grid.Add(button, 0, i);
        }
        grid.SizeChanged += (_, _) =>
        {
            if (grid.Width <= 0 || entries.Length == 0) return;
            var columns = Math.Clamp((int)((grid.Width + 8) / 176), 1, entries.Length);
            if (columns == grid.ColumnDefinitions.Count) return;
            grid.ColumnDefinitions.Clear();
            grid.RowDefinitions.Clear();
            for (var col = 0; col < columns; col++) grid.ColumnDefinitions.Add(new(GridLength.Star));
            for (var i = 0; i < entries.Length; i++)
            {
                if (i % columns == 0) grid.RowDefinitions.Add(new(GridLength.Auto));
                grid.SetColumn(grid.Children[i], i % columns);
                grid.SetRow(grid.Children[i], i / columns);
            }
        };
        return grid;
    }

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
            7 when tripsInBar && (pageHistory.FirstOrDefault(i => i is 1 or 6) == 6 || !TabAllowed(1)) => 6,
            3 or 7 => 1,
            6 when !tripsInBar => 1,
            8 or 9 => 5,
            10 => 4,
            11 => 5,
            _ => tab
        };

        var modules = new Grid { Padding = new Thickness(4, 3), ColumnSpacing = 0, MaximumWidthRequest = 760 };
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
            MinimumHeightRequest = showLabels ? 60 : 54,
            RowDefinitions = [new(1), new(GridLength.Star)]
        };
        surface.Add(new BoxView { Color = NavigationDivider });
        surface.Add(modules, 0, 1);
        navigationBar.Content = surface;
    }

    private static View NavigationItem(string label, string icon, string glyph, bool selected, bool showLabel, Action open)
    {
        var tint = selected ? NavigationActive : NavigationInactive;
        var iconArea = new Border
        {
            WidthRequest = 44,
            HeightRequest = 28,
            HorizontalOptions = LayoutOptions.Center,
            Padding = 0,
            StrokeThickness = 0,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 14 },
            BackgroundColor = selected ? NavigationAccentSurface : Colors.Transparent,
            Content = new Label
            {
                Text = glyph,
                FontFamily = "Lucide",
                FontSize = 23,
                TextColor = tint,
                FontAutoScalingEnabled = false,
                HorizontalTextAlignment = TextAlignment.Center,
                VerticalTextAlignment = TextAlignment.Center
            }
        };

        var visual = new VerticalStackLayout
        {
            Spacing = 4,
            VerticalOptions = LayoutOptions.Center,
            InputTransparent = true
        };
        visual.Add(iconArea);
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
            HorizontalOptions = LayoutOptions.End,
            VerticalOptions = LayoutOptions.Center
        };
#if WINDOWS
        // WinUI reserva largura para o texto ao lado da trilha, mesmo sem legenda.
        toggle.HandlerChanged += (_, _) =>
        {
            if (toggle.Handler?.PlatformView is Microsoft.UI.Xaml.Controls.ToggleSwitch native)
            {
                native.MinWidth = 0;
                native.OnContent = null;
                native.OffContent = null;
            }
        };
#endif
        SemanticProperties.SetDescription(toggle, setting);
        toggle.ThumbColor = toggle.IsToggled ? Colors.White : NavigationInactive;
        toggle.Toggled += (_, args) =>
        {
            toggle.ThumbColor = args.Value ? Colors.White : NavigationInactive;
            Preferences.Default.Set(key, args.Value);
            UpdateNavigationBar();
        };

        var heading = Text("Configurações visuais", 16, bold: true);
        SemanticProperties.SetHeadingLevel(heading, SemanticHeadingLevel.Level2);
        var label = Text(setting, 13);
        AutomationProperties.SetIsInAccessibleTree(label, false);
        return Card(Stack(heading, Row(label, toggle)));
    }
}
