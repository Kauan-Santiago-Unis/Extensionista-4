using System.Globalization;
using Aplicativo.Core.Models;
using Aplicativo.Mobile.Data.Local;
using Aplicativo.Mobile.Services;
using Aplicativo.Mobile.Views;
using static Aplicativo.Mobile.Views.Ui;

namespace Aplicativo.Mobile;

public partial class FleetPage : ContentPage
{
    private readonly LocalDatabase database;
    private FleetStore? activeStore;
    private FleetStore store => activeStore ?? throw new InvalidOperationException("Nenhum armazenamento está aberto.");
    private readonly GoogleAuthService authService;
    private AppSession? session = null;
    private bool signingIn;
    private string DisplayName => session?.Name ?? (role == "Operador/Motorista" ? "Motorista" : store.Data.UserName);
    private static readonly CultureInfo Br = CultureInfo.GetCultureInfo("pt-BR");
    private bool loaded;
    private int tab;
    private string vehicleFilter = "Todos", maintenanceFilter = "Todos", search = "";
    private string tripStatusFilter = "Todos", tripPlateFilter = "";
    private DateTime month = new(DateTime.Today.Year, DateTime.Today.Month, 1);
    private VerticalStackLayout body = new();
    private VerticalStackLayout vehicleList = new();
    private VerticalStackLayout tripList = new();
    private static string Money(decimal value) => value.ToString("C2", Br);
    private static string Date(DateTime value) => value.ToString("dd/MM/yyyy", Br);

    public FleetPage(GoogleAuthService authService, LocalDatabase database)
    {
        InitializeComponent();
        this.authService = authService;
        this.database = database;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (loaded)
            return;

        loaded = true;
        try
        {
            var restoredSession = await authService.GetStoredSessionAsync();
            if (restoredSession is null)
                ReturnToLogin();
            else
            {
                await EnterAccountAsync(restoredSession);
                _ = RefreshAccessAsync();
            }
        }
        catch (Exception ex) when (ex is IOException or SQLite.SQLiteException or UnauthorizedAccessException)
        {
            ReturnToLogin();
            await ShowLocalStorageErrorAsync();
        }
        catch (Exception)
        {
            ReturnToLogin();
            await DisplayAlertAsync("Sessão", "Não foi possível restaurar sua sessão. Entre novamente.", "Entendi");
        }
    }

    private readonly SemaphoreSlim accessRefreshGate = new(1, 1);
    private DateTime nextAccessRefresh;

