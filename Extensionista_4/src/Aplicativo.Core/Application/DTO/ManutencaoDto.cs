using System.Text.Json.Serialization;
using Aplicativo.Core.Domain.Enum;

namespace Aplicativo.Core.Application.DTO;

public sealed record ManutencaoDto(
    Guid Id,
    Guid VeiculoId,
    string Placa,
    string Descricao,
    DateOnly DataManutencao,
    decimal Valor,
    [property: JsonConverter(typeof(JsonStringEnumConverter<StatusManutencao>))] StatusManutencao Status,
    [property: JsonConverter(typeof(JsonStringEnumConverter<StatusLiquidacao>))] StatusLiquidacao StatusPagamento,
    DateOnly? DataVencimento,
    DateOnly? DataPagamento,
    Guid? FormaPagamentoId);
