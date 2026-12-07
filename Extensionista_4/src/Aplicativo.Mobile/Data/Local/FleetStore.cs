using System.Text;
using System.Text.Json;
using Aplicativo.Core.Application.Query;
using Aplicativo.Core.Models;

namespace Aplicativo.Mobile.Data.Local;

public partial class FleetStore
{
    private readonly LocalDatabase database;
    private readonly string scope;
    private readonly SemaphoreSlim gate = new(1, 1);

    protected FleetStore(LocalDatabase database, string scope)
    {
        this.database = database;
        this.scope = scope;
    }

    public static FleetStore ForAccount(LocalDatabase database, Guid userId)
    {
        if (userId == Guid.Empty)
            throw new ArgumentException("O identificador da conta é inválido.", nameof(userId));

        return new FleetStore(database, $"user:{userId:D}");
    }

    public FleetData Data { get; private set; } = EmptyData();

    public string ReceiptDirectory => scope == "demo"
        ? Path.Combine(Path.GetDirectoryName(database.DatabasePath)!, "receipts")
        : Path.Combine(Path.GetDirectoryName(database.DatabasePath)!, "accounts", scope["user:".Length..], "receipts");

    public async Task LoadAsync()
    {
        await gate.WaitAsync();
        try
        {
            var saved = await database.ReadAsync(scope);
            if (saved is not null)
            {
                try
                {
                    Data = JsonSerializer.Deserialize<FleetData>(saved) ?? throw new JsonException();
                }
                catch (JsonException ex)
                {
                    throw new IOException("Banco local inválido; conteúdo preservado.", ex);
                }
            }
            else
            {
                Data = await CreateInitialDataAsync();
                await SaveAsync();
            }
            await LoadReadModelsAsync();
        }
        finally
        {
            gate.Release();
        }
    }

    protected virtual Task<FleetData> CreateInitialDataAsync() => Task.FromResult(EmptyData());

    private static FleetData EmptyData() => new()
    {
        SchemaVersion = 2,
        UserName = string.Empty,
        Categories = [],
        PaymentMethods = [],
        Users = []
    };

    public virtual Task SaveAsync() => database.SaveAsync(JsonSerializer.Serialize(Data), scope: scope);

    private async Task SaveLocalSnapshotAsync(Action<FleetData> change, IReadOnlyList<PendingSyncOperation> operations)
    {
        var original = JsonSerializer.Serialize(Data);
        try
        {
            change(Data);
            var snapshot = JsonSerializer.Serialize(Data);
            if (snapshot != original || operations.Count != 0)
                await database.SaveSnapshotAsync(snapshot, operations, scope, replaceByKind: true);
        }
        catch
        {
            Data = JsonSerializer.Deserialize<FleetData>(original)!;
            throw;
        }
    }

    public async Task CommitAsync(Action<FleetData> mutation, string kind)
    {
        await gate.WaitAsync();
        try
        {
            var snapshot = JsonSerializer.Serialize(Data);
            try
            {
                mutation(Data);
                var id = Guid.NewGuid();
                var now = DateTime.UtcNow;
                Data.LocalOperations.Add(new(id, kind, now));
                var payload = JsonSerializer.Serialize(Data);
                var syncData = JsonSerializer.Deserialize<FleetData>(payload)!;
                syncData.LocalOperations.Clear();
                syncData.Transactions = syncData.Transactions.Select(t => t with { ReceiptPath = null }).ToList();
                await database.SaveAsync(payload, new PendingSyncOperation
                {
                    Id = id.ToString(),
                    Scope = scope,
                    Kind = kind,
                    Payload = JsonSerializer.Serialize(syncData),
                    CreatedAtUtc = now
                }, scope);
            }
            catch
            {
                Data = JsonSerializer.Deserialize<FleetData>(snapshot)!;
                throw;
            }
        }
        finally
        {
            gate.Release();
        }
    }

    public IEnumerable<Transaction> Ledger
    {
        get
        {
            var manutencoesLocais = Data.Maintenances.Select(x => x.Id).ToHashSet();
            return Data.Transactions.Where(x => x.ManutencaoId is not Guid id || !manutencoesLocais.Contains(id))
                .Concat(Data.Refuelings.Select(x => new Transaction($"Abastecimento - {x.Plate}", "Combustível", -x.Cost, x.Date) { Id = x.Id, PaidAt = x.Date, TripId = x.TripId, Source = "Abastecimento" }))
                .Concat(Data.Maintenances.Select(x => new Transaction($"Manutenção - {x.Plate}", "Manutenção", -x.Cost, x.Date) { Id = x.Id, Status = x.PaymentStatus, PaidAt = x.PaidAt, DueDate = x.DueDate, PaymentMethod = x.PaymentMethod, Source = "Manutenção" }));
        }
    }
    public decimal Balance => Ledger.Where(x => x.Status == "Pago/Recebido").Sum(x => x.Amount);
    internal TripIndicators DashboardIndicators(DateTime from, DateTime through, bool includeFinancials) =>
        TripIndicators.Calculate(Data.Trips, Data.Routes, includeFinancials ? Ledger : [],
            Data.Refuelings, from, through);

