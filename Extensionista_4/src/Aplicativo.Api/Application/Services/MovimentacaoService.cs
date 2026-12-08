using System.Data;
using System.Linq.Expressions;
using Aplicativo.Api.Data.Context;
using Aplicativo.Core.Application.Command;
using Aplicativo.Core.Application.DTO;
using Aplicativo.Core.Common.Validation;
using Aplicativo.Core.Domain.Enum;
using Aplicativo.Core.Domain.Model;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Aplicativo.Api.Application.Services;

public sealed class MovimentacaoService(LogTrackDbContext db)
{
    private static readonly Expression<Func<Movimentacao, MovimentacaoDto>> Projetar = x => new(
        x.Id, x.Descricao, x.Tipo, x.Valor, x.Status, x.DataLancamento, x.DataVencimento,
        x.DataLiquidacao, x.CategoriaId, x.FormaPagamentoId, x.ViagemId, x.DividaId, x.NumeroParcela,
        x.ManutencaoId, x.ChaveComprovante);
    internal static readonly Func<Movimentacao, MovimentacaoDto> ParaDto = Projetar.Compile();

    public async Task<IReadOnlyList<MovimentacaoDto>> ListarAsync(
        DateOnly? inicio, DateOnly? fim, StatusLiquidacao? status, int pagina, int tamanho,
        CancellationToken cancellationToken, bool incluirParcelas = true)
    {
        var consulta = db.Movimentacoes.AsNoTracking();
        if (!incluirParcelas)
            consulta = consulta.Where(x => x.NumeroParcela == null);
        if (status.HasValue)
            consulta = consulta.Where(x => x.Status == status.Value);
        if (inicio.HasValue)
            consulta = consulta.Where(x => (x.DataLiquidacao ?? x.DataVencimento ?? x.DataLancamento) >= inicio.Value);
        if (fim.HasValue)
            consulta = consulta.Where(x => (x.DataLiquidacao ?? x.DataVencimento ?? x.DataLancamento) <= fim.Value);

        return await consulta.OrderByDescending(x => x.DataLiquidacao ?? x.DataVencimento ?? x.DataLancamento)
            .ThenByDescending(x => x.CriadoEmUtc)
            .ThenBy(x => x.Id)
            .Skip((pagina - 1) * tamanho)
            .Take(tamanho)
            .Select(Projetar)
            .ToArrayAsync(cancellationToken);
    }

    public Task<MovimentacaoDto?> ObterAsync(Guid id, CancellationToken cancellationToken) =>
        db.Movimentacoes.AsNoTracking()
            .Where(x => x.Id == id)
            .Select(Projetar)
            .SingleOrDefaultAsync(cancellationToken);

    public async Task<MovimentacaoDto> CriarAsync(
        CriarMovimentacaoCommand comando, CancellationToken cancellationToken)
    {
        if (comando.Id == Guid.Empty)
            throw new MovimentacaoInvalidaException("Informe um identificador válido.");
        ValidarCatalogosObrigatorios(comando.Lancamento);

        if (comando.Id is not Guid id)
            return await CadastrarAsync(Guid.NewGuid(), comando, cancellationToken);

        if (await ObterAsync(id, cancellationToken) is { } existente)
            return ConfirmarLancamento(existente);

        try
        {
            return await CadastrarAsync(id, comando, cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2601 or 2627 })
        {
            var confirmado = await ObterAsync(id, cancellationToken);
            if (confirmado is null)
                throw;
            return ConfirmarLancamento(confirmado);
        }
    }

    private static MovimentacaoDto ConfirmarLancamento(MovimentacaoDto movimentacao)
    {
        if (movimentacao.ManutencaoId.HasValue)
            throw new ConflitoCadastroException("O identificador já pertence à saída de uma manutenção.");
        if (movimentacao.NumeroParcela.HasValue)
            throw new ConflitoCadastroException("O identificador já pertence a uma parcela de dívida.");
        return movimentacao;
    }

    private async Task<MovimentacaoDto> CadastrarAsync(
        Guid id, CriarMovimentacaoCommand comando, CancellationToken cancellationToken)
    {
        var hoje = Hoje();
        var dataLancamento = comando.DataLancamento ?? hoje;
        ValidarDataReal(dataLancamento, hoje, "lançamento");
        if (comando.DataLiquidacao is DateOnly liquidacao)
            ValidarDataReal(liquidacao, hoje, "liquidação");

        var movimentacao = new Movimentacao
        {
            Id = id,
            DataLancamento = dataLancamento,
            DataLiquidacao = comando.DataLiquidacao,
            Status = comando.DataLiquidacao.HasValue ? StatusLiquidacao.Liquidado : StatusLiquidacao.Pendente
        };

        // Protege a validação dos cadastros até a gravação do vínculo.
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        await AplicarLancamentoAsync(movimentacao, comando.Lancamento, cancellationToken);
        db.Movimentacoes.Add(movimentacao);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return ParaDto(movimentacao);
    }

