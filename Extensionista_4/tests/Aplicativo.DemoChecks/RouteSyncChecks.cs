using System.Net.Http.Headers;
using Aplicativo.Core.Application.Command;
using Aplicativo.Core.Models;
using Aplicativo.Mobile.Data.Local;
using Aplicativo.Mobile.Services;
using Aplicativo.Mobile.Services.Api;
using Aplicativo.Mobile.Services.Sync;

internal static class RouteSyncChecks
{
    public static async Task RunAsync(Action<bool, string> check)
    {
        var database = new LocalDatabase(Path.Combine(FileSystem.AppDataDirectory, "route-sync-checks.db3"));
        var user = Guid.NewGuid();
        var store = FleetStore.ForAccount(database, user);
        await store.LoadAsync();
        var legacy = new RoutePlan(Guid.NewGuid(), "Origem local antiga", "Destino local antigo", 123);
        await store.CommitAsync(data => data.Routes.Add(legacy), "route");
        var draft = new RoutePlan(Guid.NewGuid(), "  Coração   de  Jesus / MG  ", $"Destino offline {user:N}", 214.875m);

        foreach (var invalid in new[]
        {
            draft with { Destination = "coracao DE jesus/ MG" },
            draft with { EstimatedKm = 0 },
            draft with { EstimatedKm = -1 },
            draft with { EstimatedKm = 1.2345m }
        })
        {
            try
            {
                await store.SaveRouteAsync(invalid, create: true);
                throw new InvalidOperationException("O trajeto inválido deveria ter sido recusado.");
            }
            catch (ArgumentException)
            {
                check(store.Data.Routes.Single() == legacy &&
                    (await database.PendingAsync(store.Scope)).All(x => !RouteSynchronizer.IsRouteOperation(x)),
                    "Invalid or equivalent places and invalid distance do not modify the SQLite route or outbox");
            }
        }

        var connection = await database.GetConnectionAsync();
        await connection.ExecuteAsync("""
            CREATE TRIGGER reject_route_queue BEFORE INSERT ON PendingSyncOperations
            WHEN NEW.Kind LIKE 'fleet:route:%' BEGIN SELECT RAISE(ABORT, 'simulated outbox failure'); END
            """);
        try
        {
            await store.SaveRouteAsync(draft, create: true);
            throw new InvalidOperationException("A gravação deveria ter sido abortada.");
        }
        catch (IOException)
        {
            var reopened = FleetStore.ForAccount(database, user);
            await reopened.LoadAsync();
            check(reopened.Data.Routes.Single() == legacy && store.Data.Routes.Single() == legacy,
                "A failed outbox insert rolls back the route in memory and SQLite");
        }
        finally { await connection.ExecuteAsync("DROP TRIGGER reject_route_queue"); }

        await store.SaveRouteAsync(draft, create: true);
        var localTrip = new Trip(Guid.NewGuid(), "QZX-2A46", draft.Id, user.ToString(), 100, DateTime.Today);
        await store.CommitAsync(data => data.Trips.Add(localTrip), "trip");
        var calls = 0;
        var offline = new RouteApiClient((_, _) => { calls++; throw new HttpRequestException("Offline"); });
        var outbox = new OutboxProcessor(database);
        var token = CancellationToken.None;
        var offlineSync = new RouteSynchronizer(outbox, offline);
        var demo = new DemoStore(database);
        await demo.LoadAsync();
        await offlineSync.RunAsync(demo, token);
        check(calls == 0, "Demo mode never sends or downloads routes");
        await offlineSync.RunAsync(store, token);
        store = FleetStore.ForAccount(new LocalDatabase(database.DatabasePath), user);
        await store.LoadAsync();
        var queued = (await database.PendingAsync(store.Scope)).Single(RouteSynchronizer.IsRouteOperation);
        check(queued.Attempts == 1 && store.Data.Routes.Single(x => x.Id == draft.Id).Origin == "Coração de Jesus/MG" &&
            store.Data.Routes.Single(x => x.Id == draft.Id).EstimatedKm == 214.875m && store.Data.Trips.Single().RouteId == draft.Id,
            "Offline route, decimal distance, trip link and retry state survive reopening SQLite");

        if (Environment.GetEnvironmentVariable("LOGTRACK_CATALOG_TEST_URL") is not { } url)
            return;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var endpoint) || !endpoint.IsLoopback)
            throw new InvalidOperationException("Os testes de rotas exigem uma API local.");

        using var http = new HttpClient { BaseAddress = endpoint };
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            Environment.GetEnvironmentVariable("LOGTRACK_ROUTE_TEST_TOKEN") ?? throw new InvalidOperationException("Token local ausente."));
        var lost = false;
        var client = new RouteApiClient(async (request, ct) =>
        {
            var response = await http.SendAsync(request, ct);
            if (!lost && request.Method == HttpMethod.Post && response.IsSuccessStatusCode)
            {
                lost = true;
                response.Dispose();
                throw new HttpRequestException("Resposta perdida após a gravação");
            }
            return response;
        });
        var api = new RouteApiClient(http.SendAsync);
        var sync = new RouteSynchronizer(outbox, client);
        queued.NextAttemptUtc = DateTime.UtcNow.AddSeconds(-1);
        await connection.UpdateAsync(queued);
        await sync.RunAsync(store, token);
        var committed = await api.GetAsync(draft.Id, token);
        check(lost && committed.Item?.DistanciaEstimadaKm == draft.EstimatedKm &&
            (await database.PendingAsync(store.Scope)).Count(RouteSynchronizer.IsRouteOperation) == 1 &&
            store.Data.Routes.Count(x => x.Id == draft.Id) == 1,
            "A lost acknowledgement leaves the original route queued without duplicating the SQLite record");

        store = FleetStore.ForAccount(new LocalDatabase(database.DatabasePath), user);
        await store.LoadAsync();
        var edit = store.Data.Routes.Single(x => x.Id == draft.Id) with { EstimatedKm = 220.125m };
        await store.SaveRouteAsync(edit, create: false);
        await sync.RunAsync(store, token);
        var confirmed = await api.GetAsync(draft.Id, token);
        check(confirmed.Item?.DistanciaEstimadaKm == 220.125m &&
            (await database.PendingAsync(store.Scope)).All(x => !RouteSynchronizer.IsRouteOperation(x)) &&
            store.Data.Routes.Single(x => x.Id == draft.Id) == edit && store.Data.Trips.Single().RouteId == draft.Id &&
            store.Data.Routes.Contains(legacy) && (await api.GetAsync(legacy.Id, token)).Status == 404,
            "Retry after restart corrects the original route, preserves its trip ID and leaves unedited legacy records local");

        var concurrent = new SalvarRotaCommand($"Origem concorrente {user:N}", "Destino concorrente", 150.125m, Guid.NewGuid());
        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => api.CreateAsync(concurrent, token)));
        var duplicate = await api.CreateAsync(concurrent, token);
        var badPlace = await api.CreateAsync(new("São Paulo / SP", "sao paulo/sp", 1, Guid.NewGuid()), token);
        var badDistance = await api.CreateAsync(concurrent with { Id = Guid.NewGuid(), DistanciaEstimadaKm = -5 }, token);
        check(responses.All(x => x.Status == 201 && x.Item?.Id == concurrent.Id) &&
            duplicate.Item?.Id == concurrent.Id && badPlace.Status == 400 && badDistance.Status == 400,
            "Eight concurrent sends share the same route ID and the API rejects equivalent places and negative distance");

        var other = FleetStore.ForAccount(database, Guid.NewGuid());
        await other.LoadAsync();
        await new RouteSynchronizer(outbox, api).RunAsync(other, token);
        check(other.Data.Routes.Count(x => x.Id == draft.Id) == 1 &&
            other.Data.Routes.Count(x => x.Id == concurrent.Id) == 1 && other.Data.Routes.All(x => x.Id != legacy.Id),
            "Another account cache downloads only one copy of each confirmed route");
    }
}
