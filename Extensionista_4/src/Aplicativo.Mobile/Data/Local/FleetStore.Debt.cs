using System.Text.Json;
using Aplicativo.Core.Application.Command;
using Aplicativo.Core.Application.DTO;
using Aplicativo.Core.Common.Validation;
using Aplicativo.Core.Domain.Enum;
using Aplicativo.Core.Models;

namespace Aplicativo.Mobile.Data.Local;

public partial class FleetStore
{
    internal const string DebtPrefix = "finance:debt:";
    internal const string DebtInstallmentSource = "Parcela de dívida";

    public async Task CreateDebtAsync(Debt debt, Guid? paymentId)
    {
        if (IsDemo)
            throw new InvalidOperationException("A sincronização de dívidas exige uma conta.");

        debt = debt with { Description = debt.Description.Trim() };
        var firstDue = DateOnly.FromDateTime(debt.FirstDueDate);
        if (debt.Id == Guid.Empty || debt.Description.Length is 0 or > 500 ||
            !ValidacaoFinanceira.PrimeiroVencimentoValido(firstDue, debt.Installments) ||
            !ValidacaoFinanceira.ValorMonetarioPositivo(debt.InstallmentAmount) ||
            (debt.EarlySettlement is decimal early && !ValidacaoFinanceira.ValorMonetarioPositivo(early)))
        {
            throw new ArgumentException("Revise a descrição, a quantidade, os valores e o vencimento da dívida.");
        }

        await gate.WaitAsync();
        try
        {
            if (Data.Debts.Any(x => x.Id == debt.Id))
                throw new ArgumentException("Esta dívida já está cadastrada.");
            if (!Data.Categories.Any(x => x.Id == debt.CategoryId && x.Active && x.Type == "Saída"))
                throw new ArgumentException("Selecione uma categoria de saída ativa.");
            var payment = PaymentCatalog.SingleOrDefault(x => x.Id == paymentId && x.Ativo);
            if (paymentId.HasValue && payment is null)
                throw new ArgumentException("Selecione uma forma de pagamento ativa.");

            var command = new CriarDividaCommand(debt.Description, debt.Installments, debt.InstallmentAmount,
                firstDue, debt.CategoryId, paymentId, debt.EarlySettlement, debt.Id);
            var operation = new PendingSyncOperation
            {
                Scope = scope,
                Kind = DebtPrefix + debt.Id,
                Payload = JsonSerializer.Serialize(command)
            };
            await SaveLocalSnapshotAsync(data =>
            {
                AddDebt(data, debt, payment?.Nome ?? "Não informado", DebtInstallmentSource);
                data.LocalOperations.Add(new(Guid.Parse(operation.Id), operation.Kind, operation.CreatedAtUtc));
            }, [operation]);
        }
        finally { gate.Release(); }
    }

    internal bool NeedsDebtDetail(DividaDto summary)
    {
        var installments = Data.Transactions.Where(x => x.DebtId == summary.Id && x.Source == DebtInstallmentSource).ToList();
        return installments.Count != summary.QuantidadeParcelas ||
            installments.Count(x => x.Status == "Pago/Recebido") != summary.ParcelasLiquidadas;
    }

    internal async Task ApplyDebtAsync(DividaDetalheDto detail, bool acknowledgedCreation, CancellationToken token)
    {
        await gate.WaitAsync(token);
        try
        {
            var summary = detail.Divida;
            var operations = await database.PendingAsync(scope);
            if (!acknowledgedCreation && operations.Any(x => x.Kind == DebtPrefix + summary.Id))
                return;

            token.ThrowIfCancellationRequested();
            var debt = new Debt(summary.Id, summary.Descricao, summary.QuantidadeParcelas, summary.ValorParcela,
                summary.PrimeiroVencimento.ToDateTime(TimeOnly.MinValue), summary.CategoriaId, summary.ValorQuitacaoAntecipada);
            var settlements = operations.Where(x => x.Kind.StartsWith(SettlementPrefix, StringComparison.Ordinal))
                .ToDictionary(x => x.Kind);
            await SaveLocalSnapshotAsync(data =>
            {
                var index = data.Debts.FindIndex(x => x.Id == debt.Id);
                if (index < 0) data.Debts.Add(debt);
                else data.Debts[index] = debt;

                data.Transactions.RemoveAll(x => x.DebtId == debt.Id && x.Source == DebtInstallmentSource);
                data.Transactions.AddRange(detail.Parcelas.Select(x => OverlaySettlement(
                    ProjectMovement(x, DebtInstallmentSource), settlements, SettlementKey(x.Id, debt.Id, x.NumeroParcela))));
            }, []);
        }
        finally { gate.Release(); }
    }
}
