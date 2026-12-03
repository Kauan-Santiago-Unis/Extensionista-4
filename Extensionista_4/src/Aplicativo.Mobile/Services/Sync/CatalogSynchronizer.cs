using Aplicativo.Mobile.Data.Local;
using Aplicativo.Mobile.Services.Api;

namespace Aplicativo.Mobile.Services.Sync;

internal sealed class CatalogSynchronizer(OutboxProcessor outbox, CatalogApiClient api)
{
    public async Task RunAsync(FleetStore store, bool categories, bool payments, CancellationToken token)
    {
        if (store.IsDemo || (!categories && !payments))
            return;

        await outbox.DrainAsync(store.Scope, api.SendAsync, operation =>
            (categories && operation.Kind.StartsWith(FleetStore.CategoryPrefix, StringComparison.Ordinal)) ||
            (payments && operation.Kind.StartsWith(FleetStore.PaymentPrefix, StringComparison.Ordinal)), token);

        var categoryList = categories ? await TryPullAsync(api.GetCategoriesAsync, token) : null;
        var paymentList = payments ? await TryPullAsync(api.GetPaymentsAsync, token) : null;
        token.ThrowIfCancellationRequested();
        await store.MergeCatalogAsync(categoryList, paymentList);
    }

    private static async Task<T[]?> TryPullAsync<T>(Func<CancellationToken, Task<T[]?>> pull, CancellationToken token)
    {
        try { return await pull(token); }
        catch (HttpRequestException) { return null; }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { return null; }
    }
}
