using Aplicativo.Core.Application.Command;
using Aplicativo.Core.Application.DTO;
using Aplicativo.Core.Common.Validation;
using Aplicativo.Core.Domain.Enum;
using Aplicativo.Core.Models;

namespace Aplicativo.Mobile.Data.Local;

public partial class FleetStore
{
    internal const string FuelCreatePrefix = "fleet:fuel:create:";

    internal async Task CreateFuelAsync(CriarAbastecimentoCommand command)
    {
        if (IsDemo || command.Id is not Guid id || id == Guid.Empty || !Enum.IsDefined(command.Combustivel))
            throw new ArgumentException("Informe um abastecimento válido.");
        if (!ValidacaoAbastecimento.QuantidadeValida(command.Quantidade))
            throw new ArgumentException("Informe uma quantidade positiva com até três casas decimais.");
        if (!ValidacaoFinanceira.ValorMonetarioPositivo(command.Valor))
            throw new ArgumentException("Informe um valor positivo com até duas casas decimais.");
        if (command.DataAbastecimento == DateOnly.MinValue ||
            command.DataAbastecimento > ValidacaoFinanceira.DataLocal(DateTime.UtcNow))
            throw new ArgumentException("Informe uma data de abastecimento válida e que não esteja no futuro.");

        await gate.WaitAsync();
        try
        {
            var vehicle = Data.Vehicles.FirstOrDefault(x => x.Id == command.VeiculoId)
                ?? throw new ArgumentException("Selecione um veículo válido.");
            var pending = await database.PendingAsync(scope);
            if (!IsServerVehicle(vehicle.Id) && !pending.Any(x => x.Kind == VehiclePrefix + vehicle.Id))
                throw new ArgumentException("Salve o veículo na Frota para enviá-lo à API antes do abastecimento.");
            if (command.ViagemId is Guid tripId &&
                !Data.Trips.Any(x => x.Id == tripId && x.VehicleId == vehicle.Id))
                throw new ArgumentException("Selecione uma viagem existente que pertença ao veículo informado.");
            if (Data.Refuelings.Any(x => x.Id == id))
                throw new ArgumentException("O abastecimento já está registrado.");

            var entry = ProjectFuel(new(id, vehicle.Id, vehicle.Plate, command.ViagemId,
                command.Combustivel, command.Quantidade, command.Valor, command.DataAbastecimento), vehicle.Plate);
            var operation = FinanceOperation(FuelCreatePrefix + id, command);
            await SaveLocalSnapshotAsync(data =>
            {
                data.Refuelings.Add(entry);
                data.LocalOperations.Add(new(Guid.Parse(operation.Id), operation.Kind, operation.CreatedAtUtc));
            }, [operation]);
        }
        finally { gate.Release(); }
    }

    internal async Task MergeFuelAsync(IReadOnlyCollection<AbastecimentoDto> items, CancellationToken token)
    {
        if (items.Count == 0) return;
        await gate.WaitAsync(token);
        try
        {
            var pending = (await database.PendingAsync(scope)).Select(x => x.Kind).ToHashSet();
            token.ThrowIfCancellationRequested();
            await SaveLocalSnapshotAsync(data =>
            {
                var entries = data.Refuelings.ToDictionary(x => x.Id);
                foreach (var item in items)
                {
                    if (pending.Contains(FuelCreatePrefix + item.Id) ||
                        (entries.TryGetValue(item.Id, out var local) && !local.VehicleId.HasValue))
                        continue;
                    var plate = data.Vehicles.FirstOrDefault(x => x.Id == item.VeiculoId)?.Plate ?? item.Placa;
                    entries[item.Id] = ProjectFuel(item, plate);
                }
                data.Refuelings = entries.Values.OrderByDescending(x => x.Date).ThenBy(x => x.Id).ToList();
            }, []);
        }
        finally { gate.Release(); }
    }

    private static Refueling ProjectFuel(AbastecimentoDto item, string plate) =>
        new(plate, item.Combustivel == TipoCombustivel.Gnv ? "GNV" : item.Combustivel.ToString(),
            item.Quantidade, item.Valor, item.DataAbastecimento.ToDateTime(TimeOnly.MinValue))
        {
            Id = item.Id, VehicleId = item.VeiculoId, TripId = item.ViagemId
        };
}
