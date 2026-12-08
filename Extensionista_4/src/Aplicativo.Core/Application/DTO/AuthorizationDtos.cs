namespace Aplicativo.Core.Application.DTO;

public sealed record GroupResponse(int Id, string Name);

public sealed record GroupDetailsResponse(int Id, string Name, string? Description, bool Active,
    IReadOnlyList<ModuleAdminResponse> Modules, IReadOnlyList<PermissionAdminResponse>? Permissions = null);

public sealed record PermissionAdminResponse(int Id, string Code, string Name, bool Active);

public sealed record ModuleAdminResponse(int Id, string Code, string Name, string? Description, bool Active);

public sealed record AuthorizationUserResponse(Guid Id, string Email, string Name, string Status, GroupResponse? Group, bool AccessDenied);
