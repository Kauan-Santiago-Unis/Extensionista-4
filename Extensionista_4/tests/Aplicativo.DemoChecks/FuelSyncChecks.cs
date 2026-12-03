using System.Net.Http.Headers;
using System.Net.Http.Json;
using Aplicativo.Core.Application.Command;
using Aplicativo.Core.Application.DTO;
using Aplicativo.Core.Common.Validation;
using Aplicativo.Core.Domain.Enum;
using Aplicativo.Core.Models;
using Aplicativo.Mobile.Data.Local;
using Aplicativo.Mobile.Services;
using Aplicativo.Mobile.Services.Api;
using Aplicativo.Mobile.Services.Sync;

internal static class FuelSyncChecks
{
    public static async Task RunAsync(Action<bool, string> check)
    {
        var database = new LocalDatabase(Path.Combine(FileSystem.AppDataDirectory, "fuel-sync-checks.db3"));
        var user = Guid.Parse(Environment.GetEnvironmentVariable("LOGTRACK_TRIP_DRIVER_ID") ?? Guid.NewGuid().ToString());
        var store = FleetStore.ForAccount(database, user);
        await store.LoadAsync();
        var vehicle = new Vehicle("ZAB-8162", "Abastecimento offline", 2025, 100, "Disponível")
        { Brand = "Teste", CapacityTons = 3 };
        var other = vehicle with { Id = Guid.NewGuid(), Plate = "ZAB-8163" };
        var route = new RoutePlan(Guid.NewGuid(), "Origem do abastecimento", "Destino do abastecimento", 52);
        await store.SaveVehicleAsync(vehicle);
        await store.SaveVehicleAsync(other);
        await store.SaveRouteAsync(route, create: true);
        var token = CancellationToken.None;
        await store.MergeTripsAsync(new([], [], [new(user, "Motorista elegível")]), [], token);
        var trip = new AbrirViagemCommand(vehicle.Id, route.Id, user, 108, Guid.NewGuid(), DateTimeOffset.UtcNow.AddMinutes(-5));
        await store.OpenTripAsync(trip, managesFleet: true);
        var date = ValidacaoFinanceira.DataLocal(DateTime.UtcNow);
        var command = new CriarAbastecimentoCommand(vehicle.Id, TipoCombustivel.Gnv, 21.375m, 76.49m, date, trip.Id, Guid.NewGuid());
        var legacy = new Refueling(vehicle.Plate, "Diesel", 2, 12, date.ToDateTime(TimeOnly.MinValue));
        await store.CommitAsync(data => data.Refuelings.Add(legacy), "fuel");

        foreach (var invalid in new[]
        {
            command with { VeiculoId = Guid.NewGuid() }, command with { VeiculoId = other.Id },
            command with { ViagemId = Guid.NewGuid() }, command with { Quantidade = 0 },
            command with { Quantidade = -1 }, command with { Quantidade = 1.2345m },
            command with { Valor = 0 }, command with { Valor = -1 }, command with { Valor = 1.234m }
        })
        {
            try
            {
                await store.CreateFuelAsync(invalid);
                throw new InvalidOperationException("O abastecimento inválido deveria ter sido recusado.");
            }
            catch (ArgumentException)
            {
                check(store.Data.Refuelings.Single() == legacy &&
                    (await database.PendingAsync(store.Scope)).All(x => !FuelSynchronizer.IsFuelOperation(x)),
                    "Invalid vehicle, trip, quantity or value leaves the cache and outbox unchanged");
            }
        }

        var connection = await database.GetConnectionAsync();
        await connection.ExecuteAsync("""
            CREATE TRIGGER reject_fuel_queue BEFORE INSERT ON PendingSyncOperations
            WHEN NEW.Kind LIKE 'fleet:fuel:create:%' BEGIN SELECT RAISE(ABORT, 'simulated outbox failure'); END
            """);
        try
        {
            await store.CreateFuelAsync(command);
            throw new InvalidOperationException("A gravação deveria ter sido abortada.");
        }
        catch (IOException)
        {
            var reopened = FleetStore.ForAccount(database, user);
            await reopened.LoadAsync();
            check(reopened.Data.Refuelings.Single() == legacy && store.Data.Refuelings.Single() == legacy,
                "A failed outbox insert rolls back the refueling in SQLite and memory");
        }
        finally { await connection.ExecuteAsync("DROP TRIGGER reject_fuel_queue"); }

        await store.CreateFuelAsync(command);
        store = FleetStore.ForAccount(new LocalDatabase(database.DatabasePath), user);
        await store.LoadAsync();
        check(store.Data.Refuelings.Single(x => x.Id == command.Id) is { Fuel: "GNV", Liters: 21.375m, Cost: 76.49m } saved &&
            saved.TripId == trip.Id && saved.VehicleId == vehicle.Id &&
            (await database.PendingAsync(store.Scope)).Count(FuelSynchronizer.IsFuelOperation) == 1,
            "The refueling quantity, vehicle and trip IDs survive reopening SQLite");

        var sends = 0;
        var calls = 0;
        var offline = new FuelApiClient((request, _) =>
        {
            calls++;
            if (request.Method == HttpMethod.Post) sends++;
            throw new HttpRequestException("Offline");
        });
        var outbox = new OutboxProcessor(database);
        var demo = new DemoStore(database);
        await demo.LoadAsync();
        await new FuelSynchronizer(outbox, offline).RunAsync(demo, token);
        check(calls == 0, "Demo mode never calls the refueling API");
        await new FuelSynchronizer(outbox, offline).RunAsync(store, token);
        var waiting = (await database.PendingAsync(store.Scope)).Single(FuelSynchronizer.IsFuelOperation);
        check(sends == 0 && waiting.LastError?.Contains("veículo") == true, "Refueling waits in the outbox for both dependencies");

        if (Environment.GetEnvironmentVariable("LOGTRACK_CATALOG_TEST_URL") is not { } url)
            return;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var endpoint) || !endpoint.IsLoopback)
            throw new InvalidOperationException("Os testes de abastecimento exigem uma API local.");

        using var http = new HttpClient { BaseAddress = endpoint };
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            Environment.GetEnvironmentVariable("LOGTRACK_VEHICLE_TEST_TOKEN") ?? throw new InvalidOperationException("Token local ausente."));
        await new VehicleSynchronizer(outbox, new VehicleApiClient(http.SendAsync)).RunAsync(store, token);
        await new RouteSynchronizer(outbox, new RouteApiClient(http.SendAsync)).RunAsync(store, token);
        await new TripSynchronizer(outbox, new TripApiClient(http.SendAsync)).RunAsync(store, token);

        var lost = false;
        var unreliable = new FuelApiClient(async (request, ct) =>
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
        var sync = new FuelSynchronizer(outbox, unreliable);
        await RetryNowAsync(database, store);
        await sync.RunAsync(store, token);
        var first = await http.GetFromJsonAsync<AbastecimentoDto>($"api/abastecimentos/{command.Id:D}", token);
        check(lost && first is { Quantidade: 21.375m, Valor: 76.49m } && first.VeiculoId == vehicle.Id && first.ViagemId == trip.Id &&
            (await database.PendingAsync(store.Scope)).Count(FuelSynchronizer.IsFuelOperation) == 1,
            "A lost acknowledgement keeps one item queued although SQL Server already has the linked refueling");

        store = FleetStore.ForAccount(new LocalDatabase(database.DatabasePath), user);
        await store.LoadAsync();
        await RetryNowAsync(database, store);
        await sync.RunAsync(store, token);
        var confirmed = await http.GetFromJsonAsync<AbastecimentoDto>($"api/abastecimentos/{command.Id:D}", token);
        check(confirmed == first && store.Data.Refuelings.Count(x => x.Id == command.Id) == 1 &&
            store.Ledger.Count(x => x.Id == command.Id) == 1 && store.Data.Refuelings.Contains(legacy) &&
            (await database.PendingAsync(store.Scope)).All(x => !FuelSynchronizer.IsFuelOperation(x)),
            "Retry after restart confirms the same refueling and keeps one ledger row without uploading old local data");

        var api = new FuelApiClient(http.SendAsync);
        var concurrent = command with { Id = Guid.NewGuid(), ViagemId = null, Combustivel = TipoCombustivel.Diesel, Valor = 99.35m };
        var replies = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => api.CreateAsync(concurrent, token)));
        var changed = await api.CreateAsync(concurrent with { Valor = 99.36m }, token);
        var mismatch = await api.CreateAsync(command with { Id = Guid.NewGuid(), VeiculoId = other.Id }, token);
        var missingVehicle = await api.CreateAsync(concurrent with { Id = Guid.NewGuid(), VeiculoId = Guid.NewGuid() }, token);
        check(replies.All(x => x.Status == 201 && x.Item is { } item && item.Id == concurrent.Id && item.ViagemId is null) &&
            changed.Status == 409 && mismatch.Status == 400 && missingVehicle.Status == 400,
            "The API returns the same ID for eight concurrent replays, supports no trip, and rejects conflicts or invalid links");

        var finished = DateTime.Today;
        var diesel = command with { Id = Guid.NewGuid(), Combustivel = TipoCombustivel.Diesel, Quantidade = 20, Valor = 123.51m };
        await store.CreateFuelAsync(diesel);
        await store.CloseTripAsync(trip.Id!.Value, 208, managesFleet: true);
        using var finance = new HttpClient { BaseAddress = endpoint };
        finance.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            Environment.GetEnvironmentVariable("LOGTRACK_CATALOG_TEST_TOKEN") ?? throw new InvalidOperationException("Token local ausente."));
        var revenue = new Transaction("Frete com indicadores", "Frete", 500, date.ToDateTime(TimeOnly.MinValue)) { TripId = trip.Id };
        await store.SaveMovementAsync(revenue, create: true);
        check(MatchesDashboard(store), "Dashboard shows new offline revenue, distance and fuel before any request");

        await new TripSynchronizer(outbox, new TripApiClient(http.SendAsync)).RunAsync(store, token);
        await sync.RunAsync(store, token);
        await new MovementSynchronizer(outbox, new MovementApiClient(finance.SendAsync)).RunAsync(store, token);
        check((await database.PendingAsync(store.Scope)).All(x => !FuelSynchronizer.IsFuelOperation(x) &&
            !FleetStore.IsTripKind(x.Kind) && !FleetStore.IsMovementKind(x.Kind)),
            "Trips, movements and fuel used by the dashboard are acknowledged by the API");

        var downloaded = FleetStore.ForAccount(database, Guid.NewGuid());
        await downloaded.LoadAsync();
        await new TripSynchronizer(outbox, new TripApiClient(http.SendAsync)).RunAsync(downloaded, token);
        await sync.RunAsync(downloaded, token);
        await new MovementSynchronizer(outbox, new MovementApiClient(finance.SendAsync)).RunAsync(downloaded, token);
        check(MatchesDashboard(downloaded), "A fresh account cache computes the same trip indicators from API data");

        bool MatchesDashboard(FleetStore workspace)
        {
            var result = workspace.DashboardIndicators(finished, finished, true);
            return result.Trips.SingleOrDefault(x => x.Trip.Id == trip.Id) is { Profit: 300, CostPerKm: 2, KmPerLiter: 5 } &&
                result.RoutesByProfit.Any(x => x.Route == route.ToString() && x.Profit == 300);
        }
    }

    private static async Task RetryNowAsync(LocalDatabase database, FleetStore store)
    {
        var connection = await database.GetConnectionAsync();
        foreach (var operation in (await database.PendingAsync(store.Scope)).Where(FuelSynchronizer.IsFuelOperation))
        {
            operation.NextAttemptUtc = DateTime.UtcNow.AddSeconds(-1);
            await connection.UpdateAsync(operation);
        }
    }
}
