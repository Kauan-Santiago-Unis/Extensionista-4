using System.Text.Json;
using Aplicativo.Core.Application.DTO;
using Aplicativo.Core.Domain.Enum;
using Aplicativo.Core.Models;

namespace Aplicativo.Mobile.Data.Local;

internal sealed record CatalogChange<T>(T Item, bool Create);

public partial class FleetStore
{
    internal const string CategoryPrefix = "catalog:category:";
    internal const string PaymentPrefix = "catalog:payment:";
    internal string Scope => scope;
    public bool IsDemo => scope == "demo";
    public IReadOnlyList<FormaPagamentoDto> PaymentCatalog => Data.PaymentCatalog ?? [];

    internal async Task InitializeCatalogAsync()
    {
        if (IsDemo)
            return;

        await gate.WaitAsync();
        try
        {
            if (Data.PaymentCatalog is not null)
                return;

            var payments = Data.PaymentMethods.Select(name => new FormaPagamentoDto(Guid.NewGuid(), name, true)).ToList();
            var operations = Data.Categories.Select(item => Operation(CategoryPrefix, item.Id,
                new CatalogChange<CategoriaDto>(ToDto(item), true)))
                .Concat(payments.Select(item => Operation(PaymentPrefix, item.Id,
                    new CatalogChange<FormaPagamentoDto>(item, true)))).ToArray();
            await SaveLocalSnapshotAsync(data => data.PaymentCatalog = payments, operations);
        }
        finally { gate.Release(); }
    }

    public Task SaveCategoryAsync(FinancialCategory item, bool create) =>
        CommitCatalogAsync(CategoryPrefix, item.Id, ToDto(item), create, data =>
        {
            ValidateCatalogName(item.Title);
            if (data.Categories.Any(x => x.Id != item.Id && SameName(x.Title, item.Title)))
                throw new ArgumentException("Categoria já cadastrada.");

            var current = data.Categories.FindIndex(x => x.Id == item.Id);
            if (current >= 0 && data.Categories[current].Type != item.Type &&
                (data.Transactions.Any(x => x.CategoryId == item.Id) || data.Debts.Any(x => x.CategoryId == item.Id)))
                throw new ArgumentException("Não altere o tipo de uma categoria já utilizada.");

            SetCatalogItem(data.Categories, current, item, create);
        });

    public Task SavePaymentAsync(FormaPagamentoDto item, bool create) =>
        CommitCatalogAsync(PaymentPrefix, item.Id, item, create, data =>
        {
            ValidateCatalogName(item.Nome);
            var payments = data.PaymentCatalog!;
            if (payments.Any(x => x.Id != item.Id && SameName(x.Nome, item.Nome)))
                throw new ArgumentException("Forma de pagamento já cadastrada.");

            SetCatalogItem(payments, payments.FindIndex(x => x.Id == item.Id), item, create);
            UpdatePaymentChoices(data);
        });

    private async Task CommitCatalogAsync<T>(string prefix, Guid id, T item, bool create, Action<FleetData> change)
    {
        if (IsDemo)
            throw new InvalidOperationException("O catálogo da API exige uma conta.");

        await gate.WaitAsync();
        try
        {
            var kind = prefix + id.ToString("D");
            var previous = (await database.PendingAsync(scope)).SingleOrDefault(x => x.Kind == kind);
            var needsCreate = create || (previous is not null &&
                JsonSerializer.Deserialize<CatalogChange<T>>(previous.Payload)!.Create);
            var operation = Operation(prefix, id, new CatalogChange<T>(item, needsCreate));
            await SaveLocalSnapshotAsync(data =>
            {
                change(data);
                data.LocalOperations.Add(new(Guid.Parse(operation.Id), kind, operation.CreatedAtUtc));
            }, [operation]);
        }
        finally { gate.Release(); }
    }

    internal async Task MergeCatalogAsync(IReadOnlyList<CategoriaDto>? categories, IReadOnlyList<FormaPagamentoDto>? payments)
    {
        if (categories is null && payments is null)
            return;

        await gate.WaitAsync();
        try
        {
            var pending = (await database.PendingAsync(scope)).Select(x => x.Kind).ToHashSet();
            await SaveLocalSnapshotAsync(data =>
            {
                if (categories is not null)
                {
                    data.Categories = categories.Where(x => !pending.Contains(CategoryPrefix + x.Id))
                        .Select(x => new FinancialCategory(x.Id, x.Titulo, Label(x.Tipo), x.Ativo))
                        .Concat(data.Categories.Where(x => pending.Contains(CategoryPrefix + x.Id)))
                        .OrderBy(x => x.Title).ToList();
                }

                if (payments is not null)
                {
                    data.PaymentCatalog = payments.Where(x => !pending.Contains(PaymentPrefix + x.Id))
                        .Concat(PaymentCatalog.Where(x => pending.Contains(PaymentPrefix + x.Id)))
                        .OrderBy(x => x.Nome).ToList();
                    UpdatePaymentChoices(data);
                }
            }, []);
        }
        finally { gate.Release(); }
    }

    internal async Task<List<PendingSyncOperation>> CatalogPendingAsync() =>
        (await database.PendingAsync(scope)).Where(x => IsCatalogOperation(x.Kind)).ToList();

    internal static bool IsCatalogOperation(string kind) =>
        kind.StartsWith(CategoryPrefix, StringComparison.Ordinal) || kind.StartsWith(PaymentPrefix, StringComparison.Ordinal);

    private PendingSyncOperation Operation<T>(string prefix, Guid id, CatalogChange<T> change) => new()
    {
        Scope = scope,
        Kind = prefix + id.ToString("D"),
        Payload = JsonSerializer.Serialize(change)
    };

    private static void SetCatalogItem<T>(List<T> items, int index, T item, bool create)
    {
        if (index >= 0)
            items[index] = item;
        else if (create)
            items.Add(item);
        else
            throw new ArgumentException("Registro não encontrado.");
    }

    private static void ValidateCatalogName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 120)
            throw new ArgumentException("Informe um nome de até 120 caracteres.");
    }

    private static bool SameName(string left, string right) => left.Equals(right, StringComparison.OrdinalIgnoreCase);
    private static string Label(TipoMovimentacao type) => type == TipoMovimentacao.Saida ? "Saída" : "Entrada";
    private static CategoriaDto ToDto(FinancialCategory item) => new(item.Id, item.Title,
        item.Type == "Saída" ? TipoMovimentacao.Saida : TipoMovimentacao.Entrada, item.Active);
    private static void UpdatePaymentChoices(FleetData data) =>
        data.PaymentMethods = data.PaymentCatalog!.Where(x => x.Ativo).Select(x => x.Nome).Order().ToList();
}
