using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Aplicativo.Core.Application.Command;
using Aplicativo.Core.Application.DTO;

namespace Aplicativo.Mobile.Services.Api;

internal sealed class AdministrationApiClient(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
{
    private const string Route = "api/authorization";

    public Task<AuthorizationUserResponse[]> UsersAsync(CancellationToken token) =>
        SendAsync<AuthorizationUserResponse[]>(HttpMethod.Get, "users", token);

    public Task<GroupDetailsResponse[]> GroupsAsync(CancellationToken token) =>
        SendAsync<GroupDetailsResponse[]>(HttpMethod.Get, "groups", token);

    public Task<ModuleAdminResponse[]> ModulesAsync(CancellationToken token) =>
        SendAsync<ModuleAdminResponse[]>(HttpMethod.Get, "modules", token);

    public Task<PermissionAdminResponse[]> PermissionsAsync(CancellationToken token) =>
        SendAsync<PermissionAdminResponse[]>(HttpMethod.Get, "permissions", token);

    public Task<AuthorizationUserResponse> SaveAccessAsync(Guid id, UpdateUserAccessRequest request, CancellationToken token) =>
        SendAsync<AuthorizationUserResponse>(HttpMethod.Put, $"users/{id:D}/access", token, JsonContent.Create(request));

    public Task<AuthorizationUserResponse> DenyAccessAsync(Guid id, CancellationToken token) =>
        SendAsync<AuthorizationUserResponse>(HttpMethod.Put, $"users/{id:D}/deny", token);

    public Task<AuthorizationUserResponse> ReopenAccessAsync(Guid id, CancellationToken token) =>
        SendAsync<AuthorizationUserResponse>(HttpMethod.Put, $"users/{id:D}/reopen", token);

    public Task<GroupDetailsResponse> SaveGroupAsync(int? id, SaveGroupRequest request, CancellationToken token) =>
        SendAsync<GroupDetailsResponse>(id.HasValue ? HttpMethod.Put : HttpMethod.Post,
            id.HasValue ? $"groups/{id}" : "groups", token, JsonContent.Create(request));

    public Task<GroupDetailsResponse> SaveGroupModulesAsync(int id, SetGroupModulesRequest request, CancellationToken token) =>
        SendAsync<GroupDetailsResponse>(HttpMethod.Put, $"groups/{id}/modules", token, JsonContent.Create(request));

    public Task<GroupDetailsResponse> SaveGroupPermissionsAsync(int id, SetGroupPermissionsRequest request, CancellationToken token) =>
        SendAsync<GroupDetailsResponse>(HttpMethod.Put, $"groups/{id}/permissions", token, JsonContent.Create(request));

    public Task<ModuleAdminResponse> SaveModuleAsync(int? id, SaveModuleRequest request, CancellationToken token) =>
        SendAsync<ModuleAdminResponse>(id.HasValue ? HttpMethod.Put : HttpMethod.Post,
            id.HasValue ? $"modules/{id}" : "modules", token, JsonContent.Create(request));

    private async Task<T> SendAsync<T>(HttpMethod method, string path, CancellationToken token, HttpContent? content = null)
    {
        using var request = new HttpRequestMessage(method, $"{Route}/{path}") { Content = content };
        using var response = await send(request, token);
        if (response.IsSuccessStatusCode)
            return await response.Content.ReadFromJsonAsync<T>(token) ?? throw new JsonException("Resposta administrativa vazia.");

        var message = response.StatusCode switch
        {
            HttpStatusCode.Unauthorized => "Sessão expirada. Entre novamente.",
            HttpStatusCode.Forbidden => "Acesso ao módulo Administração negado.",
            HttpStatusCode.NotFound => "Cadastro não encontrado. Atualize a lista.",
            HttpStatusCode.BadRequest or HttpStatusCode.Conflict => await ReadErrorAsync(response, token),
            _ => "O servidor não conseguiu concluir a solicitação."
        };
        throw new HttpRequestException(message, null, response.StatusCode);
    }

    private static async Task<string> ReadErrorAsync(HttpResponseMessage response, CancellationToken token)
    {
        try
        {
            using var payload = await response.Content.ReadFromJsonAsync<JsonDocument>(token);
            if (payload is not null && payload.RootElement.TryGetProperty("message", out var message) && message.ValueKind == JsonValueKind.String)
                return message.GetString() ?? "Revise os dados informados.";
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or NotSupportedException) { }
        return "Revise os dados informados.";
    }
}
