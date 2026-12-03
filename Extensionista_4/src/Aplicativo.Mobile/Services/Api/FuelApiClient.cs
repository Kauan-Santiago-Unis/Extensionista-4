using System.Net.Http.Json;
using System.Text.Json;
using Aplicativo.Core.Application.Command;
using Aplicativo.Core.Application.DTO;

namespace Aplicativo.Mobile.Services.Api;

internal sealed class FuelApiClient(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
{
    internal const int PageSize = 100;
    private const string Route = "api/abastecimentos";

    public async Task<(AbastecimentoDto? Item, int Status)> CreateAsync(CriarAbastecimentoCommand command, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Route) { Content = JsonContent.Create(command) };
        using var response = await send(request, token);
        return (await ReadAsync<AbastecimentoDto>(response, token), (int)response.StatusCode);
    }

    public async Task<AbastecimentoDto[]?> ListAsync(int page, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{Route}?pagina={page}&tamanho={PageSize}");
        using var response = await send(request, token);
        return await ReadAsync<AbastecimentoDto[]>(response, token);
    }

    private static async Task<T?> ReadAsync<T>(HttpResponseMessage response, CancellationToken token)
    {
        if (!response.IsSuccessStatusCode) return default;
        try { return await response.Content.ReadFromJsonAsync<T>(token); }
        catch (JsonException) { return default; }
        catch (NotSupportedException) { return default; }
    }
}
