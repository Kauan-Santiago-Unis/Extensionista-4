using System.Net;
using System.Net.Http.Headers;
using Aplicativo.Core.Application.DTO;
using Aplicativo.Core.Models;
using Aplicativo.Mobile.Data.Local;
using Aplicativo.Mobile.Services.Api;
using Aplicativo.Mobile.Services.Sync;

internal static class CatalogChecks
{
    public static async Task RunAsync(Action<bool, string> check)
    {
        var database = new LocalDatabase(Path.Combine(FileSystem.AppDataDirectory, "catalog-checks.db3"));
        var userId = Guid.NewGuid();
        var account = FleetStore.ForAccount(database, userId);
        await account.LoadAsync();
        var category = new FinancialCategory(Guid.NewGuid(), "Categoria local", "Saída");
        await account.CommitAsync(data =>
        {
            data.Categories.Add(category);
            data.PaymentMethods.Add("Pagamento local");
        }, "legacy-catalog");
        await account.InitializeCatalogAsync();
        var payment = account.PaymentCatalog.Single();
        await account.InitializeCatalogAsync();
        check((await account.CatalogPendingAsync()).Count == 2 && payment.Nome == "Pagamento local",
            "Legacy account catalogs enter the typed outbox once");

        var name = "Categoria offline " + userId.ToString("N");
        category = category with { Title = name, Active = false };
        await account.SaveCategoryAsync(category, create: false);
        payment = payment with { Nome = "Pagamento offline " + userId.ToString("N"), Ativo = false };
        await account.SavePaymentAsync(payment, create: false);

        account = FleetStore.ForAccount(database, userId);
        await account.LoadAsync();
        var pending = await account.CatalogPendingAsync();
        check(pending.Count == 2 && account.Data.Categories.Single() == category &&
            account.PaymentCatalog.Single() == payment && account.Data.PaymentMethods.Count == 0,
            "Offline edits and status survive reopening SQLite and coalesce per item");

        var other = FleetStore.ForAccount(database, Guid.NewGuid());
        await other.LoadAsync();
        await other.InitializeCatalogAsync();
        check(other.Data.Categories.Count == 0 && other.PaymentCatalog.Count == 0 &&
            (await other.CatalogPendingAsync()).Count == 0, "Offline catalogs are scoped by account");

        using var demoToken = new CancellationTokenSource();
        var calls = 0;
        var unavailable = new CatalogApiClient((_, _) =>
        {
            calls++;
            throw new HttpRequestException("Offline");
        });
        var offlineSync = new CatalogSynchronizer(new OutboxProcessor(database), unavailable);
        var demo = new Aplicativo.Mobile.Services.DemoStore(database);
        await demo.LoadAsync();
        await offlineSync.RunAsync(demo, true, true, demoToken.Token);
        check(calls == 0 && demo.Data.Categories.Count > 0, "Demo catalog never calls the API");
        await offlineSync.RunAsync(account, true, false, demoToken.Token);
        pending = await account.CatalogPendingAsync();
        check(pending.Count == 2 && pending.Single(x => x.Kind.StartsWith(FleetStore.CategoryPrefix)).Attempts == 1 &&
            pending.Single(x => x.Kind.StartsWith(FleetStore.PaymentPrefix)).Attempts == 0 &&
            account.Data.Categories.Single() == category && account.PaymentCatalog.Single() == payment,
            "Offline network errors keep the cache and only allowed catalog operations are attempted");

        if (Environment.GetEnvironmentVariable("LOGTRACK_CATALOG_TEST_URL") is not { } url)
            return;

        if (!Uri.TryCreate(url, UriKind.Absolute, out var endpoint) || !endpoint.IsLoopback)
            throw new InvalidOperationException("Os testes de integração do catálogo exigem uma API local.");

        await RunIntegrationAsync(check, database, account, other, category, payment, endpoint);
    }

