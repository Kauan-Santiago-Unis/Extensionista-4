using System.Text.Json;
using Aplicativo.Core.Application.Command;
using Aplicativo.Core.Application.DTO;
using Aplicativo.Core.Domain.Enum;
using Aplicativo.Core.Models;
using Aplicativo.Core.Validation;

namespace Aplicativo.Mobile.Data.Local;

internal sealed record TripClose(Guid VehicleId, FecharViagemCommand Command);

public partial class FleetStore
{
    internal const string TripOpenPrefix = "fleet:trip:open:";
    internal const string TripClosePrefix = "fleet:trip:close:";

    internal async Task<OpcoesViagemDto> TripFormOptionsAsync(bool managesFleet)
    {
        await gate.WaitAsync();
        try { return TripFormOptions(managesFleet, await database.PendingAsync(scope)); }
        finally { gate.Release(); }
    }

    private OpcoesViagemDto TripFormOptions(bool managesFleet, IReadOnlyCollection<PendingSyncOperation> pending)
    {
        var options = Data.TripOptions ?? new([], [], []);
        var vehicles = options.Veiculos.ToDictionary(x => x.Id);
        var routes = options.Rotas.ToDictionary(x => x.Id);
        var keys = pending.Select(x => x.Kind).ToHashSet();
        if (managesFleet)
        {
            foreach (var item in Data.Vehicles)
            {
                if (!vehicles.ContainsKey(item.Id) && !IsServerVehicle(item.Id) && !keys.Contains(VehiclePrefix + item.Id))
                    continue;
                vehicles[item.Id] = new(item.Id, item.Plate, item.Mileage, item.Status == "Disponível"
                    ? StatusVeiculo.Disponivel : StatusVeiculo.Inativo);
            }
            foreach (var route in Data.Routes.Where(x => routes.ContainsKey(x.Id) || keys.Contains(RoutePrefix + x.Id)))
                routes[route.Id] = new(route.Id, route.Origin, route.Destination, route.EstimatedKm);
        }

        var available = vehicles.Values.Where(x => x.Status == StatusVeiculo.Disponivel &&
            !Data.Trips.Any(t => (t.VehicleId == x.Id || t.VehicleId is null && t.Plate == x.Placa) && !t.FinalMileage.HasValue) &&
            !Data.Maintenances.Any(m => (m.VehicleId == x.Id || m.VehicleId is null && m.Plate == x.Placa) && m.Status == "Pendente"))
            .Select(x => x with { HodometroKm = TripMileage(Data, x) }).OrderBy(x => x.Placa).ToArray();
        var drivers = options.Motoristas.Where(x => DriverAvailable(Data, x.Id.ToString("D"))).ToArray();
        return new(available, routes.Values.OrderBy(x => x.Origem).ThenBy(x => x.Destino).ToArray(), drivers);

    }

    internal async Task OpenTripAsync(AbrirViagemCommand command, bool managesFleet)
    {
        if (IsDemo || command.Id is not Guid id || id == Guid.Empty || command.IniciadaEmUtc is not { } started ||
            started.UtcDateTime == DateTime.MinValue || started > DateTimeOffset.UtcNow)
            throw new ArgumentException("Informe uma viagem válida.");

        await gate.WaitAsync();
        try
        {
            var pending = await database.PendingAsync(scope);
            var options = TripFormOptions(managesFleet, pending);
            var vehicle = options.Veiculos.SingleOrDefault(x => x.Id == command.VeiculoId)
                ?? throw new ArgumentException("Selecione um veículo disponível.");
            var route = options.Rotas.SingleOrDefault(x => x.Id == command.RotaId)
                ?? throw new ArgumentException("Selecione uma rota válida.");
            var driver = options.Motoristas.SingleOrDefault(x => x.Id == command.MotoristaId);
            if (driver is null || (!managesFleet && scope != $"user:{driver.Id:D}"))
                throw new ArgumentException("Selecione um motorista disponível com acesso a Viagens e sem viagem em andamento.");
            if (command.HodometroInicialKm < vehicle.HodometroKm)
                throw new ArgumentException("O hodômetro inicial não pode ser menor que o atual do veículo.");
            if (Data.Trips.Any(x => x.Id == id))
                throw new ArgumentException("Esta viagem já está registrada.");

            var trip = new Trip(id, vehicle.Placa, route.Id, driver.Id.ToString("D"),
                command.HodometroInicialKm, started.LocalDateTime)
            {
                VehicleId = vehicle.Id, DriverName = driver.Nome, RouteLabel = $"{route.Origem} → {route.Destino}"
            };
            var operation = FinanceOperation(TripOpenPrefix + id, command);
            await SaveLocalSnapshotAsync(data =>
            {
                data.Trips.Add(trip);
                SetTripVehicleState(data, vehicle.Id, trip.InitialMileage, active: true);
                LogTripOperation(data, operation);
            }, [operation]);
        }
        finally { gate.Release(); }
    }

