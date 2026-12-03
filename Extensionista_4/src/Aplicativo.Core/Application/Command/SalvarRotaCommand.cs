using System.ComponentModel.DataAnnotations;

namespace Aplicativo.Core.Application.Command;

public sealed record SalvarRotaCommand(
    [Required, StringLength(200)] string Origem,
    [Required, StringLength(200)] string Destino,
    decimal DistanciaEstimadaKm,
    Guid? Id = null);
