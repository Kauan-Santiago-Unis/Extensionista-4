using System.Text.Json;
using Aplicativo.Core.Application.Command;
using Aplicativo.Core.Application.DTO;
using Aplicativo.Core.Common.Validation;
using Aplicativo.Core.Domain.Enum;
using Aplicativo.Core.Models;

namespace Aplicativo.Mobile.Data.Local;

internal sealed record VehicleChange(SalvarVeiculoCommand Fields, bool Create, bool UpdateMileage, bool UpdateStatus);

public partial class FleetStore
{
    internal const string VehiclePrefix = "fleet:vehicle:";

    internal bool IsServerVehicle(Guid id) => Data.VehicleCatalog.Any(x => x.Id == id);

    internal async Task SaveVehicleAsync(Vehicle draft, Vehicle? original = null)
    {
        var plate = ValidacaoVeiculo.NormalizarPlaca(draft.Plate)
            ?? throw new ArgumentException("Use uma placa válida no formato ABC-1234 ou ABC-1D23.");
        var brand = draft.Brand.Trim();
        var model = draft.Model.Trim();
        if (draft.Id == Guid.Empty || (brand.Length is 0 or > 120) || (model.Length is 0 or > 120) ||
            draft.Year < 1900 || draft.Year > DateTime.UtcNow.Year + 1 ||
            !ValidacaoVeiculo.CapacidadeValida(draft.CapacityTons) || draft.Mileage < 0)
            throw new ArgumentException("Revise a marca, o modelo, o ano, a capacidade e o hodômetro.");

        await gate.WaitAsync();
        try
        {
            var current = Data.Vehicles.SingleOrDefault(x => x.Id == draft.Id);
            if (IsDemo || (original is null ? current is not null : current is null || original.Id != draft.Id))
                throw new ArgumentException("Veículo indisponível para esta alteração.");
            if (Data.Vehicles.Any(x => x.Id != draft.Id && (ValidacaoVeiculo.NormalizarPlaca(x.Plate) ?? x.Plate) == plate) ||
                Data.VehicleCatalog.Any(x => x.Id != draft.Id && x.Placa == plate))
                throw new ArgumentException("Já existe um veículo com essa placa.");

            var mileageChanged = original is not null && draft.Mileage != original.Mileage;
            var statusChanged = original is not null && draft.Status != original.Status;
            if (current is not null && ((mileageChanged && draft.Mileage < current.Mileage) ||
                (!IsManual(current.Status) && (mileageChanged || statusChanged))))
                throw new ArgumentException("O hodômetro não pode diminuir. Conclua a operação antes de alterar o status ou o hodômetro.");
            if ((original is null || statusChanged) && !IsManual(draft.Status))
                throw new ArgumentException("Selecione Disponível ou Inativo.");

            var kind = VehiclePrefix + draft.Id;
            var previous = (await database.PendingAsync(scope)).SingleOrDefault(x => x.Kind == kind);
            var queued = previous is null ? null : JsonSerializer.Deserialize<VehicleChange>(previous.Payload);
            var remote = Data.VehicleCatalog.SingleOrDefault(x => x.Id == draft.Id);
            var create = queued?.Create ?? remote is null;
            var mileage = mileageChanged ? draft.Mileage : queued?.Fields.HodometroKm ?? remote?.HodometroKm ?? draft.Mileage;
            var status = statusChanged || (create && queued is null) ? ManualStatus(draft.Status) : queued?.Fields.Status;
            var operation = FinanceOperation(kind, new VehicleChange(
                new(plate, brand, model, draft.Year, draft.CapacityTons, mileage, status),
                create, mileageChanged || queued?.UpdateMileage == true, statusChanged || queued?.UpdateStatus == true));

            var saved = draft with
            {
                Plate = plate, Brand = brand, Model = model,
                Mileage = mileageChanged ? draft.Mileage : current?.Mileage ?? draft.Mileage,
                Status = statusChanged ? draft.Status : current?.Status ?? draft.Status
            };
            await SaveLocalSnapshotAsync(data =>
            {
                if (current is not null && current.Plate != plate)
                    RenameVehicleReferences(data, new Dictionary<string, string> { [current.Plate] = plate });
                SetCatalogItem(data.Vehicles, data.Vehicles.FindIndex(x => x.Id == draft.Id), saved, original is null);
                data.LocalOperations.Add(new(Guid.Parse(operation.Id), operation.Kind, operation.CreatedAtUtc));
            }, [operation]);
        }
        finally { gate.Release(); }
    }

