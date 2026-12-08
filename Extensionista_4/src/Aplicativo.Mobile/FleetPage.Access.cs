using System.Globalization;
using Aplicativo.Core.Application.DTO;
using Aplicativo.Core.Models;
using Aplicativo.Mobile.Services;
using Aplicativo.Mobile.Services.Api;
using Aplicativo.Mobile.Views;
using Microsoft.Maui.Controls.Shapes;
using static Aplicativo.Mobile.Views.Ui;

namespace Aplicativo.Mobile;

public partial class FleetPage
{
    private string role = "Administrador";
    private bool busy;
    private string Actor => session?.User.Id ?? (role == "Operador/Motorista" ? "driver" : "admin");
    private AccountAccess? accountAccess;
    private static AccountAccess GetAccountAccess(AppSession account) =>
        new(account.User.EffectiveStatus, account.User.EffectiveModules.Select(x => x.Code),
            account.User.EffectivePermissions.Select(x => x.Code));
    private bool Can(string action) => accountAccess?.Can(action) ??
        AccessPolicy.Can(role, action is "category" or "payment" ? "finance" : action is "maintenance" or "route" ? "manageFleet" : action);
    private bool TabAllowed(int index) => accountAccess?.CanOpenTab(index) ??
        Can(index switch { 0 => role == "Gestor de Frota" ? "logistics" : "finance", 1 => "fleet", 2 or 3 or 7 => "manageFleet", 4 or 8 or 9 or 10 => "finance", 6 => "trips", 11 => "admin", _ => "profile" });
    private bool FormAllowed(string kind) => (session is null || kind is not ("company" or "profile")) && Can(kind switch { "category" or "payment" or "maintenance" or "route" => kind, "transaction" or "debt" => "finance", "vehicle" or "fuel" => "manageFleet", "trip" => "trips", "company" => "admin", _ => "profile" });
    private void PendingApproval()
    {
        Root.Clear(); Root.RowDefinitions.Clear();
        var denied = session?.User.AccessDenied == true;
        var inactive = session?.User.EffectiveStatus == "Inativo";
        var title = denied ? "Pedido de acesso negado" : inactive ? "Acesso bloqueado" : "Aguardando aprovação";
        var status = denied
            ? "Um administrador negou sua solicitação de acesso ao LogTrack. Se acredita que houve um engano, entre em contato com a administração."
            : inactive ? "Sua conta está inativa." : "Sua identidade foi autenticada, mas a conta ainda aguarda aprovação e atribuição de grupo.";
        var panel = Stack(Text(title, 25, Blue, true), Text(session?.Name ?? "Conta Google", 18), Text(status, 15, Muted));
        panel.Add(Button(denied ? "Verificar acesso" : "Verificar aprovação", async () => await RefreshAccessAsync(showResult: true)));
        panel.Add(Button("Sair", async () => await SignOutAsync(), true));
        panel.Padding = 28; panel.MaximumWidthRequest = 500; Root.Add(new ScrollView { Content = panel });
    }
    private readonly Stack<int> pageHistory = new();
    private bool BackToPrevious()
    {
        while (pageHistory.TryPop(out var previous))
        {
            if (!TabAllowed(previous)) continue;
            Go(previous, remember: false);
            return true;
        }
        return false;
    }
    protected override bool OnBackButtonPressed() => BackToPrevious() || base.OnBackButtonPressed();

