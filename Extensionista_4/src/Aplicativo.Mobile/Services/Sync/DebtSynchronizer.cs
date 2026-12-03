using System.Text.Json;
using Aplicativo.Core.Application.Command;
using Aplicativo.Core.Application.DTO;
using Aplicativo.Core.Common.Validation;
using Aplicativo.Core.Domain.Enum;
using Aplicativo.Mobile.Data.Local;
using Aplicativo.Mobile.Services.Api;

namespace Aplicativo.Mobile.Services.Sync;

internal sealed class DebtSynchronizer(OutboxProcessor outbox, DebtApiClient api)
{
    public async Task RunAsync(FleetStore store, CancellationToken token)
    {
        if (store.IsDemo)
            return;

        await outbox.DrainAsync(store.Scope, SendAsync, IsDebtOperation, token);

        var pending = await store.PendingFinanceAsync();
        var debtsWithPendingSettlement = pending
            .Where(x => x.Kind.StartsWith(FleetStore.SettlementPrefix, StringComparison.Ordinal))
            .Select(x => JsonSerializer.Deserialize<MovementSettlement>(x.Payload)?.DebtId)
            .OfType<Guid>().ToHashSet();
        var debtsAwaitingCreation = pending.Where(IsDebtOperation).Select(x => x.Kind).ToHashSet();

        try
        {
            for (var page = 1; ; page++)
            {
                var summaries = await api.ListAsync(page, token);
                if (summaries is null)
                    return;

                foreach (var summary in summaries.Where(x => !debtsAwaitingCreation.Contains(FleetStore.DebtPrefix + x.Id) &&
                    (debtsWithPendingSettlement.Contains(x.Id) || store.NeedsDebtDetail(x))))
                {
                    var detail = await api.GetAsync(summary.Id, token);
                    if (IsComplete(detail, summary.Id))
                        await store.ApplyDebtAsync(detail!, acknowledgedCreation: false, token);
                }

                if (summaries.Length < DebtApiClient.PageSize)
                    return;
            }
        }
        catch (HttpRequestException) { }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { }

        async Task<bool> SendAsync(PendingSyncOperation operation, CancellationToken cancellationToken)
        {
            var command = JsonSerializer.Deserialize<CriarDividaCommand>(operation.Payload)!;
            var catalogs = await store.CatalogPendingAsync();
            if (catalogs.Any(x => x.Kind == FleetStore.CategoryPrefix + command.CategoriaId ||
                x.Kind == FleetStore.PaymentPrefix + command.FormaPagamentoId))
            {
                operation.LastError = "Aguardando sincronização da categoria ou da forma de pagamento.";
                return false;
            }

            var (detail, failure) = await api.CreateAsync(command, cancellationToken);
            if (!IsComplete(detail, command.Id) || detail!.Divida.QuantidadeParcelas != command.QuantidadeParcelas)
            {
                operation.LastError = failure ?? "O servidor ainda não confirmou todas as parcelas.";
                return false;
            }

            await store.ApplyDebtAsync(detail, acknowledgedCreation: true, cancellationToken);
            return true;
        }
    }

    internal static bool IsDebtOperation(PendingSyncOperation operation) =>
        operation.Kind.StartsWith(FleetStore.DebtPrefix, StringComparison.Ordinal);

    private static bool IsComplete(DividaDetalheDto? detail, Guid? id)
    {
        if (detail?.Divida is not { } debt || debt.Id != id ||
            !ValidacaoFinanceira.PrimeiroVencimentoValido(debt.PrimeiroVencimento, debt.QuantidadeParcelas) ||
            detail.Parcelas is not { } installments || installments.Count != debt.QuantidadeParcelas ||
            installments.Select(x => x.Id).Distinct().Count() != installments.Count)
            return false;

        return installments.OrderBy(x => x.NumeroParcela).Select((x, index) =>
            x.Id != Guid.Empty && x.DividaId == debt.Id && x.NumeroParcela == index + 1 &&
            x.Tipo == TipoMovimentacao.Saida && x.Valor == debt.ValorParcela &&
            x.DataVencimento == debt.PrimeiroVencimento.AddMonths(index)).All(x => x);
    }
}
