using System.Net.Http.Headers;
using Aplicativo.Core.Application.Command;
using Aplicativo.Core.Domain.Enum;
using Aplicativo.Core.Models;
using Aplicativo.Mobile.Data.Local;
using Aplicativo.Mobile.Services;
using Aplicativo.Mobile.Services.Api;
using Aplicativo.Mobile.Services.Sync;

internal static class VehicleSyncChecks
{
    public static async Task RunAsync(Action<bool, string> check)
    {
        var database = new LocalDatabase(Path.Combine(FileSystem.AppDataDirectory, "vehicle-sync-checks.db3"));
        var user = Guid.NewGuid();
        var account = FleetStore.ForAccount(database, user);
        await account.LoadAsync();
        var original = new Vehicle(" qzx 2a45 ", "Caminhão offline", 2024, 120, "Disponível")
        {
            Brand = "Marca offline", CapacityTons = 3.125m
        };
        var legacy = original with { Id = Guid.NewGuid(), Plate = "ZQV-9087", Model = "Veículo antigo local" };
        await account.CommitAsync(data => data.Vehicles.Add(legacy), "vehicle");
        var connection = await database.GetConnectionAsync();
        await connection.ExecuteAsync("""
            CREATE TRIGGER reject_vehicle_queue BEFORE INSERT ON PendingSyncOperations
            WHEN NEW.Kind LIKE 'fleet:vehicle:%' BEGIN SELECT RAISE(ABORT, 'simulated outbox failure'); END
            """);
        try
        {
            await account.SaveVehicleAsync(original);
            throw new InvalidOperationException("O cadastro deveria ter sido abortado.");
        }
        catch (IOException)
        {
            var reopened = FleetStore.ForAccount(database, user);
            await reopened.LoadAsync();
            check(account.Data.Vehicles.Single() == legacy && reopened.Data.Vehicles.Single() == legacy &&
                (await account.PendingFinanceAsync()).All(x => !VehicleSynchronizer.IsVehicleOperation(x)),
                "SQLite rolls back the vehicle if writing its outbox item fails");
        }
        finally { await connection.ExecuteAsync("DROP TRIGGER reject_vehicle_queue"); }

        await account.SaveVehicleAsync(original);
        try
        {
            await account.SaveVehicleAsync(original with { Id = Guid.NewGuid(), Plate = "QZX-2A45" });
            throw new InvalidOperationException("A placa duplicada deveria ter sido recusada.");
        }
        catch (ArgumentException)
        {
            check(account.Data.Vehicles.Count == 2 && (await account.PendingFinanceAsync()).Count(VehicleSynchronizer.IsVehicleOperation) == 1,
                "Mobile rejects duplicate plates after normalizing casing, spaces and hyphen");
        }

        var offlineCalls = 0;
        var offline = new VehicleApiClient((_, _) =>
        {
            offlineCalls++;
            throw new HttpRequestException("Offline");
        });
        var outbox = new OutboxProcessor(database);
        var token = CancellationToken.None;
        var offlineSync = new VehicleSynchronizer(outbox, offline);
        var demo = new DemoStore(database);
        await demo.LoadAsync();
        await offlineSync.RunAsync(demo, token);
        check(offlineCalls == 0, "Vehicle synchronization never sends or downloads data for demo mode");
        await offlineSync.RunAsync(account, token);
        account = FleetStore.ForAccount(new LocalDatabase(database.DatabasePath), user);
        await account.LoadAsync();
        var saved = account.Data.Vehicles.Single(x => x.Id == original.Id);
        check(saved.Plate == "QZX-2A45" && saved.CapacityTons == 3.125m &&
            (await account.PendingFinanceAsync()).Single(VehicleSynchronizer.IsVehicleOperation).Attempts == 1,
            "A failed request keeps the normalized vehicle, three-decimal capacity and retry state across restart");

        if (Environment.GetEnvironmentVariable("LOGTRACK_CATALOG_TEST_URL") is not { } url)
            return;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var endpoint) || !endpoint.IsLoopback)
            throw new InvalidOperationException("Os testes de veículos exigem uma API local.");

        using var http = new HttpClient { BaseAddress = endpoint };
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            Environment.GetEnvironmentVariable("LOGTRACK_VEHICLE_TEST_TOKEN") ?? throw new InvalidOperationException("Token local ausente."));
        var regularApi = new VehicleApiClient(http.SendAsync);
        var lost = false;
        var api = new VehicleApiClient(async (request, ct) =>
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
        var sync = new VehicleSynchronizer(outbox, api);
        await RetryNowAsync(database, account);
        await sync.RunAsync(account, token);
        var committed = (await regularApi.GetAsync(original.Id, token)).Vehicle;
        check(lost && committed?.Placa == "QZX-2A45" &&
            (await account.PendingFinanceAsync()).Count(VehicleSynchronizer.IsVehicleOperation) == 1 &&
            account.Data.Vehicles.Count(x => x.Plate == "QZX-2A45") == 1,
            "A lost response leaves the draft queued and does not create a second cached vehicle");

        await account.CommitAsync(data =>
        {
            var index = data.Vehicles.FindIndex(x => x.Id == saved.Id);
            data.Vehicles[index] = data.Vehicles[index] with { Status = "Em viagem", Mileage = 210 };
            data.Trips.Add(new(Guid.NewGuid(), saved.Plate, Guid.NewGuid(), user.ToString(), 210, DateTime.Today));
            data.Refuelings.Add(new(saved.Plate, "Diesel", 10, 30, DateTime.Today));
        }, "trip");
        var edit = account.Data.Vehicles.Single(x => x.Id == original.Id);
        var serverEdit = new SalvarVeiculoCommand(saved.Plate, saved.Brand, saved.Model, saved.Year, saved.CapacityTons, 180);
        var updatedMeter = await regularApi.UpdateAsync(original.Id, serverEdit, token);
        await account.SaveVehicleAsync(edit with { Plate = "QZX-2A46", Brand = "Marca corrigida" }, edit);
        await RetryNowAsync(database, account);
        await sync.RunAsync(account, token);
        var synced = (await regularApi.GetAsync(original.Id, token)).Vehicle;
        var local = account.Data.Vehicles.Single(x => x.Id == original.Id);
        check(updatedMeter.Status == 200 && synced is { Placa: "QZX-2A46", Marca: "Marca corrigida", HodometroKm: 180, Status: StatusVeiculo.Disponivel } &&
            local.Mileage == 210 && local.Status == "Em viagem" &&
            account.Data.Trips.Single().Plate == local.Plate && account.Data.Refuelings.Single().Plate == local.Plate &&
            (await account.PendingFinanceAsync()).All(x => !VehicleSynchronizer.IsVehicleOperation(x)),
            "Retry applies the corrected plate to the original ID without overwriting server or local operational mileage");

        var duplicateCommand = new SalvarVeiculoCommand(" zqn 7012 ", "Concorrência", "Teste", 2025, 1.25m, 0, Id: Guid.NewGuid());
        var conflictDraft = original with { Id = Guid.NewGuid(), Plate = "ZQN-7012", Model = "Correção após conflito" };
        await account.SaveVehicleAsync(conflictDraft);
        var replicas = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => regularApi.CreateAsync(duplicateCommand, token)));
        var duplicate = await regularApi.CreateAsync(duplicateCommand with { Id = Guid.NewGuid(), Placa = "ZQN-7012" }, token);
        check(replicas.All(x => x.Status == 201 && x.Vehicle?.Id == duplicateCommand.Id) && duplicate.Status == 409,
            "Eight concurrent replays return the same vehicle and another ID with the same normalized plate is rejected");

        await sync.RunAsync(account, token);
        check(account.Data.Vehicles.Single(x => x.Plate == conflictDraft.Plate).Id == conflictDraft.Id &&
            (await account.PendingFinanceAsync()).Single(VehicleSynchronizer.IsVehicleOperation).LastError?.Contains("placa") == true,
            "A server plate conflict is visible in the outbox and the cache keeps only the pending draft for that plate");

        await account.SaveVehicleAsync(conflictDraft with { Plate = "ZQN-7013" }, conflictDraft);
        await sync.RunAsync(account, token);
        check(account.Data.Vehicles.Single(x => x.Plate == "ZQN-7012").Id == duplicateCommand.Id &&
            account.Data.Vehicles.Single(x => x.Plate == "ZQN-7013").Id == conflictDraft.Id &&
            account.Data.Vehicles.Contains(legacy) && (await regularApi.GetAsync(legacy.Id, token)).Status == 404,
            "Correcting the plate syncs the draft without merging it into the conflicting vehicle or uploading old local records");
    }

    private static async Task RetryNowAsync(LocalDatabase database, FleetStore store)
    {
        var connection = await database.GetConnectionAsync();
        foreach (var operation in (await store.PendingFinanceAsync()).Where(VehicleSynchronizer.IsVehicleOperation))
        {
            operation.NextAttemptUtc = DateTime.UtcNow.AddSeconds(-1);
            await connection.UpdateAsync(operation);
        }
    }
}
