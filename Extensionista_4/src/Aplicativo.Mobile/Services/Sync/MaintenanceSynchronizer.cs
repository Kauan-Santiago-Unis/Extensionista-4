using System.Text.Json;
using Aplicativo.Core.Application.Command;
using Aplicativo.Core.Application.DTO;
using Aplicativo.Core.Domain.Enum;
using Aplicativo.Mobile.Data.Local;
using Aplicativo.Mobile.Services.Api;

namespace Aplicativo.Mobile.Services.Sync;

internal sealed class MaintenanceSynchronizer(OutboxProcessor outbox, MaintenanceApiClient api)
{
    public async Task RunAsync(FleetStore store, CancellationToken token)
    {
        if (store.IsDemo) return;

        await outbox.DrainAsync(store.Scope, SendAsync, x => FleetStore.IsMaintenanceKind(x.Kind), token);
        try
        {
            var items = new Dictionary<Guid, ManutencaoDto>();
            for (var page = 1; ; page++)
            {
                var batch = await api.ListAsync(page, token);
                if (batch is null) return;
                foreach (var item in batch) items[item.Id] = item;
                if (batch.Length < MaintenanceApiClient.PageSize) break;
            }
            await store.ApplyMaintenancesAsync(items.Values, token);
        }
        catch (HttpRequestException) { }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { }

        async Task<bool> SendAsync(PendingSyncOperation operation, CancellationToken ct)
        {
            var pending = await store.PendingFinanceAsync();
            if (operation.Kind.StartsWith(FleetStore.MaintenanceCreatePrefix, StringComparison.Ordinal))
            {
                var command = JsonSerializer.Deserialize<CriarManutencaoCommand>(operation.Payload)!;
                if (pending.Any(x => x.Kind == FleetStore.VehiclePrefix + command.VeiculoId ||
                    x.Kind == FleetStore.PaymentPrefix + command.FormaPagamentoId))
                    return Failed(operation, "Aguardando sincronização do veículo ou da forma de pagamento.");
                if (pending.Any(x => x.CreatedAtUtc < operation.CreatedAtUtc && FleetStore.IsTripKind(x.Kind) &&
                    FleetStore.VehicleOfTripOperation(x) == command.VeiculoId))
                    return Failed(operation, "Aguardando a viagem anterior deste veículo.");
                var (created, status) = await api.CreateAsync(command, ct);
                return (created is not null && created.Id == command.Id && created.VeiculoId == command.VeiculoId) ||
                    Failed(operation, Error(status, "Confira o veículo e os dados do serviço."));
            }

            var completing = operation.Kind.StartsWith(FleetStore.MaintenanceCompletePrefix, StringComparison.Ordinal);
            var prefix = completing ? FleetStore.MaintenanceCompletePrefix : FleetStore.MaintenancePaymentPrefix;
            var id = Guid.Parse(operation.Kind[prefix.Length..]);
            if (pending.Any(x => x.Kind == FleetStore.MaintenanceCreatePrefix + id))
                return Failed(operation, "Aguardando o cadastro da manutenção no servidor.");

            if (completing)
            {
                var (completed, status) = await api.CompleteAsync(id, ct);
                return (completed?.Id == id && completed.Status == StatusManutencao.Concluida) ||
                    Failed(operation, Error(status, "Confira o serviço no servidor."));
            }

            var payment = JsonSerializer.Deserialize<RegistrarPagamentoManutencaoCommand>(operation.Payload)!;
            var (paid, paymentStatus) = await api.PayAsync(id, payment, ct);
            return (paid?.Id == id && paid.StatusPagamento == StatusLiquidacao.Liquidado && paid.DataPagamento == payment.DataPagamento) ||
                Failed(operation, Error(paymentStatus, "O pagamento já consta no servidor com outra data."));
        }
    }

    private static bool Failed(PendingSyncOperation operation, string message)
    {
        operation.LastError = message;
        return false;
    }

    private static string Error(int status, string conflict) => status switch
    {
        400 => "O servidor recusou o cadastro. Confira o veículo, a forma de pagamento e as datas.",
        401 or 403 => "A conta não tem acesso ao módulo Manutenção neste momento.",
        404 => "Manutenção não encontrada no servidor.",
        409 => conflict,
        _ => "Sem confirmação do servidor"
    };
}
