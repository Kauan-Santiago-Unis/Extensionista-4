using System.Text.Json;
using Aplicativo.Core.Application.Command;
using Aplicativo.Core.Application.DTO;
using Aplicativo.Core.Domain.Enum;
using Aplicativo.Mobile.Data.Local;
using Aplicativo.Mobile.Services.Api;

namespace Aplicativo.Mobile.Services.Sync;

internal sealed class TripSynchronizer(OutboxProcessor outbox, TripApiClient api)
{
    public async Task RunAsync(FleetStore store, CancellationToken token)
    {
        if (store.IsDemo) return;

        await outbox.DrainAsync(store.Scope, SendAsync, x => FleetStore.IsTripKind(x.Kind), token);
        try
        {
            var trips = new Dictionary<Guid, ViagemDto>();
            var options = await api.OptionsAsync(token);
            for (var page = 1; ; page++)
            {
                var batch = await api.ListAsync(page, token);
                if (batch is null) break;
                foreach (var item in batch) trips[item.Id] = item;
                if (batch.Length < TripApiClient.PageSize) break;
            }
            await store.MergeTripsAsync(options, trips.Values, token);
        }
        catch (HttpRequestException) { }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { }

        async Task<bool> SendAsync(PendingSyncOperation operation, CancellationToken ct)
        {
            var pending = await store.PendingFinanceAsync();
            if (operation.Kind.StartsWith(FleetStore.TripOpenPrefix, StringComparison.Ordinal))
            {
                var command = JsonSerializer.Deserialize<AbrirViagemCommand>(operation.Payload)!;
                if (pending.Any(x => x.Kind == FleetStore.VehiclePrefix + command.VeiculoId ||
                    x.Kind == FleetStore.RoutePrefix + command.RotaId))
                    return Failed(operation, "Aguardando sincronização do veículo ou da rota.");
                if (pending.Any(x => x.CreatedAtUtc < operation.CreatedAtUtc &&
                    (FleetStore.IsTripKind(x.Kind) && FleetStore.VehicleOfTripOperation(x) == command.VeiculoId ||
                     FleetStore.IsMaintenanceKind(x.Kind) && store.VehicleOfMaintenanceOperation(x) == command.VeiculoId)))
                    return Failed(operation, "Aguardando a operação anterior deste veículo.");

                var (created, status) = await api.OpenAsync(command, ct);
                return (created is not null && created.Id == command.Id && created.VeiculoId == command.VeiculoId &&
                    created.RotaId == command.RotaId && created.MotoristaId == command.MotoristaId &&
                    created.HodometroInicialKm == command.HodometroInicialKm) ||
                    Failed(operation, Error(status, "O servidor recusou a abertura. Confira a disponibilidade do motorista e do veículo e o hodômetro inicial."));
            }

            var id = Guid.Parse(operation.Kind[FleetStore.TripClosePrefix.Length..]);
            if (pending.Any(x => x.Kind == FleetStore.TripOpenPrefix + id))
                return Failed(operation, "Aguardando a abertura da viagem no servidor.");

            var close = JsonSerializer.Deserialize<TripClose>(operation.Payload)!;
            var (closed, closeStatus) = await api.CloseAsync(id, close.Command, ct);
            return (closed?.Id == id && closed.Status == StatusViagem.Concluida && closed.VeiculoId == close.VehicleId &&
                closed.HodometroFinalKm == close.Command.HodometroFinalKm) ||
                Failed(operation, Error(closeStatus, "A viagem já pode ter sido fechada com outro hodômetro ou o veículo mudou de estado."));
        }
    }

    private static bool Failed(PendingSyncOperation operation, string message)
    {
        operation.LastError = message;
        return false;
    }

    private static string Error(int status, string conflict) => status switch
    {
        400 => "O servidor recusou a viagem. Revise os vínculos, as datas ou o hodômetro.",
        401 or 403 => "A conta não tem acesso a esta viagem neste momento.",
        404 => "Viagem não encontrada no servidor.",
        409 => conflict,
        _ => "Sem confirmação do servidor"
    };
}
