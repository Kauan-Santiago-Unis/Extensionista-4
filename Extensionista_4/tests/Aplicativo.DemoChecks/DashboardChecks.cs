using Aplicativo.Core.Application.DTO;
using Aplicativo.Core.Common.Validation;
using Aplicativo.Core.Domain.Enum;
using Aplicativo.Core.Models;
using Aplicativo.Mobile.Data.Local;

internal static class DashboardChecks
{
    public static async Task RunAsync(Action<bool, string> check)
    {
        var path = Path.Combine(FileSystem.AppDataDirectory, "dashboard.db3");
        var user = Guid.NewGuid();
        var store = FleetStore.ForAccount(new LocalDatabase(path), user);
        await store.LoadAsync();
        var today = DateTime.Today;
        var date = ValidacaoFinanceira.DataLocal(DateTime.UtcNow);
        var now = DateTime.UtcNow;
        var token = CancellationToken.None;
        var vehicle = new Vehicle("ABC-1D23", "Caminhão", 2024, 100, "Disponível") { Brand = "Teste", CapacityTons = 3 };
        var route = new RoutePlan(Guid.NewGuid(), "Alfa", "Beta", 999);
        var localId = Guid.NewGuid();
        await store.SaveVehicleAsync(vehicle);
        await store.SaveRouteAsync(route, create: true);
        await store.MergeTripsAsync(new([], [], [new(user, "Motorista")]), [], token);
        await store.OpenTripAsync(new(vehicle.Id, route.Id, user, 100, localId, DateTimeOffset.UtcNow.AddMinutes(-5)), true);
        await store.CreateFuelAsync(new(vehicle.Id, TipoCombustivel.Diesel, 20, 120, date, localId, Guid.NewGuid()));
        await store.CreateFuelAsync(new(vehicle.Id, TipoCombustivel.Gnv, 40, 60, date, localId, Guid.NewGuid()));
        await store.CreateFuelAsync(new(vehicle.Id, TipoCombustivel.Diesel, 99, 990, date, null, Guid.NewGuid()));
        await store.SaveMovementAsync(new("Frete pendente", "Frete", 500, date.ToDateTime(TimeOnly.MinValue)) { TripId = localId }, true);
        await store.SaveMovementAsync(new("Pedágio", "Pedágio", -20, date.ToDateTime(TimeOnly.MinValue)) { TripId = localId }, true);
        check(store.DashboardIndicators(today, today, true).Trips.Count == 0, "Dashboard excludes an open trip even with local movements");

        await store.CloseTripAsync(localId, 200, true);
        store = FleetStore.ForAccount(new LocalDatabase(path), user);
        await store.LoadAsync();
        var offline = store.DashboardIndicators(today, today, true);
        check(offline.Trips is [{ Profit: 300, CostPerKm: 2, KmPerLiter: 5 }] &&
            offline.RoutesByProfit is [{ Route: "Alfa → Beta", Profit: 300 }] && offline.AverageKmPerLiter == 5,
            "Offline dashboard survives SQLite restart and counts diesel and GNV costs once, with real distance and diesel liters only");

        var remoteId = Guid.NewGuid();
        var lossId = Guid.NewGuid();
        var previousId = Guid.NewGuid();
        var emptyId = Guid.NewGuid();
        var lossRouteId = Guid.NewGuid();
        await store.MergeTripsAsync(null,
        [
            new(remoteId, vehicle.Id, vehicle.Plate, route.Id, "Alfa", "Beta", user, "Motorista", 200, 500,
                now.AddDays(-1), now, StatusViagem.Concluida),
            new(lossId, vehicle.Id, vehicle.Plate, lossRouteId, "Gama", "Delta", user, "Motorista", 500, 550,
                now.AddDays(-1), now, StatusViagem.Concluida),
            new(previousId, vehicle.Id, vehicle.Plate, route.Id, "Alfa", "Beta", user, "Motorista", 0, 100,
                now.AddDays(-3), now.AddDays(-2), StatusViagem.Concluida),
            new(emptyId, vehicle.Id, vehicle.Plate, Guid.NewGuid(), "Sem", "Dados", user, "Motorista", 550, 600,
                now, now, StatusViagem.Concluida)
        ], token);
        var remoteFuel = new AbastecimentoDto(
            Guid.NewGuid(), vehicle.Id, vehicle.Plate, remoteId, TipoCombustivel.Diesel, 30, 180, date);
        await store.MergeFuelAsync([remoteFuel], token);
        await store.MergeFuelAsync([remoteFuel], token);
        await store.ApplyMovementPageAsync(
        [
            new(Guid.NewGuid(), "Frete remoto", TipoMovimentacao.Entrada, 400, StatusLiquidacao.Liquidado,
                date, null, date, null, null, remoteId, null, null),
            new(Guid.NewGuid(), "Prejuízo", TipoMovimentacao.Saida, 430, StatusLiquidacao.Pendente,
                date, null, null, null, null, lossId, null, null)
        ], token);

        store = FleetStore.ForAccount(new LocalDatabase(path), user);
        await store.LoadAsync();
        var merged = store.DashboardIndicators(today, today, true);
        check(merged.Trips.Count == 4 && merged.Trips.All(x => x.Trip.Id != previousId) &&
            merged.Trips.Single(x => x.Trip.Id == remoteId) is { Profit: 220, CostPerKm: 0.6m, KmPerLiter: 10 },
            "Synced trips and postings change persisted metrics; completion date controls the period and replay does not duplicate fuel");
        check(merged.RoutesByProfit is [{ Route: "Alfa → Beta", Profit: 520 }, { Route: "Gama → Delta", Profit: -430 }] &&
            merged.AverageKmPerLiter == 8 && merged.Trips.Single(x => x.Trip.Id == emptyId) is
                { Profit: null, CostPerKm: null, KmPerLiter: null },
            "Routes rank by accumulated profit, including a loss, and fleet consumption is weighted by total liters");
        check(merged.HighestCostRoute is { Route: "Gama → Delta", Cost: 430 } &&
            merged.HighestCostRoute.RouteId == lossRouteId,
            "Highest operating cost adds expenses by route independently of the profit ranking");
        var fleetOnly = store.DashboardIndicators(today, today, false);
        check(fleetOnly.Trips.All(x => x.Profit is null && x.CostPerKm is null) && fleetOnly.RoutesByProfit.Count == 0 &&
            fleetOnly.VehiclesByCost.Count == 0 && fleetOnly.HighestCostRoute is null && fleetOnly.AverageKmPerLiter == 8,
            "Logistics dashboard retains consumption without using cached financial data when access is withdrawn");
    }
}
