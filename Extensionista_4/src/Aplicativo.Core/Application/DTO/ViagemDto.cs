using System.Text.Json.Serialization;
using Aplicativo.Core.Domain.Enum;

namespace Aplicativo.Core.Application.DTO;

public sealed record ViagemDto(
    Guid Id,
    Guid VeiculoId,
    string Placa,
    Guid RotaId,
    string Origem,
    string Destino,
    Guid MotoristaId,
    string MotoristaNome,
    int HodometroInicialKm,
    int? HodometroFinalKm,
    DateTime IniciadaEmUtc,
    DateTime? FinalizadaEmUtc,
    [property: JsonConverter(typeof(JsonStringEnumConverter<StatusViagem>))] StatusViagem Status)
{
    public int? DistanciaKm => HodometroFinalKm - HodometroInicialKm;
}

public sealed record ViagemFinanceiraDto(
    Guid Id, string Placa, string Origem, string Destino, DateTime IniciadaEmUtc);
