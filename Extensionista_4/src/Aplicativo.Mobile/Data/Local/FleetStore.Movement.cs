using System.Text.Json;
using Aplicativo.Core.Application.Command;
using Aplicativo.Core.Application.DTO;
using Aplicativo.Core.Common.Validation;
using Aplicativo.Core.Domain.Enum;
using Aplicativo.Core.Models;

namespace Aplicativo.Mobile.Data.Local;

internal sealed record MovementWrite(SalvarMovimentacaoCommand Fields, DateOnly Date, bool Create);
internal sealed record MovementSettlement(Guid MovementId, Guid? DebtId, int? Number, DateOnly Date);

public partial class FleetStore
{
    internal const string MovementPrefix = "finance:movement:";
    internal const string SettlementPrefix = "finance:settlement:";
    internal const string ReceiptPrefix = "finance:receipt:";
    internal const string MovementSource = "Movimentação";
    internal const string MaintenanceMovementSource = "Saída de manutenção";

    internal static bool IsApiMovement(Transaction item) => item.Source is MovementSource or DebtInstallmentSource;
    internal static bool IsMovementKind(string kind) =>
        kind.StartsWith(MovementPrefix, StringComparison.Ordinal) || kind.StartsWith(SettlementPrefix, StringComparison.Ordinal) ||
        kind.StartsWith(ReceiptPrefix, StringComparison.Ordinal);
    internal static string SettlementKey(Guid movement, Guid? debt, int? number) =>
        number.HasValue ? $"{SettlementPrefix}{debt:D}:{number}" : SettlementPrefix + movement;

    internal int? InstallmentNumber(Transaction item)
    {
        if (item.InstallmentNumber.HasValue)
            return item.InstallmentNumber;
        if (item.Source != DebtInstallmentSource || item.DueDate is not DateTime due ||
            Data.Debts.SingleOrDefault(x => x.Id == item.DebtId) is not { } debt)
            return null;

        // As parcelas no SQLite de versões anteriores já tinham vencimentos ancorados no primeiro mês.
        return 1 + (due.Year - debt.FirstDueDate.Year) * 12 + due.Month - debt.FirstDueDate.Month;
    }

    internal async Task SaveMovementAsync(Transaction draft, bool create)
    {
        await gate.WaitAsync();
        try
        {
            var current = Data.Transactions.SingleOrDefault(x => x.Id == draft.Id);
            if (IsDemo || (create ? current is not null : current?.Source != MovementSource))
                throw new ArgumentException("Movimentação indisponível para edição.");

            var description = draft.Description.Trim();
            var date = DateOnly.FromDateTime(draft.Date);
            var today = ValidacaoFinanceira.DataLocal(DateTime.UtcNow);
            var paid = draft.PaidAt is DateTime paidAt ? DateOnly.FromDateTime(paidAt) : (DateOnly?)null;
            if (draft.Id == Guid.Empty || description.Length is 0 or > 500 ||
                !ValidacaoFinanceira.ValorMonetarioPositivo(Math.Abs(draft.Amount)) ||
                date == DateOnly.MinValue || date > today ||
                (paid.HasValue && (paid == DateOnly.MinValue || paid > today)) ||
                draft.DueDate == DateTime.MinValue)
                throw new ArgumentException("Revise a descrição, o valor e as datas da movimentação.");

            var fields = new SalvarMovimentacaoCommand(description,
                draft.Amount < 0 ? TipoMovimentacao.Saida : TipoMovimentacao.Entrada,
                Math.Abs(draft.Amount), draft.DueDate is DateTime due ? DateOnly.FromDateTime(due) : null,
                draft.CategoryId, draft.PaymentMethodId, draft.TripId, draft.DebtId);
            var kind = MovementPrefix + draft.Id;
            var previous = (await database.PendingAsync(scope)).SingleOrDefault(x => x.Kind == kind);
            var needsCreate = create || (previous is not null && JsonSerializer.Deserialize<MovementWrite>(previous.Payload)!.Create);
            var operations = new List<PendingSyncOperation> { FinanceOperation(kind, new MovementWrite(fields, date, needsCreate)) };
            if (draft.ReceiptPath is { } receipt && receipt != current?.ReceiptPath)
                operations.Add(FinanceOperation(ReceiptPrefix + draft.Id, receipt));

            var saved = draft with { Description = description, Source = MovementSource, Status = "Pendente", PaidAt = null };
            if (current?.PaidAt is { } existingPayment)
                saved = WithSettlement(saved, DateOnly.FromDateTime(existingPayment));
            else if (paid is DateOnly paymentDate)
            {
                operations.Add(FinanceOperation(SettlementKey(draft.Id, null, null),
                    new MovementSettlement(draft.Id, null, null, paymentDate)));
                saved = WithSettlement(saved, paymentDate);
            }

            await SaveLocalSnapshotAsync(data =>
            {
                SetCatalogItem(data.Transactions, data.Transactions.FindIndex(x => x.Id == draft.Id), saved, create);
                data.LocalOperations.AddRange(operations.Select(op => new LocalOperation(Guid.Parse(op.Id), op.Kind, op.CreatedAtUtc)));
            }, operations);
        }
        finally { gate.Release(); }
    }

