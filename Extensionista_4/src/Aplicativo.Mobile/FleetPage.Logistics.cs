using Aplicativo.Core.Application.DTO;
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
        var (start, end) = SelectedLogisticsPeriod;
        var cached = store.IsDemo ? null : store.CachedLogistics(start, end);
        var report = cached ?? LocalLogistics(start, end, includeFinancials);
        var showTripAmounts = cached is not null || includeFinancials;
        if (!store.IsDemo && cached is null)
            body.Add(Text("Indicadores do servidor ainda não sincronizados para este período.", 12, Muted));

        string Consumption(decimal? value) => value is decimal rate
            ? rate.ToString("N2", Br) + " km/L"
            : "Sem abastecimento em litros";

        body.Add(Row(
            Card(Stack(Text("Viagens concluídas no período", 12, Muted), Text(report.ViagensConcluidas.ToString(Br), 18, Blue, true))),
            Card(Stack(Text("Veículos em viagem", 12, Muted), Text(report.VeiculosEmViagem.ToString(Br), 18, Blue, true)))));
        if (report.Viagens.Count == 0)
        {
            body.Add(Empty("Sem viagens concluídas com distância registrada neste período."));
            return;
        }

        body.Add(Card(Stack(Text("Consumo médio estimado", 12, Muted),
            Text(Consumption(report.ConsumoMedioKmPorLitro), 18, Blue, true))));

        if (showTripAmounts)
        {
            if (report.RotaMaiorCusto is { } highest)
                body.Add(Card(Stack(Text("Rota de maior custo", 12, Muted),
                    Row(Text(highest.Rota, 16, bold: true), Text(Money(highest.CustoTotal), 16, Blue, true)))));
            else
                body.Add(Text("Nenhum custo vinculado às rotas do período.", 12, Muted));
            body.Add(Text("Rotas por lucro acumulado", 16, bold: true));
            if (report.RotasPorLucro.Count == 0)
                body.Add(Empty("Vincule receitas ou despesas às viagens para calcular o resultado das rotas."));
            foreach (var route in report.RotasPorLucro)
                body.Add(Card(Row(Text(route.Rota), Text(Money(route.Lucro), 16, route.Lucro < 0 ? Red : Green))));

            if (report.VeiculosPorCusto.Count > 0)
            {
                body.Add(Text("Top 3 veículos por maior custo/km", 16, bold: true));
                foreach (var vehicle in report.VeiculosPorCusto)
                    body.Add(Card(Row(Text(vehicle.Placa), Text(Money(vehicle.CustoPorKm) + "/km", 16, Blue))));
            }
        }

        body.Add(Text(showTripAmounts ? "Rentabilidade por viagem" : "Consumo por viagem", 16, bold: true));
        foreach (var trip in report.Viagens)
        {
            var finalDate = ValidacaoFinanceira.DataLocal(trip.FinalizadaEmUtc.ToUniversalTime());
            var content = Stack(Text(trip.Rota, 15, bold: true),
                Text($"{trip.Placa} • {trip.DistanciaKm} km • {finalDate:dd/MM/yyyy}", 12, Muted));
            if (showTripAmounts)
            {
                content.Add(Text(trip.Lucro is decimal profit ? $"Resultado: {Money(profit)}" : "Sem lançamentos vinculados", 13));
                content.Add(Text(trip.CustoPorKm is decimal cost ? $"Custo por km: {Money(cost)}" : "Sem despesas vinculadas", 13));
            }
            content.Add(Text($"Consumo estimado: {Consumption(trip.ConsumoKmPorLitro)}", 12, Muted));
            body.Add(Card(content));
        }

        body.Add(Text("O período usa a data de conclusão da viagem. O consumo usa abastecimentos vinculados em litros e exclui GNV.", 11, Muted));
        if (showTripAmounts)
            body.Add(Text("O resultado inclui receitas e despesas vinculadas, inclusive pendentes. O abastecimento vinculado entra como despesa.", 11, Muted));
    }

    private IndicadoresLogisticosDto LocalLogistics(DateOnly start, DateOnly end, bool includeFinancials)
    {
        var local = store.DashboardIndicators(periodStart, periodEnd, includeFinancials);
        var activeVehicles = store.Data.Trips.Where(x => x.FinishedAt is null)
            .Select(x => x.Plate).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        return new(start, end, local.Trips.Count, activeVehicles, local.AverageKmPerLiter,
            local.Trips.Select(x => new IndicadorViagemDto(x.Trip.Id, x.Trip.RouteId, x.Route, x.Trip.Plate,
                x.Trip.FinishedAt!.Value.ToUniversalTime(), x.Trip.Distance, x.Profit, x.CostPerKm, x.KmPerLiter)).ToArray(),
            local.RoutesByProfit.Take(3).Select(x => new RotaPorLucroDto(x.Route, x.Profit)).ToArray(),
            local.VehiclesByCost.Take(3).Select(x => new VeiculoPorCustoDto(x.Plate, x.CostPerKm)).ToArray(),
            local.HighestCostRoute is { } highest ? new(highest.RouteId, highest.Route, highest.Cost) : null);
    }
}
