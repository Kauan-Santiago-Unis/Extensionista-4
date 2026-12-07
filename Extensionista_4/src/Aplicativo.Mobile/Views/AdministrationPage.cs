using System.Text.Json;
using Aplicativo.Core.Application.Command;
using Aplicativo.Core.Application.DTO;
using Aplicativo.Core.Models;
using Aplicativo.Mobile.Services.Api;
using static Aplicativo.Mobile.Views.Ui;

namespace Aplicativo.Mobile.Views;

internal sealed class AdministrationPage : ContentPage
{
    private enum Pane { Users, Groups, Modules }
    private readonly AdministrationApiClient api;
    private readonly Func<bool> allowed;
    private readonly Func<Task> refreshAccess;
    private readonly VerticalStackLayout body = new() { Spacing = 16, Padding = 20, MaximumWidthRequest = 760 };
    private readonly VerticalStackLayout results = new() { Spacing = 16 };
    private AuthorizationUserResponse[] users = [];
    private GroupDetailsResponse[] groups = [];
    private ModuleAdminResponse[] modules = [];
    private PermissionAdminResponse[] permissions = [];
    private Pane pane;
    private string searchText = string.Empty;
    private string statusFilter = "Todos";
    private bool loaded;
    private bool busy;
    private bool editing;
    private Func<bool>? requiredFieldReady;
    private Button? saveButton;

    public AdministrationPage(AdministrationApiClient api, Func<bool> allowed, Func<Task> refreshAccess,
        int initialSection = 0)
    {
        this.api = api;
        this.allowed = allowed;
        this.refreshAccess = refreshAccess;
        pane = (Pane)Math.Clamp(initialSection, 0, 2);
        BackgroundColor = Ui.Background;
        Content = new ScrollView { Content = body };
        Shell();
        body.Add(Text("Carregando cadastros…", 14, Muted));
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (loaded) return;
        loaded = true;
        await ReloadAsync();
    }

    private void Shell(bool showAdd = false)
    {
        editing = false;
        body.Clear();
        var title = pane switch { Pane.Users => "Usuários", Pane.Groups => "Grupos", _ => "Módulos" };
        var heading = BackHeading(Text(title, 24, bold: true), async () => await Navigation.PopModalAsync());
        if (!showAdd || pane == Pane.Users)
        {
            body.Add(heading);
            return;
        }
        var add = Button("+", () =>
        {
            if (pane == Pane.Groups) EditGroup(null); else EditModule(null);
        });
        add.FontSize = 24;
        add.Padding = 0;
        add.WidthRequest = 48;
        add.HeightRequest = 48;
        SemanticProperties.SetDescription(add, pane == Pane.Groups ? "Novo grupo" : "Novo módulo");
        body.Add(Row(heading, add));
    }

    private Task ReloadAsync() => RunAsync(LoadAsync, loading: true);

    private async Task LoadAsync(CancellationToken token)
    {
        var usersTask = api.UsersAsync(token);
        var groupsTask = api.GroupsAsync(token);
        var modulesTask = api.ModulesAsync(token);
        var permissionsTask = api.PermissionsAsync(token);
        await Task.WhenAll(usersTask, groupsTask, modulesTask, permissionsTask);
        if (!allowed())
        {
            HideRestrictedData();
            return;
        }
        users = await usersTask;
        groups = await groupsTask;
        modules = await modulesTask;
        permissions = await permissionsTask;
        ShowLists();
    }

    internal void HideRestrictedData()
    {
        if (allowed()) return;
        users = [];
        groups = [];
        modules = [];
        permissions = [];
        Shell();
        body.Add(Text("Acesso ao módulo Administração negado.", 14, Muted));
    }

    private void ShowLists()
    {
        Shell(showAdd: true);
        var search = new SearchBar
        {
            Placeholder = pane switch
            {
                Pane.Users => "Buscar nome, e-mail ou grupo...",
                Pane.Groups => "Buscar nome ou descrição...",
                _ => "Buscar nome, código ou descrição..."
            },
            Text = searchText,
            FontSize = 14,
            BackgroundColor = Colors.White,
            TextColor = Ink,
            PlaceholderColor = Muted
        };
        search.TextChanged += (_, e) => { searchText = e.NewTextValue ?? string.Empty; PopulateLists(); };
        body.Add(search);

        string[] statuses = pane == Pane.Users
            ? ["Todos", "Aguardando aprovação", "Negado", "Ativo", "Inativo"]
            : ["Todos", "Ativo", "Inativo"];
        Button statusButton = null!;
        statusButton = Button(statusFilter + "  ▾", async () =>
        {
            var index = await SelectionPage.ShowAsync(this, "Filtrar por status", statuses,
                Array.IndexOf(statuses, statusFilter));
            if (index is not int selected) return;
            statusFilter = statuses[selected];
            statusButton.Text = statusFilter + "  ▾";
            PopulateLists();
        }, true);
        body.Add(Stack(Text("Status", 13, Muted), statusButton));
        body.Add(results);
        PopulateLists();
    }