    private static async Task RunIntegrationAsync(Action<bool, string> check, LocalDatabase database,
        FleetStore account, FleetStore other, FinancialCategory category, FormaPagamentoDto payment, Uri endpoint)
    {
        using var client = new HttpClient { BaseAddress = endpoint };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            Environment.GetEnvironmentVariable("LOGTRACK_CATALOG_TEST_TOKEN") ?? throw new InvalidOperationException("Token local ausente."));
        var droppedCreateResponse = false;
        var api = new CatalogApiClient(async (request, token) =>
        {
            var response = await client.SendAsync(request, token);
            if (!droppedCreateResponse && request.Method == HttpMethod.Post &&
                request.RequestUri!.AbsolutePath == "/api/categorias" && response.IsSuccessStatusCode)
            {
                droppedCreateResponse = true;
                response.Dispose();
                throw new HttpRequestException("Resposta da criação perdida após a gravação");
            }
            return response;
        });
        var sync = new CatalogSynchronizer(new OutboxProcessor(database), api);
        var token = CancellationToken.None;
        await RetryNowAsync(database, account);
        await sync.RunAsync(account, true, true, token);
        var remote = (await api.GetCategoriesAsync(token))!;
        check(droppedCreateResponse && remote.Count(x => x.Id == category.Id) == 1 &&
            (await account.CatalogPendingAsync()).Single().Kind == FleetStore.CategoryPrefix + category.Id &&
            account.Data.Categories.Single(x => x.Id == category.Id) == category &&
            !account.PaymentCatalog.Single(x => x.Id == payment.Id).Ativo,
            "Lost acknowledgement keeps the local edit visible while the independent payment syncs");

        // Reopen the actual SQLite file before resuming the pending request.
        var reopened = FleetStore.ForAccount(new LocalDatabase(database.DatabasePath), Guid.Parse(account.Scope["user:".Length..]));
        await reopened.LoadAsync();
        await RetryNowAsync(database, reopened);
        await sync.RunAsync(reopened, true, true, token);
        remote = (await api.GetCategoriesAsync(token))!;
        check(remote.Count(x => x.Id == category.Id) == 1 && !remote.Single(x => x.Id == category.Id).Ativo &&
            (await reopened.CatalogPendingAsync()).Count == 0,
            "Network retry reuses the client ID, completes the status change and removes one acknowledged operation");

        var conflict = category with { Id = Guid.NewGuid(), Active = true };
        await other.SaveCategoryAsync(conflict, create: true);
        var independent = payment with { Id = Guid.NewGuid(), Nome = payment.Nome + " adicional", Ativo = true };
        await other.SavePaymentAsync(independent, create: true);
        await other.CommitAsync(data => data.CompanyName = "Apenas local", "company");
        await sync.RunAsync(other, true, true, token);
        check((await other.CatalogPendingAsync()).Single().LastError?.Contains("Conflito") == true &&
            other.Data.Categories.Any(x => x == conflict) && (await api.GetPaymentsAsync(token))!.Any(x => x == independent),
            "Server conflicts retain the local draft and do not block independent operations");

        conflict = conflict with { Title = conflict.Title + " corrigida" };
        await other.SaveCategoryAsync(conflict, create: false);
        await other.SavePaymentAsync(independent with { Nome = independent.Nome + " revisado", Ativo = false }, create: false);
        await sync.RunAsync(other, true, true, token);
        check((await other.CatalogPendingAsync()).Count == 0 &&
            (await database.PendingAsync(other.Scope)).Single().Kind == "company",
            "Corrected draft syncs and outbox keeps operations from other modules");

        var update = reopened.PaymentCatalog.Single(x => x.Id == payment.Id) with { Ativo = true };
        await reopened.SavePaymentAsync(update, create: false);
        await sync.RunAsync(reopened, true, true, token);
        check(reopened.Data.Categories.Any(x => x == conflict) &&
            reopened.PaymentCatalog.Single(x => x.Id == independent.Id).Nome.EndsWith(" revisado", StringComparison.Ordinal) &&
            !reopened.PaymentCatalog.Single(x => x.Id == independent.Id).Ativo &&
            reopened.Data.PaymentMethods.Contains(update.Nome) && !reopened.Data.PaymentMethods.Contains(independent.Nome),
            "Remote changes populate another account cache and only active payment methods appear in pickers");
    }

    private static async Task RetryNowAsync(LocalDatabase database, FleetStore store)
    {
        var connection = await database.GetConnectionAsync();
        foreach (var operation in await store.CatalogPendingAsync())
        {
            operation.NextAttemptUtc = DateTime.UtcNow.AddSeconds(-1);
            await connection.UpdateAsync(operation);
        }
    }
}
