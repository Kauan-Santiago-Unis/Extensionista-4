using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace Aplicativo.Core.Application.Command;

public sealed record AbrirViagemCommand(
    [property: JsonRequired] Guid VeiculoId,
    [property: JsonRequired] Guid RotaId,
    [property: JsonRequired] Guid MotoristaId,
    [property: JsonRequired]
    [Range(0, int.MaxValue)] int HodometroInicialKm,
    Guid? Id = null,
    DateTimeOffset? IniciadaEmUtc = null);

public sealed record FecharViagemCommand(
    [property: JsonRequired]
    [Range(0, int.MaxValue)] int HodometroFinalKm,
    DateTimeOffset? FinalizadaEmUtc = null);
