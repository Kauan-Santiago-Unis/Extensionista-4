using System.Net.Http.Headers;
using System.Net.Http.Json;
using Aplicativo.Core.Application.Command;
using Aplicativo.Core.Application.DTO;
using Aplicativo.Core.Domain.Enum;
using Aplicativo.Core.Models;
using Aplicativo.Mobile.Data.Local;
using Aplicativo.Mobile.Services.Api;
using Aplicativo.Mobile.Services.Sync;

internal static class TripSyncChecks
{
    public static async Task RunAsync(Action<bool, string> check)
    {
        var database = new LocalDatabase(Path.Combine(FileSystem.AppDataDirectory, "trip-sync-checks.db3"));
        var user = Guid.Parse(Environment.GetEnvironmentVariable("LOGTRACK_TRIP_DRIVER_ID") ?? Guid.NewGuid().ToString());
        var store = FleetStore.ForAccount(database, user);
        await store.LoadAsync();
        var vehicle = new Vehicle("ZTV-4489", "Caminhão offline", 2024, 100, "Disponível")
        { Brand = "Teste", CapacityTons = 3 };
        var route = new RoutePlan(Guid.NewGuid(), "Origem viagem offline", "Destino viagem offline", 86.25m);
        await store.SaveVehicleAsync(vehicle);
        await store.SaveRouteAsync(route, create: true);
        var otherVehicle = Guid.NewGuid();
        await store.MergeTripsAsync(new([new(otherVehicle, "XYZ-1234", 0, StatusVeiculo.Disponivel)], [], [new(user, "Motorista elegível")]), [], CancellationToken.None);
        var started = DateTimeOffset.UtcNow.AddMinutes(-2);
        var command = new AbrirViagemCommand(vehicle.Id, route.Id, user, 105, Guid.NewGuid(), started);
        foreach (var invalid in new[]
        {
            command with { VeiculoId = Guid.NewGuid() }, command with { RotaId = Guid.NewGuid() },
            command with { MotoristaId = Guid.NewGuid() }, command with { HodometroInicialKm = 99 }
        })
        {
            try
            {
                await store.OpenTripAsync(invalid, managesFleet: true);
                throw new InvalidOperationException("A abertura inválida deveria ter sido recusada.");
            }
            catch (ArgumentException)
            {
                check(store.Data.Trips.Count == 0 && store.Data.Vehicles.Single().Status == "Disponível",
                    "Invalid vehicle, route, driver or initial mileage leaves the SQLite trip and vehicle unchanged");
            }
        }

        var id = command.Id!.Value;
        await store.OpenTripAsync(command, managesFleet: true);
        var options = await store.TripFormOptionsAsync(true);
        check(options.Motoristas.Count == 0 && options.Veiculos.Any(x => x.Id == otherVehicle),
            "An active trip removes the driver from selection even with another vehicle available");
        try
        {
            await store.OpenTripAsync(command with { Id = Guid.NewGuid(), VeiculoId = otherVehicle }, true);
            throw new InvalidOperationException("O motorista não pode abrir duas viagens simultâneas.");
        }
        catch (ArgumentException)
        {
            check(store.Data.Trips.Count == 1, "A stale form cannot assign a busy driver to a second vehicle");
        }
        try
        {
            await store.CloseTripAsync(id, 105, managesFleet: true);
            throw new InvalidOperationException("O hodômetro inválido deveria ter sido recusado.");
        }
        catch (ArgumentException)
        {
            check(store.Data.Trips.Single().FinalMileage is null && store.Data.Vehicles.Single().Status == "Em viagem",
                "Closing with an equal odometer does not alter the trip or the vehicle reservation");
        }
        await store.CloseTripAsync(id, 160, managesFleet: true);
        await store.CloseTripAsync(id, 160, managesFleet: true);
        var second = command with { Id = Guid.NewGuid(), HodometroInicialKm = 160, IniciadaEmUtc = DateTimeOffset.UtcNow };
        await store.OpenTripAsync(second, managesFleet: true);
        store = FleetStore.ForAccount(new LocalDatabase(database.DatabasePath), user);
        await store.LoadAsync();
        check(store.Data.Trips.Count == 2 && store.Data.Trips.Single(x => x.Id == id).Distance == 55 &&
            store.Data.Vehicles.Single().Mileage == 160 && store.Data.Vehicles.Single().Status == "Em viagem" &&
            (await database.PendingAsync(store.Scope)).Count(x => FleetStore.IsTripKind(x.Kind)) == 3,
            "Offline open and close persist across restart with one close in the outbox and the next trip reserved");

        var attempts = 0;
        var outbox = new OutboxProcessor(database);
        var token = CancellationToken.None;
        var offline = new TripApiClient((request, _) =>
        {
            if (request.Method != HttpMethod.Get) attempts++;
            throw new HttpRequestException("Offline");
        });
        await new TripSynchronizer(outbox, offline).RunAsync(store, token);
        check(attempts == 0 && (await database.PendingAsync(store.Scope)).Count(x => FleetStore.IsTripKind(x.Kind)) == 3,
            "Open waits for its vehicle and route, and close waits for the trip ID to reach the API");

        if (Environment.GetEnvironmentVariable("LOGTRACK_CATALOG_TEST_URL") is not { } url)
            return;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var endpoint) || !endpoint.IsLoopback)
            throw new InvalidOperationException("Os testes de viagens exigem uma API local.");

        using var http = new HttpClient { BaseAddress = endpoint };
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            Environment.GetEnvironmentVariable("LOGTRACK_VEHICLE_TEST_TOKEN") ?? throw new InvalidOperationException("Token local ausente."));
        using var driverHttp = new HttpClient { BaseAddress = endpoint };
        driverHttp.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            Environment.GetEnvironmentVariable("LOGTRACK_TRIP_DRIVER_TEST_TOKEN") ?? throw new InvalidOperationException("Token local ausente."));
        var driver = new TripApiClient(driverHttp.SendAsync);
        var vehicles = new VehicleApiClient(http.SendAsync);
        await new VehicleSynchronizer(outbox, vehicles).RunAsync(store, token);
        await new RouteSynchronizer(outbox, new RouteApiClient(http.SendAsync)).RunAsync(store, token);
        var driverOptions = await driver.OptionsAsync(token);
        var api = new TripApiClient(http.SendAsync);
        var managementOptions = await api.OptionsAsync(token);
        check(driverOptions?.Motoristas.Single().Id == user && driverOptions.Veiculos.Any(x => x.Id == vehicle.Id) &&
            driverOptions.Rotas.Any(x => x.Id == route.Id) && managementOptions?.Motoristas.Count > 1,
            "A driver can load their own identity and the selection cache without fleet permissions, and management sees eligible drivers");

        var lostOpen = false;
        var lostClose = false;
        var unreliable = new TripApiClient(async (request, ct) =>
        {
            var reply = await http.SendAsync(request, ct);
            if (reply.IsSuccessStatusCode && request.Method == HttpMethod.Post && !lostOpen)
            {
                lostOpen = true;
                reply.Dispose();
                throw new HttpRequestException("Resposta perdida após a abertura");
            }
            if (reply.IsSuccessStatusCode && request.Method == HttpMethod.Put && !lostClose)
            {
                lostClose = true;
                reply.Dispose();
                throw new HttpRequestException("Resposta perdida após o fechamento");
            }
            return reply;
        });
        var sync = new TripSynchronizer(outbox, unreliable);
        await RetryNowAsync(database, store);
        await sync.RunAsync(store, token);
        var remote = await http.GetFromJsonAsync<ViagemDto>($"api/viagens/{id:D}", token);
        check(lostOpen && remote is { Status: StatusViagem.EmAndamento } && remote.IniciadaEmUtc == started.UtcDateTime &&
            (await database.PendingAsync(store.Scope)).Count(x => FleetStore.IsTripKind(x.Kind)) == 3,
            "Lost opening response leaves a single remote trip with its offline timestamp, and the two dependent operations wait");

        store = FleetStore.ForAccount(new LocalDatabase(database.DatabasePath), user);
        await store.LoadAsync();
        await RetryNowAsync(database, store);
        await sync.RunAsync(store, token);
        remote = await http.GetFromJsonAsync<ViagemDto>($"api/viagens/{id:D}", token);
        check(lostClose && remote is { HodometroFinalKm: 160, Status: StatusViagem.Concluida } &&
            (await database.PendingAsync(store.Scope)).Count(x => FleetStore.IsTripKind(x.Kind)) == 2,
            "The replay acknowledges the same opening and a lost closing response leaves the next trip waiting");
        var closedAt = remote!.FinalizadaEmUtc;
        await RetryNowAsync(database, store);
        await sync.RunAsync(store, token);
        remote = await http.GetFromJsonAsync<ViagemDto>($"api/viagens/{id:D}", token);
        check(remote?.FinalizadaEmUtc == closedAt && store.Data.Trips.Count(x => x.Id == id) == 1 &&
            store.Data.Trips.Count(x => x.Id == second.Id) == 1 &&
            (await database.PendingAsync(store.Scope)).All(x => !FleetStore.IsTripKind(x.Kind)),
            "The close replay does not alter the original timestamp and the next trip is sent once");

        var directVehicle = new SalvarVeiculoCommand("ZTV-4490", "Teste", "Concorrente", 2024, 3, 10, Id: Guid.NewGuid());
        await vehicles.CreateAsync(directVehicle, token);
        var concurrent = new AbrirViagemCommand(directVehicle.Id!.Value, route.Id, user, 10, Guid.NewGuid(), DateTimeOffset.UtcNow);
        var replies = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => api.OpenAsync(concurrent, token)));
        var finalId = concurrent.Id!.Value;
        var invalidFinal = await api.CloseAsync(finalId, new(10), token);
        var finishes = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => api.CloseAsync(finalId, new(19), token)));
        var different = await api.CloseAsync(finalId, new(20), token);
        check(replies.All(x => x.Status == 201 && x.Item?.Id == concurrent.Id) &&
            invalidFinal.Status == 400 && finishes.All(x => x.Status == 200 && x.Item?.HodometroFinalKm == 19) &&
            finishes.Select(x => x.Item?.FinalizadaEmUtc).Distinct().Count() == 1 && different.Status == 409 &&
            (await vehicles.GetAsync(directVehicle.Id.Value, token)).Vehicle is { Status: StatusVeiculo.Disponivel, HodometroKm: 19 },
            "Eight concurrent opening and closing replays produce one trip, one close, and the correct available vehicle");
    }

    private static async Task RetryNowAsync(LocalDatabase database, FleetStore store)
    {
        var connection = await database.GetConnectionAsync();
        foreach (var operation in (await database.PendingAsync(store.Scope)).Where(x => FleetStore.IsTripKind(x.Kind)))
        {
            operation.NextAttemptUtc = DateTime.UtcNow.AddSeconds(-1);
            await connection.UpdateAsync(operation);
        }
    }
}