    private void Go(int index, bool remember = true)
    {
        if (!TabAllowed(index))
        {
            _ = DisplayAlertAsync("Acesso negado", "Este perfil não pode acessar este módulo.", "OK");
            return;
        }
        if (remember && index != tab) pageHistory.Push(tab);
        tab = index;
        Render();
        if (index == 0 && Can("logisticsDashboard"))
            _ = SynchronizeWorkspaceAsync();
    }
    private void Profile()
    {
        Header("Perfil");
        var details = Stack(
            Text(DisplayName, 19, bold: true),
            Text(session?.User.Group?.Name ?? role, 14, Blue));

        if (session?.User is { } user)
        {
            var identity = new Grid
            {
                ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Star)],
                ColumnSpacing = 14
            };
            identity.Add(CreateProfileAvatar(user), 0);
            identity.Add(details, 1);
            body.Add(Card(identity));
        }
        else
        {
            body.Add(Card(details));
        }
        if (Can("admin") && session is null) { body.Add(Button("Dados da empresa", () => OpenForm("company"), true)); body.Add(Button("Usuários da demonstração", () => Go(11), true)); }
        if (session is not null && Can("admin"))
        {
            Button AdminLink(string label, string glyph, int section)
            {
                var link = Button(label, async () => await OpenAdministrationAsync(section), true);
                link.ImageSource = LucideIcon(glyph);
                link.ContentLayout = new(Microsoft.Maui.Controls.Button.ButtonContentLayout.ImagePosition.Left, 8);
                return link;
            }
            body.Add(Card(Stack(Text("Administração", 16, bold: true),
                AdminLink("Usuários", "\uE462", 0),
                AdminLink("Grupos", "\uE35C", 1),
                AdminLink("Módulos", "\uE1C1", 2))));
        }
        if (session is null && role != "Operador/Motorista") body.Add(Button("Nome da demonstração", () => OpenForm("profile"), true));
        body.Add(VisualSettingsCard());
        var catalogs = new[] { ("Categorias financeiras", 8), ("Formas de pagamento", 9), ("Rotas", 7) }
            .Where(item => TabAllowed(item.Item2)).ToArray();
        if (catalogs.Length > 0)
            body.Add(Card(Stack(Text("Cadastros", 16, bold: true), ModuleMenu(catalogs))));
        var storageMessage = session is null
            ? "Os registros da demonstração ficam neste dispositivo."
            : "Os cadastros de frota e finanças sincronizam com a API.";
        body.Add(Card(Stack(Text("Armazenamento local", 16, bold: true),
            Text($"{store.Data.LocalOperations.Count} operação(ões) registrada(s). {storageMessage}", 12, Muted))));
        body.Add(Button("Sair", async () => await SignOutAsync(), true));
    }
    private static View CreateProfileAvatar(AppUser user)
    {
        const double size = 64;
        var names = user.Name.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var initials = names.Length switch
        {
            0 => "?",
            1 => StringInfo.GetNextTextElement(names[0]),
            _ => StringInfo.GetNextTextElement(names[0]) + StringInfo.GetNextTextElement(names[^1])
        };

        var initialsLabel = Text(initials.ToUpperInvariant(), 20, Blue, true);
        initialsLabel.HorizontalTextAlignment = TextAlignment.Center;
        initialsLabel.VerticalTextAlignment = TextAlignment.Center;

        var avatar = new Grid
        {
            WidthRequest = size,
            HeightRequest = size,
            HorizontalOptions = LayoutOptions.Start,
            VerticalOptions = LayoutOptions.Center,
            BackgroundColor = Blue.WithAlpha(0.12f),
            Clip = new EllipseGeometry
            {
                Center = new Point(size / 2, size / 2),
                RadiusX = size / 2,
                RadiusY = size / 2
            }
        };
        avatar.Add(initialsLabel);

        if (Uri.TryCreate(user.Picture, UriKind.Absolute, out var picture) && picture.Scheme == Uri.UriSchemeHttps)
        {
            var image = new Image
            {
                Source = new UriImageSource { Uri = picture, CachingEnabled = true },
                Aspect = Aspect.AspectFill
            };
            SemanticProperties.SetDescription(image, "Foto de perfil");
            avatar.Add(image);
        }

        return avatar;
    }

    private async Task OpenAdministrationAsync(int section)
    {
        if (busy || session is not { } account || !Can("admin")) return;
        var lifetime = workspaceLifetime;
        bool Allowed() => lifetime is not null && ReferenceEquals(workspaceLifetime, lifetime) &&
            session?.User.Id == account.User.Id && Can("admin");

        busy = true;
        try
        {
            var api = new AdministrationApiClient((request, token) =>
                Allowed()
                    ? authService.SendApiAsync(request, session!.AccessToken, token)
                    : Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.Forbidden)));
            await Navigation.PushModalAsync(new AdministrationPage(api, Allowed, () => RefreshAccessAsync(), section));
        }
        finally { busy = false; }
    }

    private void Users()
    {
        Header("Usuários da demonstração"); body.Add(Text("Simulação de gestão de perfis. Não altera contas Google nem permissões no servidor.", 12, Muted));
        foreach (var user in store.Data.Users)
        {
            var selectedRole = user.Role;
            Button roleButton = null!;
            roleButton = Button(selectedRole + "  ▾", async () =>
            {
                var index = await SelectionPage.ShowAsync(this, "Perfil de " + user.Name, AccessPolicy.Roles,
                    Array.IndexOf(AccessPolicy.Roles, selectedRole));
                if (index is not int choice) return;
                selectedRole = AccessPolicy.Roles[choice];
                roleButton.Text = selectedRole + "  ▾";
            }, true);
            body.Add(Card(Stack(Text(user.Name, 16, bold: true), Badge(user.Approved ? "Ativo" : "Aguardando aprovação"), roleButton,
                Button("Salvar perfil e aprovar", async () => await Mutate("admin", d =>
                {
                    if (user.Id == "admin" && selectedRole != "Administrador") throw new ArgumentException("Mantenha o administrador da demonstração.");
                    if (user.Id == "driver" && selectedRole != "Operador/Motorista") throw new ArgumentException("Mantenha o motorista usado na demonstração.");
                    var index = d.Users.FindIndex(u => u.Id == user.Id);
                    d.Users[index] = user with { Role = selectedRole, Approved = true };
                }, "user-role"), true))));
        }
    }
    private async Task Mutate(string permission, Action<FleetData> change, string kind)
    {
        if (busy) return; busy = true;
        try { if (!Can(permission)) throw new ArgumentException("Acesso negado."); await store.CommitAsync(change, kind); Render(); await DisplayAlertAsync("Salvo", "Alteração salva localmente.", "OK"); }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or InvalidOperationException) { await DisplayAlertAsync("Não foi possível concluir", ex is ArgumentException ? ex.Message : "Verifique os dados e o armazenamento.", "OK"); }
        finally { busy = false; }
    }
    private async void OpenForm(string kind, object? editing = null)
    {
        if (activeStore is not { } currentStore) return;
        if (!FormAllowed(kind)) { await DisplayAlertAsync("Acesso negado", "Este perfil não pode executar esta ação.", "OK"); return; }
        if (kind == "debt" && !currentStore.Data.Categories.Any(x => x.Active && x.Type == "Saída"))
        {
            await DisplayAlertAsync("Categoria da dívida", "Cadastre ou sincronize uma categoria de saída ativa antes de criar a dívida.", "OK");
            return;
        }
        if ((kind is "maintenance" or "fuel" || kind == "trip" && currentStore.IsDemo) && currentStore.Data.Vehicles.Count == 0) { await DisplayAlertAsync("Cadastre um veículo", "Adicione um veículo antes de continuar.", "OK"); return; }
        if (kind == "maintenance" && !currentStore.IsDemo && !currentStore.Data.Vehicles.Any(v => v.Status is "Disponível" or "Em manutenção"))
        {
            await DisplayAlertAsync("Veículo indisponível", "Selecione um veículo disponível ou em manutenção.", "OK");
            return;
        }
        if (kind == "trip" && currentStore.IsDemo && (!currentStore.Data.Vehicles.Any(v => v.Status == "Disponível") || currentStore.Data.Routes.Count == 0))
        { await DisplayAlertAsync("Viagem indisponível", "É necessário ter uma rota e um veículo disponível.", "OK"); return; }
        OpcoesViagemDto? tripOptions = null;
        var managesFleet = Can("manageFleet");
        if (kind == "trip" && !currentStore.IsDemo)
        {
            try { tripOptions = await currentStore.TripFormOptionsAsync(managesFleet); }
            catch (Exception ex) when (ex is IOException or SQLite.SQLiteException)
            { await ShowLocalStorageErrorAsync(); return; }
            if (!ReferenceEquals(activeStore, currentStore) || !FormAllowed(kind)) return;
            if (tripOptions.Veiculos.Count == 0 || tripOptions.Rotas.Count == 0 || tripOptions.Motoristas.Count == 0)
            {
                await DisplayAlertAsync("Viagem indisponível", "A abertura precisa de veículo disponível, rota e motorista com acesso a Viagens. Sincronize os cadastros ou confira as opções disponíveis.", "OK");
                return;
            }
        }
        if (!ReferenceEquals(activeStore, currentStore) || !FormAllowed(kind)) return;
        await Navigation.PushModalAsync(new RecordForm(
            kind, currentStore, () =>
            {
                if (!ReferenceEquals(activeStore, currentStore)) return;
                Render();
                if (kind is "vehicle" or "maintenance" or "route" or "trip" or "fuel" or "category" or "payment" or "debt" or "transaction") _ = SynchronizeWorkspaceAsync();
            },
            () => ReferenceEquals(activeStore, currentStore) && FormAllowed(kind), editing, Actor, tripOptions, managesFleet,
            () => ReferenceEquals(activeStore, currentStore) && Can("trips")));
        if (kind == "transaction" && !currentStore.IsDemo)
            _ = SynchronizeWorkspaceAsync();
    }
}
