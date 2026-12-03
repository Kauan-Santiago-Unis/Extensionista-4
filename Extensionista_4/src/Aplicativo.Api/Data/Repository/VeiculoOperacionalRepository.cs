using Aplicativo.Api.Data.Context;
using Aplicativo.Core.Domain.Model;
using Microsoft.EntityFrameworkCore;

namespace Aplicativo.Api.Data.Repository;

internal static class VeiculoOperacionalRepository
{
    // Dentro da transação, operações de viagem e manutenção bloqueiam primeiro o mesmo veículo.
    public static Task<Veiculo?> ObterVeiculoComBloqueioAsync(
        this LogTrackDbContext db, Guid id, CancellationToken cancellationToken) =>
        db.Veiculos.FromSql($"SELECT * FROM dbo.Veiculo WITH (UPDLOCK, HOLDLOCK) WHERE Id = {id}")
            .SingleOrDefaultAsync(cancellationToken);
}