    private async Task RefreshAccessAsync(bool showResult = false)
    {
        if (session is not { } previous || workspaceLifetime is null || !await accessRefreshGate.WaitAsync(0))
            return;
        var token = workspaceLifetime.Token;
        nextAccessRefresh = DateTime.UtcNow.AddSeconds(45);
        try
        {
            var confirmed = await authService.RefreshSessionAsync(token);
            if (token.IsCancellationRequested || !ReferenceEquals(session, previous))
                return;

            if (confirmed is null)
                ReturnToLogin();
            else if (confirmed.User.EffectiveStatus != previous.User.EffectiveStatus)
                await EnterAccountAsync(confirmed);
            else
            {
                session = confirmed;
                accountAccess = GetAccountAccess(confirmed);
                role = confirmed.User.Group?.Name ?? string.Empty;
                if (confirmed.User.Group != previous.User.Group ||
                    !confirmed.User.EffectiveModules.SequenceEqual(previous.User.EffectiveModules) ||
                    !confirmed.User.EffectivePermissions.SequenceEqual(previous.User.EffectivePermissions))
                {
                    Render();
                    _ = SynchronizeWorkspaceAsync();
                }
                if (showResult && confirmed.User.EffectiveStatus == "AguardandoAprovacao")
                    await DisplayAlertAsync("Aguardando aprovação", "Sua conta ainda aguarda a liberação de um administrador.", "OK");
                else if (showResult && confirmed.User.AccessDenied)
                    await DisplayAlertAsync("Pedido de acesso negado", "Sua solicitação continua negada. Entre em contato com a administração se precisar de ajuda.", "OK");
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or System.Net.WebException or System.Net.Sockets.SocketException or OperationCanceledException or System.Text.Json.JsonException
            or IOException or SQLite.SQLiteException or InvalidOperationException or UnauthorizedAccessException)
        {
            System.Diagnostics.Debug.WriteLine("Validação da sessão indisponível: " + ex.GetType().Name);
            if (showResult && !token.IsCancellationRequested && ReferenceEquals(session, previous))
                await DisplayAlertAsync("Verificar aprovação", "Não foi possível consultar o servidor. Confira a conexão e tente novamente.", "OK");
        }
        finally
        {
            if (Navigation.ModalStack.LastOrDefault() is AdministrationPage admin)
                admin.HideRestrictedData();
            else if (Navigation.ModalStack.LastOrDefault() is RecordForm form)
                form.RefreshFinanceTrips();
            accessRefreshGate.Release();
        }
    }

    private async Task EnterAccountAsync(AppSession account)
    {
        FleetStore? accountStore = null;
        if (account.User.EffectiveStatus == "Ativo")
        {
            if (!Guid.TryParse(account.User.Id, out var userId) || userId == Guid.Empty)
                throw new InvalidOperationException("A sessão retornou um identificador de usuário inválido.");

            accountStore = FleetStore.ForAccount(database, userId);
            await accountStore.LoadAsync();
            await accountStore.InitializeCatalogAsync();
        }

        SetWorkspace(account, accountStore, account.User.Group?.Name ?? string.Empty, GetAccountAccess(account).StartTab);
        Render();
        if (accountStore is not null)
            _ = SynchronizeWorkspaceAsync();
    }

    private async Task EnterDemoAsync(string demoRole)
    {
        if (signingIn)
            return;

        signingIn = true;
        Root.IsEnabled = false;
        try
        {
            var demo = new DemoStore(database);
            await demo.LoadAsync();
            SetWorkspace(null, demo, demoRole, demoRole == "Operador/Motorista" ? 6 : 0);
            Render();
            if (demo.LoadWarning is not null)
                await DisplayAlertAsync("Dados locais", demo.LoadWarning, "Entendi");
        }
        catch (Exception ex) when (ex is IOException or SQLite.SQLiteException or UnauthorizedAccessException)
        {
            ReturnToLogin();
            await ShowLocalStorageErrorAsync();
        }
        finally
        {
            signingIn = false;
            Root.IsEnabled = true;
        }
    }

    private void SetWorkspace(AppSession? account, FleetStore? workspace, string selectedRole, int initialTab)
    {
        StopWorkspaceSync();
        session = account;
        accountAccess = account is null ? null : GetAccountAccess(account);
        activeStore = workspace;
        role = selectedRole;
        pageHistory.Clear();
        tab = initialTab;
        search = string.Empty;
        vehicleFilter = maintenanceFilter = "Todos";
        var today = DateTime.Today;
        month = periodStart = new DateTime(today.Year, today.Month, 1);
        periodEnd = today;
        periodChoice = "Este mês";
        reportsExpanded = false;
        chartMonths = 6;
        rankingChoice = "Rotas";
        body = new VerticalStackLayout();
        vehicleList = new VerticalStackLayout();
        if (account is not null)
            StartWorkspaceSync();
    }

    private void ReturnToLogin()
    {
        SetWorkspace(null, null, "Administrador", 0);
        Login();
    }

    private Task ShowLocalStorageErrorAsync() =>
        DisplayAlertAsync("Banco local", "Não foi possível abrir os dados locais. Tente entrar novamente.", "Entendi");

    private async Task SignInAsync(IProgress<string> progress)
    {
        if (signingIn) return;
        signingIn = true;
        try
        {
            var account = await authService.SignInAsync(progress: progress);
            progress.Report("Carregando seus dados…");
            await EnterAccountAsync(account);
        }
        catch (Exception ex) when (ex is IOException or SQLite.SQLiteException or UnauthorizedAccessException)
        {
            ReturnToLogin();
            throw;
        }
        finally { signingIn = false; }
    }

    private static string LoginFriendlyMessage(Exception exception)
    {
        var detail = exception.ToString();
        if (detail.Contains("Account reauth failed", StringComparison.OrdinalIgnoreCase))
            return "O Google não conseguiu confirmar sua conta neste aparelho. Verifique se ela está conectada aos serviços Google e tente novamente.";
        if (exception is TaskCanceledException)
            return "A conexão com o servidor demorou demais. Verifique sua internet e tente novamente.";
        if (exception is OperationCanceledException || detail.Contains("GetCredentialCancellationException", StringComparison.OrdinalIgnoreCase))
            return "A seleção da conta Google foi cancelada. Você pode tentar novamente.";
        if (exception is IOException or SQLite.SQLiteException or UnauthorizedAccessException)
            return "Não foi possível abrir os dados salvos neste aparelho. Tente novamente.";
        if (exception is HttpRequestException)
            return "Não foi possível conectar ao servidor. Verifique sua internet e tente novamente.";
        if (detail.Contains("A API recusou o login (403)", StringComparison.Ordinal))
            return "Sua conta não tem acesso ao LogTrack neste momento. Consulte um administrador.";
        if (detail.Contains("A API recusou o login (401)", StringComparison.Ordinal))
            return "Não foi possível validar sua conta. Tente entrar novamente.";
        if (detail.Contains("A API recusou o login (5", StringComparison.Ordinal))
            return "O servidor não conseguiu concluir o login agora. Tente novamente em instantes.";
        return "Não foi possível concluir o login. Tente novamente. Se o problema continuar, copie os detalhes e envie ao suporte.";
    }

    private async Task ShowLoginErrorAsync(Exception exception)
    {
        var copy = await DisplayAlertAsync("Não foi possível entrar",
            LoginFriendlyMessage(exception) + "\n\nDeseja copiar os detalhes do erro?",
            "Copiar detalhes", "Fechar");
        if (!copy) return;
        try
        {
            await Clipboard.Default.SetTextAsync(exception.ToString());
            await DisplayAlertAsync("Detalhes copiados", "Envie o texto copiado para quem cuida do aplicativo.", "OK");
        }
        catch (Exception)
        {
            await DisplayAlertAsync("Não foi possível copiar", "Tente novamente ou faça uma captura desta tela.", "OK");
        }
    }

    private async Task SignOutAsync()
    {
        if (signingIn || busy) return;
        signingIn = true;
        Root.IsEnabled = false;
        try
        {
            StopWorkspaceSync();
            await authService.SignOutAsync();
            ReturnToLogin();
        }
        catch (Exception)
        {
            if (session is not null)
                StartWorkspaceSync();
            await DisplayAlertAsync("Não foi possível sair", "Tente novamente para encerrar a sessão salva.", "Entendi");
        }
        finally { signingIn = false; Root.IsEnabled = true; }
    }
    private void Login()
    {
        Root.Clear(); Root.RowDefinitions.Clear();
        var mark = Card(new Image { Source = "logo_logtrack.png", WidthRequest = 72, HeightRequest = 72, Aspect = Aspect.AspectFit }, Color.FromArgb("#05183F"));
        mark.HorizontalOptions = LayoutOptions.Center;
        var title = Text("LogTrack", 32, Blue, true); title.HorizontalTextAlignment = TextAlignment.Center;
        var subtitle = Text("Gestão inteligente de frotas", 14, Muted); subtitle.HorizontalTextAlignment = TextAlignment.Center;
        var illustration = new Image { Source = "fleet_illustration.png", HeightRequest = 190, Aspect = Aspect.AspectFit };
        var spinner = new ActivityIndicator { Color = Blue, HeightRequest = 24 };
        var progressMessage = Text("Confirmando sua conta Google…", 14, Blue, true);
        progressMessage.HorizontalTextAlignment = TextAlignment.Center;
        var progressView = Stack(spinner, progressMessage);
        progressView.HorizontalOptions = LayoutOptions.Center;
        progressView.IsVisible = false;
        Button googleButton = null!;
        googleButton = Button("Entrar com Google", async () =>
        {
            if (signingIn) return;
            googleButton.IsEnabled = false;
            progressMessage.Text = "Confirmando sua conta Google…";
            progressView.IsVisible = spinner.IsRunning = true;
            Exception? error = null;
            try { await SignInAsync(new Progress<string>(message => progressMessage.Text = message)); }
            catch (Exception ex) { error = ex; }
            finally
            {
                progressView.IsVisible = spinner.IsRunning = false;
                googleButton.IsEnabled = true;
            }
            if (error is not null) await ShowLoginErrorAsync(error);
        }, true);
        googleButton.ImageSource = "google_logo.png";
        googleButton.ContentLayout = new Microsoft.Maui.Controls.Button.ButtonContentLayout(Microsoft.Maui.Controls.Button.ButtonContentLayout.ImagePosition.Left, 10);
        var login = Stack(mark, title, subtitle, Card(illustration, Color.FromArgb("#DCEFF8")), googleButton, progressView);
        login.Spacing = 20; login.Padding = new Thickness(28, 40);
        login.MaximumWidthRequest = 440; login.HorizontalOptions = LayoutOptions.Fill; login.VerticalOptions = LayoutOptions.Center;
        Root.Add(new ScrollView { Content = login });
    }

    private ScrollView? dashboardScroll;

    private void Render()
    {
        if (session is not null && session.User.EffectiveStatus != "Ativo") { PendingApproval(); return; }
        if (!TabAllowed(tab)) tab = accountAccess?.StartTab ?? (role == "Operador/Motorista" ? 6 : 5);
        if (tab == 0 && dashboardScroll?.Parent == Root && dashboardScroll.Content == body)
        {
            body.Clear();
            Home();
            UpdateNavigationBar();
            return;
        }
        dashboardScroll = null;
        Root.Clear(); Root.RowDefinitions.Clear();
        Root.RowDefinitions.Add(new RowDefinition(GridLength.Star));
        Root.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        body = new VerticalStackLayout { Padding = new Thickness(20, 24, 20, 24), Spacing = 18, MaximumWidthRequest = 760, HorizontalOptions = LayoutOptions.Fill };
        switch (tab) { case 0: Home(); break; case 1: Fleet(); break; case 2: Maintenances(); break; case 3: Fuel(); break; case 4: Finance(); break; case 5: Profile(); break; case 6: Trips(); break; case 7: Routes(); break; case 8: Categories(); break; case 9: Payments(); break; case 10: Debts(); break; case 11: Users(); break; }
        var scroll = new ScrollView { Content = body };
        if (tab == 0) dashboardScroll = scroll;
        Root.Add(scroll, 0, 0);
        UpdateNavigationBar();
        Root.Add(navigationBar, 0, 1);
    }

    private void Header(string title, Action? add = null)
    {
        var label = Text(title, 24, bold: true); SemanticProperties.SetHeadingLevel(label, SemanticHeadingLevel.Level1);
        View heading = tab != 0 && pageHistory.Any(TabAllowed) ? BackHeading(label, () => BackToPrevious()) : label;
        if (add is null) { body.Add(heading); return; }
        var create = Button("+", add);
        create.FontSize = 24;
        create.Padding = 0;
        create.WidthRequest = create.HeightRequest = 48;
        create.VerticalOptions = LayoutOptions.Center;
        SemanticProperties.SetDescription(create, $"Adicionar em {title}");
        body.Add(Row(heading, create));
    }

    private static bool MatchesSearch(string text, string searchText) =>
        Br.CompareInfo.IndexOf(text, searchText.Trim(), System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.IgnoreNonSpace) >= 0;

    private static SearchBar CatalogSearch(string placeholder, string current, Action<string> change)
    {
        var input = new SearchBar { Placeholder = placeholder, Text = current, FontSize = 14, BackgroundColor = Colors.White, TextColor = Ink, PlaceholderColor = Muted };
        SemanticProperties.SetDescription(input, placeholder);
        input.TextChanged += (_, e) => change(e.NewTextValue ?? "");
        return input;
    }

    private View StatusFilter(string title, string selected, string[] options, Action<string> change,
        string? automationId = null)
    {
        Button button = null!;
        button = Button(selected + "  ▾", async () =>
        {
            var index = await SelectionPage.ShowAsync(this, title, options, Array.IndexOf(options, selected));
            if (index is not int choice) return;
            selected = options[choice];
            button.Text = selected + "  ▾";
            change(selected);
        }, true);
        button.AutomationId = automationId;
        return Card(Stack(Text(title, 12, Muted), button), padding: new Thickness(12, 8));
    }

    private void Fleet()
    {
        Header("Frota", Can("manageFleet") ? () => OpenForm("vehicle") : null);
        var options = new[] { (Label: "Abastecimentos", Tab: 3),
            (Label: "Viagens", Tab: 6) }
            .Where(x => TabAllowed(x.Tab)).ToArray();
        if (options.Length > 0)
            body.Add(ModuleMenu(options));
        if (!Can("fleet")) return;
        var input = new SearchBar { Placeholder = "Buscar placa ou modelo...", Text = search, FontSize = 14, BackgroundColor = Colors.White, TextColor = Ink, PlaceholderColor = Muted };
        input.TextChanged += (_, e) => { search = e.NewTextValue ?? ""; PopulateVehicles(); };
        body.Add(input);
        body.Add(StatusFilter("Status do veículo", vehicleFilter,
            ["Todos", "Disponível", "Em viagem", "Em manutenção", "Inativo"],
            value => { vehicleFilter = value; PopulateVehicles(); }, "fleet-status-filter"));
        vehicleList = new VerticalStackLayout { Spacing = 12 }; body.Add(vehicleList); PopulateVehicles();
    }

    private void PopulateVehicles()
    {
        vehicleList.Clear();
        var status = vehicleFilter == "Todos" ? "" : vehicleFilter;
        foreach (var x in store.Data.Vehicles.Where(x => (status == "" || x.Status == status) && ($"{x.Plate} {x.Model}".Contains(search, StringComparison.OrdinalIgnoreCase))))
        {
            var card = Stack(Row(Stack(Text(x.Plate, 15, bold: true), Text($"{x.Brand} {x.Model} {x.Year} • {x.CapacityTons:0.###} t", 12, Muted)), Badge(x.Status)),
                new BoxView { HeightRequest = 1, Color = Line }, Row(Text("Quilometragem", 11, Muted), Text($"{x.Mileage.ToString("N0", Br)} km", 12, bold: true)));
            if (!store.IsDemo && Can("manageFleet"))
            {
                var key = FleetStore.VehiclePrefix + x.Id;
                AddSyncStatus(card, key);
                if (!store.IsServerVehicle(x.Id) && !syncPending.Any(operation => operation.Kind == key))
                    card.Add(Text("Somente neste dispositivo", 12, Muted));
                card.Add(Button("Editar veículo", () => OpenForm("vehicle", x), true));
            }
            vehicleList.Add(Card(card));
        }
        if (vehicleList.Count == 0) vehicleList.Add(Empty(Can("manageFleet")
            ? "Tente outra busca ou cadastre um veículo pelo botão +."
            : "Nenhum veículo corresponde aos filtros."));
    }


}
