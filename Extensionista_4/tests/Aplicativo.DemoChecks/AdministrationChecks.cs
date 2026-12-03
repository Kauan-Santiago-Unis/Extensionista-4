using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Aplicativo.Mobile.Services;
using Aplicativo.Mobile.Services.Api;

internal static class AdministrationChecks
{
    public static async Task RunAsync(Action<bool, string> check)
    {
        var admin = new AccountAccess("Ativo", ["ADMINISTRACAO", "DASHBOARD", "FINANCEIRO", "FROTA", "VIAGENS"]);
        var fleet = new AccountAccess("Ativo", ["DASHBOARD", "FROTA", "ROTAS", "MANUTENCAO", "VIAGENS"]);
        var finance = new AccountAccess("Ativo", ["DASHBOARD", "FINANCEIRO", "CATEGORIAS_FINANCEIRAS", "FORMAS_PAGAMENTO"]);
        var driver = new AccountAccess("Ativo", ["viagens"]);
        var pending = new AccountAccess("AguardandoAprovacao", ["ADMINISTRACAO", "FINANCEIRO", "VIAGENS"]);
        var inactive = new AccountAccess("Inativo", ["ADMINISTRACAO", "VIAGENS"]);
        check(admin.Can("admin") && admin.StartTab == 0 && admin.CanOpenTab(1) && admin.CanOpenTab(4) && admin.CanOpenTab(6),
            "Administrator navigation follows the granted modules");
        check(fleet.StartTab == 0 && fleet.Can("logistics") && fleet.CanOpenTab(1) && fleet.CanOpenTab(6) &&
            !fleet.Can("finance") && !fleet.CanOpenTab(4) && !fleet.Can("admin"),
            "Fleet manager sees logistics and trips without cash flow or administration");
        check(finance.StartTab == 0 && finance.CanOpenTab(4) && finance.CanOpenTab(8) && finance.CanOpenTab(9) &&
            !finance.CanOpenTab(1) && !finance.CanOpenTab(6) && !finance.Can("admin"),
            "Finance navigation excludes fleet, trips and administration");
        check(driver.StartTab == 6 && driver.CanOpenTab(6) && !driver.CanOpenTab(0) && !driver.CanOpenTab(4) &&
            !driver.CanOpenTab(1) && !driver.Can("admin"), "Driver opens directly in trips without dashboard or finance");
        check(!pending.CanOpenTab(6) && !pending.Can("admin") && !inactive.Can("admin"),
            "Pending and inactive users cannot open active modules even with cached grants");

        if (Environment.GetEnvironmentVariable("LOGTRACK_ADMIN_TEST_URL") is not { } url)
            return;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var baseUri) || !baseUri.IsLoopback)
            throw new InvalidOperationException("Os testes de administração exigem uma API local.");

        using var adminHttp = Client(baseUri, "LOGTRACK_ADMIN_TEST_TOKEN");
        using var fleetHttp = Client(baseUri, "LOGTRACK_VEHICLE_TEST_TOKEN");
        using var financeHttp = Client(baseUri, "LOGTRACK_CATALOG_TEST_TOKEN");
        using var driverHttp = Client(baseUri, "LOGTRACK_TRIP_DRIVER_TEST_TOKEN");
        using var pendingHttp = Client(baseUri, "LOGTRACK_ADMIN_PENDING_TOKEN");
        using var anonymous = new HttpClient { BaseAddress = baseUri };
        var token = CancellationToken.None;
        var api = new AdministrationApiClient(adminHttp.SendAsync);
        var pendingId = Guid.Parse(Environment.GetEnvironmentVariable("LOGTRACK_ADMIN_PENDING_ID")!);
        var users = await api.UsersAsync(token);
        check(users.Single(x => x.Id == pendingId) is { Status: "AguardandoAprovacao", Group: null } &&
            await GetStatus(anonymous, "api/authorization/users") == HttpStatusCode.Unauthorized,
            "Administrator can see the pending user and unauthenticated access is denied");
        check(await GetStatus(fleetHttp, "api/veiculos") == HttpStatusCode.OK &&
            await GetStatus(fleetHttp, "api/movimentacoes") == HttpStatusCode.Forbidden &&
            await GetStatus(fleetHttp, "api/authorization/users") == HttpStatusCode.Forbidden,
            "API permits fleet functions and blocks financial and administrative access for the fleet manager");
        check(await GetStatus(financeHttp, "api/movimentacoes") == HttpStatusCode.OK &&
            await GetStatus(financeHttp, "api/veiculos") == HttpStatusCode.Forbidden &&
            await GetStatus(financeHttp, "api/authorization/groups") == HttpStatusCode.Forbidden,
            "API permits finance and blocks fleet and administrative access for the finance account");
        check(await GetStatus(driverHttp, "api/viagens") == HttpStatusCode.OK &&
            await GetStatus(driverHttp, "api/movimentacoes") == HttpStatusCode.Forbidden &&
            await GetStatus(driverHttp, "api/authorization/modules") == HttpStatusCode.Forbidden,
            "API permits driver trips only within the granted operational module");

        var module = await api.SaveModuleAsync(null, new(" admin_test ", "Teste de módulo", null), token);
        var editedModule = await api.SaveModuleAsync(module.Id, new(module.Code, "Teste de módulo editado", "Descrição", false), token);
        check(module.Code == "ADMIN_TEST" && !editedModule.Active && editedModule.Name == "Teste de módulo editado" &&
            (await api.ModulesAsync(token)).Any(x => x == editedModule), "The mobile client creates and edits a module with its active status");

        var trips = (await api.ModulesAsync(token)).Single(x => x.Code == "VIAGENS");
        var group = await api.SaveGroupAsync(null, new("Equipe teste", null), token);
        await api.SaveGroupModulesAsync(group.Id, new([trips.Id, module.Id]), token);
        await api.SaveGroupModulesAsync(group.Id, new([trips.Id, module.Id]), token);
        var renamed = await api.SaveGroupAsync(group.Id, new("Equipe teste editada", "Descrição", true), token);
        var changed = await api.SaveGroupModulesAsync(group.Id, new([trips.Id]), token);
        check(renamed.Modules.Count == 2 && changed.Modules.Select(x => x.Id).SequenceEqual([trips.Id]),
            "Group editing preserves membership, repeated assignment is safe, and removing a module is reflected");

        var approved = await api.SaveAccessAsync(pendingId, new("Ativo", group.Id), token);
        var profile = await pendingHttp.GetFromJsonAsync<Profile>("api/auth/me", token);
        check(approved is { Status: "Ativo", Group: not null } && approved.Group.Id == group.Id &&
            profile is { Status: "Ativo" } && new AccountAccess(profile.Status, profile.Modules.Select(x => x.Code)).StartTab == 6 &&
            await GetStatus(pendingHttp, "api/viagens") == HttpStatusCode.OK &&
            await GetStatus(pendingHttp, "api/authorization/users") == HttpStatusCode.Forbidden,
            "Approval and assignment take effect on the pending account's existing session");

        await api.SaveGroupAsync(group.Id, new(renamed.Name, renamed.Description, false), token);
        profile = await pendingHttp.GetFromJsonAsync<Profile>("api/auth/me", token);
        check(profile?.Modules.Count == 0 && await GetStatus(pendingHttp, "api/viagens") == HttpStatusCode.Forbidden,
            "Group deactivation removes session grants and immediately blocks the API");
        await api.SaveAccessAsync(pendingId, new("Inativo", group.Id), token);
        check(await GetStatus(pendingHttp, "api/auth/me") == HttpStatusCode.Forbidden,
            "User deactivation blocks session refresh");
    }

    private static HttpClient Client(Uri uri, string tokenVariable)
    {
        var http = new HttpClient { BaseAddress = uri };
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            Environment.GetEnvironmentVariable(tokenVariable) ?? throw new InvalidOperationException("Token local ausente."));
        return http;
    }

    private static async Task<HttpStatusCode> GetStatus(HttpClient client, string path)
    {
        using var response = await client.GetAsync(path);
        return response.StatusCode;
    }

    private sealed record Profile(string Status, IReadOnlyList<Module> Modules);
    private sealed record Module(string Code);
}
