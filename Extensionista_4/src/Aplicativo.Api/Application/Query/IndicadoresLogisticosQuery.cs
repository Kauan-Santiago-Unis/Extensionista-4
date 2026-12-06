using Aplicativo.Api.Data.Context;
using Aplicativo.Core.Application.DTO;
using Aplicativo.Core.Application.Query;
using Aplicativo.Core.Common.Validation;
using Aplicativo.Core.Domain.Enum;
using Microsoft.EntityFrameworkCore;

namespace Aplicativo.Api.Application.Query;

public sealed class IndicadoresLogisticosQuery(LogTrackDbContext db)
{
    public async Task<IndicadoresLogisticosDto> ConsultarAsync(
        DateOnly inicio, DateOnly fim, CancellationToken cancellationToken)
    {
        var inicioUtc = ValidacaoFinanceira.InicioDiaEmUtc(inicio);
        var fimExclusivoUtc = ValidacaoFinanceira.InicioDiaEmUtc(fim.AddDays(1));

        var viagens = await (
            from viagem in db.Viagens.AsNoTracking()
            where viagem.Status == StatusViagem.Concluida
                && viagem.FinalizadaEmUtc >= inicioUtc && viagem.FinalizadaEmUtc < fimExclusivoUtc
            orderby viagem.FinalizadaEmUtc descending, viagem.Id
            select new
            {
                viagem.Id,
                viagem.RotaId,
                viagem.Rota.Origem,
                viagem.Rota.Destino,
                viagem.Veiculo.Placa,
                FinalizadaEmUtc = viagem.FinalizadaEmUtc!.Value,
                DistanciaKm = viagem.HodometroFinalKm!.Value - viagem.HodometroInicialKm,
                Receitas = db.Movimentacoes
                    .Where(x => x.ViagemId == viagem.Id && x.Tipo == TipoMovimentacao.Entrada).Sum(x => x.Valor),
                Despesas = db.Movimentacoes
                    .Where(x => x.ViagemId == viagem.Id && x.Tipo == TipoMovimentacao.Saida).Sum(x => x.Valor),
                CustoCombustivel = db.Abastecimentos.Where(x => x.ViagemId == viagem.Id).Sum(x => x.Valor),
                Litros = db.Abastecimentos
                    .Where(x => x.ViagemId == viagem.Id && x.Combustivel != TipoCombustivel.Gnv).Sum(x => x.Quantidade)
            }).ToArrayAsync(cancellationToken);

        var medicoes = new List<TripMeasurements>(viagens.Length);
        var indicadores = new List<IndicadorViagemDto>(viagens.Length);
        foreach (var viagem in viagens)
        {
            var despesas = viagem.Despesas + viagem.CustoCombustivel;
            var medicao = new TripMeasurements(viagem.RotaId, $"{viagem.Origem} → {viagem.Destino}",
                viagem.Placa, viagem.DistanciaKm, viagem.Receitas > 0 || despesas > 0 ? viagem.Receitas - despesas : null,
                despesas, viagem.Litros);
            medicoes.Add(medicao);
            indicadores.Add(new(viagem.Id, viagem.RotaId, medicao.Route, viagem.Placa,
                DateTime.SpecifyKind(viagem.FinalizadaEmUtc, DateTimeKind.Utc), viagem.DistanciaKm,
                medicao.Profit, medicao.CostPerKm, medicao.KmPerLiter));
        }

        var totais = TripIndicatorSummary.Calculate(medicoes);
        var veiculosEmViagem = await db.Viagens.Where(x => x.Status == StatusViagem.EmAndamento)
            .Select(x => x.VeiculoId).Distinct().CountAsync(cancellationToken);
        return new(inicio, fim, viagens.Length, veiculosEmViagem, totais.AverageKmPerLiter, indicadores,
            totais.RoutesByProfit.Take(3).Select(x => new RotaPorLucroDto(x.Route, x.Profit)).ToArray(),
            totais.VehiclesByCost.Take(3).Select(x => new VeiculoPorCustoDto(x.Plate, x.CostPerKm)).ToArray(),
            totais.HighestCostRoute is { } rota ? new(rota.RouteId, rota.Route, rota.Cost) : null);
    }
}
