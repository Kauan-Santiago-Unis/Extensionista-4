using System.Text.Json;
using Aplicativo.Core.Application.DTO;

namespace Aplicativo.Mobile.Data.Local;

public partial class FleetStore
{
    private const int CachedLogisticsPeriods = 6;
    private string FinanceTripsScope => $"{scope}:finance-trips";
    private string LogisticsScope => $"{scope}:logistics";
    private IndicadoresLogisticosDto[] logisticsPeriods = [];

    internal IReadOnlyList<ViagemFinanceiraDto>? FinancialTrips { get; private set; }

    internal IndicadoresLogisticosDto? CachedLogistics(DateOnly start, DateOnly end) =>
        logisticsPeriods.FirstOrDefault(x => x.Inicio == start && x.Fim == end);

    private async Task LoadReadModelsAsync()
    {
        if (IsDemo) return;

        FinancialTrips = await ReadAsync<ViagemFinanceiraDto[]>(FinanceTripsScope);
        logisticsPeriods = await ReadAsync<IndicadoresLogisticosDto[]>(LogisticsScope) ?? [];

        async Task<T?> ReadAsync<T>(string key) where T : class
        {
            var json = await database.ReadAsync(key);
            if (json is null) return null;
            try { return JsonSerializer.Deserialize<T>(json); }
            catch (JsonException) { return null; }
        }
    }

    internal async Task<bool> SaveFinancialTripsAsync(ViagemFinanceiraDto[] trips, CancellationToken token)
    {
        if (IsDemo) return false;
        await gate.WaitAsync(token);
        try
        {
            if (FinancialTrips is not null && FinancialTrips.SequenceEqual(trips))
                return false;

            token.ThrowIfCancellationRequested();
            await database.SaveAsync(JsonSerializer.Serialize(trips), scope: FinanceTripsScope);
            FinancialTrips = trips;
            return true;
        }
        finally { gate.Release(); }
    }

    internal async Task<bool> SaveLogisticsAsync(IndicadoresLogisticosDto report, CancellationToken token)
    {
        if (IsDemo) return false;
        await gate.WaitAsync(token);
        try
        {
            var previous = CachedLogistics(report.Inicio, report.Fim);
            if (previous is not null && JsonSerializer.Serialize(previous) == JsonSerializer.Serialize(report))
                return false;

            var periods = logisticsPeriods.Where(x => x.Inicio != report.Inicio || x.Fim != report.Fim)
                .Prepend(report).Take(CachedLogisticsPeriods).ToArray();
            token.ThrowIfCancellationRequested();
            await database.SaveAsync(JsonSerializer.Serialize(periods), scope: LogisticsScope);
            logisticsPeriods = periods;
            return true;
        }
        finally { gate.Release(); }
    }
}
