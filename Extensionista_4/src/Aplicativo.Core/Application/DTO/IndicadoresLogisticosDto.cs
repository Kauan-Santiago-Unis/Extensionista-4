namespace Aplicativo.Core.Application.DTO;

public sealed record IndicadoresLogisticosDto(
    DateOnly Inicio,
    DateOnly Fim,
    int ViagensConcluidas,
    int VeiculosEmViagem,
    decimal? ConsumoMedioKmPorLitro,
    IReadOnlyList<IndicadorViagemDto> Viagens,
    IReadOnlyList<RotaPorLucroDto> RotasPorLucro,
    IReadOnlyList<VeiculoPorCustoDto> VeiculosPorCusto,
    RotaMaiorCustoDto? RotaMaiorCusto);

public sealed record IndicadorViagemDto(
    Guid ViagemId, Guid RotaId, string Rota, string Placa,
    DateTime FinalizadaEmUtc, int DistanciaKm, decimal? Lucro,
    decimal? CustoPorKm, decimal? ConsumoKmPorLitro);

public sealed record RotaPorLucroDto(string Rota, decimal Lucro);

public sealed record VeiculoPorCustoDto(string Placa, decimal CustoPorKm);

public sealed record RotaMaiorCustoDto(Guid RotaId, string Rota, decimal CustoTotal);
