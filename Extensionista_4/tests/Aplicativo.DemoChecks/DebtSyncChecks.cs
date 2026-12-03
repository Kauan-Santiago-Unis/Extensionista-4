using System.Net.Http.Headers;
using System.Net.Http.Json;
using Aplicativo.Core.Application.Command;
using Aplicativo.Core.Application.DTO;
using Aplicativo.Core.Models;
using Aplicativo.Mobile.Data.Local;
using Aplicativo.Mobile.Services.Api;
using Aplicativo.Mobile.Services.Sync;

internal static class DebtSyncChecks
{
    public static async Task RunAsync(Action<bool, string> check)
    {
        var database = new LocalDatabase(Path.Combine(FileSystem.AppDataDirectory, "debt-sync-checks.db3"));
        var user = Guid.NewGuid();
        var account = FleetStore.ForAccount(database, user);
        await account.LoadAsync();
        await account.InitializeCatalogAsync();
        var category = new FinancialCategory(Guid.NewGuid(), $"Despesas de teste {user:N}", "Saída");
        var payment = new FormaPagamentoDto(Guid.NewGuid(), $"Pagamento de teste {user:N}", true);
        var draft = new Debt(Guid.NewGuid(), $"Financiamento offline {user:N}", 3, 100.25m, new(2028, 1, 31), category.Id, 275.15m);
        var legacy = draft with { Id = Guid.NewGuid(), Description = "Dívida local anterior" };
        await account.SaveCategoryAsync(category, create: true);
        await account.SavePaymentAsync(payment, create: true);
        await account.CommitAsync(data => FleetStore.AddDebt(data, legacy, payment.Nome), "debt");

        var connection = await database.GetConnectionAsync();
        await connection.ExecuteAsync("""
            CREATE TRIGGER reject_debt_queue BEFORE INSERT ON PendingSyncOperations
            WHEN NEW.Kind LIKE 'finance:debt:%' BEGIN SELECT RAISE(ABORT, 'simulated outbox failure'); END
            """);
        try
        {
            await account.CreateDebtAsync(draft, payment.Id);
            throw new InvalidOperationException("A gravação deveria ter sido abortada.");
        }
        catch (IOException)
        {
            var reopened = FleetStore.ForAccount(database, user);
            await reopened.LoadAsync();
            check(account.Data.Debts.Single() == legacy && reopened.Data.Debts.Single() == legacy &&
                (await database.PendingAsync(account.Scope)).All(row => !DebtSynchronizer.IsDebtOperation(row)),
                "Failed debt outbox insert rolls back the debt and its provisional installments in SQLite");
        }
        finally { await connection.ExecuteAsync("DROP TRIGGER reject_debt_queue"); }

        await account.CreateDebtAsync(draft, payment.Id);
        account = FleetStore.ForAccount(database, user);
        await account.LoadAsync();
        var previews = Installments(account, draft.Id);
        check(account.Data.Debts.Contains(draft) && previews.Length == 3 &&
            previews.Select(x => x.DueDate).SequenceEqual(new DateTime?[] { new(2028, 1, 31), new(2028, 2, 29), new(2028, 3, 31) }) &&
            previews.All(x => x.Status == "Pendente" && x.Amount == -100.25m),
            "Offline debt and all three installments persist across reopen, with original month-end due dates");

        var attempts = 0;
        var offline = new DebtApiClient((request, _) =>
        {
            if (request.Method == HttpMethod.Post) attempts++;
            throw new HttpRequestException("Offline");
        });
        var outbox = new OutboxProcessor(database);
        await new DebtSynchronizer(outbox, offline).RunAsync(account, CancellationToken.None);
        var pending = (await database.PendingAsync(account.Scope)).Single(DebtSynchronizer.IsDebtOperation);
        check(attempts == 0 && pending.LastError?.Contains("categoria") == true && Installments(account, draft.Id).SequenceEqual(previews),
            "Debt sync waits for its queued category and payment method and keeps every local installment");

        if (Environment.GetEnvironmentVariable("LOGTRACK_CATALOG_TEST_URL") is not { } url)
            return;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var endpoint) || !endpoint.IsLoopback)
            throw new InvalidOperationException("Os testes de integração de dívidas exigem uma API local.");

        using var http = new HttpClient { BaseAddress = endpoint };
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            Environment.GetEnvironmentVariable("LOGTRACK_CATALOG_TEST_TOKEN") ?? throw new InvalidOperationException("Token local ausente."));
        var token = CancellationToken.None;
        await new CatalogSynchronizer(outbox, new CatalogApiClient(http.SendAsync)).RunAsync(account, true, true, token);

        var returnedPost = 0;
        var api = new DebtApiClient(async (request, ct) =>
        {
            var response = await http.SendAsync(request, ct);
            if (request.Method != HttpMethod.Post || !response.IsSuccessStatusCode)
                return response;
            if (++returnedPost == 1)
            {
                response.Dispose();
                throw new HttpRequestException("Resposta perdida após o commit");
            }
            if (returnedPost == 2)
            {
                using (response)
                {
                    var detail = (await response.Content.ReadFromJsonAsync<DividaDetalheDto>(ct))!;
                    return new(response.StatusCode)
                    {
                        Content = JsonContent.Create(detail with { Parcelas = detail.Parcelas.Skip(1).ToArray() })
                    };
                }
            }
            return response;
        });
        var sync = new DebtSynchronizer(outbox, api);
        await RetryNowAsync(database, account);
        await sync.RunAsync(account, token);
        var committed = (await api.GetAsync(draft.Id, token))!;
        var serverIds = committed.Parcelas.Select(x => x.Id).ToArray();
        check(serverIds.Length == 3 && serverIds.Distinct().Count() == 3 &&
            (await database.PendingAsync(account.Scope)).Count(DebtSynchronizer.IsDebtOperation) == 1 &&
            Installments(account, draft.Id).SequenceEqual(previews),
            "A committed debt survives a lost response and all provisional installments stay visible");

        await RetryNowAsync(database, account);
        await sync.RunAsync(account, token);
        check((await database.PendingAsync(account.Scope)).Single(DebtSynchronizer.IsDebtOperation).LastError?.Contains("todas as parcelas") == true,
            "An incomplete acknowledgement leaves the debt queued");

        account = FleetStore.ForAccount(new LocalDatabase(database.DatabasePath), user);
        await account.LoadAsync();
        await RetryNowAsync(database, account);
        await sync.RunAsync(account, token);
        check((await database.PendingAsync(account.Scope)).All(x => !DebtSynchronizer.IsDebtOperation(x)) &&
            Installments(account, draft.Id).Select(x => x.Id).SequenceEqual(serverIds) && Installments(account, legacy.Id).Length == 3 &&
            await api.GetAsync(legacy.Id, token) is null &&
            (await api.GetAsync(draft.Id, token))!.Parcelas.Select(x => x.Id).SequenceEqual(serverIds),
            "A restart and retry replace the provisional installments with the same three server IDs, leaving old local debts intact");

        var standardApi = new DebtApiClient(http.SendAsync);
        var concurrent = new CriarDividaCommand($"Limite concorrente {user:N}", 360, 1.25m,
            new(2028, 1, 31), category.Id, Id: Guid.NewGuid());
        var replies = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => standardApi.CreateAsync(concurrent, token)));
        var ids = (await standardApi.GetAsync(concurrent.Id!.Value, token))!.Parcelas.Select(x => x.Id).ToArray();
        check(ids.Length == 360 && ids.Distinct().Count() == 360 && replies.All(x => x.Detail is { } detail &&
            detail.Divida.FormaPagamentoId is null && detail.Parcelas.Select(y => y.Id).SequenceEqual(ids)),
            "Eight concurrent requests for 360 installments all return the same 360 unique IDs");
        var conflict = await standardApi.CreateAsync(concurrent with { ValorParcela = 2m }, token);
        check(conflict.Detail is null && conflict.Failure?.Contains("dados diferentes") == true,
            "Reusing a debt ID with a different payload produces a conflict");

        var secondAccount = FleetStore.ForAccount(database, Guid.NewGuid());
        await secondAccount.LoadAsync();
        await secondAccount.InitializeCatalogAsync();
        var secondSync = new DebtSynchronizer(outbox, standardApi);
        await secondSync.RunAsync(secondAccount, token);
        using var response = await http.PutAsJsonAsync($"api/movimentacoes/{serverIds[0]:D}/liquidacao",
            new LiquidarMovimentacaoCommand(DateOnly.FromDateTime(DateTime.Today)), token);
        response.EnsureSuccessStatusCode();
        await secondSync.RunAsync(secondAccount, token);
        check(Installments(secondAccount, draft.Id).Select(x => x.Id).SequenceEqual(serverIds) &&
            Installments(secondAccount, draft.Id).Count(x => x.Status == "Pago/Recebido") == 1 &&
            Installments(secondAccount, concurrent.Id.Value).Length == 360 && Installments(account, draft.Id).All(x => x.Status == "Pendente"),
            "Remote debt and installment status refresh independently in the other account cache");
    }

    private static Transaction[] Installments(FleetStore account, Guid id) =>
        account.Data.Transactions.Where(x => x.DebtId == id).OrderBy(x => x.DueDate).ToArray();

    private static async Task RetryNowAsync(LocalDatabase database, FleetStore store)
    {
        var connection = await database.GetConnectionAsync();
        foreach (var operation in (await database.PendingAsync(store.Scope)).Where(DebtSynchronizer.IsDebtOperation))
        {
            operation.NextAttemptUtc = DateTime.UtcNow.AddSeconds(-1);
            await connection.UpdateAsync(operation);
        }
    }
}
