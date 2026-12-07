using System.Text.Json.Serialization;
using Aplicativo.Core.Domain.Enum;

namespace Aplicativo.Core.Application.DTO;

public sealed record MovimentacaoDto(
    Guid Id,
    string Descricao,
    [property: JsonConverter(typeof(JsonStringEnumConverter<TipoMovimentacao>))] TipoMovimentacao Tipo,
    decimal Valor,
    [property: JsonConverter(typeof(JsonStringEnumConverter<StatusLiquidacao>))] StatusLiquidacao Status,
    DateOnly DataLancamento,
    DateOnly? DataVencimento,
    DateOnly? DataLiquidacao,
    Guid? CategoriaId,
    Guid? FormaPagamentoId,
    Guid? ViagemId,
    Guid? DividaId,
    int? NumeroParcela,
    Guid? ManutencaoId = null,
    string? ReceiptKey = null);
