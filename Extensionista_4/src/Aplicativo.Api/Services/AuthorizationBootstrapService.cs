using Aplicativo.Api.Data.Context;
using Aplicativo.Api.Options;
using Aplicativo.Core.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Aplicativo.Api.Services;

public sealed class AuthorizationBootstrapService(
    LogTrackDbContext db,
    IOptions<BootstrapOptions> bootstrapOptions)
{
    private readonly LogTrackDbContext _db = db;
    private readonly BootstrapOptions _options = bootstrapOptions.Value;

    public async Task ApplyFirstAdministratorAsync(Usuario user, CancellationToken cancellationToken)
    {
        var configuredEmail = _options.AdminEmail.Trim();
        if (string.IsNullOrWhiteSpace(configuredEmail) ||
            !string.Equals(user.Email, configuredEmail, StringComparison.OrdinalIgnoreCase) ||
            user.AcessoNegado ||
            user.Status != StatusUsuario.AguardandoAprovacao ||
            user.GrupoUsuarioId is not null)
            return;

        var adminGroup = await _db.GruposUsuario
            .Where(x => x.Nome == AuthorizationCatalog.AdministratorGroupName && x.Ativo)
            .SingleOrDefaultAsync(x => x.GrupoUsuarioModulos.Any(v =>
                v.Modulo.Ativo && v.Modulo.Codigo == AuthorizationCatalog.Administracao), cancellationToken);
        if (adminGroup is null)
            return;


        user.Status = StatusUsuario.Ativo;
        user.GrupoUsuarioId = adminGroup.Id;
        user.AtualizadoEmUtc = DateTime.UtcNow;
    }
}