    private void PopulateLists()
    {
        results.Clear();
        var query = searchText.Trim();
        switch (pane)
        {
            case Pane.Users:
                var filteredUsers = users.Where(x =>
                    (statusFilter == "Todos" || UserStatusLabel(x) == statusFilter) &&
                    (query.Length == 0 || Contains(x.Name, query) || Contains(x.Email, query) || Contains(x.Group?.Name, query)))
                    .OrderByDescending(x => x.AccessDenied || x.Status == nameof(StatusUsuario.AguardandoAprovacao)).ToArray();
                foreach (var user in filteredUsers)
                    results.Add(Card(Stack(Row(Text(user.Name, 16, bold: true), Badge(UserStatusLabel(user))),
                        Text(user.Email, 13, Muted), Text(user.Group?.Name ?? "Sem grupo", 13, Muted),
                        Button("Editar acesso", () => EditUser(user), true))));
                if (filteredUsers.Length == 0) results.Add(Empty(users.Length == 0
                    ? "Nenhum usuário cadastrado." : "Nenhum usuário corresponde aos filtros."));
                break;
            case Pane.Groups:
                var filteredGroups = groups.Where(x =>
                    MatchesStatus(x.Active) &&
                    (query.Length == 0 || Contains(x.Name, query) || Contains(x.Description, query))).ToArray();
                foreach (var group in filteredGroups)
                    results.Add(Card(Stack(Row(Text(group.Name, 16, bold: true), Badge(group.Active ? "Ativo" : "Inativo")),
                        Text($"{group.Modules.Count} módulo(s) • {group.Permissions?.Count ?? 0} permissão(ões)", 13, Muted),
                        Button("Editar grupo", () => EditGroup(group), true),
                        Button("Módulos do grupo", () => EditGroupModules(group), true),
                        Button("Permissões do grupo", () => EditGroupPermissions(group), true))));
                if (filteredGroups.Length == 0) results.Add(Empty(groups.Length == 0
                    ? "Nenhum grupo cadastrado." : "Nenhum grupo corresponde aos filtros."));
                break;
            case Pane.Modules:
                var filteredModules = modules.Where(x =>
                    MatchesStatus(x.Active) &&
                    (query.Length == 0 || Contains(x.Name, query) || Contains(x.Code, query) || Contains(x.Description, query))).ToArray();
                foreach (var module in filteredModules)
                    results.Add(Card(Stack(Row(Text(module.Name, 16, bold: true), Badge(module.Active ? "Ativo" : "Inativo")),
                        Button("Editar módulo", () => EditModule(module), true))));
                if (filteredModules.Length == 0) results.Add(Empty(modules.Length == 0
                    ? "Nenhum módulo cadastrado." : "Nenhum módulo corresponde aos filtros."));
                break;
        }
    }

    private bool MatchesStatus(bool active) => statusFilter == "Todos" ||
        (active ? "Ativo" : "Inativo") == statusFilter;

    private static bool Contains(string? value, string query) =>
        value?.Contains(query, StringComparison.OrdinalIgnoreCase) == true;

    private void Editor(string title)
    {
        editing = true;
        requiredFieldReady = null;
        saveButton = null;
        body.Clear();
        body.Add(BackHeading(Text(title, 22, bold: true), async () => await LeaveEditorAsync()));
    }

    private bool confirmingExit;
    private async Task LeaveEditorAsync()
    {
        if (confirmingExit || busy) return;
        confirmingExit = true;
        try
        {
            if (await DisplayAlertAsync("Sair do formulário?", "As alterações não salvas serão perdidas.", "Descartar e sair", "Continuar editando"))
            {
                if (allowed()) ShowLists(); else HideRestrictedData();
            }
        }
        finally { confirmingExit = false; }
    }

    protected override bool OnBackButtonPressed()
    {
        if (!editing) return base.OnBackButtonPressed();
        _ = LeaveEditorAsync();
        return true;
    }

