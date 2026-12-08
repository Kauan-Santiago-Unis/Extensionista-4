using System.Net.Http.Headers;
using System.Net.Http.Json;
using Aplicativo.Core.Application.Command;
using Aplicativo.Core.Application.DTO;
using Aplicativo.Core.Common.Validation;
using Aplicativo.Core.Domain.Enum;
using Aplicativo.Core.Models;
using Aplicativo.Mobile.Data.Local;
using Aplicativo.Mobile.Services.Api;
using Aplicativo.Mobile.Services.Sync;

internal static class MovementSyncChecks
{
    public static async Task RunAsync(Action<bool, string> check)
    {
        var database = new LocalDatabase(Path.Combine(FileSystem.AppDataDirectory, "movement-sync-checks.db3"));
        var user = Guid.NewGuid();
        var account = FleetStore.ForAccount(database, user);
        await account.LoadAsync();
        await account.InitializeCatalogAsync();
        var category = new FinancialCategory(Guid.NewGuid(), $"Movimentos {user:N}", "Saída");
        await account.SaveCategoryAsync(category, create: true);
        var payment = new FormaPagamentoDto(Guid.NewGuid(), $"Pagamento {user:N}", true);
        await account.SavePaymentAsync(payment, create: true);
        var date = ValidacaoFinanceira.DataLocal(DateTime.UtcNow);
        var today = date.ToDateTime(TimeOnly.MinValue);
        var debt = new Debt(Guid.NewGuid(), $"Dívida baixa offline {user:N}", 3, 50m, new(2028, 1, 31), category.Id, null);
        await account.CreateDebtAsync(debt, null);
        var provisional = Installments(account, debt.Id).First();
        await account.QueueSettlementAsync(provisional, date);
        await account.QueueSettlementAsync(provisional, date);
        Directory.CreateDirectory(account.ReceiptDirectory);
        var receiptPath = Path.Combine(account.ReceiptDirectory, "fixture.png");
        await File.WriteAllBytesAsync(receiptPath, Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+/e6cAAAAASUVORK5CYII="));
        var movement = new Transaction($"Lançamento sem duplicação {user:N}", category.Title, -25m, today)
        {
            CategoryId = category.Id, PaymentMethodId = payment.Id, DebtId = debt.Id, PaidAt = today,
            ReceiptPath = receiptPath
        };
        await account.SaveMovementAsync(movement, create: true);

        // Previously generated provisional records lacked a stored installment number.
        await account.CommitAsync(data =>
        {
            var index = data.Transactions.FindIndex(x => x.Id == provisional.Id);
            data.Transactions[index] = data.Transactions[index] with { InstallmentNumber = null };
        }, "legacy-fixture");
        account = FleetStore.ForAccount(database, user);
        await account.LoadAsync();
        var queued = (await account.PendingFinanceAsync()).Where(x => FleetStore.IsMovementKind(x.Kind)).ToArray();
        check(queued.Length == 4 && queued.Count(x => x.Kind == FleetStore.ReceiptPrefix + movement.Id) == 1 &&
            queued.Where(x => x.Kind != FleetStore.ReceiptPrefix + movement.Id)
                .All(x => !x.Payload.Contains("fixture.png", StringComparison.Ordinal)) &&
            Installments(account, debt.Id).First().PaidAt == today &&
            account.Data.Transactions.Single(x => x.Id == movement.Id).PaidAt == today,
            "Offline movement, settlement and receipt upload survive reopening SQLite");

        var attempted = 0;
        var offline = new MovementApiClient((request, _) =>
        {
            if (request.Method != HttpMethod.Get) attempted++;
            throw new HttpRequestException("Offline");
        });
        await new MovementSynchronizer(new OutboxProcessor(database), offline).RunAsync(account, CancellationToken.None);
        check(attempted == 0 && (await account.PendingFinanceAsync()).Count(x => FleetStore.IsMovementKind(x.Kind)) == 4,
            "Queued movements and settlements wait for their unsynchronized debt and catalog");

        var maintenance = new Maintenance("ABC-1234", "Revisão", today, 40m, "Pendente");
        var generated = new MovimentacaoDto(Guid.NewGuid(), maintenance.Description,
            TipoMovimentacao.Saida, maintenance.Cost, StatusLiquidacao.Pendente, date,
            null, null, category.Id, payment.Id, null, null, null, maintenance.Id);
        var financeOnly = FleetStore.ForAccount(database, Guid.NewGuid());
        await financeOnly.LoadAsync();
        await financeOnly.ApplyMovementPageAsync([generated], CancellationToken.None);
        await account.CommitAsync(data => data.Maintenances.Add(maintenance), "maintenance-fixture");
        await account.ApplyMovementPageAsync([generated], CancellationToken.None);
        check(financeOnly.Ledger.Count(x => x.ManutencaoId == maintenance.Id) == 1 &&
            account.Ledger.Count(x => x.Id == maintenance.Id || x.ManutencaoId == maintenance.Id) == 1,
            "The server maintenance expense is visible to finance and counted once with a local maintenance");

        if (Environment.GetEnvironmentVariable("LOGTRACK_CATALOG_TEST_URL") is not { } url)
            return;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var endpoint) || !endpoint.IsLoopback)
            throw new InvalidOperationException("Os testes de movimentações exigem uma API local.");

