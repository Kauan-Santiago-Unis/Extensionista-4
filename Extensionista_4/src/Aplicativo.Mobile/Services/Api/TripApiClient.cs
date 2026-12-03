using System.Net.Http.Json;
using System.Text.Json;
using Aplicativo.Core.Application.Command;
using Aplicativo.Core.Application.DTO;

namespace Aplicativo.Mobile.Services.Api;

internal sealed class TripApiClient(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
{
    internal const int PageSize = 100;
    private const string Route = "api/viagens";

    public Task<(ViagemDto? Item, int Status)> OpenAsync(AbrirViagemCommand command, CancellationToken token) =>
        SendAsync<ViagemDto>(HttpMethod.Post, Route, JsonContent.Create(command), token);

    public Task<(ViagemDto? Item, int Status)> CloseAsync(Guid id, FecharViagemCommand command, CancellationToken token) =>
        SendAsync<ViagemDto>(HttpMethod.Put, $"{Route}/{id:D}/fechamento", JsonContent.Create(command), token);

    public async Task<OpcoesViagemDto?> OptionsAsync(CancellationToken token) =>
        (await SendAsync<OpcoesViagemDto>(HttpMethod.Get, $"{Route}/opcoes", null, token)).Item;

    public async Task<ViagemDto[]?> ListAsync(int page, CancellationToken token) =>
        (await SendAsync<ViagemDto[]>(HttpMethod.Get, $"{Route}?pagina={page}&tamanho={PageSize}", null, token)).Item;

    private async Task<(T? Item, int Status)> SendAsync<T>(HttpMethod method, string route, HttpContent? body, CancellationToken token)
    {
        using var request = new HttpRequestMessage(method, route) { Content = body };
        using var response = await send(request, token);
        var status = (int)response.StatusCode;
        if (!response.IsSuccessStatusCode) return (default, status);
        try { return (await response.Content.ReadFromJsonAsync<T>(token), status); }
        catch (JsonException) { return (default, status); }
        catch (NotSupportedException) { return (default, status); }
    }
}
