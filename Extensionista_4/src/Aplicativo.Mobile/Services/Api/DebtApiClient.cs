using System.Net.Http.Json;
using System.Text.Json;
using Aplicativo.Core.Application.Command;
using Aplicativo.Core.Application.DTO;

namespace Aplicativo.Mobile.Services.Api;

internal sealed class DebtApiClient(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
{
    internal const int PageSize = 50;
    private const string Route = "api/dividas";

    public async Task<(DividaDetalheDto? Detail, string? Failure)> CreateAsync(CriarDividaCommand command, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Route) { Content = JsonContent.Create(command) };
        using var response = await send(request, token);
        if (response.IsSuccessStatusCode)
            return (await ReadAsync<DividaDetalheDto>(response, token), null);

        var failure = (int)response.StatusCode switch
        {
            400 => "O servidor recusou a dívida. Revise os vínculos com os cadastros.",
            401 or 403 => "A conta não tem acesso à API neste momento.",
            409 => "Já existe uma dívida com este identificador e dados diferentes.",
            _ => "Sem confirmação do servidor"
        };
        return (null, failure);
    }

    public Task<DividaDto[]?> ListAsync(int page, CancellationToken token) =>
        GetAsync<DividaDto[]>($"{Route}?pagina={page}&tamanho={PageSize}", token);

    public Task<DividaDetalheDto?> GetAsync(Guid id, CancellationToken token) =>
        GetAsync<DividaDetalheDto>($"{Route}/{id:D}", token);

    private async Task<T?> GetAsync<T>(string route, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, route);
        using var response = await send(request, token);
        return response.IsSuccessStatusCode ? await ReadAsync<T>(response, token) : default;
    }

    private static async Task<T?> ReadAsync<T>(HttpResponseMessage response, CancellationToken token)
    {
        try { return await response.Content.ReadFromJsonAsync<T>(token); }
        catch (JsonException) { return default; }
        catch (NotSupportedException) { return default; }
    }
}
