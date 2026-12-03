using System.Net.Http.Json;
using System.Text.Json;
using Aplicativo.Core.Application.Command;
using Aplicativo.Core.Application.DTO;

namespace Aplicativo.Mobile.Services.Api;

internal sealed class VehicleApiClient(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
{
    internal const int PageSize = 100;
    private const string Route = "api/veiculos";

    public Task<(VeiculoDto? Vehicle, int Status)> CreateAsync(SalvarVeiculoCommand command, CancellationToken token) =>
        SendAsync<VeiculoDto>(HttpMethod.Post, Route, command, token);

    public Task<(VeiculoDto? Vehicle, int Status)> GetAsync(Guid id, CancellationToken token) =>
        SendAsync<VeiculoDto>(HttpMethod.Get, $"{Route}/{id:D}", null, token);

    public Task<(VeiculoDto? Vehicle, int Status)> UpdateAsync(Guid id, SalvarVeiculoCommand command, CancellationToken token) =>
        SendAsync<VeiculoDto>(HttpMethod.Put, $"{Route}/{id:D}", command, token);

    public async Task<VeiculoDto[]?> ListAsync(int page, CancellationToken token) =>
        (await SendAsync<VeiculoDto[]>(HttpMethod.Get, $"{Route}?pagina={page}&tamanho={PageSize}", null, token)).Item;

    private async Task<(T? Item, int Status)> SendAsync<T>(
        HttpMethod method, string route, SalvarVeiculoCommand? command, CancellationToken token)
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
