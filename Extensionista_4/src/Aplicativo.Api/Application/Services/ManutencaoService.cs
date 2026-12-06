using System.Data;
using System.Linq.Expressions;
using Aplicativo.Api.Data.Context;
using Aplicativo.Api.Data.Repository;
using Aplicativo.Core.Application.Command;
using Aplicativo.Core.Application.DTO;
using Aplicativo.Core.Common.Validation;
using Aplicativo.Core.Domain.Enum;
using Aplicativo.Core.Domain.Model;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Aplicativo.Api.Application.Services;

public sealed class ManutencaoService(LogTrackDbContext db)
{
    private static readonly Expression<Func<Manutencao, ManutencaoDto>> Projetar = x => new(
        x.Id, x.VeiculoId, x.Veiculo.Placa, x.Descricao, x.DataManutencao, x.Valor, x.Status,
        x.StatusPagamento, x.DataVencimento, x.DataPagamento, x.FormaPagamentoId);

    private static readonly Func<Manutencao, ManutencaoDto> ParaDto = Projetar.Compile();

    public async Task<IReadOnlyList<ManutencaoDto>> ListarAsync(
        Guid? veiculoId, StatusManutencao? status, int pagina, int tamanho, CancellationToken cancellationToken)
    {
        var consulta = db.Manutencoes.AsNoTracking();
        if (veiculoId.HasValue)
            consulta = consulta.Where(x => x.VeiculoId == veiculoId.Value);
        if (status.HasValue)
            consulta = consulta.Where(x => x.Status == status.Value);

        return await consulta.OrderByDescending(x => x.DataManutencao)
            .ThenBy(x => x.Id)
            .Skip((pagina - 1) * tamanho)
            .Take(tamanho)
            .Select(Projetar)
            .ToArrayAsync(cancellationToken);
    }

    public Task<ManutencaoDto?> ObterAsync(Guid id, CancellationToken cancellationToken) =>
        db.Manutencoes.AsNoTracking()
            .Where(x => x.Id == id)
            .Select(Projetar)
            .SingleOrDefaultAsync(cancellationToken);

