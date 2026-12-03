namespace Aplicativo.Core.Application.DTO;

public sealed record RotaDto(Guid Id, string Origem, string Destino, decimal DistanciaEstimadaKm);
