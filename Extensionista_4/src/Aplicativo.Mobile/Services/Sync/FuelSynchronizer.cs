using System.Text.Json;
using Aplicativo.Core.Application.Command;
using Aplicativo.Core.Application.DTO;
using Aplicativo.Mobile.Data.Local;
using Aplicativo.Mobile.Services.Api;

namespace Aplicativo.Mobile.Services.Sync;

internal sealed class FuelSynchronizer(OutboxProcessor outbox, FuelApiClient api)
{
    public async Task RunAsync(FleetStore store, CancellationToken token)
    {
        if (store.IsDemo) return;

        await outbox.DrainAsync(store.Scope, SendAsync, IsFuelOperation, token);
        try
        {
            var entries = new Dictionary<Guid, AbastecimentoDto>();
            for (var page = 1; ; page++)
            {
                var batch = await api.ListAsync(page, token);
                if (batch is null) break;
                foreach (var item in batch) entries[item.Id] = item;
                if (batch.Length < FuelApiClient.PageSize) break;
            }
            await store.MergeFuelAsync(entries.Values, token);
        }
        catch (HttpRequestException) { }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { }

        async Task<bool> SendAsync(PendingSyncOperation operation, CancellationToken ct)
        {
            var command = JsonSerializer.Deserialize<CriarAbastecimentoCommand>(operation.Payload)!;
            var pending = await store.PendingFinanceAsync();
            if (pending.Any(x => x.Kind == FleetStore.VehiclePrefix + command.VeiculoId ||
                x.Kind == FleetStore.TripOpenPrefix + command.ViagemId))
            {
                operation.LastError = "Aguardando sincronização do veículo ou da viagem.";
                return false;
            }

            var (item, status) = await api.CreateAsync(command, ct);
            if (item is not null && item.Id == command.Id && item.VeiculoId == command.VeiculoId &&
                item.ViagemId == command.ViagemId && item.Combustivel == command.Combustivel &&
                item.Quantidade == command.Quantidade && item.Valor == command.Valor &&
                item.DataAbastecimento == command.DataAbastecimento)
                return true;

            operation.LastError = status switch
            {
                400 => "O servidor recusou o abastecimento. Confira os dados e os vínculos.",
                401 or 403 => "A conta precisa de acesso ao módulo Frota.",
                409 => "Já existe um abastecimento com esse identificador e dados diferentes.",
                _ => "Sem confirmação do servidor"
            };
            return false;
        }
    }

    internal static bool IsFuelOperation(PendingSyncOperation operation) =>
        operation.Kind.StartsWith(FleetStore.FuelCreatePrefix, StringComparison.Ordinal);
}
