using System.Net.Http.Headers;
using System.Net.Http.Json;
using Aplicativo.Core.Application.Command;
using Aplicativo.Core.Application.DTO;
using Aplicativo.Core.Common.Validation;
using Aplicativo.Core.Domain.Enum;
using Aplicativo.Core.Models;
using Aplicativo.Mobile.Data.Local;
using Aplicativo.Mobile.Services.Api;
using Aplicativo.Mobile.Services.Sync;

internal static class MaintenanceSyncChecks
{
    public static async Task RunAsync(Action<bool, string> check)
    {
        var database = new LocalDatabase(Path.Combine(FileSystem.AppDataDirectory, "maintenance-sync-checks.db3"));
        var user = Guid.NewGuid();
        var account = FleetStore.ForAccount(database, user);
        await account.LoadAsync();
        var vehicle = new Vehicle("ZMM-4221", "Caminhão", 2024, 125, "Disponível")
        {
            Brand = "Teste", CapacityTons = 1.25m
        };
        await account.SaveVehicleAsync(vehicle);
        var date = ValidacaoFinanceira.DataLocal(DateTime.UtcNow);
        var today = date.ToDateTime(TimeOnly.MinValue);
        var first = new Maintenance(vehicle.Plate, $"Manutenção offline {user:N}", today, 125.25m, "Pendente");
        var second = first with { Id = Guid.NewGuid(), Description = "Outra manutenção pendente" };

        try
        {
            await account.CreateMaintenanceAsync(first, Guid.NewGuid(), null);
            throw new InvalidOperationException("O vínculo inválido deveria ter sido recusado.");
        }
        catch (ArgumentException)
        {
            check(account.Data.Maintenances.Count == 0 && account.Data.Vehicles.Single().Status == "Disponível",
                "Unknown vehicle is rejected before the maintenance changes SQLite or the vehicle status");
        }

        var connection = await database.GetConnectionAsync();
        await connection.ExecuteAsync("""
            CREATE TRIGGER reject_maintenance_queue BEFORE INSERT ON PendingSyncOperations
            WHEN NEW.Kind LIKE 'fleet:maintenance:create:%' BEGIN SELECT RAISE(ABORT, 'simulated outbox failure'); END
            """);
        try
        {
            await account.CreateMaintenanceAsync(first, vehicle.Id, null);
            throw new InvalidOperationException("A gravação deveria ter sido abortada.");
        }
        catch (IOException)
        {
            var reopened = FleetStore.ForAccount(database, user);
            await reopened.LoadAsync();
            check(reopened.Data.Maintenances.Count == 0 && reopened.Data.Vehicles.Single().Status == "Disponível",
                "A failed outbox insert rolls back both maintenance and vehicle status");
        }
        finally { await connection.ExecuteAsync("DROP TRIGGER reject_maintenance_queue"); }

        await account.CreateMaintenanceAsync(first, vehicle.Id, null);
        await account.CreateMaintenanceAsync(second, vehicle.Id, null);
        await account.CompleteMaintenanceAsync(first.Id);
        await account.CompleteMaintenanceAsync(first.Id);
        await account.PayMaintenanceAsync(first.Id, date);
        await account.PayMaintenanceAsync(first.Id, date);
        account = FleetStore.ForAccount(new LocalDatabase(database.DatabasePath), user);
        await account.LoadAsync();
        check(account.Data.Maintenances.Count == 2 && account.Data.Maintenances.All(x => x.VehicleId == vehicle.Id) &&
            account.Data.Maintenances.Single(x => x.Id == first.Id) is { Status: "Concluída", PaidAt: not null } &&
            account.Data.Vehicles.Single().Status == "Em manutenção" &&
            (await account.PendingFinanceAsync()).Count(x => FleetStore.IsMaintenanceKind(x.Kind)) == 4,
            "Vehicle ID and a single offline completion/payment survive restart while another service remains pending");

        var attempted = 0;
        var offline = new MaintenanceApiClient((request, _) =>
        {
            if (request.Method != HttpMethod.Get) attempted++;
            throw new HttpRequestException("Offline");
        });
        var outbox = new OutboxProcessor(database);
        var token = CancellationToken.None;
        await new MaintenanceSynchronizer(outbox, offline).RunAsync(account, token);
        check(attempted == 0 && (await account.PendingFinanceAsync()).Count(x => FleetStore.IsMaintenanceKind(x.Kind)) == 4,
            "Maintenance POST waits for the queued vehicle, and payment and completion wait for maintenance creation");

        if (Environment.GetEnvironmentVariable("LOGTRACK_CATALOG_TEST_URL") is not { } url)
            return;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var endpoint) || !endpoint.IsLoopback)
            throw new InvalidOperationException("Os testes de manutenção exigem uma API local.");

        using var http = new HttpClient { BaseAddress = endpoint };
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            Environment.GetEnvironmentVariable("LOGTRACK_VEHICLE_TEST_TOKEN") ?? throw new InvalidOperationException("Token local ausente."));
        var vehicles = new VehicleApiClient(http.SendAsync);
        await new VehicleSynchronizer(outbox, vehicles).RunAsync(account, token);
        var lost = false;
        var client = new MaintenanceApiClient(async (request, ct) =>
        {
            var response = await http.SendAsync(request, ct);
            if (!lost && request.Method == HttpMethod.Post && response.IsSuccessStatusCode)
            {
                var item = await response.Content.ReadFromJsonAsync<ManutencaoDto>(ct);
                if (item?.Id == first.Id)
                {
                    lost = true;
                    response.Dispose();
                    throw new HttpRequestException("Resposta perdida após a gravação");
                }
            }
            return response;
        });
        var sync = new MaintenanceSynchronizer(outbox, client);
        await RetryNowAsync(database, account);
        await sync.RunAsync(account, token);
        var remoteFirst = await http.GetFromJsonAsync<ManutencaoDto>($"api/manutencoes/{first.Id:D}", token);
        check(lost && remoteFirst?.VeiculoId == vehicle.Id && remoteFirst.Status == StatusManutencao.Pendente &&
            account.Data.Maintenances.Single(x => x.Id == first.Id).Status == "Concluída" &&
            (await account.PendingFinanceAsync()).Count(x => FleetStore.IsMaintenanceKind(x.Kind)) == 3,
            "Losing the POST response preserves the local completion and payment without duplicating the committed service");

        account = FleetStore.ForAccount(new LocalDatabase(database.DatabasePath), user);
        await account.LoadAsync();
        await RetryNowAsync(database, account);
        await sync.RunAsync(account, token);
        remoteFirst = await http.GetFromJsonAsync<ManutencaoDto>($"api/manutencoes/{first.Id:D}", token);
        check(remoteFirst is { Status: StatusManutencao.Concluida, StatusPagamento: StatusLiquidacao.Liquidado } &&
            remoteFirst.DataPagamento == date && account.Data.Maintenances.Count(x => x.Id == first.Id) == 1 &&
            account.Ledger.Count(x => x.Id == first.Id) == 1 &&
            (await vehicles.GetAsync(vehicle.Id, token)).Vehicle?.Status == StatusVeiculo.EmManutencao &&
            (await account.PendingFinanceAsync()).All(x => !FleetStore.IsMaintenanceKind(x.Kind)),
            "Retry creates one service and one ledger row, confirms payment and completion, and preserves the remaining maintenance");

        await account.CompleteMaintenanceAsync(second.Id);
        await sync.RunAsync(account, token);
        check((await vehicles.GetAsync(vehicle.Id, token)).Vehicle?.Status == StatusVeiculo.Disponivel &&
            account.Data.Vehicles.Single(x => x.Id == vehicle.Id).Status == "Disponível",
            "Completing the last service releases the linked vehicle in SQLite and SQL Server");

        var normal = new MaintenanceApiClient(http.SendAsync);
        var command = new CriarManutencaoCommand(vehicle.Id, $"Manutenção concorrente {user:N}", date, 20.50m, Id: Guid.NewGuid());
        var replicas = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => normal.CreateAsync(command, token)));
        var invalid = await normal.CreateAsync(command with { Id = Guid.NewGuid(), VeiculoId = Guid.NewGuid() }, token);
        var wrong = await normal.CreateAsync(command with { VeiculoId = Guid.NewGuid() }, token);
        check(replicas.All(x => x.Status == 201 && x.Item is { } item && item.Id == command.Id && item.VeiculoId == vehicle.Id) &&
            invalid.Status == 400 && wrong.Status == 409, "Eight concurrent replays keep one service and reject a nonexistent or changed vehicle link");
    }

    private static async Task RetryNowAsync(LocalDatabase database, FleetStore store)
    {
        var connection = await database.GetConnectionAsync();
        foreach (var operation in (await store.PendingFinanceAsync()).Where(x => FleetStore.IsMaintenanceKind(x.Kind)))
        {
            operation.NextAttemptUtc = DateTime.UtcNow.AddSeconds(-1);
            await connection.UpdateAsync(operation);
        }
    }
}
