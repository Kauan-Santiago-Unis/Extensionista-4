using System.Net.Http.Json;
using System.Text.Json;
using Aplicativo.Core.Application.Command;
using Aplicativo.Core.Application.DTO;

namespace Aplicativo.Mobile.Services.Api;

internal sealed class MaintenanceApiClient(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
{
    internal const int PageSize = 100;
    private const string Route = "api/manutencoes";

    public Task<(ManutencaoDto? Item, int Status)> CreateAsync(CriarManutencaoCommand command, CancellationToken token) =>
        SendAsync<ManutencaoDto>(HttpMethod.Post, Route, JsonContent.Create(command), token);

    public Task<(ManutencaoDto? Item, int Status)> CompleteAsync(Guid id, CancellationToken token) =>
        SendAsync<ManutencaoDto>(HttpMethod.Put, $"{Route}/{id:D}/conclusao", null, token);

    public Task<(ManutencaoDto? Item, int Status)> PayAsync(Guid id, RegistrarPagamentoManutencaoCommand command, CancellationToken token) =>
        SendAsync<ManutencaoDto>(HttpMethod.Put, $"{Route}/{id:D}/pagamento", JsonContent.Create(command), token);

    public async Task<ManutencaoDto[]?> ListAsync(int page, CancellationToken token) =>
        (await SendAsync<ManutencaoDto[]>(HttpMethod.Get, $"{Route}?pagina={page}&tamanho={PageSize}", null, token)).Item;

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
