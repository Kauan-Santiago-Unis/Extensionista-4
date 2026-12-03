using Aplicativo.Mobile.Data.Local;
namespace Aplicativo.Mobile.Services.Sync;

// Transport must authenticate at send time and return true only for a matching server acknowledgement.
// Demo data is deliberately excluded.
public sealed class OutboxProcessor(LocalDatabase database)
{
    private readonly SemaphoreSlim gate = new(1, 1);
    public async Task DrainAsync(string scope, Func<PendingSyncOperation, CancellationToken, Task<bool>> send, CancellationToken cancellationToken = default)
        => await DrainAsync(scope, send, null, cancellationToken);

    internal async Task DrainAsync(string scope, Func<PendingSyncOperation, CancellationToken, Task<bool>> send,
        Func<PendingSyncOperation, bool>? selectIndependentOperations, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(scope) || scope == "demo") return;
        await gate.WaitAsync(cancellationToken);
        try
        {
            var db = await database.GetConnectionAsync();
            foreach (var operation in await database.PendingAsync(scope))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (selectIndependentOperations is not null && !selectIndependentOperations(operation)) continue;
                if (operation.NextAttemptUtc > DateTime.UtcNow)
                {
                    if (selectIndependentOperations is null) break; // Preserve mutation order.
                    continue;
                }
                bool accepted;
                try { accepted = await send(operation, cancellationToken); }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
                catch (HttpRequestException) { accepted = false; }
                catch (TaskCanceledException) { accepted = false; }
                if (accepted) { await db.DeleteAsync(operation); continue; }
                operation.Attempts++;
                operation.NextAttemptUtc = DateTime.UtcNow.AddSeconds(Math.Min(3600, 5 * Math.Pow(2, Math.Min(operation.Attempts, 10))));
                operation.LastError ??= "Sem confirmação do servidor"; // Never persist responses or credentials.
                await db.UpdateAsync(operation);
                if (selectIndependentOperations is null) break;
            }
        }
        finally { gate.Release(); }
    }
}
