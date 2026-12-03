using System.ComponentModel.DataAnnotations;
using Aplicativo.Api.Application.Services;
using Aplicativo.Api.Authorization;
using Aplicativo.Api.Services;
using Aplicativo.Core.Application.Command;
using Aplicativo.Core.Application.DTO;
using Microsoft.AspNetCore.Mvc;

namespace Aplicativo.Api.Controllers;

[ApiController]
[Route("api/abastecimentos")]
[RequireModule(AuthorizationCatalog.Frota)]
public sealed class AbastecimentosController(AbastecimentoService service) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<AbastecimentoDto>>> Listar(
        CancellationToken cancellationToken,
        [FromQuery] Guid? veiculoId = null,
        [FromQuery] Guid? viagemId = null,
        [FromQuery, Range(1, 10_000_000)] int pagina = 1,
        [FromQuery, Range(1, 100)] int tamanho = 50)
    {
        return Ok(await service.ListarAsync(veiculoId, viagemId, pagina, tamanho, cancellationToken));
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<AbastecimentoDto>> Obter(Guid id, CancellationToken cancellationToken)
    {
        var abastecimento = await service.ObterAsync(id, cancellationToken);
        return abastecimento is null ? NotFound() : Ok(abastecimento);
    }

    [HttpPost]
    public async Task<ActionResult<AbastecimentoDto>> Criar(
        CriarAbastecimentoCommand comando, CancellationToken cancellationToken)
    {
        try
        {
            var abastecimento = await service.CriarAsync(comando, cancellationToken);
            return CreatedAtAction(nameof(Obter), new { id = abastecimento.Id }, abastecimento);
        }
        catch (AbastecimentoInvalidoException ex)
        {
            return Problem(detail: ex.Message, statusCode: StatusCodes.Status400BadRequest);
        }
        catch (ConflitoCadastroException ex)
        {
            return Problem(detail: ex.Message, statusCode: StatusCodes.Status409Conflict);
        }
    }
}
