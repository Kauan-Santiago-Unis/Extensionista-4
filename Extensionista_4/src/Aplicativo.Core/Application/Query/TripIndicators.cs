using Aplicativo.Core.Models;

namespace Aplicativo.Core.Application.Query;

public sealed record TripIndicator(Trip Trip, string Route, decimal? Profit, decimal? CostPerKm, decimal Liters)
{
    public decimal? KmPerLiter => Liters > 0 ? Trip.Distance / Liters : null;
    internal decimal Expenses { get; init; }
}

public sealed record RouteProfit(string Route, decimal Profit);
public sealed record VehicleCost(string Plate, decimal CostPerKm);
public sealed record RouteCost(Guid RouteId, string Route, decimal Cost);

public sealed record TripMeasurements(
    Guid RouteId, string Route, string Plate, int DistanceKm, decimal? Profit, decimal Expenses, decimal Liters)
{
    public decimal? CostPerKm => Expenses > 0 ? Expenses / DistanceKm : null;
    public decimal? KmPerLiter => Liters > 0 ? DistanceKm / Liters : null;
}

public sealed record TripIndicatorSummary(
    IReadOnlyList<RouteProfit> RoutesByProfit,
    IReadOnlyList<VehicleCost> VehiclesByCost,
    decimal? AverageKmPerLiter,
    RouteCost? HighestCostRoute)
{
    public static TripIndicatorSummary Calculate(IReadOnlyList<TripMeasurements> rows)
    {
        var routes = rows.GroupBy(x => x.RouteId).ToArray();
        var routeProfits = routes.Where(g => g.Any(x => x.Profit.HasValue))
            .Select(g => new RouteProfit(g.First().Route, g.Sum(x => x.Profit.GetValueOrDefault())))
            .OrderByDescending(x => x.Profit).ThenBy(x => x.Route, StringComparer.OrdinalIgnoreCase).ToArray();
        var highestCostRoute = routes
            .Select(g => new RouteCost(g.Key, g.First().Route, g.Sum(x => x.Expenses)))
            .Where(x => x.Cost > 0)
            .OrderByDescending(x => x.Cost).ThenBy(x => x.Route, StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.RouteId)
            .FirstOrDefault();
        var vehicleCosts = rows.GroupBy(x => x.Plate, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Any(x => x.Expenses > 0))
            .Select(g => new VehicleCost(g.Key, g.Sum(x => x.Expenses) / g.Sum(x => (decimal)x.DistanceKm)))
            .OrderByDescending(x => x.CostPerKm).ThenBy(x => x.Plate, StringComparer.OrdinalIgnoreCase).ToArray();

        var measured = rows.Where(x => x.Liters > 0).ToArray();
        var liters = measured.Sum(x => x.Liters);
        return new(routeProfits, vehicleCosts,
            liters > 0 ? measured.Sum(x => (decimal)x.DistanceKm) / liters : null, highestCostRoute);
    }
}

public sealed record TripIndicators(
    IReadOnlyList<TripIndicator> Trips,
    IReadOnlyList<RouteProfit> RoutesByProfit,
    IReadOnlyList<VehicleCost> VehiclesByCost,
    decimal? AverageKmPerLiter)
{
    public RouteCost? HighestCostRoute { get; init; }

    public static TripIndicators Calculate(
        IEnumerable<Trip> trips, IEnumerable<RoutePlan> routes, IEnumerable<Transaction> ledger,
        IEnumerable<Refueling> refuelings, DateTime from, DateTime through)
    {
        var routeLabels = routes.ToDictionary(x => x.Id, x => x.ToString());
        var entriesByTrip = ledger.Where(x => x.TripId.HasValue).ToLookup(x => x.TripId!.Value);
        var litersByTrip = refuelings.Where(x => x.TripId.HasValue && x.Liters > 0 &&
            !string.Equals(x.Fuel, "GNV", StringComparison.OrdinalIgnoreCase)).ToLookup(x => x.TripId!.Value);
        var rows = trips
            .Where(x => x.Distance > 0 && x.FinishedAt is { } finished &&
                finished.Date >= from.Date && finished.Date <= through.Date)
            .OrderByDescending(x => x.FinishedAt).ThenBy(x => x.Id)
            .Select(trip =>
            {
                var entries = entriesByTrip[trip.Id];
                var expenses = -entries.Where(x => x.Amount < 0).Sum(x => x.Amount);
                var route = routeLabels.GetValueOrDefault(trip.RouteId) ?? trip.RouteLabel ?? "Rota sem nome";
                var liters = litersByTrip[trip.Id].Sum(x => x.Liters);
                return new TripIndicator(trip, route, entries.Any() ? entries.Sum(x => x.Amount) : null,
                    expenses > 0 ? expenses / trip.Distance : null, liters) { Expenses = expenses };
            }).ToArray();

        var summary = TripIndicatorSummary.Calculate(rows.Select(x => new TripMeasurements(
            x.Trip.RouteId, x.Route, x.Trip.Plate, x.Trip.Distance, x.Profit, x.Expenses, x.Liters)).ToArray());
        return new(rows, summary.RoutesByProfit, summary.VehiclesByCost, summary.AverageKmPerLiter)
        {
            HighestCostRoute = summary.HighestCostRoute
        };
    }
}