    internal async Task MergeVehiclesAsync(IReadOnlyList<VeiculoDto> confirmed, CancellationToken token)
    {
        await gate.WaitAsync(token);
        try
        {
            var pending = (await database.PendingAsync(scope)).Where(x => x.Kind.StartsWith(VehiclePrefix, StringComparison.Ordinal))
                .Select(x => x.Kind).ToHashSet();
            token.ThrowIfCancellationRequested();
            await SaveLocalSnapshotAsync(data =>
            {
                var byId = confirmed.ToDictionary(x => x.Id);
                var serverPlates = confirmed.Select(x => x.Placa).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var drafts = data.Vehicles.Where(x => pending.Contains(VehiclePrefix + x.Id)).ToList();
                var draftPlates = drafts.Select(x => x.Plate).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var visible = confirmed.Where(x => !pending.Contains(VehiclePrefix + x.Id) && !draftPlates.Contains(x.Placa)).ToArray();
                var visibleById = visible.ToDictionary(x => x.Id);
                // Os módulos locais ainda referenciam a placa. Atualize os vínculos na mesma gravação.
                var renamed = data.Vehicles
                    .Where(x => visibleById.TryGetValue(x.Id, out var replacement) && replacement.Placa != x.Plate)
                    .ToDictionary(x => x.Plate, x => visibleById[x.Id].Placa);
                RenameVehicleReferences(data, renamed);
                var localOnly = data.Vehicles.Where(x => !pending.Contains(VehiclePrefix + x.Id) &&
                    !byId.ContainsKey(x.Id) && !serverPlates.Contains(ValidacaoVeiculo.NormalizarPlaca(x.Plate) ?? x.Plate));
                data.Vehicles = drafts.Concat(localOnly).Concat(visible.Select(x => ProjectVehicle(data, x)))
                    .OrderBy(x => x.Plate, StringComparer.Ordinal).ToList();
                data.VehicleCatalog = confirmed.OrderBy(x => x.Placa, StringComparer.Ordinal).ToList();
            }, []);
        }
        finally { gate.Release(); }
    }

    private static void RenameVehicleReferences(FleetData data, IReadOnlyDictionary<string, string> renamed)
    {
        if (renamed.Count == 0) return;
        data.Trips = data.Trips.Select(x => renamed.TryGetValue(x.Plate, out var plate) ? x with { Plate = plate } : x).ToList();
        data.Maintenances = data.Maintenances.Select(x => renamed.TryGetValue(x.Plate, out var plate) ? x with { Plate = plate } : x).ToList();
        data.Refuelings = data.Refuelings.Select(x => renamed.TryGetValue(x.Plate, out var plate) ? x with { Plate = plate } : x).ToList();
    }

    private static Vehicle ProjectVehicle(FleetData data, VeiculoDto item)
    {
        var trips = data.Trips.Where(x => x.Plate == item.Placa).ToArray();
        var odometer = trips.Select(x => x.FinalMileage ?? x.InitialMileage).Append(item.HodometroKm).Max();
        var status = item.Status switch
        {
            StatusVeiculo.Inativo => "Inativo",
            StatusVeiculo.EmViagem => "Em viagem",
            StatusVeiculo.EmManutencao => "Em manutenção",
            _ when trips.Any(x => x.FinalMileage is null) => "Em viagem",
            _ when data.Maintenances.Any(x => x.Plate == item.Placa && x.Status == "Pendente") => "Em manutenção",
            _ => "Disponível"
        };
        return new Vehicle(item.Placa, item.Modelo, item.AnoFabricacao, odometer, status)
        {
            Id = item.Id,
            Brand = item.Marca,
            CapacityTons = item.CapacidadeToneladas
        };
    }

    private static bool IsManual(string status) => status is "Disponível" or "Inativo";
    private static StatusVeiculo ManualStatus(string status) =>
        status == "Inativo" ? StatusVeiculo.Inativo : StatusVeiculo.Disponivel;
}
