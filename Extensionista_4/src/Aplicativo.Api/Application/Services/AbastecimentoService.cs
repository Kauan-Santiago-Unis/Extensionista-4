using System.Data;
using System.Linq.Expressions;
using Aplicativo.Api.Data.Context;
using Aplicativo.Core.Application.Command;
using Aplicativo.Core.Application.DTO;
using Aplicativo.Core.Common.Validation;
using Aplicativo.Core.Domain.Model;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Aplicativo.Api.Application.Services;

public sealed class AbastecimentoService(LogTrackDbContext db)
{
    private static readonly Expression<Func<Abastecimento, AbastecimentoDto>> Projetar = x => new(
        x.Id, x.VeiculoId, x.Veiculo.Placa, x.ViagemId, x.Combustivel, x.Quantidade, x.Valor, x.DataAbastecimento);
    private static readonly Func<Abastecimento, AbastecimentoDto> ParaDto = Projetar.Compile();

    public async Task<IReadOnlyList<AbastecimentoDto>> ListarAsync(
        Guid? veiculoId, Guid? viagemId, int pagina, int tamanho, CancellationToken cancellationToken)
    {
        var consulta = db.Abastecimentos.AsNoTracking();
        if (veiculoId.HasValue)
            consulta = consulta.Where(x => x.VeiculoId == veiculoId.Value);
        if (viagemId.HasValue)
            consulta = consulta.Where(x => x.ViagemId == viagemId.Value);

        return await consulta.OrderByDescending(x => x.DataAbastecimento)
            .ThenBy(x => x.Id)
            .Skip((pagina - 1) * tamanho)
            .Take(tamanho)
            .Select(Projetar)
            .ToArrayAsync(cancellationToken);
    }

    public Task<AbastecimentoDto?> ObterAsync(Guid id, CancellationToken cancellationToken) =>
        db.Abastecimentos.AsNoTracking()
            .Where(x => x.Id == id)
            .Select(Projetar)
            .SingleOrDefaultAsync(cancellationToken);

    public async Task<AbastecimentoDto> CriarAsync(
        CriarAbastecimentoCommand comando, CancellationToken cancellationToken)
    {
        if (comando.Id == Guid.Empty)
            throw new AbastecimentoInvalidoException("Informe um identificador válido.");
        if (!ValidacaoAbastecimento.QuantidadeValida(comando.Quantidade))
        {
            throw new AbastecimentoInvalidoException(
                "Informe uma quantidade positiva de até 999.999.999,999, com no máximo três casas decimais.");
        }
        if (!ValidacaoFinanceira.ValorMonetarioPositivo(comando.Valor))
            throw new AbastecimentoInvalidoException("Informe um valor positivo com até duas casas decimais e 16 dígitos inteiros.");
        if (comando.DataAbastecimento == DateOnly.MinValue ||
            comando.DataAbastecimento > ValidacaoFinanceira.DataLocal(DateTime.UtcNow))
        {
            throw new AbastecimentoInvalidoException("Informe uma data de abastecimento válida e que não esteja no futuro.");
        }

        if (comando.Id is Guid id && await ObterAsync(id, cancellationToken) is { } existente)
            return ConfirmarReenvio(comando, existente);

        try
        {
            return await CadastrarAsync(comando, cancellationToken);
        }
        catch (DbUpdateException ex) when (comando.Id.HasValue && ex.InnerException is SqlException { Number: 2601 or 2627 })
        {
            var confirmado = await ObterAsync(comando.Id.Value, cancellationToken);
            if (confirmado is null)
                throw;
            return ConfirmarReenvio(comando, confirmado);
        }
    }

    private static AbastecimentoDto ConfirmarReenvio(CriarAbastecimentoCommand comando, AbastecimentoDto existente)
    {
        if (existente.VeiculoId != comando.VeiculoId || existente.ViagemId != comando.ViagemId ||
            existente.Combustivel != comando.Combustivel || existente.Quantidade != comando.Quantidade ||
            existente.Valor != comando.Valor || existente.DataAbastecimento != comando.DataAbastecimento)
            throw new ConflitoCadastroException("Já existe um abastecimento com esse identificador e dados diferentes.");
        return existente;
    }

    private async Task<AbastecimentoDto> CadastrarAsync(
        CriarAbastecimentoCommand comando, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);

        var veiculo = await db.Veiculos.FindAsync([comando.VeiculoId], cancellationToken)
            ?? throw new AbastecimentoInvalidoException("O veículo informado não existe.");

        if (comando.ViagemId is Guid viagemId && !await db.Viagens.AnyAsync(
            x => x.Id == viagemId && x.VeiculoId == veiculo.Id, cancellationToken))
        {
            throw new AbastecimentoInvalidoException("Selecione uma viagem existente que pertença ao veículo informado.");
        }

        var abastecimento = new Abastecimento
        {
            Id = comando.Id ?? Guid.NewGuid(),
            VeiculoId = veiculo.Id,
            Veiculo = veiculo,
            ViagemId = comando.ViagemId,
            Combustivel = comando.Combustivel,
            Quantidade = comando.Quantidade,
            Valor = comando.Valor,
            DataAbastecimento = comando.DataAbastecimento
        };

        db.Abastecimentos.Add(abastecimento);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return ParaDto(abastecimento);
    }
}

internal sealed class AbastecimentoInvalidoException(string mensagem) : Exception(mensagem);
