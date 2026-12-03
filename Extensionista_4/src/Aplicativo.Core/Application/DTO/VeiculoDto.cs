using System.Text.Json.Serialization;
using Aplicativo.Core.Domain.Enum;

namespace Aplicativo.Core.Application.DTO;

public sealed record VeiculoDto(
    Guid Id,
    string Placa,
    string Marca,
    string Modelo,
    int AnoFabricacao,
    decimal CapacidadeToneladas,
    int HodometroKm,
    [property: JsonConverter(typeof(JsonStringEnumConverter<StatusVeiculo>))] StatusVeiculo Status);