    internal async Task QueueSettlementAsync(Transaction item, DateOnly date)
    {
        await gate.WaitAsync();
        try
        {
            var number = InstallmentNumber(item);
            var debt = number.HasValue ? item.DebtId : null;
            var target = ResolveSettlement(new(item.Id, debt, number, date));
            if (IsDemo || target is null || !IsApiMovement(target))
                throw new ArgumentException("Movimentação indisponível para baixa.");
            if (target.PaidAt is DateTime existing && DateOnly.FromDateTime(existing) == date)
                return;
            if (target.PaidAt.HasValue || date == DateOnly.MinValue || date > ValidacaoFinanceira.DataLocal(DateTime.UtcNow))
                throw new ArgumentException("A baixa já foi registrada ou a data é inválida.");

            var operation = FinanceOperation(SettlementKey(target.Id, debt, number),
                new MovementSettlement(target.Id, debt, number, date));
            await SaveLocalSnapshotAsync(data =>
            {
                data.Transactions[data.Transactions.IndexOf(target)] = WithSettlement(target, date);
                data.LocalOperations.Add(new(Guid.Parse(operation.Id), operation.Kind, operation.CreatedAtUtc));
            }, [operation]);
        }
        finally { gate.Release(); }
    }

    internal Transaction? ResolveSettlement(MovementSettlement target) => target.Number.HasValue
        ? Data.Transactions.SingleOrDefault(x => x.Source == DebtInstallmentSource &&
            x.DebtId == target.DebtId && InstallmentNumber(x) == target.Number)
        : Data.Transactions.SingleOrDefault(x => x.Id == target.MovementId);

    internal Task<List<PendingSyncOperation>> PendingFinanceAsync() => database.PendingAsync(scope);

    internal async Task QueueLegacyReceiptsAsync()
    {
        await gate.WaitAsync();
        try
        {
            var pending = (await database.PendingAsync(scope)).Select(x => x.Kind).ToHashSet();
            var uploads = Data.Transactions.Where(x => x.Source == MovementSource && x.ReceiptKey is null &&
                x.ReceiptPath is { } path && File.Exists(path) &&
                !pending.Contains(ReceiptPrefix + x.Id) &&
                Path.GetFullPath(path).StartsWith(Path.GetFullPath(ReceiptDirectory) + Path.DirectorySeparatorChar,
                    StringComparison.OrdinalIgnoreCase))
                .Select(x => FinanceOperation(ReceiptPrefix + x.Id, x.ReceiptPath!)).ToArray();
            if (uploads.Length == 0) return;
            await SaveLocalSnapshotAsync(data => data.LocalOperations.AddRange(
                uploads.Select(op => new LocalOperation(Guid.Parse(op.Id), op.Kind, op.CreatedAtUtc))), uploads);
        }
        finally { gate.Release(); }
    }

    internal async Task CacheReceiptAsync(Guid id, string path)
    {
        await gate.WaitAsync();
        try
        {
            await SaveLocalSnapshotAsync(data =>
            {
                var index = data.Transactions.FindIndex(x => x.Id == id);
                if (index >= 0) data.Transactions[index] = data.Transactions[index] with { ReceiptPath = path };
            }, []);
        }
        finally { gate.Release(); }
    }

    internal async Task ConfirmReceiptAsync(Guid id, string key)
    {
        await gate.WaitAsync();
        try
        {
            await SaveLocalSnapshotAsync(data =>
            {
                var index = data.Transactions.FindIndex(x => x.Id == id);
                if (index >= 0) data.Transactions[index] = data.Transactions[index] with { ReceiptKey = key };
            }, []);
        }
        finally { gate.Release(); }
    }

