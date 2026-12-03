using Aplicativo.Api.Data.Context;
using Aplicativo.Core.Application.Command;
using Aplicativo.Core.Application.DTO;
using Aplicativo.Core.Domain.Model;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Aplicativo.Api.Application.Services;

public sealed class FormaPagamentoService(LogTrackDbContext db)
{
    public async Task<IReadOnlyList<FormaPagamentoDto>> ListarAsync(bool incluirInativos, CancellationToken cancellationToken)
    {
        return await db.FormasPagamento.AsNoTracking()
            .Where(x => incluirInativos || x.Ativo)
            .OrderBy(x => x.Nome)
            .Select(x => new FormaPagamentoDto(x.Id, x.Nome, x.Ativo))
            .ToArrayAsync(cancellationToken);
    }

    public Task<FormaPagamentoDto?> ObterAsync(Guid id, CancellationToken cancellationToken) =>
        db.FormasPagamento.AsNoTracking()
            .Where(x => x.Id == id)
            .Select(x => new FormaPagamentoDto(x.Id, x.Nome, x.Ativo))
            .SingleOrDefaultAsync(cancellationToken);

    public async Task<FormaPagamentoDto> CriarAsync(
        SalvarFormaPagamentoCommand comando, CancellationToken cancellationToken)
    {
        var id = comando.Id ?? Guid.NewGuid();
        if (comando.Id.HasValue && await ObterAsync(id, cancellationToken) is { } existente)
            return existente;

        var forma = new FormaPagamento { Id = id, Nome = comando.Nome.Trim() };
        db.FormasPagamento.Add(forma);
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
        return new FormaPagamentoDto(forma.Id, forma.Nome, forma.Ativo);
    }

    public async Task<FormaPagamentoDto?> AtualizarAsync(
        Guid id, SalvarFormaPagamentoCommand comando, CancellationToken cancellationToken)
    {
        var forma = await db.FormasPagamento.FindAsync([id], cancellationToken);
        if (forma is null)
            return null;

        forma.Nome = comando.Nome.Trim();
        await SalvarAsync(cancellationToken);
        return new FormaPagamentoDto(forma.Id, forma.Nome, forma.Ativo);
    }

    public async Task<bool> AlterarAtivoAsync(Guid id, bool ativo, CancellationToken cancellationToken)
    {
        var alterados = await db.FormasPagamento.Where(x => x.Id == id)
            .ExecuteUpdateAsync(x => x.SetProperty(f => f.Ativo, ativo), cancellationToken);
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
            throw new ConflitoCadastroException("Já existe uma forma de pagamento com esse nome.", ex);
        }
    }
}