    public decimal Forecast(DateTime end) => Balance + Ledger.Where(x => x.Status == "Pendente" && x.DueDate is DateTime due && due.Date <= end.Date).Sum(x => x.Amount);
    internal static bool DriverAvailable(FleetData data, string driverId) =>
        !data.Trips.Any(t => t.FinalMileage is null && string.Equals(t.DriverId, driverId, StringComparison.OrdinalIgnoreCase));

    public static void AddTrip(FleetData data, Trip trip)
    {
        var vehicle = data.Vehicles.Single(x => x.Plate == trip.Plate);
        if (!DriverAvailable(data, trip.DriverId)) throw new ArgumentException("Este motorista já está em uma viagem em andamento.");
        if (vehicle.Status != "Disponível" || data.Trips.Any(t => t.Plate == trip.Plate && t.FinalMileage is null)) throw new ArgumentException("O veículo não está disponível.");
        if (trip.InitialMileage < vehicle.Mileage) throw new ArgumentException("O hodômetro inicial não pode ser menor que o atual.");
        if (!data.Routes.Any(r => r.Id == trip.RouteId) || !data.Users.Any(u => u.Id == trip.DriverId && u.Approved && u.Role == "Operador/Motorista")) throw new ArgumentException("Selecione rota e motorista válidos.");
        data.Trips.Add(trip);
        data.Vehicles[data.Vehicles.IndexOf(vehicle)] = vehicle with { Status = "Em viagem", Mileage = trip.InitialMileage };
    }
    public static void FinishTrip(FleetData data, Guid id, int final)
    {
        var trip = data.Trips.Single(t => t.Id == id);
        if (trip.FinalMileage is not null) throw new ArgumentException("Esta viagem já foi concluída.");
        _ = Aplicativo.Core.Validation.TripValidation.Distance(trip.InitialMileage, final);
        data.Trips[data.Trips.IndexOf(trip)] = trip with { FinalMileage = final, FinishedAt = DateTime.Now };
        var vehicle = data.Vehicles.Single(v => v.Plate == trip.Plate);
        data.Vehicles[data.Vehicles.IndexOf(vehicle)] = vehicle with { Mileage = final, Status = data.Maintenances.Any(m => m.Plate == trip.Plate && m.Status == "Pendente") ? "Em manutenção" : "Disponível" };
    }
    public static void AddDebt(FleetData data, Debt debt, string payment, string source = "Manual")
    {
        if (debt.Installments is < 1 or > 360 || debt.InstallmentAmount <= 0) throw new ArgumentException("Informe de 1 a 360 parcelas e valor positivo.");
        var category = data.Categories.Single(c => c.Id == debt.CategoryId && c.Active && c.Type == "Saída");
        data.Debts.Add(debt);
        for (var i = 0; i < debt.Installments; i++)
            data.Transactions.Add(new(debt.Description + $" ({i + 1}/{debt.Installments})", category.Title, -debt.InstallmentAmount, DateTime.Today) { Status = "Pendente", DueDate = debt.FirstDueDate.AddMonths(i), DebtId = debt.Id, CategoryId = category.Id, PaymentMethod = payment, Source = source, InstallmentNumber = i + 1 });
    }
    public static string Csv(IEnumerable<Transaction> rows)
    {
        static string Quote(string? value)
        {
            value ??= "";
            if (value.TrimStart().StartsWith('=') || value.TrimStart().StartsWith('+') || value.TrimStart().StartsWith('-') || value.TrimStart().StartsWith('@')) value = "'" + value;
            return "\"" + value.Replace("\"", "\"\"") + "\"";
        }
        var lines = new List<string> { "Data;Descrição;Categoria;Valor;Status" };
        lines.AddRange(rows.Select(x => string.Join(';', Quote(x.ReferenceDate.ToString("dd/MM/yyyy")), Quote(x.Description), Quote(x.Category), x.Amount.ToString("0.00", System.Globalization.CultureInfo.GetCultureInfo("pt-BR")), Quote(x.Status))));
        return string.Join(Environment.NewLine, lines);
    }
}
