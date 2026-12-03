using System.Text.Json;
using Aplicativo.Core.Application.Command;
using Aplicativo.Core.Application.DTO;
using Aplicativo.Core.Common.Validation;
using Aplicativo.Core.Models;

namespace Aplicativo.Mobile.Data.Local;

public partial class FleetStore
{
    internal const string RoutePrefix = "fleet:route:";

    internal async Task SaveRouteAsync(RoutePlan draft, bool create)
    {
        var origin = ValidacaoRota.NormalizarLocal(draft.Origin);
        var destination = ValidacaoRota.NormalizarLocal(draft.Destination);
        if (draft.Id == Guid.Empty || origin.Length is 0 or > 200 || destination.Length is 0 or > 200)
            throw new ArgumentException("Informe uma origem e um destino com até 200 caracteres.");
        if (ValidacaoRota.MesmoLocal(origin, destination))
            throw new ArgumentException("Origem e destino devem ser diferentes.");
        if (!ValidacaoRota.DistanciaValida(draft.EstimatedKm))
            throw new ArgumentException("Informe uma distância positiva de até 999.999.999,999 km, com no máximo três casas decimais.");

        await gate.WaitAsync();
        try
        {
            var index = Data.Routes.FindIndex(x => x.Id == draft.Id);
            if (IsDemo || (create ? index >= 0 : index < 0))
                throw new ArgumentException("Rota indisponível para esta alteração.");

            var command = new SalvarRotaCommand(origin, destination, draft.EstimatedKm, draft.Id);
            var operation = new PendingSyncOperation
            {
                Scope = scope,
                Kind = RoutePrefix + draft.Id,
                Payload = JsonSerializer.Serialize(command)
            };
            await SaveLocalSnapshotAsync(data =>
            {
                SetCatalogItem(data.Routes, index, draft with { Origin = origin, Destination = destination }, create);
                data.LocalOperations.Add(new(Guid.Parse(operation.Id), operation.Kind, operation.CreatedAtUtc));
            }, [operation]);
        }
        finally { gate.Release(); }
    }

    internal async Task MergeRoutesAsync(IReadOnlyCollection<RotaDto> confirmed, CancellationToken token)
    {
        if (confirmed.Count == 0) return;
        await gate.WaitAsync(token);
        try
        {
            var pending = (await database.PendingAsync(scope)).Select(x => x.Kind).ToHashSet();
            token.ThrowIfCancellationRequested();
            await SaveLocalSnapshotAsync(data =>
            {
                var routes = data.Routes.ToDictionary(x => x.Id);
                foreach (var item in confirmed)
                {
                    if (!pending.Contains(RoutePrefix + item.Id))
                        routes[item.Id] = new RoutePlan(item.Id, item.Origem, item.Destino, item.DistanciaEstimadaKm);
                }
                data.Routes = routes.Values.OrderBy(x => x.Origin).ThenBy(x => x.Destination).ThenBy(x => x.Id).ToList();
            }, []);
        }
        finally { gate.Release(); }
    }
}
