using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Aplicativo.Core.Application.DTO;
using Aplicativo.Core.Models;
using Aplicativo.Mobile.Data.Local;
using Aplicativo.Mobile.Services;
using Aplicativo.Mobile.Services.Api;
using Aplicativo.Mobile.Services.Sync;

internal static class WorkspaceReadChecks
{
    public static async Task RunAsync(Action<bool, string> check)
    {
        var path = Path.Combine(FileSystem.AppDataDirectory, "workspace-read-checks.db3");
        var database = new LocalDatabase(path);
        var accountId = Guid.NewGuid();
        var store = FleetStore.ForAccount(database, accountId);
        await store.LoadAsync();
        var token = CancellationToken.None;
        var firstDay = new DateOnly(2026, 10, 1);
        var lastDay = firstDay.AddMonths(1).AddDays(-1);
        var started = firstDay.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var trips = Enumerable.Range(0, MovementApiClient.PageSize + 1)
            .Select(i => new ViagemFinanceiraDto(Guid.NewGuid(), "ABC-1D23", "Campinas", "Santos", started.AddMinutes(-i)))
            .ToArray();
        var requestedPaths = new List<string>();
        var financeApi = new MovementApiClient((request, _) =>
        {
            var path = request.RequestUri!.OriginalString;
            requestedPaths.Add(path);
            var items = path.Contains("pagina=1&", StringComparison.Ordinal)
                ? trips[..MovementApiClient.PageSize]
                : trips[(MovementApiClient.PageSize - 1)..];
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(items) });
        });
        var tripsChanged = await WorkspaceReadSynchronizer.FinanceTripsAsync(store, financeApi, token);
        check(tripsChanged && store.FinancialTrips!.SequenceEqual(trips) && store.Data.Trips.Count == 0 &&
            requestedPaths.SequenceEqual(["api/movimentacoes/viagens?pagina=1&tamanho=100",
                "api/movimentacoes/viagens?pagina=2&tamanho=100"]),
            "Finance trip options use the authorized paginated catalog without duplicating or adding operational trips");

        var incompleteApi = new MovementApiClient((request, _) =>
        {
            if (request.RequestUri!.OriginalString.Contains("pagina=2&", StringComparison.Ordinal))
                throw new HttpRequestException("Offline");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(trips[..MovementApiClient.PageSize].Select(x => x with { Destino = "Alterado" }))
            });
        });
        check(!await WorkspaceReadSynchronizer.FinanceTripsAsync(store, incompleteApi, token) &&
            store.FinancialTrips!.SequenceEqual(trips),
            "A finance trip download interrupted on a later page preserves the last complete snapshot");

        var route = new RotaMaiorCustoDto(Guid.NewGuid(), "Campinas → Santos", 430m);
        var completed = new IndicadorViagemDto(trips[0].Id, route.RotaId, route.Rota, trips[0].Placa,
            started.AddHours(5), 100, 70m, 4.3m, 5m);
        var report = new IndicadoresLogisticosDto(firstDay, lastDay, 1, 2, 5m, [completed],
            [new(route.Rota, 70m)], [new(completed.Placa, 4.3m)], route);
        var dashboardApi = new LogisticsDashboardApiClient((request, _) =>
        {
            var path = request.RequestUri!.OriginalString;
            requestedPaths.Add(path);
            var result = path.EndsWith("fim=2026-10-31", StringComparison.Ordinal) ? report :
                new IndicadoresLogisticosDto(firstDay, firstDay, 0, 2, null, [], [], [], null);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(result) });
        });
        var savedReport = await WorkspaceReadSynchronizer.LogisticsAsync(store, dashboardApi, firstDay, lastDay, token);
        var savedEmptyPeriod = await WorkspaceReadSynchronizer.LogisticsAsync(store, dashboardApi, firstDay, firstDay, token);
        check(savedReport && savedEmptyPeriod && !await WorkspaceReadSynchronizer.LogisticsAsync(store, dashboardApi, firstDay, lastDay, token) &&
            requestedPaths.Contains("api/dashboard/logistica?inicio=2026-10-01&fim=2026-10-31") &&
            (await database.PendingAsync(store.Scope)).Count == 0,
            "Logistics loads the selected period, saves empty periods and avoids outbox entries or redundant writes");

        var reopened = FleetStore.ForAccount(new LocalDatabase(path), accountId);
        await reopened.LoadAsync();
        var other = FleetStore.ForAccount(database, Guid.NewGuid());
        await other.LoadAsync();
        var offlineDashboard = new LogisticsDashboardApiClient((_, _) => throw new HttpRequestException("Offline"));
        var kept = reopened.CachedLogistics(firstDay, lastDay);
        check(!await WorkspaceReadSynchronizer.LogisticsAsync(reopened, offlineDashboard, firstDay, lastDay, token) &&
            kept?.RotaMaiorCusto == route && kept.Viagens.SequenceEqual([completed]) &&
            reopened.CachedLogistics(firstDay, firstDay) is { ViagensConcluidas: 0, RotaMaiorCusto: null } &&
            reopened.FinancialTrips!.SequenceEqual(trips) && other.FinancialTrips is null &&
            other.CachedLogistics(firstDay, lastDay) is null,
            "SQLite restores both read models offline, by account and exact period");

        var tripId = reopened.FinancialTrips![0].Id;
        await reopened.SaveMovementAsync(new Transaction("Frete offline", "Frete", 80, started)
        {
            TripId = tripId, CategoryId = Guid.NewGuid(), PaymentMethodId = Guid.NewGuid()
        }, create: true);
        var queued = (await database.PendingAsync(reopened.Scope)).Single();
        check(JsonSerializer.Deserialize<MovementWrite>(queued.Payload)?.Fields.ViagemId == tripId,
            "An offline financial movement queues the ID of the selected cached trip for synchronization");

        var demo = new DemoStore(database);
        check(!await WorkspaceReadSynchronizer.FinanceTripsAsync(demo, financeApi, token) &&
            !await WorkspaceReadSynchronizer.LogisticsAsync(demo, dashboardApi, firstDay, lastDay, token) &&
            demo.FinancialTrips is null && demo.CachedLogistics(firstDay, lastDay) is null,
            "Demo mode never uses the authenticated read caches");
    }
}
