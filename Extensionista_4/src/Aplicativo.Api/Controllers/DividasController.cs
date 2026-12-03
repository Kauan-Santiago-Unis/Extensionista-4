using System.ComponentModel.DataAnnotations;
using Aplicativo.Api.Application.Services;
using Aplicativo.Api.Authorization;
using Aplicativo.Api.Services;
using Aplicativo.Core.Application.Command;
using Aplicativo.Core.Application.DTO;
using Microsoft.AspNetCore.Mvc;

namespace Aplicativo.Api.Controllers;

[ApiController]
[Route("api/dividas")]
[RequireModule(AuthorizationCatalog.Financeiro)]
public sealed class DividasController(DividaService service) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<DividaDto>>> Listar(
        CancellationToken cancellationToken,
        [FromQuery, Range(1, 10_000_000)] int pagina = 1,
        [FromQuery, Range(1, 100)] int tamanho = 50)
    {
        return Ok(await service.ListarAsync(pagina, tamanho, cancellationToken));
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<DividaDetalheDto>> Obter(Guid id, CancellationToken cancellationToken)
    {
        var divida = await service.ObterAsync(id, cancellationToken);
        return divida is null ? NotFound() : Ok(divida);
    }

    [HttpPost]
    public async Task<ActionResult<DividaDetalheDto>> Criar(
        CriarDividaCommand comando, CancellationToken cancellationToken)
    {
        try
        {
            var divida = await service.CriarAsync(comando, cancellationToken);
            return CreatedAtAction(nameof(Obter), new { id = divida.Divida.Id }, divida);
        }
        catch (DividaInvalidaException ex)
        {
            return Problem(detail: ex.Message, statusCode: StatusCodes.Status400BadRequest);
        }
        catch (ConflitoCadastroException ex)
        {
            return Problem(detail: ex.Message, statusCode: StatusCodes.Status409Conflict);
        }
    }
}
