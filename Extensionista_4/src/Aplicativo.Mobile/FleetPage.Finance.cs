using System.Text;
using Aplicativo.Core.Common.Validation;
using Aplicativo.Core.Models;
using Aplicativo.Mobile.Data.Local;
using Aplicativo.Mobile.Views;
using static Aplicativo.Mobile.Views.Ui;
namespace Aplicativo.Mobile;

public partial class FleetPage
{
    private void Finance()
    {
        Header("Financeiro", Can("finance") ? async () =>
        {
            var actions = new[] { "Nova movimentação", "Nova dívida parcelada", "Consultar parcelamentos" };
            var action = await SelectionPage.ShowAsync(this, "Financeiro", actions, -1, showSelection: false);
            switch (action)
            {
                case 0: OpenForm("transaction"); break;
                case 1: OpenForm("debt"); break;
                case 2: Go(10); break;
            }
        } : null);
        if (!Can("finance"))
            return;
        var previous = Button("‹", () => { month = month.AddMonths(-1); Render(); }, true);
        var next = Button("›", () => { month = month.AddMonths(1); Render(); }, true);
        SemanticProperties.SetDescription(previous, "Mês anterior");
        SemanticProperties.SetDescription(next, "Próximo mês");
        var caption = Text(month.ToString("MMMM yyyy", System.Globalization.CultureInfo.CurrentCulture), 17, Blue, true);
        caption.HorizontalTextAlignment = TextAlignment.Center;
        var months = new Grid { ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto)] };
        months.Add(previous); months.Add(caption, 1); months.Add(next, 2); body.Add(months);
        var records = store.Ledger.Where(x => x.ReferenceDate >= month && x.ReferenceDate < month.AddMonths(1)).OrderByDescending(x => x.ReferenceDate).ToList();
        var paid = records.Where(x => x.Status == "Pago/Recebido").ToList();
        body.Add(Card(Stack(Text("Saldo atual (todo o histórico pago)", 12, Muted), Text(Money(store.Balance), 28, store.Balance < 0 ? Red : Blue, true), Text($"Resultado pago do mês: {Money(paid.Sum(x => x.Amount))}", 13))));
        body.Add(Card(Stack(Text($"Entradas do mês: {Money(paid.Where(x => x.Amount > 0).Sum(x => x.Amount))}", 14, Green), Text($"Saídas do mês: {Money(-paid.Where(x => x.Amount < 0).Sum(x => x.Amount))}", 14, Red))));
        body.Add(Text("Previsão dos próximos 3 meses", 17, bold: true));
        for (var i = 0; i < 3; i++) { var end = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1).AddMonths(i + 1).AddDays(-1); var amount = store.Forecast(end); body.Add(Card(Row(Text(end.ToString("MMM/yyyy", Br)), Text(Money(amount), 16, amount < 0 ? Red : Green, true)))); }
        var undated = store.Ledger.Count(x => x.Status == "Pendente" && x.DueDate is null);
        if (undated > 0) body.Add(Text($"{undated} pendência(s) sem vencimento não entram na previsão.", 12, Red));
        body.Add(Button("Exportar CSV do mês", async () => await Export(records), true));
        foreach (var x in records)
        {
            var content = Stack(Row(Text(x.Description, 14, bold: true), Badge(x.Status)), Text($"{x.Category} • {x.PaymentMethod}", 12, Muted), Row(Text(Date(x.ReferenceDate), 12), Text(Money(x.Amount), 15, x.Amount > 0 ? Green : Red, true)));
            if (x.Source is FleetStore.MovementSource or "Manual")
                content.Add(Button("Editar movimentação", () => OpenForm("transaction", x), true));
            var managedMaintenance = x.Source == "Manutenção" &&
                store.Data.Maintenances.Any(m => m.Id == x.Id && m.VehicleId.HasValue);
            if (x.Status == "Pendente" && x.ManutencaoId is null && (!managedMaintenance || Can("maintenance")))
                content.Add(Button("Registrar pagamento/recebimento hoje", async () => await SettleAsync(x), true));
            if (managedMaintenance) AddMaintenanceSyncStatus(content, x.Id);
            if (FleetStore.IsApiMovement(x))
            {
                AddSyncStatus(content, FleetStore.MovementPrefix + x.Id);
                AddSyncStatus(content, FleetStore.SettlementKey(x.Id, x.DebtId, store.InstallmentNumber(x)));
                AddSyncStatus(content, FleetStore.ReceiptPrefix + x.Id, "Comprovante: ");
            }
            else if (!store.IsDemo && x.Source == "Manual")
                content.Add(Text("Somente neste dispositivo", 12, Muted));
            if (x.ReceiptPath is not null || x.ReceiptKey is not null)
                content.Add(Button("Ver comprovante", async () => await OpenReceiptAsync(x), true));
            body.Add(Card(content));
        }
        if (records.Count == 0) body.Add(Empty("Sem movimentações neste mês."));
    }

    private async Task OpenReceiptAsync(Transaction item)
    {
        try
        {
            var path = item.ReceiptPath;
            if (path is null || !File.Exists(path))
            {
                if (item.ReceiptKey is null || session is null)
                    throw new IOException("Arquivo local indisponível. Aguarde a sincronização.");
                var account = session;
                var api = new Aplicativo.Mobile.Services.Api.MovementApiClient(
                    (request, token) => authService.SendApiAsync(request, account.AccessToken, token));
                var (bytes, extension) = await api.DownloadReceiptAsync(item.Id, CancellationToken.None);
                if (bytes is null || extension is null)
                    throw new IOException("Não foi possível baixar o comprovante. Confira a conexão.");
                Directory.CreateDirectory(store.ReceiptDirectory);
                path = Path.Combine(store.ReceiptDirectory, item.Id.ToString("D") + extension);
                await File.WriteAllBytesAsync(path, bytes);
                await store.CacheReceiptAsync(item.Id, path);
            }
            await Launcher.Default.OpenAsync(new OpenFileRequest("Comprovante", new ReadOnlyFile(path)));
        }
        catch (Exception ex) when (ex is IOException or HttpRequestException or UnauthorizedAccessException or InvalidOperationException)
        {
            await DisplayAlertAsync("Comprovante", ex.Message, "OK");
        }
    }

    private async Task SettleAsync(Transaction item)
    {
        if (item.Source == FleetStore.DebtInstallmentSource)
        {
            var description = store.Data.Debts.FirstOrDefault(x => x.Id == item.DebtId)?.Description
                ?? System.Text.RegularExpressions.Regex.Replace(item.Description, @"\s*\(\d+/\d+\)$", "");
            var message = $"Deseja registrar o pagamento da parcela {store.InstallmentNumber(item)} de " +
                $"{Money(Math.Abs(item.Amount))} do {description.Trim().TrimEnd('.', '?')}?";
            if (!await ConfirmationPage.ShowAsync(this, "Confirmar pagamento", message, "Registrar pagamento"))
                return;
        }
        else if (item.Source == "Manutenção" &&
            store.Data.Maintenances.FirstOrDefault(x => x.Id == item.Id) is { } maintenance)
        {
            if (!await ConfirmMaintenanceAsync(maintenance, payment: true)) return;
            if (maintenance.VehicleId.HasValue)
            {
                await PayMaintenanceAsync(item.Id);
                return;
            }
        }
        else
        {
            var operation = item.Amount > 0 ? "recebimento" : "pagamento";
            if (!await ConfirmationPage.ShowAsync(this, $"Confirmar {operation}",
                $"Deseja registrar o {operation} de {Money(Math.Abs(item.Amount))} referente a “{item.Description}”?",
                $"Registrar {operation}", note: $"O {operation} será registrado com a data de hoje."))
                return;
        }

        if (!FleetStore.IsApiMovement(item))
        {
            await Mutate("finance", data =>
            {
                if (item.Source == "Manutenção")
                {
                    var index = data.Maintenances.FindIndex(x => x.Id == item.Id);
                    data.Maintenances[index] = data.Maintenances[index] with { PaymentStatus = "Pago/Recebido", PaidAt = DateTime.Today };
                }
                else
                {
                    var index = data.Transactions.FindIndex(x => x.Id == item.Id);
                    data.Transactions[index] = data.Transactions[index] with { Status = "Pago/Recebido", PaidAt = DateTime.Today, UpdatedAt = DateTime.UtcNow };
                }
            }, "payment");
            return;
        }

        await UpdateCatalogStatusAsync("finance",
            () => store.QueueSettlementAsync(item, ValidacaoFinanceira.DataLocal(DateTime.UtcNow)));
    }
    private async Task Export(List<Transaction> rows)
    {
        if (!Can("finance")) return;
        try { var path = Path.Combine(FileSystem.CacheDirectory, $"movimentacoes-{month:yyyy-MM}.csv"); await File.WriteAllTextAsync(path, FleetStore.Csv(rows), new UTF8Encoding(true)); await Share.Default.RequestAsync(new ShareFileRequest { Title = "Relatório financeiro", File = new ShareFile(path, "text/csv") }); }
        catch (Exception) { await DisplayAlertAsync("Exportação", "Não foi possível gerar ou compartilhar o arquivo.", "OK"); }
    }
    private string categorySearch = "", categoryType = "Entrada e saída", categoryStatus = "Todos";

    private void Categories()
    {
        Header("Categorias financeiras", () => OpenForm("category"));
        var list = new VerticalStackLayout { Spacing = 12 };
        body.Add(CatalogSearch("Buscar categoria pelo nome", categorySearch, value => { categorySearch = value; PopulateCategories(list); }));
        body.Add(StatusFilter("Tipo de categoria", categoryType, ["Entrada e saída", "Entrada", "Saída"],
            value => { categoryType = value; PopulateCategories(list); }));
        body.Add(StatusFilter("Status da categoria", categoryStatus, ["Todos", "Ativo", "Inativo"],
            value => { categoryStatus = value; PopulateCategories(list); }));
        body.Add(list);
        PopulateCategories(list);
    }

    private void PopulateCategories(VerticalStackLayout list)
    {
        list.Children.Clear();
        foreach (var c in store.Data.Categories.Where(c => MatchesSearch(c.Title, categorySearch) &&
            (categoryType == "Entrada e saída" || c.Type == categoryType) &&
            (categoryStatus == "Todos" || c.Active == (categoryStatus == "Ativo"))))
        {
            var badges = new HorizontalStackLayout { Spacing = 6, Children = { Badge(c.Type), Badge(c.Active ? "Ativo" : "Inativo") } };
            var card = Stack(Row(Text(c.Title, 16, bold: true), badges),
                CatalogActions(c.Active, () => OpenForm("category", c), async () =>
                {
                    if (store.IsDemo)
                        await Mutate("category", data =>
                        {
                            var index = data.Categories.FindIndex(x => x.Id == c.Id);
                            data.Categories[index] = data.Categories[index] with { Active = !c.Active };
                        }, "category-status");
                    else
                        await UpdateCatalogStatusAsync("category", () => store.SaveCategoryAsync(c with { Active = !c.Active }, create: false));
                }));
            AddSyncStatus(card, FleetStore.CategoryPrefix + c.Id);
            list.Add(Card(card));
        }
        if (list.Children.Count == 0)
            list.Add(Empty(store.Data.Categories.Count == 0 ? "Nenhuma categoria no dispositivo." : "Nenhuma categoria corresponde aos filtros."));
    }

    private void Payments()
    {
        Header("Formas de pagamento", () => OpenForm("payment"));
        if (store.IsDemo)
        {
            foreach (var name in store.Data.PaymentMethods) body.Add(Card(Text(name, 15)));
            return;
        }

        foreach (var payment in store.PaymentCatalog)
        {
            var card = Stack(Row(Text(payment.Nome, 16, bold: true), Badge(payment.Ativo ? "Ativo" : "Inativo")),
                CatalogActions(payment.Ativo, () => OpenForm("payment", payment), () =>
                    UpdateCatalogStatusAsync("payment",
                        () => store.SavePaymentAsync(payment with { Ativo = !payment.Ativo }, create: false))));
            AddSyncStatus(card, FleetStore.PaymentPrefix + payment.Id);
            body.Add(Card(card));
        }
        if (store.PaymentCatalog.Count == 0)
            body.Add(Empty("Nenhuma forma de pagamento no dispositivo."));
    }

    private static Grid CatalogActions(bool active, Action edit, Func<Task> toggle)
    {
        var editButton = Button("Editar", edit, true);
        editButton.ImageSource = LucideIcon("\uE1F9");
        var statusButton = Button(active ? "Desativar" : "Reativar", async () => await toggle(), true);
        var statusIcon = LucideIcon(active ? "\uE051" : "\uE06C");
        if (active)
        {
            statusButton.BackgroundColor = Color.FromArgb("#EFF1F4");
            statusButton.BorderColor = Line;
            statusButton.TextColor = statusIcon.Color = Color.FromArgb("#485466");
        }
        statusButton.ImageSource = statusIcon;
        var layout = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Star)], ColumnSpacing = 8 };
        layout.Add(editButton);
        layout.Add(statusButton, 1);
        return layout;
    }

    private async Task UpdateCatalogStatusAsync(string permission, Func<Task> save)
    {
        if (busy || !Can(permission)) return;
        busy = true;
        try
        {
            await save();
            Render();
            _ = SynchronizeWorkspaceAsync();
        }
        catch (Exception ex) when (ex is IOException or SQLite.SQLiteException or ArgumentException)
        {
            await DisplayAlertAsync("Cadastro local", ex is ArgumentException ? ex.Message : "Não foi possível salvar no dispositivo.", "OK");
        }
        finally { busy = false; }
    }
    private void Debts()
    {
        Header("Movimentações de Caixa", () => OpenForm("debt"));
        foreach (var debt in store.Data.Debts)
        {
            var installments = store.Data.Transactions.Where(x => x.DebtId == debt.Id && x.Source != FleetStore.MovementSource)
                .OrderBy(x => x.DueDate).ToArray();
            var card = Stack(Text(debt.Description, 16, bold: true),
                Text($"{debt.Installments} parcelas de {Money(debt.InstallmentAmount)}"),
                Text($"Total: {Money(debt.Installments * debt.InstallmentAmount)}", 17, Blue, true),
                Text($"Primeiro vencimento: {Date(debt.FirstDueDate)}", 12, Muted),
                Text(debt.EarlySettlement is decimal value ? $"Quitação informada: {Money(value)}" : "Sem valor de quitação antecipada", 12),
                Text($"{installments.Count(x => x.Status == "Pendente")} parcela(s) pendente(s)", 12));
            if (!store.IsDemo)
            {
                if (installments.Any(x => x.Source == FleetStore.DebtInstallmentSource))
                {
                    AddSyncStatus(card, FleetStore.DebtPrefix + debt.Id);
                    if (installments.FirstOrDefault(x => x.Status == "Pendente") is { } next)
                        card.Add(Button($"Registrar pagamento da parcela {store.InstallmentNumber(next)}", async () => await SettleAsync(next), true));
                    foreach (var installment in installments)
                    {
                        var number = store.InstallmentNumber(installment);
                        AddSyncStatus(card, FleetStore.SettlementKey(installment.Id, debt.Id, number), $"Parcela {number} • ");
                    }
                }
                else
                    card.Add(Text("Somente neste dispositivo", 12, Muted));
            }
            body.Add(Card(card));
        }
        if (store.Data.Debts.Count == 0) body.Add(Empty("Cadastre uma dívida para gerar as parcelas locais."));
    }
}
