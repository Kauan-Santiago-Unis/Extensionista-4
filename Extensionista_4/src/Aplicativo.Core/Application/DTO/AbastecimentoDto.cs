using System.Text.Json.Serialization;
using Aplicativo.Core.Domain.Enum;

namespace Aplicativo.Core.Application.DTO;

public sealed record AbastecimentoDto(
    Guid Id,
    Guid VeiculoId,
    string Placa,
    Guid? ViagemId,
    [property: JsonConverter(typeof(JsonStringEnumConverter<TipoCombustivel>))] TipoCombustivel Combustivel,
    decimal Quantidade,
    decimal Valor,
    DateOnly DataAbastecimento);
