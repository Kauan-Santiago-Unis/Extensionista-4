using System.Text.Json;
using Aplicativo.Core.Models;
using Aplicativo.Mobile.Data.Local;

namespace Aplicativo.Mobile.Services;

public sealed class DemoStore : FleetStore
{
    private readonly string path = Path.Combine(FileSystem.AppDataDirectory, "fleet-demo.json");
    private bool recoveryCopied;

    public DemoStore() : this(new LocalDatabase(Path.Combine(FileSystem.AppDataDirectory, "logtrack.db3"))) { }

    public DemoStore(LocalDatabase database) : base(database, "demo") { }

    public string? LoadWarning { get; private set; }

    protected override async Task<FleetData> CreateInitialDataAsync()
    {
        LoadWarning = null;
        if (File.Exists(path))
        {
            try
            {
                var data = JsonSerializer.Deserialize<FleetData>(await File.ReadAllTextAsync(path)) ?? throw new JsonException();
                if (data.Vehicles is null || data.Maintenances is null || data.Refuelings is null ||
                    data.Transactions is null || data.Categories is null || data.PaymentMethods is null ||
                    data.Routes is null || data.Trips is null || data.Debts is null ||
                    data.Users is null || data.LocalOperations is null)
                {
                    throw new JsonException();
                }

                if (data.SchemaVersion < 2)
                {
                    data.Vehicles = data.Vehicles.Select(v => v with { Status = v.Status == "Ativo" ? "Disponível" : v.Status }).ToList();
                    data.Maintenances = data.Maintenances.Select(m => m with
                    {
                        PaymentStatus = m.Status == "Concluída" ? "Pago/Recebido" : "Pendente",
                        PaidAt = m.Status == "Concluída" ? m.Date : null
                    }).ToList();
                    data.SchemaVersion = 2;
                }

                return data;
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
            {
                LoadWarning = "Não foi possível ler os dados locais. A demonstração foi carregada; o arquivo original será preservado como cópia antes de salvar.";
            }
        }

        var day = DateTime.Today;
        return new FleetData
        {
            SchemaVersion = 2,
            Vehicles = [new("ABC-1D23", "Strada", 2022, 45230, "Disponível") { Brand = "Fiat", CapacityTons = 0.7m }, new("DEF-4G56", "Delivery", 2021, 78150, "Em manutenção") { Brand = "Volkswagen", CapacityTons = 4 }, new("GHI-7J89", "Master", 2023, 12000, "Disponível") { Brand = "Renault", CapacityTons = 1.5m }, new("JKL-0M12", "Hilux", 2020, 102500, "Inativo") { Brand = "Toyota", CapacityTons = 1 }],
            Maintenances = [new("DEF-4G56", "Troca de óleo", day.AddDays(-2), 280, "Pendente") { DueDate = day.AddDays(10), PaymentMethod = "Boleto" }, new("ABC-1D23", "Alinhamento", day.AddDays(-4), 150, "Concluída") { PaymentStatus = "Pago/Recebido", PaidAt = day.AddDays(-4), PaymentMethod = "Pix" }],
            Refuelings = [new("ABC-1D23", "Diesel", 120, 780, day.AddDays(-1)), new("DEF-4G56", "Diesel", 95, 617.50m, day.AddDays(-3))],
            Transactions = [new("Frete - Cliente ABC", "Frete", 3500, day.AddDays(-1)) { PaymentMethod = "Pix", PaidAt = day.AddDays(-1) }, new("Frete a receber", "Frete", 2200, day) { Status = "Pendente", DueDate = day.AddDays(7), PaymentMethod = "Boleto" }],
            Routes = [new(Guid.NewGuid(), "São Paulo/SP", "Campinas/SP", 99)]
        };

    }

    public override Task SaveAsync()
    {
        if (LoadWarning is not null && !recoveryCopied && File.Exists(path))
        {
            File.Copy(path, path + ".recovery-" + DateTime.UtcNow.Ticks, false);
            recoveryCopied = true;
        }

        return base.SaveAsync();
    }
}
