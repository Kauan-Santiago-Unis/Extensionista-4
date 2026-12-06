using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using Aplicativo.Core.Domain.Enum;

namespace Aplicativo.Core.Application.Command;

public sealed record SalvarMovimentacaoCommand(
    [Required, StringLength(500)] string Descricao,
    [property: JsonRequired, JsonConverter(typeof(JsonStringEnumConverter<TipoMovimentacao>))]
    [EnumDataType(typeof(TipoMovimentacao))] TipoMovimentacao Tipo,
    decimal Valor,
    DateOnly? DataVencimento = null,
    [Required] Guid? CategoriaId = null,
    [Required] Guid? FormaPagamentoId = null,
    Guid? ViagemId = null,
    Guid? DividaId = null);

public sealed record CriarMovimentacaoCommand(
    [Required] SalvarMovimentacaoCommand Lancamento,
    DateOnly? DataLancamento = null,
    DateOnly? DataLiquidacao = null,
    Guid? Id = null);

public sealed record LiquidarMovimentacaoCommand([property: JsonRequired] DateOnly DataLiquidacao);