        using var http = new HttpClient { BaseAddress = endpoint };
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            Environment.GetEnvironmentVariable("LOGTRACK_CATALOG_TEST_TOKEN") ?? throw new InvalidOperationException("Token local ausente."));
        var token = CancellationToken.None;
        var outbox = new OutboxProcessor(database);
        await new CatalogSynchronizer(outbox, new CatalogApiClient(http.SendAsync)).RunAsync(account, true, true, token);
        var debtApi = new DebtApiClient(http.SendAsync);
        await new DebtSynchronizer(outbox, debtApi).RunAsync(account, token);
        var canonical = Installments(account, debt.Id).First();
        check(canonical.Id != provisional.Id && canonical.InstallmentNumber == 1 && canonical.PaidAt == today,
            "Debt acknowledgement maps the offline settlement to the original installment number and the server ID");

        var creationLost = false;
        var settlementLost = false;
        var api = new MovementApiClient(async (request, ct) =>
        {
            var response = await http.SendAsync(request, ct);
            if (response.IsSuccessStatusCode && request.Method == HttpMethod.Post && !creationLost)
            {
                creationLost = true;
                response.Dispose();
                throw new HttpRequestException("Resposta perdida após cadastro");
            }
            if (response.IsSuccessStatusCode && request.Method == HttpMethod.Put && !settlementLost &&
                request.RequestUri!.AbsolutePath.EndsWith($"/{canonical.Id:D}/liquidacao", StringComparison.Ordinal))
            {
                settlementLost = true;
                response.Dispose();
                throw new HttpRequestException("Resposta perdida após a baixa");
            }
            return response;
        });
        var sync = new MovementSynchronizer(outbox, api);
        await RetryNowAsync(database, account);
        await sync.RunAsync(account, token);
        var remoteInstallments = (await debtApi.GetAsync(debt.Id, token))!.Parcelas;
        check(creationLost && settlementLost && remoteInstallments.Count == 3 &&
            remoteInstallments.Count(x => x.Status == StatusLiquidacao.Liquidado) == 1 &&
            (await account.PendingFinanceAsync()).Count(x => FleetStore.IsMovementKind(x.Kind)) == 4,
            "A lost acknowledgement leaves both writes queued even though one movement and one installment settlement reached SQL Server");

        account = FleetStore.ForAccount(new LocalDatabase(database.DatabasePath), user);
        await account.LoadAsync();
        var edited = account.Data.Transactions.Single(x => x.Id == movement.Id) with { Amount = -29.50m };
        await account.SaveMovementAsync(edited, create: false);
        await RetryNowAsync(database, account);
        await sync.RunAsync(account, token);
        var remoteMovement = await http.GetFromJsonAsync<MovimentacaoDto>($"api/movimentacoes/{movement.Id:D}", token);
        check(remoteMovement is { Valor: 29.50m, Status: StatusLiquidacao.Liquidado, NumeroParcela: null } &&
            remoteMovement.DividaId == debt.Id && remoteMovement.DataLiquidacao == date &&
            account.Data.Transactions.Count(x => x.Id == movement.Id) == 1 &&
            account.Data.Transactions.Single(x => x.Id == movement.Id).ReceiptPath == movement.ReceiptPath &&
            (await account.PendingFinanceAsync()).All(x => !FleetStore.IsMovementKind(x.Kind)),
            "After a restart, retry updates the original movement, settles it, and keeps exactly one local row with its receipt");

        var normal = new MovementApiClient(http.SendAsync);
        var command = new CriarMovimentacaoCommand(new($"Movimento concorrente {user:N}", TipoMovimentacao.Saida, 17.50m,
            CategoriaId: category.Id, FormaPagamentoId: payment.Id),
            date, Id: Guid.NewGuid());
        var creates = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => normal.CreateAsync(command, token)));
        var target = remoteInstallments.Single(x => x.NumeroParcela == 2).Id;
        var settles = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => normal.SettleAsync(target, new(date), token)));
        var conflict = await normal.SettleAsync(target, new(date.AddDays(-1)), token);
        check(creates.All(x => x.Movement is { } result && result.Id == command.Id && result.Valor == 17.50m) &&
            settles.All(x => x.Movement is { } result && result.Id == target && result.DataLiquidacao == date) &&
            conflict.Status == 409 && (await normal.CreateAsync(command with { Id = target }, token)).Status == 409,
            "Eight concurrent create and settlement retries share one ID and date, while a different date or an installment ID conflict");

        var second = FleetStore.ForAccount(database, Guid.NewGuid());
        await second.LoadAsync();
        await second.InitializeCatalogAsync();
        await new DebtSynchronizer(outbox, debtApi).RunAsync(second, token);
        await new MovementSynchronizer(outbox, normal).RunAsync(second, token);
        check(Installments(second, debt.Id).Length == 3 && Installments(second, debt.Id).Count(x => x.PaidAt.HasValue) == 2 &&
            second.Data.Transactions.Count(x => x.Id == movement.Id && x.Source == FleetStore.MovementSource) == 1 &&
            second.Data.Transactions.Count(x => x.Id == command.Id) == 1,
            "A second cache downloads exactly three installments and one row for each standalone movement");

        var last = Installments(second, debt.Id).Last();
        await second.QueueSettlementAsync(last, date);
        var earlier = date.AddDays(-1);
        var elsewhere = await normal.SettleAsync(last.Id, new(earlier), token);
        await new DebtSynchronizer(outbox, debtApi).RunAsync(second, token);
        await new MovementSynchronizer(outbox, normal).RunAsync(second, token);
        check(elsewhere.Status == 200 && Installments(second, debt.Id).Last().PaidAt == earlier.ToDateTime(TimeOnly.MinValue) &&
            (await second.PendingFinanceAsync()).Single(x => FleetStore.IsMovementKind(x.Kind)).LastError?.Contains("outra data") == true,
            "A remote settlement with another date updates the displayed date and leaves the conflict visible");
    }

    private static Transaction[] Installments(FleetStore store, Guid debt) =>
        store.Data.Transactions.Where(x => x.Source == FleetStore.DebtInstallmentSource && x.DebtId == debt)
            .OrderBy(x => x.DueDate).ToArray();

    private static async Task RetryNowAsync(LocalDatabase database, FleetStore store)
    {
        var connection = await database.GetConnectionAsync();
        foreach (var operation in (await store.PendingFinanceAsync()).Where(x => FleetStore.IsMovementKind(x.Kind)))
        {
            operation.NextAttemptUtc = DateTime.UtcNow.AddSeconds(-1);
            await connection.UpdateAsync(operation);
        }
    }
}
