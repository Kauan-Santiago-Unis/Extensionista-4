using Aplicativo.Core.Application.DTO;
using Aplicativo.Mobile.Data.Local;
using Aplicativo.Mobile.Services.Api;

namespace Aplicativo.Mobile.Services.Sync;

internal static class WorkspaceReadSynchronizer
{
    public static async Task<bool> FinanceTripsAsync(FleetStore store, MovementApiClient api, CancellationToken token)
    {
        if (store.IsDemo) return false;
        try
        {
            var trips = new Dictionary<Guid, ViagemFinanceiraDto>();
            for (var page = 1; ; page++)
            {
                var items = await api.ListTripsAsync(page, token);
                if (items is null || items.Any(x => x is null || x.Id == Guid.Empty)) return false;
                foreach (var item in items)
                    trips[item.Id] = item;
                if (items.Length < MovementApiClient.PageSize)
                    return await store.SaveFinancialTripsAsync(trips.Values.OrderByDescending(x => x.IniciadaEmUtc)
                        .ThenBy(x => x.Id).ToArray(), token);
            }
        }
        catch (HttpRequestException) { return false; }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { return false; }
    }

    public static async Task<bool> LogisticsAsync(FleetStore store, LogisticsDashboardApiClient api,
        DateOnly start, DateOnly end, CancellationToken token)
    {
        if (store.IsDemo) return false;
        try
        {
            var report = await api.GetAsync(start, end, token);
            return report is { Viagens: not null, RotasPorLucro: not null, VeiculosPorCusto: not null } &&
                report.Inicio == start && report.Fim == end &&
                await store.SaveLogisticsAsync(report, token);
        }
        catch (HttpRequestException) { return false; }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { return false; }
    }
}