    private void EditUser(AuthorizationUserResponse user)
    {
        Editor(user.Name);
        body.Add(Text(user.Email, 13, Muted));
        if (user.AccessDenied)
        {
            body.Add(Card(Stack(Text("Pedido de acesso negado", 17, bold: true),
                Text("Esta conta não tem acesso aos módulos do LogTrack. Reabra a solicitação para permitir uma nova análise.", 14, Muted))));
            body.Add(Button("Reabrir solicitação", async () =>
            {
                if (!await ConfirmationPage.ShowAsync(this, "Reabrir solicitação",
                    $"Deseja reabrir a solicitação de {user.Name} ({user.Email})? O acesso continuará pendente até a aprovação.",
                    "Reabrir solicitação", "↺", "A conta voltará a aguardar aprovação.")) return;
                await RunAsync(async token => { await api.ReopenAccessAsync(user.Id, token); }, reloadAfterSave: true);
            }));
            return;
        }
        var validGroups = groups.Where(x => x.Active || x.Id == user.Group?.Id).ToArray();
        var group = new Picker { ItemsSource = new[] { "Sem grupo" }.Concat(validGroups.Select(x => x.Name + (x.Active ? "" : " (inativo)"))).ToArray(),
            SelectedIndex = Array.FindIndex(validGroups, x => x.Id == user.Group?.Id) + 1 };
        var values = new[] { nameof(StatusUsuario.Ativo), nameof(StatusUsuario.Inativo) };
        var status = new Picker { ItemsSource = values.Select(StatusLabel).ToArray(),
            SelectedIndex = Array.IndexOf(values, user.Status) };
        requiredFieldReady = () => status.SelectedIndex >= 0;
        AddSelect("Situação (obrigatória)", status);
        AddSelect("Grupo de usuário", group);
        Save(async token =>
        {
            if (status.SelectedIndex < 0) throw new ArgumentException("Selecione Ativo ou Inativo para salvar o acesso.");
            var groupId = group.SelectedIndex > 0 ? validGroups[group.SelectedIndex - 1].Id : (int?)null;
            await api.SaveAccessAsync(user.Id, new(values[status.SelectedIndex], groupId), token);
        });
        body.Add(Button("Negar acesso", async () =>
        {
            if (!await ConfirmationPage.ShowAsync(this, "Negar acesso",
                $"Deseja negar o acesso de {user.Name} ({user.Email})? A conta perderá imediatamente o acesso aos módulos, inclusive em sessões abertas.",
                "Negar acesso", "×", "A solicitação poderá ser reaberta por um administrador.")) return;
            await RunAsync(async token => { await api.DenyAccessAsync(user.Id, token); }, reloadAfterSave: true);
        }, true));
    }

    private void EditGroup(GroupDetailsResponse? group)
    {
        Editor(group is null ? "Novo grupo" : "Editar grupo");
        var name = EntryFor("Nome", group?.Name, 120);
        var description = EntryFor("Descrição (opcional)", group?.Description, 500);
        var active = ActiveField(group?.Active ?? true);
        Save(async token => { await api.SaveGroupAsync(group?.Id, new(Required(name), description.Text?.Trim(), active.IsToggled), token); });
    }

    private void EditGroupModules(GroupDetailsResponse group)
    {
        Editor($"Módulos de {group.Name}");
        var selected = group.Modules.Select(x => x.Id).ToHashSet();
        var choices = modules.Select(module =>
        {
            var checkbox = new CheckBox { IsChecked = selected.Contains(module.Id) };
            SemanticProperties.SetDescription(checkbox, module.Name);
            body.Add(Row(Text(module.Name + (module.Active ? "" : " (inativo)"), 14), checkbox));
            return (module.Id, Check: checkbox);
        }).ToArray();
        Save(async token =>
        {
            var ids = choices.Where(x => x.Check.IsChecked).Select(x => x.Id).ToArray();
            await api.SaveGroupModulesAsync(group.Id, new(ids), token);
        });
    }

    private void EditGroupPermissions(GroupDetailsResponse group)
    {
        Editor($"Permissões de {group.Name}");
        var selected = (group.Permissions ?? []).Select(x => x.Id).ToHashSet();
        var choices = permissions.Select(permission =>
        {
            var checkbox = new CheckBox { IsChecked = selected.Contains(permission.Id) };
            SemanticProperties.SetDescription(checkbox, permission.Name);
            body.Add(Row(Text(permission.Name + (permission.Active ? "" : " (inativa)"), 14), checkbox));
            return (permission.Id, Check: checkbox);
        }).ToArray();
        Save(async token =>
        {
            await api.SaveGroupPermissionsAsync(group.Id,
                new(choices.Where(x => x.Check.IsChecked).Select(x => x.Id).ToArray()), token);
        });
    }