    public async Task<ManutencaoDto> CriarAsync(
        CriarManutencaoCommand comando, CancellationToken cancellationToken)
    {
        if (comando.Id == Guid.Empty)
            throw new ManutencaoInvalidaException("Informe um identificador válido.");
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

    private static ManutencaoDto ConfirmarReenvio(CriarManutencaoCommand comando, ManutencaoDto existente)
    {
        if (comando.VeiculoId != existente.VeiculoId || comando.Descricao.Trim() != existente.Descricao ||
            comando.DataManutencao != existente.DataManutencao || comando.Valor != existente.Valor ||
            comando.DataVencimento != existente.DataVencimento || comando.FormaPagamentoId != existente.FormaPagamentoId ||
            (comando.DataPagamento.HasValue && comando.DataPagamento != existente.DataPagamento))
            throw new ConflitoCadastroException("Já existe uma manutenção com esse identificador e dados diferentes.");

        return existente;
    }

    private async Task<ManutencaoDto> CadastrarAsync(CriarManutencaoCommand comando, CancellationToken cancellationToken)
    {
        var hoje = ValidacaoFinanceira.DataLocal(DateTime.UtcNow);
        ValidarDataReal(comando.DataManutencao, hoje, "da manutenção");
        if (comando.DataPagamento is DateOnly dataPagamento)
            ValidarDataReal(dataPagamento, hoje, "do pagamento");
        if (comando.DataVencimento == DateOnly.MinValue)
            throw new ManutencaoInvalidaException("Informe uma data de vencimento válida.");
        if (!ValidacaoFinanceira.ValorMonetarioPositivo(comando.Valor))
            throw new ManutencaoInvalidaException("Informe um valor positivo com até duas casas decimais e 16 dígitos inteiros.");

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var veiculo = await db.ObterVeiculoComBloqueioAsync(comando.VeiculoId, cancellationToken);
        if (veiculo is null)
            throw new ManutencaoInvalidaException("O veículo informado não existe.");
        if (comando.Id is Guid id && await ObterAsync(id, cancellationToken) is { } existente)
            return ConfirmarReenvio(comando, existente);
        if (veiculo.Status is StatusVeiculo.EmViagem or StatusVeiculo.Inativo)
            throw new ConflitoCadastroException("O veículo deve estar disponível ou em manutenção para receber um novo serviço.");

        if (comando.FormaPagamentoId is Guid formaId &&
            !await db.FormasPagamento.AnyAsync(x => x.Id == formaId && x.Ativo, cancellationToken))
        {
            throw new ManutencaoInvalidaException("Selecione uma forma de pagamento ativa.");
        }

        var categoriaId = await db.Categorias
            .Where(x => x.CodigoSistema == Categoria.CodigoManutencao && x.Tipo == TipoMovimentacao.Saida)
            .Select(x => (Guid?)x.Id)
            .SingleOrDefaultAsync(cancellationToken)
            ?? throw new InvalidOperationException("A categoria de sistema de manutenção não foi provisionada.");

        var manutencao = new Manutencao
        {
            Id = comando.Id ?? Guid.NewGuid(),
            VeiculoId = veiculo.Id,
            Veiculo = veiculo,
            Descricao = comando.Descricao.Trim(),
            DataManutencao = comando.DataManutencao,
            Valor = comando.Valor,
            StatusPagamento = comando.DataPagamento.HasValue ? StatusLiquidacao.Liquidado : StatusLiquidacao.Pendente,
            DataVencimento = comando.DataVencimento,
            DataPagamento = comando.DataPagamento,
            FormaPagamentoId = comando.FormaPagamentoId
        };

        db.Manutencoes.Add(manutencao);
        db.Movimentacoes.Add(new Movimentacao
        {
            Manutencao = manutencao,
            Descricao = manutencao.Descricao,
            Tipo = TipoMovimentacao.Saida,
            Valor = manutencao.Valor,
            Status = manutencao.StatusPagamento,
            DataLancamento = manutencao.DataManutencao,
            DataVencimento = manutencao.DataVencimento,
            DataLiquidacao = manutencao.DataPagamento,
            CategoriaId = categoriaId,
            FormaPagamentoId = manutencao.FormaPagamentoId
        });
        veiculo.Status = StatusVeiculo.EmManutencao;
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return ParaDto(manutencao);
    }

    public async Task<ManutencaoDto?> ConcluirAsync(Guid id, CancellationToken cancellationToken)
    {
        var veiculoId = await db.Manutencoes.AsNoTracking()
            .Where(x => x.Id == id)
            .Select(x => (Guid?)x.VeiculoId)
            .SingleOrDefaultAsync(cancellationToken);
        if (!veiculoId.HasValue)
            return null;

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var veiculo = await db.ObterVeiculoComBloqueioAsync(veiculoId.Value, cancellationToken);
        var manutencao = await db.Manutencoes.Include(x => x.Veiculo)
            .SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (manutencao is null || veiculo is null)
            return null;

        if (manutencao.Status == StatusManutencao.Pendente)
        {
            manutencao.Status = StatusManutencao.Concluida;
            if (veiculo.Status == StatusVeiculo.EmManutencao &&
                !await db.Manutencoes.AnyAsync(x => x.VeiculoId == veiculo.Id && x.Id != id &&
                    x.Status == StatusManutencao.Pendente, cancellationToken))
            {
                veiculo.Status = StatusVeiculo.Disponivel;
            }

            await db.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return ParaDto(manutencao);
    }

    public async Task<ManutencaoDto?> RegistrarPagamentoAsync(
        Guid id, DateOnly dataPagamento, CancellationToken cancellationToken)
    {
        ValidarDataReal(dataPagamento, ValidacaoFinanceira.DataLocal(DateTime.UtcNow), "do pagamento");
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var pagamentoRegistrado = await db.Manutencoes
            .Where(x => x.Id == id && x.StatusPagamento == StatusLiquidacao.Pendente)
            .ExecuteUpdateAsync(update => update
                .SetProperty(x => x.DataPagamento, dataPagamento)
                .SetProperty(x => x.StatusPagamento, StatusLiquidacao.Liquidado), cancellationToken);

        if (pagamentoRegistrado == 1)
        {
            var agora = DateTime.UtcNow;
            var saidasAtualizadas = await db.Movimentacoes
                .Where(x => x.ManutencaoId == id)
                .ExecuteUpdateAsync(update => update
                    .SetProperty(x => x.Status, StatusLiquidacao.Liquidado)
                    .SetProperty(x => x.DataLiquidacao, dataPagamento)
                    .SetProperty(x => x.AtualizadoEmUtc, agora), cancellationToken);
            if (saidasAtualizadas != 1)
                throw new InvalidOperationException("A saída financeira vinculada à manutenção não foi encontrada.");
        }

        await transaction.CommitAsync(cancellationToken);
        var manutencao = await ObterAsync(id, cancellationToken);
        if (manutencao is not null && manutencao.DataPagamento != dataPagamento)
            throw new ConflitoCadastroException("O pagamento da manutenção já foi registrado em outra data.");
        return manutencao;
    }

    private static void ValidarDataReal(DateOnly data, DateOnly hoje, string campo)
    {
        if (data == DateOnly.MinValue || data > hoje)
            throw new ManutencaoInvalidaException($"Informe uma data {campo} válida e que não esteja no futuro.");
    }
}

internal sealed class ManutencaoInvalidaException(string mensagem) : Exception(mensagem);
