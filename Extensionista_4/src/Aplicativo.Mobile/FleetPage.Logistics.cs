using Aplicativo.Core.Common.Validation;
using Aplicativo.Mobile.Data.Local;
using Aplicativo.Mobile.Views;
using static Aplicativo.Mobile.Views.Ui;
namespace Aplicativo.Mobile;

public partial class FleetPage
{
    private void Trips()
    {
        Header("Viagens", () => OpenForm("trip"));
        if (store.IsDemo)
            body.Add(Text("As viagens da demonstração ficam neste dispositivo.", 12, Muted));
        if (Can("route")) body.Add(Button("Gerenciar rotas", () => Go(7), true));
        var canSeeAll = store.IsDemo ? role != "Operador/Motorista" : Can("manageFleet");
        var records = store.Data.Trips.Where(t => canSeeAll || t.DriverId == Actor).OrderByDescending(t => t.StartedAt).ToList();
        foreach (var t in records)
        {
            var route = store.Data.Routes.FirstOrDefault(r => r.Id == t.RouteId);
            var content = Stack(Row(Text(t.Plate, 16, bold: true), Badge(t.Status)),
                Text(route?.ToString() ?? t.RouteLabel ?? "Rota não encontrada", 13),
                Text($"Motorista: {t.DriverName ?? store.Data.Users.FirstOrDefault(u => u.Id == t.DriverId)?.Name}", 12, Muted),
                Text($"Início: {t.InitialMileage} km • {t.StartedAt:dd/MM HH:mm}", 12));
            if (t.FinalMileage is null) content.Add(Button("Fechar viagem", async () =>
            {
                var input = await DisplayPromptAsync("Fechar viagem", "Hodômetro final (maior que o inicial)", "Concluir", "Cancelar", keyboard: Keyboard.Numeric);
                if (input is null) return;
                if (!int.TryParse(input, out var final)) { await DisplayAlertAsync("Valor inválido", "Informe um hodômetro inteiro.", "OK"); return; }
                if (t.VehicleId.HasValue)
                {
                    await UpdateCatalogStatusAsync("trips", () => store.CloseTripAsync(t.Id, final, Can("manageFleet")));
                    return;
                }
                await Mutate("trips", d => { var current = d.Trips.Single(x => x.Id == t.Id); if (role == "Operador/Motorista" && current.DriverId != Actor) throw new ArgumentException("Acesso negado a esta viagem."); FleetStore.FinishTrip(d, t.Id, final); }, "trip-finish");
            }));
            else content.Add(Text($"Final: {t.FinalMileage} km • Rodados: {t.Distance} km", 13, Blue, true));
            if (t.VehicleId.HasValue)
            {
                AddSyncStatus(content, FleetStore.TripOpenPrefix + t.Id, "Abertura • ");
                AddSyncStatus(content, FleetStore.TripClosePrefix + t.Id, "Fechamento • ");
            }
            else if (!store.IsDemo)
                content.Add(Text("Somente neste dispositivo", 12, Muted));
            body.Add(Card(content));
        }
        if (records.Count == 0) body.Add(Empty("Sem viagens para este perfil. Abra uma viagem com um veículo disponível."));
    }
    private void Routes()
    {
        Header("Rotas", () => OpenForm("route"));
        var backToTrips = TabAllowed(6);
        body.Add(Button(backToTrips ? "Voltar às viagens" : "Voltar à frota", () => Go(backToTrips ? 6 : 1), true));
        foreach (var route in store.Data.Routes)
        {
            var card = Stack(Text(route.ToString(), 16, bold: true),
                Text($"Distância estimada: {route.EstimatedKm.ToString("0.###", Br)} km", 13, Muted));
            if (!store.IsDemo)
            {
                AddSyncStatus(card, FleetStore.RoutePrefix + route.Id);
                card.Add(Button("Editar rota", () => OpenForm("route", route), true));
            }
            body.Add(Card(card));
        }
        if (store.Data.Routes.Count == 0) body.Add(Empty("Cadastre uma origem e um destino."));
    }
    private void Maintenances()
    {
        Header("Manutenções", () => OpenForm("maintenance")); body.Add(Button("Voltar à frota", () => Go(1), true));
        body.Add(Filters(["Todos", "Pendentes", "Concluídas"], maintenanceFilter, value => { maintenanceFilter = value; Render(); }));
        var records = store.Data.Maintenances.Where(m => maintenanceFilter == "Todos" || m.Status == (maintenanceFilter == "Pendentes" ? "Pendente" : "Concluída")).OrderByDescending(m => m.Date).ToList();
        foreach (var m in records)
        {
            var content = Stack(Row(Text(m.Plate, 16, bold: true), Badge(m.Status)), Text(m.Description), Text($"{Date(m.Date)} • {Money(m.Cost)}"), Text($"Pagamento: {m.PaymentStatus} • {m.PaymentMethod}", 12, Muted));
            if (m.VehicleId.HasValue)
            {
                if (m.Status == "Pendente")
                    content.Add(Button("Concluir serviço", async () =>
                        await UpdateCatalogStatusAsync("maintenance", () => store.CompleteMaintenanceAsync(m.Id)), true));
                if (m.PaymentStatus == "Pendente")
                    content.Add(Button("Registrar pagamento hoje", async () => await PayMaintenanceAsync(m.Id), true));
                AddMaintenanceSyncStatus(content, m.Id);
            }
            else
            {
                if (!store.IsDemo) content.Add(Text("Somente neste dispositivo", 12, Muted));
                if (m.Status == "Pendente") content.Add(Button("Concluir serviço", async () => await Mutate("maintenance", d =>
                {
                    var current = d.Maintenances.Single(x => x.Id == m.Id);
                    d.Maintenances[d.Maintenances.IndexOf(current)] = current with { Status = "Concluída" };
                    var v = d.Vehicles.Single(x => x.Plate == current.Plate);
                    if (!d.Maintenances.Any(x => x.Plate == current.Plate && x.Status == "Pendente"))
                        d.Vehicles[d.Vehicles.IndexOf(v)] = v with { Status = "Disponível" };
                }, "maintenance-complete"), true));
            }
            body.Add(Card(content));
        }
        if (records.Count == 0) body.Add(Empty("Sem manutenções neste filtro."));
    }
    private Task PayMaintenanceAsync(Guid id) => UpdateCatalogStatusAsync("maintenance",
        () => store.PayMaintenanceAsync(id, ValidacaoFinanceira.DataLocal(DateTime.UtcNow)));

    private void AddMaintenanceSyncStatus(VerticalStackLayout card, Guid id)
    {
        AddSyncStatus(card, FleetStore.MaintenanceCreatePrefix + id);
        AddSyncStatus(card, FleetStore.MaintenanceCompletePrefix + id, "Conclusão • ");
        AddSyncStatus(card, FleetStore.MaintenancePaymentPrefix + id, "Pagamento • ");
    }
    private void Fuel()
    {
        Header("Abastecimentos", () => OpenForm("fuel")); body.Add(Button("Voltar à frota", () => Go(1), true));
        var liters = store.Data.Refuelings.Where(x => x.Fuel != "GNV").Sum(x => x.Liters);
        var cubicMeters = store.Data.Refuelings.Where(x => x.Fuel == "GNV").Sum(x => x.Liters);
        body.Add(Card(Stack(Text("Total pago", 12, Colors.White), Text(Money(store.Data.Refuelings.Sum(x => x.Cost)), 28, Colors.White, true),
            Text($"{liters.ToString("0.###", Br)} litros • {cubicMeters.ToString("0.###", Br)} m³ GNV", 12, Colors.White)), Blue));
        foreach (var item in store.Data.Refuelings.OrderByDescending(x => x.Date))
        {
            var unit = item.Fuel == "GNV" ? "m³" : "L";
            var card = Stack(Row(Text(item.Plate, 15, bold: true), Text(Money(item.Cost), 14, Blue)),
                Text($"{item.Fuel} • {item.Liters.ToString("0.###", Br)} {unit} • {Date(item.Date)}", 12, Muted));
            if (item.VehicleId.HasValue)
                AddSyncStatus(card, FleetStore.FuelCreatePrefix + item.Id);
            else if (!store.IsDemo)
                card.Add(Text("Somente neste dispositivo", 12, Muted));
            body.Add(Card(card));
        }
        if (store.Data.Refuelings.Count == 0) body.Add(Empty("Registre o primeiro abastecimento."));
    }
    private void LogisticsStats(bool includeFinancials)
    {
        body.Add(Text("Eficiência logística", 20, Blue, true));
        var indicators = store.DashboardIndicators(periodStart, periodEnd, includeFinancials);
        if (indicators.Trips.Count == 0)
        {
            body.Add(Empty("Sem viagens concluídas com distância registrada neste período."));
            return;
        }

        string Consumption(decimal? value) => value is decimal rate
            ? rate.ToString("N2", Br) + " km/L"
            : "Sem abastecimento em litros";

        body.Add(Card(Stack(Text("Consumo médio estimado", 12, Muted),
            Text(Consumption(indicators.AverageKmPerLiter), 18, Blue, true))));

        if (includeFinancials)
        {
            body.Add(Text("Rotas por lucro acumulado", 16, bold: true));
            if (indicators.RoutesByProfit.Count == 0)
                body.Add(Empty("Vincule receitas ou despesas às viagens para calcular o resultado das rotas."));
            foreach (var route in indicators.RoutesByProfit.Take(3))
                body.Add(Card(Row(Text(route.Route), Text(Money(route.Profit), 16, route.Profit < 0 ? Red : Green))));

            if (indicators.VehiclesByCost.Count > 0)
            {
                body.Add(Text("Top 3 veículos por maior custo/km", 16, bold: true));
                foreach (var vehicle in indicators.VehiclesByCost.Take(3))
                    body.Add(Card(Row(Text(vehicle.Plate), Text(Money(vehicle.CostPerKm) + "/km", 16, Blue))));
            }
        }

        body.Add(Text(includeFinancials ? "Rentabilidade por viagem" : "Consumo por viagem", 16, bold: true));
        foreach (var row in indicators.Trips)
        {
            var trip = row.Trip;
            var content = Stack(Text(row.Route, 15, bold: true),
                Text($"{trip.Plate} • {trip.Distance} km • {trip.FinishedAt:dd/MM/yyyy}", 12, Muted));
            if (includeFinancials)
            {
                content.Add(Text(row.Profit is decimal profit ? $"Resultado: {Money(profit)}" : "Sem lançamentos vinculados", 13));
                content.Add(Text(row.CostPerKm is decimal cost ? $"Custo por km: {Money(cost)}" : "Sem despesas vinculadas", 13));
            }
            content.Add(Text($"Consumo estimado: {Consumption(row.KmPerLiter)}", 12, Muted));
            body.Add(Card(content));
        }

        body.Add(Text("O período usa a data de conclusão da viagem. O consumo usa abastecimentos vinculados em litros e exclui GNV.", 11, Muted));
        if (includeFinancials)
            body.Add(Text("O resultado inclui receitas e despesas vinculadas, inclusive pendentes. O abastecimento vinculado entra como despesa.", 11, Muted));
    }
}
