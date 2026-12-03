using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Aplicativo.Core.Application.Command;
using Aplicativo.Core.Application.DTO;
using Aplicativo.Mobile.Data.Local;

namespace Aplicativo.Mobile.Services.Api;

internal sealed class CatalogApiClient(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
{
    private const string Categories = "api/categorias";
    private const string Payments = "api/formas-pagamento";

    public Task<CategoriaDto[]?> GetCategoriesAsync(CancellationToken token) => ListAsync<CategoriaDto>(Categories, token);
    public Task<FormaPagamentoDto[]?> GetPaymentsAsync(CancellationToken token) => ListAsync<FormaPagamentoDto>(Payments, token);

    public Task<bool> SendAsync(PendingSyncOperation operation, CancellationToken token)
    {
        if (operation.Kind.StartsWith(FleetStore.CategoryPrefix, StringComparison.Ordinal))
        {
            var change = JsonSerializer.Deserialize<CatalogChange<CategoriaDto>>(operation.Payload)!;
            return SaveAsync(operation, Categories, change, change.Item.Id, change.Item.Ativo,
                id => new SalvarCategoriaCommand(change.Item.Titulo, change.Item.Tipo, id),
                item => item is not null && item.Id == change.Item.Id,
                item => item with { Ativo = change.Item.Ativo } == change.Item,
                item => item.Ativo, token);
        }

        var payment = JsonSerializer.Deserialize<CatalogChange<FormaPagamentoDto>>(operation.Payload)!;
        return SaveAsync(operation, Payments, payment, payment.Item.Id, payment.Item.Ativo,
            id => new SalvarFormaPagamentoCommand(payment.Item.Nome, id),
            item => item is not null && item.Id == payment.Item.Id,
            item => item with { Ativo = payment.Item.Ativo } == payment.Item,
            item => item.Ativo, token);
    }

    private async Task<bool> SaveAsync<T, TCommand>(PendingSyncOperation operation, string route, CatalogChange<T> change,
        Guid id, bool active, Func<Guid?, TCommand> command, Func<T?, bool> matchesId,
        Func<T, bool> matchesFields, Func<T, bool> getActive, CancellationToken token) where T : class
    {
        var itemRoute = $"{route}/{id:D}";
        T? confirmed = null;
        if (change.Create)
        {
            using var response = await SendAsync(HttpMethod.Post, route, command(id), token);
            if (!response.IsSuccessStatusCode)
                return MarkFailure(operation, response.StatusCode);
            confirmed = await ReadAsync<T>(response, token);
            if (!matchesId(confirmed))
                return MarkFailure(operation);
        }

        if (confirmed is null || !matchesFields(confirmed))
        {
            using var response = await SendAsync(HttpMethod.Put, itemRoute, command(null), token);
            if (!response.IsSuccessStatusCode)
                return MarkFailure(operation, response.StatusCode);
            confirmed = await ReadAsync<T>(response, token);
            if (!matchesId(confirmed) || !matchesFields(confirmed!))
                return MarkFailure(operation);
        }

        if (getActive(confirmed!) == active)
            return true;

        using var status = await SendAsync(HttpMethod.Put, itemRoute + "/status", new AlterarAtivoCommand(active), token);
        return status.StatusCode == HttpStatusCode.NoContent || MarkFailure(operation, status.StatusCode);
    }

    private async Task<T[]?> ListAsync<T>(string route, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, route + "?incluirInativos=true");
        using var response = await send(request, token);
        return response.IsSuccessStatusCode ? await ReadAsync<T[]>(response, token) : null;
    }

    private async Task<HttpResponseMessage> SendAsync<T>(HttpMethod method, string route, T command, CancellationToken token)
    {
        using var request = new HttpRequestMessage(method, route) { Content = JsonContent.Create(command) };
        return await send(request, token);
    }

    private static async Task<T?> ReadAsync<T>(HttpResponseMessage response, CancellationToken token)
    {
        try { return await response.Content.ReadFromJsonAsync<T>(token); }
        catch (JsonException) { return default; }
        catch (NotSupportedException) { return default; }
    }

    private static bool MarkFailure(PendingSyncOperation operation, HttpStatusCode? status = null)
    {
        operation.LastError = status switch
        {
            HttpStatusCode.Conflict => "Conflito no cadastro do servidor. Revise o nome ou o tipo.",
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => "A conta não tem acesso à API neste momento.",
            HttpStatusCode.BadRequest => "O servidor recusou os dados. Revise o cadastro.",
            HttpStatusCode.NotFound => "Cadastro não encontrado no servidor.",
            _ => "Sem confirmação do servidor"
        };
        return false;
    }
}
