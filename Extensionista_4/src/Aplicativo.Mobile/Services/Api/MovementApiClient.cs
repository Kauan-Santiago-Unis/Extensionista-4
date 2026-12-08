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

    public async Task<(string? Key, int Status)> UploadReceiptAsync(Guid id, string path, CancellationToken token)
    {
        await using var file = File.OpenRead(path);
        using var form = new MultipartFormDataContent();
        form.Add(new StreamContent(file), "arquivo", Path.GetFileName(path));
        using var request = new HttpRequestMessage(HttpMethod.Put, $"{Route}/{id:D}/comprovante") { Content = form };
        using var response = await send(request, token);
        var acknowledged = response.IsSuccessStatusCode
            ? await ReadAsync<ReceiptResponse>(response, token) : null;
        return (acknowledged?.ReceiptKey, (int)response.StatusCode);
    }

    public async Task<(byte[]? Bytes, string? Extension)> DownloadReceiptAsync(Guid id, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{Route}/{id:D}/comprovante");
        using var response = await send(request, token);
        if (!response.IsSuccessStatusCode) return (null, null);
        var mime = response.Content.Headers.ContentType?.MediaType;
        var extension = mime switch
        {
            "application/pdf" => ".pdf",
            "image/jpeg" => ".jpg",
            "image/png" => ".png",
            _ => null
        };
        if (extension is null || response.Content.Headers.ContentLength > 10 * 1024 * 1024) return (null, null);
        var bytes = await response.Content.ReadAsByteArrayAsync(token);
        return bytes.Length <= 10 * 1024 * 1024 ? (bytes, extension) : (null, null);
    }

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

    private sealed record ReceiptResponse(string ReceiptKey);
}
