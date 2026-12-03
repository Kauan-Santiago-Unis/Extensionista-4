using System.Data;
using Aplicativo.Api.Data.Context;
using Aplicativo.Core.Application.Command;
using Aplicativo.Core.Application.DTO;
using Aplicativo.Core.Common.Validation;
using Aplicativo.Core.Domain.Enum;
using Aplicativo.Core.Domain.Model;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Aplicativo.Api.Application.Services;

public sealed class DividaService(LogTrackDbContext db)
{
    public async Task<IReadOnlyList<DividaDto>> ListarAsync(int pagina, int tamanho, CancellationToken cancellationToken)
    {
        return await db.Dividas.AsNoTracking()
            .OrderBy(x => x.PrimeiroVencimento)
            .ThenBy(x => x.Id)
            .Skip((pagina - 1) * tamanho)
            .Take(tamanho)
            .Select(x => new DividaDto(
                x.Id, x.Descricao, x.QuantidadeParcelas, x.ValorParcela, x.PrimeiroVencimento,
                x.ValorQuitacaoAntecipada, x.CategoriaId, x.FormaPagamentoId,
                db.Movimentacoes.Count(m => m.DividaId == x.Id && m.NumeroParcela.HasValue && m.Status == StatusLiquidacao.Pendente),
                db.Movimentacoes.Count(m => m.DividaId == x.Id && m.NumeroParcela.HasValue && m.Status == StatusLiquidacao.Liquidado)))
            .ToArrayAsync(cancellationToken);
    }

    public async Task<DividaDetalheDto?> ObterAsync(Guid id, CancellationToken cancellationToken)
    {
        var resultado = await db.Dividas.AsNoTracking()
            .Where(x => x.Id == id)
            .Select(x => new
            {
                Divida = x,
                Parcelas = db.Movimentacoes
                    .Where(m => m.DividaId == x.Id && m.NumeroParcela.HasValue)
                    .OrderBy(m => m.NumeroParcela)
                    .ToList()
            })
            .SingleOrDefaultAsync(cancellationToken);

        return resultado is null ? null : Detalhar(resultado.Divida, resultado.Parcelas);
    }

    public async Task<DividaDetalheDto> CriarAsync(CriarDividaCommand comando, CancellationToken cancellationToken)
    {
        ValidarParcelamento(comando);

        if (comando.Id is not Guid id)
            return await CadastrarAsync(Guid.NewGuid(), comando, cancellationToken);

        if (await ObterAsync(id, cancellationToken) is { } existente)
            return ConfirmarReenvio(comando, existente);

        try
        {
            return await CadastrarAsync(id, comando, cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2601 or 2627 })
        {
            // Outra requisição pode ter confirmado a mesma dívida enquanto esta aguardava o INSERT.
            var confirmada = await ObterAsync(id, cancellationToken);
            if (confirmada is null)
                throw;
            return ConfirmarReenvio(comando, confirmada);
        }
    }

    private static DividaDetalheDto ConfirmarReenvio(CriarDividaCommand comando, DividaDetalheDto existente)
    {
        var divida = existente.Divida;
        if (divida.Descricao != comando.Descricao.Trim() || divida.QuantidadeParcelas != comando.QuantidadeParcelas ||
            divida.ValorParcela != comando.ValorParcela || divida.PrimeiroVencimento != comando.PrimeiroVencimento ||
            divida.CategoriaId != comando.CategoriaId || divida.FormaPagamentoId != comando.FormaPagamentoId ||
            divida.ValorQuitacaoAntecipada != comando.ValorQuitacaoAntecipada)
        {
            throw new ConflitoCadastroException("Já existe uma dívida com esse identificador e dados diferentes.");
        }

        return existente;
    }

    private async Task<DividaDetalheDto> CadastrarAsync(Guid id, CriarDividaCommand comando, CancellationToken cancellationToken)
    {
        var divida = new Divida
        {
            Id = id,
            Descricao = comando.Descricao.Trim(),
            QuantidadeParcelas = comando.QuantidadeParcelas,
            ValorParcela = comando.ValorParcela,
            PrimeiroVencimento = comando.PrimeiroVencimento,
            ValorQuitacaoAntecipada = comando.ValorQuitacaoAntecipada,
            CategoriaId = comando.CategoriaId,
            FormaPagamentoId = comando.FormaPagamentoId
        };

        // A validação dos cadastros, a dívida e todo o parcelamento participam da mesma transação.
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);

