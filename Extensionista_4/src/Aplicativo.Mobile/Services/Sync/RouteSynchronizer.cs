using System.Text.Json;
using Aplicativo.Core.Application.Command;
using Aplicativo.Core.Application.DTO;
using Aplicativo.Mobile.Data.Local;
using Aplicativo.Mobile.Services.Api;

namespace Aplicativo.Mobile.Services.Sync;

internal sealed class RouteSynchronizer(OutboxProcessor outbox, RouteApiClient api)
{
    public async Task RunAsync(FleetStore store, CancellationToken token)
    {
        if (store.IsDemo) return;

        await outbox.DrainAsync(store.Scope, SendAsync, IsRouteOperation, token);
        try
        {
            var routes = new Dictionary<Guid, RotaDto>();
            for (var page = 1; ; page++)
            {
                var items = await api.ListAsync(page, token);
                if (items is null) return;
                foreach (var item in items) routes[item.Id] = item;
                if (items.Length < RouteApiClient.PageSize) break;
            }
            await store.MergeRoutesAsync(routes.Values, token);
        }
        catch (HttpRequestException) { }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
    }

    private async Task<bool> SendAsync(PendingSyncOperation operation, CancellationToken token)
    {
        var command = JsonSerializer.Deserialize<SalvarRotaCommand>(operation.Payload)!;
        var id = command.Id!.Value;
        var (route, status) = await api.GetAsync(id, token);
        if (status == 404)
            (route, status) = await api.CreateAsync(command, token);
        if (route?.Id != id)
            return Failed(operation, status);
        if (Matches(route, command))
            return true;

        var (updated, updateStatus) = await api.UpdateAsync(id, command with { Id = null }, token);
        return (updated?.Id == id && Matches(updated, command)) || Failed(operation, updateStatus);
    }

    internal static bool IsRouteOperation(PendingSyncOperation operation) =>
        operation.Kind.StartsWith(FleetStore.RoutePrefix, StringComparison.Ordinal);

    private static bool Matches(RotaDto item, SalvarRotaCommand command) =>
        item.Origem == command.Origem && item.Destino == command.Destino &&
        item.DistanciaEstimadaKm == command.DistanciaEstimadaKm;

    private static bool Failed(PendingSyncOperation operation, int status)
    {
        operation.LastError = status switch
        {
            400 => "O servidor recusou a rota. Revise a origem, o destino e a distância.",
            401 or 403 => "A conta não tem acesso ao módulo Rotas neste momento.",
            404 => "Rota não encontrada no servidor.",
            _ => "Sem confirmação do servidor"
        };
        return false;
    }
}