    internal async Task CloseTripAsync(Guid id, int final, bool managesFleet)
    {
        await gate.WaitAsync();
        try
        {
            var trip = Data.Trips.SingleOrDefault(x => x.Id == id);
            if (IsDemo || trip?.VehicleId is not Guid vehicleId || (!managesFleet && scope != $"user:{trip.DriverId}"))
                throw new ArgumentException("Viagem indisponível para fechamento.");
            if (trip.FinalMileage == final) return;
            if (trip.FinalMileage.HasValue) throw new ArgumentException("Esta viagem já foi concluída.");
            _ = TripValidation.Distance(trip.InitialMileage, final);
            var mileage = Data.Vehicles.FirstOrDefault(x => x.Id == vehicleId)?.Mileage ??
                Data.TripOptions?.Veiculos.FirstOrDefault(x => x.Id == vehicleId)?.HodometroKm ?? trip.InitialMileage;
            if (final < mileage)
                throw new ArgumentException("O hodômetro final não pode ser menor que o atual do veículo.");

            var now = DateTimeOffset.UtcNow;
            if (now.UtcDateTime < trip.StartedAt.ToUniversalTime())
                throw new ArgumentException("O fechamento deve ocorrer após a abertura da viagem.");
            var operation = FinanceOperation(TripClosePrefix + id, new TripClose(vehicleId, new(final, now)));
            await SaveLocalSnapshotAsync(data =>
            {
                data.Trips[data.Trips.IndexOf(trip)] = trip with { FinalMileage = final, FinishedAt = now.LocalDateTime };
                SetTripVehicleState(data, vehicleId, final, active: false);
                LogTripOperation(data, operation);
            }, [operation]);
        }
        finally { gate.Release(); }
    }

    internal async Task MergeTripsAsync(OpcoesViagemDto? options, IReadOnlyCollection<ViagemDto> items, CancellationToken token)
    {
        if (options is null && items.Count == 0) return;
        await gate.WaitAsync(token);
        try
        {
            var operations = await database.PendingAsync(scope);
            var pending = operations.Where(x => IsTripKind(x.Kind)).ToDictionary(x => x.Kind);
            var pendingVehicles = operations.Where(x => x.Kind.StartsWith(VehiclePrefix, StringComparison.Ordinal))
                .Select(x => x.Kind).ToHashSet();
            token.ThrowIfCancellationRequested();
            await SaveLocalSnapshotAsync(data =>
            {
                if (options is not null) data.TripOptions = options;
                var trips = data.Trips.ToDictionary(x => x.Id);
                foreach (var item in items)
                {
                    if (pending.ContainsKey(TripOpenPrefix + item.Id)) continue;
                    var final = item.HodometroFinalKm;
                    var finished = item.FinalizadaEmUtc?.ToLocalTime();
                    if (!final.HasValue && pending.TryGetValue(TripClosePrefix + item.Id, out var op) &&
                        JsonSerializer.Deserialize<TripClose>(op.Payload) is { } closing)
                    {
                        final = closing.Command.HodometroFinalKm;
                        finished = closing.Command.FinalizadaEmUtc?.LocalDateTime;
                    }
                    var plate = data.Vehicles.FirstOrDefault(x => x.Id == item.VeiculoId)?.Plate ?? item.Placa;
                    trips[item.Id] = new Trip(item.Id, plate, item.RotaId, item.MotoristaId.ToString("D"),
                        item.HodometroInicialKm, item.IniciadaEmUtc.ToLocalTime())
                    {
                        VehicleId = item.VeiculoId, DriverName = item.MotoristaNome, RouteLabel = $"{item.Origem} → {item.Destino}",
                        FinalMileage = final, FinishedAt = finished
                    };
                }
                data.Trips = trips.Values.OrderByDescending(x => x.StartedAt).ThenBy(x => x.Id).ToList();
                if (options is not null)
                {
                    var usedVehicles = data.Trips.Where(x => x.VehicleId.HasValue).Select(x => x.VehicleId!.Value).ToHashSet();
                    foreach (var vehicle in options.Veiculos.Where(x => usedVehicles.Contains(x.Id) &&
                        !pendingVehicles.Contains(VehiclePrefix + x.Id) &&
                        x.Status is StatusVeiculo.Disponivel or StatusVeiculo.EmViagem))
                    {
                        var active = data.Trips.Any(x => (x.VehicleId == vehicle.Id || x.VehicleId is null && x.Plate == vehicle.Placa) &&
                            !x.FinalMileage.HasValue);
                        SetTripVehicleState(data, vehicle.Id, TripMileage(data, vehicle), active || vehicle.Status == StatusVeiculo.EmViagem);
                    }
                }
            }, []);
        }
        finally { gate.Release(); }
    }

    internal static bool IsTripKind(string kind) =>
        kind.StartsWith(TripOpenPrefix, StringComparison.Ordinal) || kind.StartsWith(TripClosePrefix, StringComparison.Ordinal);

    internal static Guid? VehicleOfTripOperation(PendingSyncOperation operation) =>
        operation.Kind.StartsWith(TripOpenPrefix, StringComparison.Ordinal)
            ? JsonSerializer.Deserialize<AbrirViagemCommand>(operation.Payload)?.VeiculoId
            : JsonSerializer.Deserialize<TripClose>(operation.Payload)?.VehicleId;

    private static int TripMileage(FleetData data, VeiculoViagemDto vehicle) =>
        data.Trips.Where(x => x.VehicleId == vehicle.Id || x.VehicleId is null && x.Plate == vehicle.Placa)
            .Select(x => x.FinalMileage ?? x.InitialMileage).Append(vehicle.HodometroKm).Max();

    private static void SetTripVehicleState(FleetData data, Guid id, int mileage, bool active)
    {
        var index = data.Vehicles.FindIndex(x => x.Id == id);
        if (index < 0 || data.Vehicles[index].Status == "Inativo") return;
        var vehicle = data.Vehicles[index];
        var maintenance = data.Maintenances.Any(x => (x.VehicleId == id || x.VehicleId is null && x.Plate == vehicle.Plate) &&
            x.Status == "Pendente");
        data.Vehicles[index] = vehicle with
        {
            Mileage = mileage,
            Status = active ? "Em viagem" : maintenance ? "Em manutenção" : "Disponível"
        };
    }

    private static void LogTripOperation(FleetData data, PendingSyncOperation operation) =>
        data.LocalOperations.Add(new(Guid.Parse(operation.Id), operation.Kind, operation.CreatedAtUtc));
}
