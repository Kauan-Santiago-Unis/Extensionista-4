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
        if (count > 0) body.Add(summary);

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
            body.Add(Button(reportsExpanded ? "Ocultar indicadores" : "Ver indicadores por período", () => { reportsExpanded = !reportsExpanded; Render(); }, true));
        if (!reportsExpanded) return;
        if (showFinancials || showLogistics)
            PeriodFilter();

        if (!showFinancials)
        {
            if (showLogistics) LogisticsStats(includeFinancials: false);
            return;
        }
        var records = store.Ledger.Where(x => x.ReferenceDate.Date >= periodStart && x.ReferenceDate.Date <= periodEnd).ToList();
        var tiles = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Star)], RowDefinitions = [new(GridLength.Auto), new(GridLength.Auto)], ColumnSpacing = 10, RowSpacing = 10 };
        View Metric(string caption, string value, Color color) => Card(Stack(Text(caption, 11, Muted), Text(value, 20, color, true)));
        var balance = store.Ledger.Where(x => x.Status == "Pago/Recebido" && x.ReferenceDate.Date <= periodEnd).Sum(x => x.Amount);
        tiles.Add(Metric("Saldo até o fim do período", Money(balance), balance >= 0 ? Green : Red), 0, 0);
        tiles.Add(Metric("A receber no período", Money(records.Where(x => x.Status == "Pendente" && x.Amount > 0 && x.DueDate.HasValue).Sum(x => x.Amount)), Green), 1, 0);
        tiles.Add(Metric("A pagar no período", Money(-records.Where(x => x.Status == "Pendente" && x.Amount < 0 && x.DueDate.HasValue).Sum(x => x.Amount)), Red), 0, 1);
        body.Add(tiles);
        if (showLogistics) LogisticsStats(includeFinancials: true);
        body.Add(Text("Fluxo de caixa mensal", 18, bold: true));
        body.Add(Filters(["3 meses", "6 meses", "1 ano", "2 anos", "Máximo"], chartMonths switch { 3 => "3 meses", 6 => "6 meses", 12 => "1 ano", 24 => "2 anos", _ => "Máximo" }, value => { chartMonths = value switch { "3 meses" => 3, "6 meses" => 6, "1 ano" => 12, "2 anos" => 24, _ => 0 }; Render(); }));
        var first = store.Ledger.Select(x => x.ReferenceDate).DefaultIfEmpty(periodEnd).Min();
        var monthCount = chartMonths == 0 ? Math.Max(1, (periodEnd.Year - first.Year) * 12 + periodEnd.Month - first.Month + 1) : chartMonths;
        var endMonth = new DateTime(periodEnd.Year, periodEnd.Month, 1);
        var series = Enumerable.Range(0, Math.Min(monthCount, 240)).Select(i => endMonth.AddMonths(i - Math.Min(monthCount, 240) + 1)).Select(m => (Month: m, Income: store.Ledger.Where(x => x.Status == "Pago/Recebido" && x.ReferenceDate >= m && x.ReferenceDate < m.AddMonths(1) && x.Amount > 0).Sum(x => x.Amount), Expense: -store.Ledger.Where(x => x.Status == "Pago/Recebido" && x.ReferenceDate >= m && x.ReferenceDate < m.AddMonths(1) && x.Amount < 0).Sum(x => x.Amount))).ToList();
        var max = Math.Max(1m, series.Select(s => Math.Max(s.Income, s.Expense)).DefaultIfEmpty(1).Max());
        foreach (var s in series)
            body.Add(Card(Stack(Text(s.Month.ToString("MMMM 'de' yyyy", Br), 16, Blue, true),
                Row(Text("Entradas"), Text(Money(s.Income), 14, Green, true)),
                new ProgressBar { Progress = (double)(s.Income / max), ProgressColor = Green },
                Row(Text("Saídas"), Text(Money(s.Expense), 14, Red, true)),
                new ProgressBar { Progress = (double)(s.Expense / max), ProgressColor = Red })));
        var settled = records.Where(x => x.Status == "Pago/Recebido");
        AddCategoryChart("Despesas", settled.Where(x => x.Amount < 0), "Sem despesas pagas neste período.");
        AddCategoryChart("Entradas", settled.Where(x => x.Amount > 0), "Sem entradas recebidas neste período.");

        void AddCategoryChart(string title, IEnumerable<Aplicativo.Core.Models.Transaction> movements, string emptyMessage)
        {
            body.Add(Text($"{title} por categoria (período)", 18, bold: true));
            var slices = movements.GroupBy(x => x.Category).Select(g => (g.Key, Math.Abs(g.Sum(x => x.Amount)))).ToArray();
            body.Add(slices.Length > 0 ? new ExpenseChart(slices, Money) : Empty(emptyMessage));
        }
    }
    private string periodChoice = "Este mês";
    private void PeriodFilter()
    {
        body.Add(Filters(["Este mês", "30 dias", "Ano atual", "Personalizado"], periodChoice, value =>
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
        dates.Add(Stack(Text("De", 12, Muted), from)); dates.Add(Stack(Text("Até", 12, Muted), to), 1);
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