    private void EditModule(ModuleAdminResponse? module)
    {
        Editor(module is null ? "Novo módulo" : "Editar módulo");
        var name = EntryFor("Nome", module?.Name, 120);
        var description = EntryFor("Descrição (opcional)", module?.Description, 500);
        var active = ActiveField(module?.Active ?? true);
        Save(async token =>
        {
            var title = Required(name);
            var code = module?.Code ?? System.Text.RegularExpressions.Regex.Replace(
                string.Concat(title.Normalize(System.Text.NormalizationForm.FormD).Where(c => System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark)).ToUpperInvariant(),
                "[^A-Z0-9]+", "_").Trim('_');
            if (code.Length == 0) throw new ArgumentException("O nome precisa conter letras ou números.");
            await api.SaveModuleAsync(module?.Id, new(code, title, description.Text?.Trim(), active.IsToggled), token);
        });
    }

    private void AddSelect(string label, Picker selection)
    {
        var options = selection.ItemsSource.Cast<string>().ToArray();
        var button = Button("", async () =>
        {
            var index = await SelectionPage.ShowAsync(this, label, options, selection.SelectedIndex);
            if (index is int chosen) selection.SelectedIndex = chosen;
        }, true);
        void Update()
        {
            button.Text = (selection.SelectedItem?.ToString() ?? "Selecione uma opção") + "  ▾";
            button.BorderColor = selection.SelectedIndex < 0 ? Red : Line;
            UpdateSaveButton();
        }
        selection.SelectedIndexChanged += (_, _) => Update();
        Update();
        body.Add(Stack(Text(label, 14, bold: true), button));
    }

    private Entry EntryFor(string label, string? value, int maxLength)
    {
        var entry = new Entry { Text = value, MaxLength = maxLength, TextColor = Ink };
        if (label == "Nome")
        {
            label = "Nome (obrigatório)";
            requiredFieldReady = () => !string.IsNullOrWhiteSpace(entry.Text);
            entry.Placeholder = "Informe o nome";
            entry.TextChanged += (_, _) => UpdateSaveButton();
        }
        body.Add(Field(label, entry));
        return entry;
    }

    private Switch ActiveField(bool value)
    {
        var active = new Switch { IsToggled = value };
        SemanticProperties.SetDescription(active, "Ativo");
        body.Add(Row(Text("Ativo", 14), active));
        return active;
    }

    private static View Field(string label, View input)
    {
        SemanticProperties.SetDescription(input, label);
        return Stack(Text(label, 14, bold: true), Card(input));
    }

    private static string Required(Entry input) =>
        string.IsNullOrWhiteSpace(input.Text) ? throw new ArgumentException("Preencha os campos obrigatórios.") : input.Text.Trim();

    private void UpdateSaveButton()
    {
        if (saveButton is not null) saveButton.IsEnabled = requiredFieldReady?.Invoke() ?? true;
    }

    private void Save(Func<CancellationToken, Task> save)
    {
        saveButton = Button("Salvar", async () => await RunAsync(save, reloadAfterSave: true));
        UpdateSaveButton();
        body.Add(saveButton);
    }

    private async Task RunAsync(Func<CancellationToken, Task> action, bool loading = false, bool reloadAfterSave = false)
    {
        if (busy) return;
        busy = true;
        body.IsEnabled = false;
        var saved = false;
        try
        {
            if (!allowed()) throw new ArgumentException("Acesso ao módulo Administração negado.");
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await action(timeout.Token);
            saved = reloadAfterSave;
            if (saved)
            {
                await refreshAccess();
                if (!allowed())
                {
                    await Navigation.PopModalAsync();
                    return;
                }
            }
            if (reloadAfterSave && allowed())
            {
                using var reloadTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                await LoadAsync(reloadTimeout.Token);
                await DisplayAlertAsync("Salvo", "A alteração foi confirmada pelo servidor.", "OK");
            }
        }
        catch (Exception ex) when (ex is ArgumentException or HttpRequestException or OperationCanceledException or JsonException)
        {
            var message = ex is ArgumentException || ex is HttpRequestException { StatusCode: not null }
                ? ex.Message : "Não foi possível consultar a API. Confira a conexão e tente novamente.";
            await DisplayAlertAsync("Administração", saved ? "Alteração salva. Toque em Tentar novamente para carregar os dados atuais." : message, "OK");
            if (saved || loading || ex is HttpRequestException { StatusCode: System.Net.HttpStatusCode.Forbidden or System.Net.HttpStatusCode.Unauthorized })
            {
                Shell();
                body.Add(Button("Tentar novamente", async () => await ReloadAsync(), true));
            }
        }
        finally { body.IsEnabled = true; busy = false; }
    }

    private static string UserStatusLabel(AuthorizationUserResponse user) =>
        user.AccessDenied ? "Negado" : StatusLabel(user.Status);

    private static string StatusLabel(string status) => status == nameof(StatusUsuario.AguardandoAprovacao) ? "Aguardando aprovação" : status;
}