        var categoriaValida = await db.Categorias.AnyAsync(x =>
            x.Id == comando.CategoriaId && x.Ativo && x.Tipo == TipoMovimentacao.Saida, cancellationToken);
        if (!categoriaValida)
            throw new DividaInvalidaException("Selecione uma categoria de saída ativa.");

        if (comando.FormaPagamentoId is Guid formaId &&
            !await db.FormasPagamento.AnyAsync(x => x.Id == formaId && x.Ativo, cancellationToken))
        {
            throw new DividaInvalidaException("Selecione uma forma de pagamento ativa.");
        }

        var parcelas = GerarParcelas(divida);
        db.Dividas.Add(divida);
        db.Movimentacoes.AddRange(parcelas);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return Detalhar(divida, parcelas);
    }

    private static void ValidarParcelamento(CriarDividaCommand comando)
    {
        if (comando.Id == Guid.Empty)
            throw new DividaInvalidaException("Informe um identificador válido.");
        if (comando.QuantidadeParcelas is < 1 or > 360)
            throw new DividaInvalidaException("Informe de 1 a 360 parcelas.");
        if (!ValidacaoFinanceira.ValorMonetarioPositivo(comando.ValorParcela))
            throw new DividaInvalidaException("Informe um valor de parcela positivo com até duas casas decimais e 16 dígitos inteiros.");
        if (comando.ValorQuitacaoAntecipada is decimal quitacao && !ValidacaoFinanceira.ValorMonetarioPositivo(quitacao))
            throw new DividaInvalidaException("Informe um valor de quitação positivo com até duas casas decimais e 16 dígitos inteiros.");

        if (!ValidacaoFinanceira.PrimeiroVencimentoValido(comando.PrimeiroVencimento, comando.QuantidadeParcelas))
            throw new DividaInvalidaException("Informe um primeiro vencimento que permita calcular todas as parcelas.");
    }

    private static Movimentacao[] GerarParcelas(Divida divida)
    {
        var agora = DateTime.UtcNow;
        var dataLancamento = ValidacaoFinanceira.DataLocal(agora);
        var parcelas = new Movimentacao[divida.QuantidadeParcelas];

        for (var indice = 0; indice < parcelas.Length; indice++)
        {
            var numero = indice + 1;
            parcelas[indice] = new Movimentacao
            {
                Descricao = DescreverParcela(divida.Descricao, numero, parcelas.Length),
                Tipo = TipoMovimentacao.Saida,
                Valor = divida.ValorParcela,
                Status = StatusLiquidacao.Pendente,
                DataLancamento = dataLancamento,
                DataVencimento = divida.PrimeiroVencimento.AddMonths(indice),
                CriadoEmUtc = agora,
                CategoriaId = divida.CategoriaId,
                FormaPagamentoId = divida.FormaPagamentoId,
                DividaId = divida.Id,
                NumeroParcela = numero
            };
        }

        return parcelas;
    }

    private static string DescreverParcela(string descricao, int numero, int total)
    {
        var sufixo = $" ({numero}/{total})";
        var limite = 500 - sufixo.Length;
        if (descricao.Length > limite)
        {
            if (char.IsHighSurrogate(descricao[limite - 1]))
                limite--;
            descricao = descricao[..limite];
        }

        return descricao + sufixo;
    }

    private static DividaDetalheDto Detalhar(Divida divida, IReadOnlyList<Movimentacao> parcelas)
    {
        var liquidadas = parcelas.Count(x => x.Status == StatusLiquidacao.Liquidado);
        var resumo = new DividaDto(
            divida.Id, divida.Descricao, divida.QuantidadeParcelas, divida.ValorParcela,
            divida.PrimeiroVencimento, divida.ValorQuitacaoAntecipada, divida.CategoriaId,
            divida.FormaPagamentoId, parcelas.Count - liquidadas, liquidadas);
        return new DividaDetalheDto(resumo, parcelas.Select(MovimentacaoService.ParaDto).ToArray());
    }
}

internal sealed class DividaInvalidaException(string mensagem) : Exception(mensagem);
