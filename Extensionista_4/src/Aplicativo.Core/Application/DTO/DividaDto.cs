namespace Aplicativo.Core.Application.DTO;

public sealed record DividaDto(
    Guid Id,
    string Descricao,
    int QuantidadeParcelas,
    decimal ValorParcela,
    DateOnly PrimeiroVencimento,
    decimal? ValorQuitacaoAntecipada,
    Guid CategoriaId,
    Guid? FormaPagamentoId,
    int ParcelasPendentes,
    int ParcelasLiquidadas)
{
    public decimal ValorTotal => QuantidadeParcelas * ValorParcela;
}

public sealed record DividaDetalheDto(DividaDto Divida, IReadOnlyList<MovimentacaoDto> Parcelas);
