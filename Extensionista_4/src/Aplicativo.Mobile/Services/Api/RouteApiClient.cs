using System.Net.Http.Json;
using System.Text.Json;
using Aplicativo.Core.Application.Command;
using Aplicativo.Core.Application.DTO;

namespace Aplicativo.Mobile.Services.Api;

internal sealed class RouteApiClient(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
{
    internal const int PageSize = 100;
    private const string Route = "api/rotas";

    public Task<(RotaDto? Item, int Status)> GetAsync(Guid id, CancellationToken token) =>
        SendAsync<RotaDto>(HttpMethod.Get, $"{Route}/{id:D}", null, token);

    public Task<(RotaDto? Item, int Status)> CreateAsync(SalvarRotaCommand command, CancellationToken token) =>
        SendAsync<RotaDto>(HttpMethod.Post, Route, command, token);

    public Task<(RotaDto? Item, int Status)> UpdateAsync(Guid id, SalvarRotaCommand command, CancellationToken token) =>
        SendAsync<RotaDto>(HttpMethod.Put, $"{Route}/{id:D}", command, token);

    public async Task<RotaDto[]?> ListAsync(int page, CancellationToken token) =>
        (await SendAsync<RotaDto[]>(HttpMethod.Get, $"{Route}?pagina={page}&tamanho={PageSize}", null, token)).Item;

    private async Task<(T? Item, int Status)> SendAsync<T>(
        HttpMethod method, string route, SalvarRotaCommand? command, CancellationToken token)
    {
        using var request = new HttpRequestMessage(method, route);
        if (command is not null) request.Content = JsonContent.Create(command);
        using var response = await send(request, token);
        var status = (int)response.StatusCode;
        if (!response.IsSuccessStatusCode) return (default, status);
        try { return (await response.Content.ReadFromJsonAsync<T>(token), status); }
        catch (JsonException) { return (default, status); }
        catch (NotSupportedException) { return (default, status); }
    }
}
