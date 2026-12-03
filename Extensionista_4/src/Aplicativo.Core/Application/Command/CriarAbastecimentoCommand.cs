using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using Aplicativo.Core.Domain.Enum;

namespace Aplicativo.Core.Application.Command;

public sealed record CriarAbastecimentoCommand(
    [property: JsonRequired] Guid VeiculoId,
    [property: JsonRequired, JsonConverter(typeof(JsonStringEnumConverter<TipoCombustivel>))]
    [EnumDataType(typeof(TipoCombustivel))] TipoCombustivel Combustivel,
    decimal Quantidade,
    decimal Valor,
    [property: JsonRequired] DateOnly DataAbastecimento,
    Guid? ViagemId = null,
    Guid? Id = null);
