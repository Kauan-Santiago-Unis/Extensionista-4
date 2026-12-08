using Aplicativo.Api.Data.Context;
using Aplicativo.Core.Models;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace Aplicativo.Api.Authorization;

public static class ModuleAuthorization
{
    public const string PolicyPrefix = "Modulo:";
    public const string PermissionPrefix = "Permissao:";

    internal static Guid? ObterUsuarioId(ClaimsPrincipal user)
    {
        var subject = user.FindFirstValue(ClaimTypes.NameIdentifier) ?? user.FindFirstValue("sub");
        return Guid.TryParse(subject, out var id) ? id : null;
    }

    internal static IQueryable<Usuario> UsuariosComModulo(LogTrackDbContext db, string codigo) =>
        db.Usuarios
            .Where(x => !x.AcessoNegado && x.Status == StatusUsuario.Ativo && x.GrupoUsuario != null && x.GrupoUsuario.Ativo)
            .Where(x => x.GrupoUsuario!.GrupoUsuarioModulos.Any(m => m.Modulo.Ativo && m.Modulo.Codigo == codigo));
}

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true, Inherited = true)]
public sealed class RequireModuleAttribute : AuthorizeAttribute
{
    public string ModuleCode { get; }

    public RequireModuleAttribute(string moduleCode)
    {
        ModuleCode = moduleCode.Trim().ToUpperInvariant();
        Policy = $"{ModuleAuthorization.PolicyPrefix}{ModuleCode}";
    }
}

public sealed class ModuleRequirement(string moduleCode) : IAuthorizationRequirement
{
    public string ModuleCode { get; } = moduleCode.Trim().ToUpperInvariant();
}

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, Inherited = true)]
public sealed class RequirePermissionAttribute : AuthorizeAttribute
{
    public RequirePermissionAttribute(string code) => Policy = ModuleAuthorization.PermissionPrefix + code.Trim().ToUpperInvariant();
}

public sealed class PermissionRequirement(string code) : IAuthorizationRequirement
{
    public string Code { get; } = code.Trim().ToUpperInvariant();
}

public sealed class ModuleAuthorizationPolicyProvider(IOptions<AuthorizationOptions> options)
    : DefaultAuthorizationPolicyProvider(options)
{
    public override Task<AuthorizationPolicy?> GetPolicyAsync(string policyName)
    {
        if (policyName.StartsWith(ModuleAuthorization.PermissionPrefix, StringComparison.OrdinalIgnoreCase))
        {
            var code = policyName[ModuleAuthorization.PermissionPrefix.Length..];
            return Task.FromResult<AuthorizationPolicy?>(new AuthorizationPolicyBuilder(JwtBearerDefaults.AuthenticationScheme)
                .RequireAuthenticatedUser().AddRequirements(new PermissionRequirement(code)).Build());
        }
        if (!policyName.StartsWith(ModuleAuthorization.PolicyPrefix, StringComparison.OrdinalIgnoreCase))
            return base.GetPolicyAsync(policyName);

        var moduleCode = policyName[ModuleAuthorization.PolicyPrefix.Length..];
        var policy = new AuthorizationPolicyBuilder(JwtBearerDefaults.AuthenticationScheme)
            .RequireAuthenticatedUser()
            .AddRequirements(new ModuleRequirement(moduleCode))
            .Build();
        return Task.FromResult<AuthorizationPolicy?>(policy);
    }
}

public sealed class PermissionAuthorizationHandler(LogTrackDbContext db)
    : AuthorizationHandler<PermissionRequirement>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, PermissionRequirement requirement)
    {
        var userId = ModuleAuthorization.ObterUsuarioId(context.User);
        if (context.User.Identity?.IsAuthenticated != true || !userId.HasValue) return;
        if (await db.Usuarios.AnyAsync(x => x.Id == userId && !x.AcessoNegado &&
            x.Status == StatusUsuario.Ativo && x.GrupoUsuario != null && x.GrupoUsuario.Ativo &&
            x.GrupoUsuario.GrupoUsuarioPermissoes.Any(p => p.Permissao.Ativa && p.Permissao.Codigo == requirement.Code)))
            context.Succeed(requirement);
    }
}

public sealed class ModuleAuthorizationHandler(LogTrackDbContext db)
    : AuthorizationHandler<ModuleRequirement>
{
    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        ModuleRequirement requirement)
    {
        if (context.User.Identity?.IsAuthenticated != true)
            return;

        var userId = ModuleAuthorization.ObterUsuarioId(context.User);
        if (!userId.HasValue)
            return;

        var allowed = await ModuleAuthorization.UsuariosComModulo(db, requirement.ModuleCode)
            .AnyAsync(x => x.Id == userId.Value);

        if (allowed)
            context.Succeed(requirement);
    }
}
