using System.Data;
using Aplicativo.Api.Data.Context;
using Aplicativo.Core.Application.Command;
using Aplicativo.Core.Application.DTO;
using Aplicativo.Core.Domain.Model;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Aplicativo.Api.Application.Services;

public sealed class CategoriaService(LogTrackDbContext db)
{
    public async Task<IReadOnlyList<CategoriaDto>> ListarAsync(bool incluirInativos, CancellationToken cancellationToken)
    {
        return await db.Categorias.AsNoTracking()
            .Where(x => incluirInativos || x.Ativo)
            .OrderBy(x => x.Titulo)
            .Select(x => new CategoriaDto(x.Id, x.Titulo, x.Tipo, x.Ativo))
            .ToArrayAsync(cancellationToken);
    }

    public Task<CategoriaDto?> ObterAsync(Guid id, CancellationToken cancellationToken) =>
        db.Categorias.AsNoTracking()
            .Where(x => x.Id == id)
            .Select(x => new CategoriaDto(x.Id, x.Titulo, x.Tipo, x.Ativo))
            .SingleOrDefaultAsync(cancellationToken);

    public async Task<CategoriaDto> CriarAsync(SalvarCategoriaCommand comando, CancellationToken cancellationToken)
    {
        var id = comando.Id ?? Guid.NewGuid();
        if (comando.Id.HasValue && await ObterAsync(id, cancellationToken) is { } existente)
            return existente;

        var categoria = new Categoria { Id = id, Titulo = comando.Titulo.Trim(), Tipo = comando.Tipo };
        db.Categorias.Add(categoria);
        try
        {
            await SalvarAsync(cancellationToken);
        }
        catch (ConflitoCadastroException) when (comando.Id.HasValue)
        {
            // Uma repetição concorrente pode ter gravado o mesmo ID.
            var confirmado = await ObterAsync(id, cancellationToken);
            if (confirmado is null)
                throw;

            return confirmado;
        }
        return new CategoriaDto(categoria.Id, categoria.Titulo, categoria.Tipo, categoria.Ativo);
    }

    public async Task<CategoriaDto?> AtualizarAsync(
        Guid id, SalvarCategoriaCommand comando, CancellationToken cancellationToken)
    {
        // Mantém a verificação de vínculos e a alteração do tipo na mesma transação.
        await using var transaction = await db.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken);
        var categoria = await db.Categorias.FindAsync([id], cancellationToken);
        if (categoria is null)
            return null;

        if (categoria.Tipo != comando.Tipo &&
            (categoria.CodigoSistema is not null ||
             await db.Movimentacoes.AnyAsync(x => x.CategoriaId == id, cancellationToken) ||
             await db.Dividas.AnyAsync(x => x.CategoriaId == id, cancellationToken)))
        {
            throw new ConflitoCadastroException("O tipo de uma categoria usada pelo sistema ou vinculada a movimentações ou dívidas não pode ser alterado.");
        }

        categoria.Titulo = comando.Titulo.Trim();
        categoria.Tipo = comando.Tipo;
        await SalvarAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new CategoriaDto(categoria.Id, categoria.Titulo, categoria.Tipo, categoria.Ativo);
    }

    public async Task<bool> AlterarAtivoAsync(Guid id, bool ativo, CancellationToken cancellationToken)
    {
        var alterados = await db.Categorias.Where(x => x.Id == id)
            .ExecuteUpdateAsync(x => x.SetProperty(c => c.Ativo, ativo), cancellationToken);
        return alterados != 0;
    }

    private async Task SalvarAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2601 or 2627 })
        {
            throw new ConflitoCadastroException("Já existe uma categoria com esse título.", ex);
        }
    }
}
