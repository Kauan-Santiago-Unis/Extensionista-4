using System.Net.Http.Json;
using System.Text.Json;
using Aplicativo.Core.Application.Command;
using Aplicativo.Core.Application.DTO;

namespace Aplicativo.Mobile.Services.Api;

internal sealed class MovementApiClient(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
{
    internal const int PageSize = 100;
    private const string Route = "api/movimentacoes";

    public Task<(MovimentacaoDto? Movement, int Status)> CreateAsync(CriarMovimentacaoCommand command, CancellationToken token) =>
        WriteAsync(HttpMethod.Post, Route, command, token);

    public Task<(MovimentacaoDto? Movement, int Status)> UpdateAsync(Guid id, SalvarMovimentacaoCommand command, CancellationToken token) =>
        WriteAsync(HttpMethod.Put, $"{Route}/{id:D}", command, token);

    public Task<(MovimentacaoDto? Movement, int Status)> SettleAsync(Guid id, LiquidarMovimentacaoCommand command, CancellationToken token) =>
        WriteAsync(HttpMethod.Put, $"{Route}/{id:D}/liquidacao", command, token);

    public async Task<MovimentacaoDto[]?> ListAsync(int page, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{Route}?pagina={page}&tamanho={PageSize}&incluirParcelas=false");
        using var response = await send(request, token);
        return response.IsSuccessStatusCode ? await ReadAsync<MovimentacaoDto[]>(response, token) : null;
    }

    public async Task<ViagemFinanceiraDto[]?> ListTripsAsync(int page, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{Route}/viagens?pagina={page}&tamanho={PageSize}");
        using var response = await send(request, token);
        return response.IsSuccessStatusCode ? await ReadAsync<ViagemFinanceiraDto[]>(response, token) : null;
    }

    private async Task<(MovimentacaoDto?, int)> WriteAsync<T>(HttpMethod method, string route, T command, CancellationToken token)
    {
        using var request = new HttpRequestMessage(method, route) { Content = JsonContent.Create(command) };
        using var response = await send(request, token);
        return (response.IsSuccessStatusCode ? await ReadAsync<MovimentacaoDto>(response, token) : null, (int)response.StatusCode);
    }

    private static async Task<T?> ReadAsync<T>(HttpResponseMessage response, CancellationToken token)
    {
        try { return await response.Content.ReadFromJsonAsync<T>(token); }
        catch (JsonException) { return default; }
        catch (NotSupportedException) { return default; }
    }
}
