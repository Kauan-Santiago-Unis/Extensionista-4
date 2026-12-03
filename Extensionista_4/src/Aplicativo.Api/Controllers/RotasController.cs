using System.ComponentModel.DataAnnotations;
using Aplicativo.Api.Application.Services;
using Aplicativo.Api.Authorization;
using Aplicativo.Api.Services;
using Aplicativo.Core.Application.Command;
using Aplicativo.Core.Application.DTO;
using Microsoft.AspNetCore.Mvc;

namespace Aplicativo.Api.Controllers;

[ApiController]
[Route("api/rotas")]
[RequireModule(AuthorizationCatalog.Rotas)]
public sealed class RotasController(RotaService service) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<RotaDto>>> Listar(
        CancellationToken cancellationToken,
        [FromQuery, Range(1, 10_000_000)] int pagina = 1,
        [FromQuery, Range(1, 100)] int tamanho = 50)
    {
        return Ok(await service.ListarAsync(pagina, tamanho, cancellationToken));
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<RotaDto>> Obter(Guid id, CancellationToken cancellationToken)
    {
        var rota = await service.ObterAsync(id, cancellationToken);
        return rota is null ? NotFound() : Ok(rota);
    }

    [HttpPost]
    public async Task<ActionResult<RotaDto>> Criar(SalvarRotaCommand comando, CancellationToken cancellationToken)
    {
        try
        {
            var rota = await service.CriarAsync(comando, cancellationToken);
            return CreatedAtAction(nameof(Obter), new { id = rota.Id }, rota);
        }
        catch (RotaInvalidaException ex)
        {
            return Problem(detail: ex.Message, statusCode: StatusCodes.Status400BadRequest);
        }
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<RotaDto>> Atualizar(
        Guid id, SalvarRotaCommand comando, CancellationToken cancellationToken)
    {
        try
        {
            var rota = await service.AtualizarAsync(id, comando, cancellationToken);
            return rota is null ? NotFound() : Ok(rota);
        }
        catch (RotaInvalidaException ex)
        {
            return Problem(detail: ex.Message, statusCode: StatusCodes.Status400BadRequest);
        }
    }
}
