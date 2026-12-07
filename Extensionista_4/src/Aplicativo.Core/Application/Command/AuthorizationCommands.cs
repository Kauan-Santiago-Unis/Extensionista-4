using System.ComponentModel.DataAnnotations;

namespace Aplicativo.Core.Application.Command;

public sealed record SaveGroupRequest(
    [Required, StringLength(120)] string Name, [StringLength(500)] string? Description, bool Active = true);

public sealed record SetGroupModulesRequest([Required] IReadOnlyCollection<int> ModuleIds);
public sealed record SetGroupPermissionsRequest([Required] IReadOnlyCollection<int> PermissionIds);

public sealed record SaveModuleRequest(
    [Required, StringLength(80)] string Code, [Required, StringLength(120)] string Name,
    [StringLength(500)] string? Description, bool Active = true);

public sealed record UpdateUserAccessRequest([Required] string Status, int? GroupId);