    internal async Task ApplyMovementPageAsync(IReadOnlyList<MovimentacaoDto> items, CancellationToken token)
    {
        if (items.Count == 0) return;
        await gate.WaitAsync(token);
        try
        {
            var pending = (await database.PendingAsync(scope)).Where(x => IsMovementKind(x.Kind)).ToDictionary(x => x.Kind);
            token.ThrowIfCancellationRequested();
            await SaveLocalSnapshotAsync(data =>
            {
                var indexes = data.Transactions.Select((item, index) => (item.Id, index)).ToDictionary(x => x.Id, x => x.index);
                foreach (var item in items)
                {
                    if (item.NumeroParcela.HasValue || pending.ContainsKey(MovementPrefix + item.Id))
                        continue;
                    var exists = indexes.TryGetValue(item.Id, out var index);
                    var previous = exists ? data.Transactions[index] : null;
                    var source = item.ManutencaoId.HasValue ? MaintenanceMovementSource : MovementSource;
                    if (previous is not null && previous.Source != source)
                        continue;
                    var movement = ProjectMovement(item, source, previous);
                    if (pending.ContainsKey(ReceiptPrefix + item.Id) && previous is not null)
                        movement = movement with { ReceiptPath = previous.ReceiptPath, ReceiptKey = previous.ReceiptKey };
                    if (!item.ManutencaoId.HasValue)
                        movement = OverlaySettlement(movement, pending, SettlementKey(item.Id, null, null));
                    if (exists) data.Transactions[index] = movement;
                    else
                    {
                        indexes.Add(item.Id, data.Transactions.Count);
                        data.Transactions.Add(movement);
                    }
                }
            }, []);
        }
        finally { gate.Release(); }
    }

    private Transaction ProjectMovement(MovimentacaoDto item, string source, Transaction? previous = null) => new(
        item.Descricao,
        Data.Categories.FirstOrDefault(x => x.Id == item.CategoriaId)?.Title ??
            (item.CategoriaId.HasValue ? previous?.Category ?? "Categoria" : "Sem categoria"),
        item.Tipo == TipoMovimentacao.Saida ? -item.Valor : item.Valor,
        item.DataLancamento.ToDateTime(TimeOnly.MinValue))
    {
        Id = item.Id,
        Source = source,
        ManutencaoId = item.ManutencaoId,
        DebtId = item.DividaId,
        InstallmentNumber = item.NumeroParcela,
        CategoryId = item.CategoriaId,
        PaymentMethodId = item.FormaPagamentoId,
        PaymentMethod = PaymentCatalog.FirstOrDefault(x => x.Id == item.FormaPagamentoId)?.Nome ??
            (item.FormaPagamentoId.HasValue ? previous?.PaymentMethod : null) ?? "Não informado",
        Status = item.Status == StatusLiquidacao.Liquidado ? "Pago/Recebido" : "Pendente",
        TripId = item.ViagemId,
        DueDate = item.DataVencimento?.ToDateTime(TimeOnly.MinValue),
        PaidAt = item.DataLiquidacao?.ToDateTime(TimeOnly.MinValue),
        CreatedAt = previous?.CreatedAt ?? item.DataLancamento.ToDateTime(TimeOnly.MinValue),
        UpdatedAt = previous?.UpdatedAt,
        ReceiptPath = previous?.ReceiptKey == item.ReceiptKey ||
            (previous?.ReceiptKey is null && previous?.ReceiptPath is not null && item.ReceiptKey is not null)
            ? previous?.ReceiptPath : null,
        ReceiptKey = item.ReceiptKey
    };

    private static Transaction OverlaySettlement(Transaction item, IReadOnlyDictionary<string, PendingSyncOperation> pending, string key) =>
        pending.TryGetValue(key, out var op) && !item.PaidAt.HasValue
            ? WithSettlement(item, JsonSerializer.Deserialize<MovementSettlement>(op.Payload)!.Date)
            : item;

    private static Transaction WithSettlement(Transaction item, DateOnly date) =>
        item with { Status = "Pago/Recebido", PaidAt = date.ToDateTime(TimeOnly.MinValue) };

    private PendingSyncOperation FinanceOperation<T>(string kind, T payload) => new()
    {
        Scope = scope,
        Kind = kind,
        Payload = JsonSerializer.Serialize(payload)
    };
}
