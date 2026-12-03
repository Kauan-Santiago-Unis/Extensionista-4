using System.Text.Json;
using Aplicativo.Core.Application.Command;
using Aplicativo.Core.Application.DTO;
using Aplicativo.Core.Common.Validation;
using Aplicativo.Core.Domain.Enum;
using Aplicativo.Core.Models;

namespace Aplicativo.Mobile.Data.Local;

public partial class FleetStore
{
    internal const string MaintenanceCreatePrefix = "fleet:maintenance:create:";
    internal const string MaintenanceCompletePrefix = "fleet:maintenance:complete:";
    internal const string MaintenancePaymentPrefix = "fleet:maintenance:payment:";

    internal async Task CreateMaintenanceAsync(Maintenance draft, Guid vehicleId, Guid? paymentMethodId)
    {
        var description = draft.Description.Trim();
        var date = DateOnly.FromDateTime(draft.Date);
        var paidAt = DateOnlyFrom(draft.PaidAt);
        var today = ValidacaoFinanceira.DataLocal(DateTime.UtcNow);
        if (description.Length is 0 or > 500 || draft.Id == Guid.Empty || date == DateOnly.MinValue || date > today ||
            paidAt == DateOnly.MinValue || paidAt > today || draft.DueDate == DateTime.MinValue ||
            !ValidacaoFinanceira.ValorMonetarioPositivo(draft.Cost))
            throw new ArgumentException("Revise a descrição, o valor e as datas da manutenção.");

        await gate.WaitAsync();
        try
        {
            var vehicle = Data.Vehicles.SingleOrDefault(x => x.Id == vehicleId);
            if (IsDemo || vehicle is null || vehicle.Status is "Em viagem" or "Inativo")
                throw new ArgumentException("Selecione um veículo disponível ou em manutenção.");
            var pending = await database.PendingAsync(scope);
            if (!IsServerVehicle(vehicleId) && !pending.Any(x => x.Kind == VehiclePrefix + vehicleId))
                throw new ArgumentException("Salve o veículo na tela de Frota para enviá-lo à API antes da manutenção.");
            if (Data.Maintenances.Any(x => x.Id == draft.Id))
                throw new ArgumentException("A manutenção já foi cadastrada.");
            var payment = PaymentCatalog.FirstOrDefault(x => x.Id == paymentMethodId && x.Ativo);
            if (paymentMethodId.HasValue && payment is null)
                throw new ArgumentException("Selecione uma forma de pagamento ativa.");

            var command = new CriarManutencaoCommand(vehicleId, description, date, draft.Cost,
                DateOnlyFrom(draft.DueDate), paymentMethodId, paidAt, draft.Id);
            var operation = FinanceOperation(MaintenanceCreatePrefix + draft.Id, command);
            await SaveLocalSnapshotAsync(data =>
            {
                data.Maintenances.Add(draft with
                {
                    VehicleId = vehicleId, Plate = vehicle.Plate, Description = description, Status = "Pendente",
                    PaymentMethodId = paymentMethodId, PaymentMethod = payment?.Nome ?? "Não informado",
                    PaymentStatus = paidAt.HasValue ? "Pago/Recebido" : "Pendente"
                });
                RefreshMaintenanceVehicle(data, vehicleId);
                LogMaintenanceOperation(data, operation);
            }, [operation]);
        }
        finally { gate.Release(); }
    }

    internal Task CompleteMaintenanceAsync(Guid id) => ChangeMaintenanceAsync(id, null);
    internal Task PayMaintenanceAsync(Guid id, DateOnly date) => ChangeMaintenanceAsync(id, date);

    private async Task ChangeMaintenanceAsync(Guid id, DateOnly? paymentDate)
    {
        await gate.WaitAsync();
        try
        {
            var item = Data.Maintenances.SingleOrDefault(x => x.Id == id);
            if (IsDemo || item?.VehicleId is not Guid vehicleId)
                throw new ArgumentException("Manutenção indisponível para sincronização.");

            PendingSyncOperation operation;
            Maintenance changed;
            if (paymentDate is DateOnly payment)
            {
                if (DateOnlyFrom(item.PaidAt) == payment)
                    return;
                if (item.PaidAt.HasValue || payment == DateOnly.MinValue || payment > ValidacaoFinanceira.DataLocal(DateTime.UtcNow))
                    throw new ArgumentException("O pagamento já foi registrado ou a data é inválida.");
                operation = FinanceOperation(MaintenancePaymentPrefix + id, new RegistrarPagamentoManutencaoCommand(payment));
                changed = item with { PaidAt = payment.ToDateTime(TimeOnly.MinValue), PaymentStatus = "Pago/Recebido" };
            }
            else
            {
                if (item.Status == "Concluída") return;
                operation = FinanceOperation(MaintenanceCompletePrefix + id, id);
                changed = item with { Status = "Concluída" };
            }

            await SaveLocalSnapshotAsync(data =>
            {
                data.Maintenances[data.Maintenances.IndexOf(item)] = changed;
                RefreshMaintenanceVehicle(data, vehicleId);
                LogMaintenanceOperation(data, operation);
            }, [operation]);
        }
        finally { gate.Release(); }
    }

