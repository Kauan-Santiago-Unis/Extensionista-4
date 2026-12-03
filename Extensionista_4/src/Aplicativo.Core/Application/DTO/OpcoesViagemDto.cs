using Aplicativo.Core.Domain.Enum;
using System.Text.Json.Serialization;

namespace Aplicativo.Core.Application.DTO;

public sealed record VeiculoViagemDto(Guid Id, string Placa, int HodometroKm,
    [property: JsonConverter(typeof(JsonStringEnumConverter<StatusVeiculo>))] StatusVeiculo Status);

public sealed record MotoristaViagemDto(Guid Id, string Nome);

public sealed record OpcoesViagemDto(
    IReadOnlyList<VeiculoViagemDto> Veiculos, IReadOnlyList<RotaDto> Rotas, IReadOnlyList<MotoristaViagemDto> Motoristas);
