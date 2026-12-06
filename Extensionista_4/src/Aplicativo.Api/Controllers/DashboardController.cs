using Aplicativo.Api.Application.Query;
using Aplicativo.Api.Authorization;
using Aplicativo.Api.Services;
using Aplicativo.Core.Application.DTO;
using Aplicativo.Core.Common.Validation;
using Microsoft.AspNetCore.Mvc;

namespace Aplicativo.Api.Controllers;

[ApiController]
[Route("api/dashboard")]
[RequireModule(AuthorizationCatalog.Dashboard)]
public sealed class DashboardController(IndicadoresLogisticosQuery consulta) : ControllerBase
{
    [HttpGet("logistica")]
    [RequireModule(AuthorizationCatalog.Frota)]
    [RequireModule(AuthorizationCatalog.Viagens)]
    public async Task<ActionResult<IndicadoresLogisticosDto>> ObterLogistica(
        CancellationToken cancellationToken, [FromQuery] DateOnly? inicio = null, [FromQuery] DateOnly? fim = null)
    {
        var dataFinal = fim ?? ValidacaoFinanceira.DataLocal(DateTime.UtcNow);
        var dataInicial = inicio ?? new DateOnly(dataFinal.Year, dataFinal.Month, 1);
        if (dataInicial == DateOnly.MinValue || dataInicial > dataFinal || dataFinal == DateOnly.MaxValue)
            return Problem(detail: "Informe um período válido com data inicial anterior ou igual à final.",
                statusCode: StatusCodes.Status400BadRequest);

        return Ok(await consulta.ConsultarAsync(dataInicial, dataFinal, cancellationToken));
    }
}
