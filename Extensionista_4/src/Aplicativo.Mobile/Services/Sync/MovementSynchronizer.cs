using System.Text.Json;
using Aplicativo.Core.Application.Command;
using Aplicativo.Core.Application.DTO;
using Aplicativo.Core.Domain.Enum;
using Aplicativo.Mobile.Data.Local;

namespace Aplicativo.Mobile.Services.Sync;

internal sealed class MovementSynchronizer(OutboxProcessor outbox, Api.MovementApiClient api)
{
    public async Task RunAsync(FleetStore store, CancellationToken token)
    {
        if (store.IsDemo)
            return;

        await store.QueueLegacyReceiptsAsync();

        await outbox.DrainAsync(store.Scope, SendMovementAsync,
            op => op.Kind.StartsWith(FleetStore.MovementPrefix, StringComparison.Ordinal), token);
        await outbox.DrainAsync(store.Scope, SendSettlementAsync,
            op => op.Kind.StartsWith(FleetStore.SettlementPrefix, StringComparison.Ordinal), token);
        await outbox.DrainAsync(store.Scope, SendReceiptAsync,
            op => op.Kind.StartsWith(FleetStore.ReceiptPrefix, StringComparison.Ordinal), token);

        try
        {
            for (var page = 1; ; page++)
            {
                var items = await api.ListAsync(page, token);
                if (items is null) return;
                await store.ApplyMovementPageAsync(items, token);
                if (items.Length < Api.MovementApiClient.PageSize) return;
            }
        }
        catch (HttpRequestException) { }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { }

        async Task<bool> SendMovementAsync(PendingSyncOperation operation, CancellationToken ct)
        {
            var id = Guid.Parse(operation.Kind[FleetStore.MovementPrefix.Length..]);
            var change = JsonSerializer.Deserialize<MovementWrite>(operation.Payload)!;
            var fields = change.Fields;
            var pending = await store.PendingFinanceAsync();
            if (pending.Any(x => x.Kind == FleetStore.CategoryPrefix + fields.CategoriaId ||
                x.Kind == FleetStore.PaymentPrefix + fields.FormaPagamentoId ||
                x.Kind == FleetStore.DebtPrefix + fields.DividaId ||
                x.Kind == FleetStore.TripOpenPrefix + fields.ViagemId))
                return Failed(operation, "Aguardando sincronização do cadastro vinculado.");

            if (change.Create)
            {
                var (created, status) = await api.CreateAsync(new(fields, change.Date, Id: id), ct);
                if (created?.Id != id || created.NumeroParcela.HasValue)
                    return Failed(operation, Error(status));
                if (Matches(created, fields))
                    return true;
            }

            var (saved, updateStatus) = await api.UpdateAsync(id, fields, ct);
            return (saved?.Id == id && saved.NumeroParcela is null && Matches(saved, fields)) ||
                Failed(operation, Error(updateStatus));
        }

        async Task<bool> SendSettlementAsync(PendingSyncOperation operation, CancellationToken ct)
        {
            var change = JsonSerializer.Deserialize<MovementSettlement>(operation.Payload)!;
            var dependency = change.Number.HasValue ? FleetStore.DebtPrefix + change.DebtId : FleetStore.MovementPrefix + change.MovementId;
            var pending = await store.PendingFinanceAsync();
            if (pending.Any(x => x.Kind == dependency))
                return Failed(operation, "Aguardando sincronização do lançamento ou da dívida.");

            var target = store.ResolveSettlement(change);
            if (target is null)
                return Failed(operation, "Aguardando confirmação da parcela pelo servidor.");

            var (saved, status) = await api.SettleAsync(target.Id, new(change.Date), ct);
            return (saved?.Id == target.Id && saved.Status == StatusLiquidacao.Liquidado &&
                saved.DataLiquidacao == change.Date && saved.NumeroParcela == change.Number &&
                (!change.Number.HasValue || saved.DividaId == change.DebtId)) ||
                Failed(operation, status == 409 ? "A baixa já consta no servidor com outra data." : Error(status));
        }

        async Task<bool> SendReceiptAsync(PendingSyncOperation operation, CancellationToken ct)
        {
            var id = Guid.Parse(operation.Kind[FleetStore.ReceiptPrefix.Length..]);
            var pending = await store.PendingFinanceAsync();
            if (pending.Any(x => x.Kind == FleetStore.MovementPrefix + id))
                return Failed(operation, "Aguardando sincronização do lançamento.");
            var path = JsonSerializer.Deserialize<string>(operation.Payload);
            if (string.IsNullOrWhiteSpace(path) || !Path.GetFullPath(path).StartsWith(
                    Path.GetFullPath(store.ReceiptDirectory) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
                !File.Exists(path))
                return Failed(operation, "O arquivo local do comprovante não está disponível.");
            var (key, status) = await api.UploadReceiptAsync(id, path, ct);
            if (status == 200 && key is not null &&
                (key.StartsWith($"pdf/{id:D}/", StringComparison.Ordinal) ||
                 key.StartsWith($"imagens/{id:D}/", StringComparison.Ordinal)))
            {
                await store.ConfirmReceiptAsync(id, key);
                return true;
            }
            return Failed(operation, Error(status));
        }
    }

    private static bool Matches(MovimentacaoDto item, SalvarMovimentacaoCommand fields) =>
        item.Descricao == fields.Descricao && item.Tipo == fields.Tipo && item.Valor == fields.Valor &&
        item.DataVencimento == fields.DataVencimento && item.CategoriaId == fields.CategoriaId &&
        item.FormaPagamentoId == fields.FormaPagamentoId && item.ViagemId == fields.ViagemId && item.DividaId == fields.DividaId;

    private static bool Failed(PendingSyncOperation operation, string message)
    {
        operation.LastError = message;
        return false;
    }

    private static string Error(int status) => status switch
    {
        400 => "O servidor recusou os dados. Revise o valor, as datas e os vínculos.",
        401 or 403 => "A conta não tem acesso à API neste momento.",
        404 => "Lançamento não encontrado no servidor.",
        409 => "O lançamento conflita com o registro do servidor.",
        500 => "Falha no servidor ao sincronizar (HTTP 500).",
        _ => $"Sem confirmação do servidor (HTTP {status})."
    };
}
