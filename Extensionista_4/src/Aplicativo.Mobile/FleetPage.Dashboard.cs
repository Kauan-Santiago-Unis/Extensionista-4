using Aplicativo.Mobile.Views;
using static Aplicativo.Mobile.Views.Ui;
namespace Aplicativo.Mobile;
public partial class FleetPage
{
    private DateTime periodStart = new(DateTime.Today.Year, DateTime.Today.Month, 1), periodEnd = DateTime.Today;
    private (DateOnly Start, DateOnly End) SelectedLogisticsPeriod =>
        (DateOnly.FromDateTime(periodStart), DateOnly.FromDateTime(periodEnd));
    private int chartMonths = 6;
    private bool reportsExpanded;
    private void Home()
    {
        Header($"Olá, {DisplayName.Split(' ')[0]}!");
        body.Add(Text("Bem-vindo ao LogTrack", 13, Muted));
        var showFinancials = Can("finance");
        var showLogistics = store.IsDemo ? Can("logistics") && Can("trips") : Can("logisticsDashboard");
        if (showFinancials || showLogistics)
        {
            body.Add(Text("Indicadores do período", 18, bold: true));
            PeriodFilter();
            var tiles = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Star)], ColumnSpacing = 10, RowSpacing = 10 };
            var metricCount = 0;
            void AddMetric(string caption, string value, Color color)
            {
                if (metricCount % 2 == 0) tiles.RowDefinitions.Add(new(GridLength.Auto));
                tiles.Add(Card(Stack(Text(caption, 11, Muted), Text(value, 20, color, true))), metricCount % 2, metricCount / 2);
                metricCount++;
            }
            if (showFinancials)
            {
                var periodRecords = store.Ledger.Where(x => x.ReferenceDate.Date >= periodStart && x.ReferenceDate.Date <= periodEnd).ToList();
                var balance = store.Ledger.Where(x => x.Status == "Pago/Recebido" && x.ReferenceDate.Date <= periodEnd).Sum(x => x.Amount);
                AddMetric("Saldo até o fim do período", Money(balance), balance >= 0 ? Green : Red);
                AddMetric("A receber no período", Money(periodRecords.Where(x => x.Status == "Pendente" && x.Amount > 0 && x.DueDate.HasValue).Sum(x => x.Amount)), Green);
                AddMetric("A pagar no período", Money(-periodRecords.Where(x => x.Status == "Pendente" && x.Amount < 0 && x.DueDate.HasValue).Sum(x => x.Amount)), Red);
            }
            if (showLogistics)
                AddMetric("Veículos em viagem", store.Data.Trips.Where(x => x.FinishedAt is null).Select(x => x.Plate).Distinct(StringComparer.OrdinalIgnoreCase).Count().ToString(Br), Blue);
            body.Add(tiles);
        }
        var today = DateTime.Today;
        var monthStart = new DateTime(today.Year, today.Month, 1);
        var summary = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Star)], ColumnSpacing = 10, RowSpacing = 10 };
        var count = 0;
        void AddSummary(string label, string value, Color color)
        {
            if (count % 2 == 0) summary.RowDefinitions.Add(new(GridLength.Auto));
            summary.Add(Card(Stack(Text(label, 12, Muted), Text(value, 20, color, true))), count % 2, count / 2);
            count++;
        }
        if (Can("manageFleet")) AddSummary("Veículos ativos", store.Data.Vehicles.Count(v => v.Status != "Inativo").ToString(), Blue);
        if (Can("maintenance")) AddSummary("Manutenções pendentes", store.Data.Maintenances.Count(m => m.Status == "Pendente").ToString(), Red);
        if (Can("trips")) AddSummary("Km rodados no mês", store.Data.Trips.Where(t => t.FinishedAt >= monthStart && t.FinishedAt < today.AddDays(1)).Sum(t => (long)t.Distance).ToString("N0", Br), Ink);
        if (showFinancials) AddSummary("Gastos no mês", Money(-store.Ledger.Where(r => r.Status == "Pago/Recebido" && r.Amount < 0 && r.ReferenceDate >= monthStart && r.ReferenceDate < today.AddDays(1)).Sum(r => r.Amount)), Ink);
        if (count > 0)
        {
            body.Add(Text("Situação operacional", 18, bold: true));
            body.Add(summary);
        }

        var activities = new List<(DateTime When, string Label)>();
        if (Can("maintenance")) activities.AddRange(store.Data.Maintenances.Select(m => (m.Date, $"{m.Description} • {m.Plate}")));
        if (Can("manageFleet")) activities.AddRange(store.Data.Refuelings.Select(f => (f.Date, $"Abastecimento • {f.Plate}")));
        if (Can("trips")) activities.AddRange(store.Data.Trips.Select(t => (t.FinishedAt ?? t.StartedAt, $"Viagem {t.Status.ToLower(Br)} • {t.Plate}")));
        if (showFinancials) activities.AddRange(store.Data.Transactions.Select(t => (t.UpdatedAt ?? t.CreatedAt, t.Description)));
        body.Add(Text("Últimas atividades", 18, bold: true));
        foreach (var item in activities.Where(a => a.When.Date <= today).OrderByDescending(a => a.When).Take(5))
            body.Add(Card(Stack(Text(item.Label, 14, bold: true), Text(Date(item.When), 12, Muted))));
        if (!activities.Any(a => a.When.Date <= today)) body.Add(Text("Nenhuma atividade registrada.", 13, Muted));
        if (showFinancials || showLogistics)
            body.Add(Button(reportsExpanded ? "Ocultar relatórios" : "Ver relatórios detalhados", () => { reportsExpanded = !reportsExpanded; Render(); }, true));
        if (!reportsExpanded) return;

        if (!showFinancials)
        {
            if (showLogistics) LogisticsStats(includeFinancials: false);
            return;
        }
        var records = store.Ledger.Where(x => x.ReferenceDate.Date >= periodStart && x.ReferenceDate.Date <= periodEnd).ToList();
        if (showLogistics) LogisticsStats(includeFinancials: true);
        body.Add(Text("Fluxo de caixa mensal", 18, bold: true));
        body.Add(StatusFilter("Intervalo do fluxo de caixa",
            chartMonths switch { 3 => "3 meses", 6 => "6 meses", 12 => "1 ano", 24 => "2 anos", _ => "Máximo" },
            ["3 meses", "6 meses", "1 ano", "2 anos", "Máximo"], value =>
            {
                chartMonths = value switch { "3 meses" => 3, "6 meses" => 6, "1 ano" => 12, "2 anos" => 24, _ => 0 };
                Render();
            }));
        var first = store.Ledger.Select(x => x.ReferenceDate).DefaultIfEmpty(periodEnd).Min();
        var monthCount = chartMonths == 0 ? Math.Max(1, (periodEnd.Year - first.Year) * 12 + periodEnd.Month - first.Month + 1) : chartMonths;
        var endMonth = new DateTime(periodEnd.Year, periodEnd.Month, 1);
        var series = Enumerable.Range(0, Math.Min(monthCount, 240)).Select(i => endMonth.AddMonths(i - Math.Min(monthCount, 240) + 1))
            .Where(m => m.AddMonths(1) > periodStart)
            .Select(m => (Month: m,
                Income: records.Where(x => x.Status == "Pago/Recebido" && x.ReferenceDate >= m && x.ReferenceDate < m.AddMonths(1) && x.Amount > 0).Sum(x => x.Amount),
                Expense: -records.Where(x => x.Status == "Pago/Recebido" && x.ReferenceDate >= m && x.ReferenceDate < m.AddMonths(1) && x.Amount < 0).Sum(x => x.Amount))).ToList();
        var max = Math.Max(1m, series.Select(s => Math.Max(s.Income, s.Expense)).DefaultIfEmpty(1).Max());
        foreach (var s in series)
        {
            var monthLabel = s.Month.ToString("MMMM 'de' yyyy", Br);
            View Bar(string title, decimal amount, Color color)
            {
                var bar = Stack(Row(Text(title), Text(Money(amount), 14, color, true)),
                    new ProgressBar { Progress = (double)(amount / max), ProgressColor = color });
                var tappable = Card(bar, padding: new Thickness(8));
                tappable.GestureRecognizers.Add(new TapGestureRecognizer
                {
                    Command = new Command(async () => await DisplayAlertAsync($"{title} • {monthLabel}", Money(amount), "OK"))
                });
                SemanticProperties.SetDescription(tappable, $"{title} em {monthLabel}: {Money(amount)}. Toque para ver o valor.");
                return tappable;
            }
            body.Add(Card(Stack(Text(monthLabel, 16, Blue, true), Bar("Entradas", s.Income, Green), Bar("Saídas", s.Expense, Red))));
        }
        var settled = records.Where(x => x.Status == "Pago/Recebido");
        AddCategoryChart("Despesas", settled.Where(x => x.Amount < 0), "Sem despesas pagas neste período.");
        AddCategoryChart("Entradas", settled.Where(x => x.Amount > 0), "Sem entradas recebidas neste período.");

        void AddCategoryChart(string title, IEnumerable<Aplicativo.Core.Models.Transaction> movements, string emptyMessage)
        {
            body.Add(Text($"{title} por categoria (período)", 18, bold: true));
            var slices = movements.GroupBy(x => x.Category).Select(g => (g.Key, Math.Abs(g.Sum(x => x.Amount)))).ToArray();
            body.Add(slices.Length > 0 ? new ExpenseChart(slices, Money,
                (label, value, share) => _ = DisplayAlertAsync(label, $"{Money(value)} • {share:P1} do total de {title.ToLower(Br)}", "OK")) : Empty(emptyMessage));
        }
    }
    private string periodChoice = "Este mês";
    private void PeriodFilter()
    {
        body.Add(StatusFilter("Período dos indicadores", periodChoice, ["Este mês", "30 dias", "Ano atual", "Personalizado"], value =>
        {
            periodChoice = value;
            if (value == "Personalizado") { Render(); return; }
            var today = DateTime.Today;
            var start = value == "Este mês" ? new DateTime(today.Year, today.Month, 1)
                : value == "Ano atual" ? new DateTime(today.Year, 1, 1) : today.AddDays(-29);
            SetDashboardPeriod(start, today);
        }));
        if (periodChoice != "Personalizado") return;
        var from = new DatePicker { Date = periodStart }; var to = new DatePicker { Date = periodEnd };
        var dates = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Star)], ColumnSpacing = 8 };
        dates.Add(Stack(Text("De", 12, Muted), DateButton(from, "Data inicial")));
        dates.Add(Stack(Text("Até", 12, Muted), DateButton(to, "Data final")), 1);
        body.Add(Card(Stack(Text("Período personalizado", 12, Muted), dates, Button("Aplicar período", async () =>
        {
            if (from.Date is not DateTime start || to.Date is not DateTime end || start.Date > end.Date)
            {
                await DisplayAlertAsync("Período inválido", "A data inicial deve ser anterior ou igual à final.", "OK");
                return;
            }
            SetDashboardPeriod(start, end);
        }, true))));
    }

    private void SetDashboardPeriod(DateTime start, DateTime end)
    {
        periodStart = start.Date;
        periodEnd = end.Date;
        Render();
        if (Can("logisticsDashboard"))
            _ = SynchronizeWorkspaceAsync();
    }
}
