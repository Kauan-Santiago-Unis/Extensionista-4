using System.Text.Json;
using Aplicativo.Core.Application.Command;
using Aplicativo.Core.Application.DTO;
using Aplicativo.Mobile.Data.Local;
using Aplicativo.Mobile.Services.Api;

namespace Aplicativo.Mobile.Services.Sync;

internal sealed class VehicleSynchronizer(OutboxProcessor outbox, VehicleApiClient api)
{
    public async Task RunAsync(FleetStore store, CancellationToken token, bool allowWrites = true)
    {
        if (store.IsDemo) return;

        if (allowWrites)
            await outbox.DrainAsync(store.Scope, SendVehicleAsync, IsVehicleOperation, token);
        try
        {
            var catalog = new Dictionary<Guid, VeiculoDto>();
            for (var page = 1; ; page++)
            {
                var items = await api.ListAsync(page, token);
                if (items is null) return;
                foreach (var item in items) catalog[item.Id] = item;
                if (items.Length < VehicleApiClient.PageSize) break;
            }

            // Uma paginação atravessada por uma troca de placa pode repetir a placa; tente na próxima rodada.
            if (catalog.Values.Select(x => x.Placa).Distinct(StringComparer.OrdinalIgnoreCase).Count() == catalog.Count)
                await store.MergeVehiclesAsync(catalog.Values.ToArray(), token);
        }
        catch (HttpRequestException) { }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { }

        async Task<bool> SendVehicleAsync(PendingSyncOperation operation, CancellationToken ct)
        {
            var id = Guid.Parse(operation.Kind[FleetStore.VehiclePrefix.Length..]);
            var change = JsonSerializer.Deserialize<VehicleChange>(operation.Payload)!;
            var fields = change.Fields;
            var (confirmed, status) = change.Create
                ? await api.CreateAsync(fields with { Id = id }, ct)
                : await api.GetAsync(id, ct);
            if (confirmed?.Id != id)
                return Failed(operation, status, change.Create);

            var update = fields with
            {
                HodometroKm = change.UpdateMileage ? fields.HodometroKm : confirmed.HodometroKm,
                Status = change.UpdateStatus ? fields.Status : null
            };
            if (Matches(confirmed, update))
                return true;

            var (saved, updateStatus) = await api.UpdateAsync(id, update, ct);
            return (saved?.Id == id && Matches(saved, update)) || Failed(operation, updateStatus);
        }
    }

    internal static bool IsVehicleOperation(PendingSyncOperation operation) =>
        operation.Kind.StartsWith(FleetStore.VehiclePrefix, StringComparison.Ordinal);

    private static bool Matches(VeiculoDto item, SalvarVeiculoCommand fields) =>
        item.Placa == fields.Placa && item.Marca == fields.Marca && item.Modelo == fields.Modelo &&
        item.AnoFabricacao == fields.AnoFabricacao && item.CapacidadeToneladas == fields.CapacidadeToneladas &&
        item.HodometroKm == fields.HodometroKm && (fields.Status is null || item.Status == fields.Status);

    private static bool Failed(PendingSyncOperation operation, int status, bool creating = false)
    {
        operation.LastError = status switch
        {
            400 => "O servidor recusou o veículo. Revise os dados do cadastro.",
            401 or 403 => "A conta não tem acesso à API neste momento.",
            404 => "Veículo não encontrado no servidor.",
            409 when creating => "Já existe um veículo com essa placa no servidor. Corrija a placa.",
            409 => "Conflito no servidor. Confira a placa, o hodômetro ou o status.",
            _ => "Sem confirmação do servidor"
        };
        return false;
    }
}
