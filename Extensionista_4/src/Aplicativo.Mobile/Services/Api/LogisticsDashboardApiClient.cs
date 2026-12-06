using System.Net.Http.Json;
using System.Text.Json;
using Aplicativo.Core.Application.DTO;

namespace Aplicativo.Mobile.Services.Api;

internal sealed class LogisticsDashboardApiClient(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
{
    public async Task<IndicadoresLogisticosDto?> GetAsync(DateOnly start, DateOnly end, CancellationToken token)
    {
        var route = FormattableString.Invariant($"api/dashboard/logistica?inicio={start:yyyy-MM-dd}&fim={end:yyyy-MM-dd}");
        using var request = new HttpRequestMessage(HttpMethod.Get, route);
        using var response = await send(request, token);
        if (!response.IsSuccessStatusCode) return null;

        try { return await response.Content.ReadFromJsonAsync<IndicadoresLogisticosDto>(token); }
        catch (JsonException) { return null; }
        catch (NotSupportedException) { return null; }
    }
}