    internal async Task ApplyMaintenancesAsync(IReadOnlyCollection<ManutencaoDto> items, CancellationToken token)
    {
        if (items.Count == 0) return;
        await gate.WaitAsync(token);
        try
        {
            var pending = (await database.PendingAsync(scope)).Where(x => IsMaintenanceKind(x.Kind)).ToDictionary(x => x.Kind);
            token.ThrowIfCancellationRequested();
            await SaveLocalSnapshotAsync(data =>
            {
                var affected = new HashSet<Guid>();
                foreach (var item in items)
                {
                    if (pending.ContainsKey(MaintenanceCreatePrefix + item.Id)) continue;
                    var index = data.Maintenances.FindIndex(x => x.Id == item.Id);
                    var previous = index < 0 ? null : data.Maintenances[index];
                    if (previous is not null && !previous.VehicleId.HasValue) continue;

                    var completed = item.Status == StatusManutencao.Concluida || pending.ContainsKey(MaintenanceCompletePrefix + item.Id);
                    var payment = item.DataPagamento;
                    if (!payment.HasValue && pending.TryGetValue(MaintenancePaymentPrefix + item.Id, out var queued))
                        payment = JsonSerializer.Deserialize<RegistrarPagamentoManutencaoCommand>(queued.Payload)?.DataPagamento;
                    var plate = data.Vehicles.FirstOrDefault(x => x.Id == item.VeiculoId)?.Plate ?? item.Placa;
                    var record = new Maintenance(plate, item.Descricao, item.DataManutencao.ToDateTime(TimeOnly.MinValue),
                        item.Valor, completed ? "Concluída" : "Pendente")
                    {
                        Id = item.Id, VehicleId = item.VeiculoId, PaymentMethodId = item.FormaPagamentoId,
                        PaymentMethod = PaymentCatalog.FirstOrDefault(x => x.Id == item.FormaPagamentoId)?.Nome ??
                            (item.FormaPagamentoId.HasValue ? previous?.PaymentMethod : null) ?? "Não informado",
                        DueDate = item.DataVencimento?.ToDateTime(TimeOnly.MinValue),
                        PaidAt = payment?.ToDateTime(TimeOnly.MinValue),
                        PaymentStatus = payment.HasValue ? "Pago/Recebido" : "Pendente"
                    };
                    if (index < 0) data.Maintenances.Add(record);
                    else data.Maintenances[index] = record;
                    affected.Add(item.VeiculoId);
                }
                foreach (var id in affected) RefreshMaintenanceVehicle(data, id);
            }, []);
        }
        finally { gate.Release(); }
    }

    internal static bool IsMaintenanceKind(string kind) =>
        kind.StartsWith(MaintenanceCreatePrefix, StringComparison.Ordinal) ||
        kind.StartsWith(MaintenanceCompletePrefix, StringComparison.Ordinal) ||
        kind.StartsWith(MaintenancePaymentPrefix, StringComparison.Ordinal);

    internal Guid? VehicleOfMaintenanceOperation(PendingSyncOperation operation)
    {
        if (operation.Kind.StartsWith(MaintenanceCreatePrefix, StringComparison.Ordinal))
            return JsonSerializer.Deserialize<CriarManutencaoCommand>(operation.Payload)?.VeiculoId;
        if (!operation.Kind.StartsWith(MaintenanceCompletePrefix, StringComparison.Ordinal))
            return null;
        return Data.Maintenances.FirstOrDefault(x =>
            operation.Kind == MaintenanceCompletePrefix + x.Id)?.VehicleId;
    }

    private static DateOnly? DateOnlyFrom(DateTime? value) => value.HasValue ? DateOnly.FromDateTime(value.Value) : null;

    private static void LogMaintenanceOperation(FleetData data, PendingSyncOperation operation) =>
        data.LocalOperations.Add(new(Guid.Parse(operation.Id), operation.Kind, operation.CreatedAtUtc));

    private static void RefreshMaintenanceVehicle(FleetData data, Guid id)
    {
        var index = data.Vehicles.FindIndex(x => x.Id == id);
        if (index < 0 || data.Vehicles[index].Status is not ("Disponível" or "Em manutenção")) return;
        var vehicle = data.Vehicles[index];
        var hasPending = data.Maintenances.Any(x => (x.VehicleId == id || (!x.VehicleId.HasValue && x.Plate == vehicle.Plate)) &&
            x.Status == "Pendente");
        data.Vehicles[index] = vehicle with { Status = hasPending ? "Em manutenção" : "Disponível" };
    }
}