    public async Task<MovimentacaoDto?> AtualizarAsync(
        Guid id, SalvarMovimentacaoCommand comando, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var movimentacao = await db.Movimentacoes.FindAsync([id], cancellationToken);
        if (movimentacao is null)
            return null;
        if (movimentacao.ManutencaoId.HasValue)
            throw new ConflitoCadastroException("Os dados da saída são controlados pela manutenção vinculada.");
        if (movimentacao.NumeroParcela.HasValue)
            throw new ConflitoCadastroException("Os dados da parcela são controlados pela dívida vinculada.");

        ValidarCatalogosObrigatorios(comando);
        await AplicarLancamentoAsync(movimentacao, comando, cancellationToken);
        movimentacao.AtualizadoEmUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return ParaDto(movimentacao);
    }

    public async Task<MovimentacaoDto?> LiquidarAsync(
        Guid id, DateOnly dataLiquidacao, CancellationToken cancellationToken)
    {
        ValidarDataReal(dataLiquidacao, Hoje(), "liquidação");
        var agora = DateTime.UtcNow;
        await db.Movimentacoes
            .Where(x => x.Id == id && x.ManutencaoId == null && x.Status == StatusLiquidacao.Pendente)
            .ExecuteUpdateAsync(update => update
                .SetProperty(x => x.Status, StatusLiquidacao.Liquidado)
                .SetProperty(x => x.DataLiquidacao, dataLiquidacao)
                .SetProperty(x => x.AtualizadoEmUtc, agora), cancellationToken);

        var movimentacao = await ObterAsync(id, cancellationToken);
        if (movimentacao?.ManutencaoId is not null)
            throw new ConflitoCadastroException("Registre o pagamento na manutenção vinculada.");
        if (movimentacao is not null && movimentacao.DataLiquidacao != dataLiquidacao)
            throw new ConflitoCadastroException("A movimentação já foi liquidada em outra data.");
        return movimentacao;
    }

    private static void ValidarCatalogosObrigatorios(SalvarMovimentacaoCommand comando)
    {
        if (comando.CategoriaId is not Guid categoriaId || categoriaId == Guid.Empty)
            throw new MovimentacaoInvalidaException("Informe a categoria da movimentação.");
        if (comando.FormaPagamentoId is not Guid pagamentoId || pagamentoId == Guid.Empty)
            throw new MovimentacaoInvalidaException("Informe a forma de pagamento da movimentação.");
    }

    private async Task AplicarLancamentoAsync(
        Movimentacao movimentacao, SalvarMovimentacaoCommand comando, CancellationToken cancellationToken)
    {
        if (!ValidacaoFinanceira.ValorMonetarioPositivo(comando.Valor))
            throw new MovimentacaoInvalidaException("Informe um valor positivo com até duas casas decimais e dentro do limite de 16 dígitos inteiros.");
        if (comando.DataVencimento == DateOnly.MinValue)
            throw new MovimentacaoInvalidaException("Informe uma data de vencimento válida.");

        if (comando.CategoriaId is Guid categoriaId)
        {
            var categoria = await db.Categorias.AsNoTracking()
                .Where(x => x.Id == categoriaId)
                .Select(x => new { x.Tipo, x.Ativo })
                .SingleOrDefaultAsync(cancellationToken);
            if (categoria is null || (!categoria.Ativo && movimentacao.CategoriaId != categoriaId))
                throw new MovimentacaoInvalidaException("Selecione uma categoria ativa.");
            if (categoria.Tipo != comando.Tipo)
                throw new MovimentacaoInvalidaException("O tipo da movimentação deve corresponder ao tipo da categoria.");
        }

        if (comando.FormaPagamentoId is Guid formaId && movimentacao.FormaPagamentoId != formaId &&
            !await db.FormasPagamento.AnyAsync(x => x.Id == formaId && x.Ativo, cancellationToken))
        {
            throw new MovimentacaoInvalidaException("Selecione uma forma de pagamento ativa.");
        }

        if (comando.ViagemId is Guid viagemId && movimentacao.ViagemId != viagemId &&
            !await db.Viagens.AnyAsync(x => x.Id == viagemId, cancellationToken))
        {
            throw new MovimentacaoInvalidaException("A viagem informada não existe.");
        }

        if (comando.DividaId is Guid dividaId &&
            !await db.Dividas.AnyAsync(x => x.Id == dividaId, cancellationToken))
        {
            throw new MovimentacaoInvalidaException("A dívida informada não existe.");
        }

        movimentacao.Descricao = comando.Descricao.Trim();
        movimentacao.Tipo = comando.Tipo;
        movimentacao.Valor = comando.Valor;
        movimentacao.DataVencimento = comando.DataVencimento;
        movimentacao.CategoriaId = comando.CategoriaId;
        movimentacao.FormaPagamentoId = comando.FormaPagamentoId;
        movimentacao.ViagemId = comando.ViagemId;
        movimentacao.DividaId = comando.DividaId;
    }

    private static DateOnly Hoje() =>
        ValidacaoFinanceira.DataLocal(DateTime.UtcNow);

    private static void ValidarDataReal(DateOnly data, DateOnly hoje, string campo)
    {
        if (data == DateOnly.MinValue || data > hoje)
            throw new MovimentacaoInvalidaException($"Informe uma data de {campo} válida e que não esteja no futuro.");
    }
}

internal sealed class MovimentacaoInvalidaException(string mensagem) : Exception(mensagem);
