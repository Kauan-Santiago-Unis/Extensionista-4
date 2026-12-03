using System.Linq.Expressions;
using Aplicativo.Api.Data.Context;
using Aplicativo.Core.Application.Command;
using Aplicativo.Core.Application.DTO;
using Aplicativo.Core.Common.Validation;
using Aplicativo.Core.Domain.Model;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Aplicativo.Api.Application.Services;

public sealed class RotaService(LogTrackDbContext db)
{
    private static readonly Expression<Func<Rota, RotaDto>> Projetar =
        x => new RotaDto(x.Id, x.Origem, x.Destino, x.DistanciaEstimadaKm);
    private static readonly Func<Rota, RotaDto> ParaDto = Projetar.Compile();

    public async Task<IReadOnlyList<RotaDto>> ListarAsync(int pagina, int tamanho, CancellationToken cancellationToken)
    {
        return await db.Rotas.AsNoTracking()
            .OrderBy(x => x.Origem)
            .ThenBy(x => x.Destino)
            .ThenBy(x => x.Id)
            .Skip((pagina - 1) * tamanho)
            .Take(tamanho)
            .Select(Projetar)
            .ToArrayAsync(cancellationToken);
    }

    public Task<RotaDto?> ObterAsync(Guid id, CancellationToken cancellationToken) =>
        db.Rotas.AsNoTracking()
            .Where(x => x.Id == id)
            .Select(Projetar)
            .SingleOrDefaultAsync(cancellationToken);

    public async Task<RotaDto> CriarAsync(SalvarRotaCommand comando, CancellationToken cancellationToken)
    {
        if (comando.Id == Guid.Empty)
            throw new RotaInvalidaException("Informe um identificador válido.");

        var rota = new Rota { Id = comando.Id ?? Guid.NewGuid() };
        AplicarCadastro(rota, comando);
        if (comando.Id.HasValue && await ObterAsync(rota.Id, cancellationToken) is { } existente)
            return existente;

        db.Rotas.Add(rota);
        try
        {
            await SalvarAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (comando.Id.HasValue && ex.InnerException is SqlException { Number: 2601 or 2627 })
        {
            var confirmada = await ObterAsync(rota.Id, cancellationToken);
            if (confirmada is null)
                throw;
            return confirmada;
        }
        return ParaDto(rota);
    }

    public async Task<RotaDto?> AtualizarAsync(
        Guid id, SalvarRotaCommand comando, CancellationToken cancellationToken)
    {
        var rota = await db.Rotas.FindAsync([id], cancellationToken);
        if (rota is null)
            return null;

        AplicarCadastro(rota, comando);
        await SalvarAsync(cancellationToken);
        return ParaDto(rota);
    }

    private static void AplicarCadastro(Rota rota, SalvarRotaCommand comando)
    {
        var origem = ValidacaoRota.NormalizarLocal(comando.Origem);
        var destino = ValidacaoRota.NormalizarLocal(comando.Destino);
        if (origem.Length == 0 || destino.Length == 0)
            throw new RotaInvalidaException("Informe a origem e o destino.");
        if (ValidacaoRota.MesmoLocal(origem, destino))
            throw new RotaInvalidaException("Origem e destino devem ser diferentes.");

        var distancia = comando.DistanciaEstimadaKm;
        if (!ValidacaoRota.DistanciaValida(distancia))
        {
            throw new RotaInvalidaException(
                "Informe uma distância positiva de até 999.999.999,999 km, com no máximo três casas decimais.");
        }

        rota.Origem = origem;
        rota.Destino = destino;
        rota.DistanciaEstimadaKm = distancia;
    }

    private async Task SalvarAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 547 } sql &&
            sql.Message.Contains("CK_Rota_Trajeto", StringComparison.Ordinal))
        {
            throw new RotaInvalidaException("Origem e destino devem ser diferentes e a distância deve ser positiva.", ex);
        }
    }

}

internal sealed class RotaInvalidaException(string mensagem, Exception? causa = null) : Exception(mensagem, causa);
