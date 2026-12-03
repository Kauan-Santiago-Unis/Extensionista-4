using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using Aplicativo.Core.Domain.Enum;

namespace Aplicativo.Core.Application.Command;

public sealed record SalvarVeiculoCommand(
    [Required, StringLength(20)] string Placa,
    [Required, StringLength(120)] string Marca,
    [Required, StringLength(120)] string Modelo,
    int AnoFabricacao,
    decimal CapacidadeToneladas,
    [property: JsonRequired] int HodometroKm,
    [property: JsonConverter(typeof(JsonStringEnumConverter<StatusVeiculo>))]
    [EnumDataType(typeof(StatusVeiculo))] StatusVeiculo? Status = null,
    Guid? Id = null);
