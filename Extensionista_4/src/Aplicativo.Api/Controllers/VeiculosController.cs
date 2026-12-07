using System.ComponentModel.DataAnnotations;
using Aplicativo.Api.Application.Services;
using Aplicativo.Api.Authorization;
using Aplicativo.Api.Services;
using Aplicativo.Core.Application.Command;
using Aplicativo.Core.Application.DTO;
using Aplicativo.Core.Domain.Enum;
using Microsoft.AspNetCore.Mvc;

namespace Aplicativo.Api.Controllers;

[ApiController]
[Route("api/veiculos")]
public sealed class VeiculosController(VeiculoService service) : ControllerBase
{
    [HttpGet]
    [RequirePermission(AuthorizationCatalog.VeiculosLer)]
    public async Task<ActionResult<IReadOnlyList<VeiculoDto>>> Listar(
        CancellationToken cancellationToken,
        [FromQuery, StringLength(120)] string? busca = null,
        [FromQuery] StatusVeiculo? status = null,
        [FromQuery, Range(1, 10_000_000)] int pagina = 1,
        [FromQuery, Range(1, 100)] int tamanho = 50)
    {
        return Ok(await service.ListarAsync(busca, status, pagina, tamanho, cancellationToken));
    }

    [HttpGet("{id:guid}")]
    [RequirePermission(AuthorizationCatalog.VeiculosLer)]
    public async Task<ActionResult<VeiculoDto>> Obter(Guid id, CancellationToken cancellationToken)
    {
        var veiculo = await service.ObterAsync(id, cancellationToken);
        return veiculo is null ? NotFound() : Ok(veiculo);
    }

    [HttpPost]
    [RequirePermission(AuthorizationCatalog.VeiculosGerenciar)]
    public async Task<ActionResult<VeiculoDto>> Criar(SalvarVeiculoCommand comando, CancellationToken cancellationToken)
    {
        try
        {
            var veiculo = await service.CriarAsync(comando, cancellationToken);
            return CreatedAtAction(nameof(Obter), new { id = veiculo.Id }, veiculo);
        }
        catch (VeiculoInvalidoException ex)
        {
            return Problem(detail: ex.Message, statusCode: StatusCodes.Status400BadRequest);
        }
        catch (ConflitoCadastroException ex)
        {
            return Problem(detail: ex.Message, statusCode: StatusCodes.Status409Conflict);
        }
    }

    [HttpPut("{id:guid}")]
    [RequirePermission(AuthorizationCatalog.VeiculosGerenciar)]
    public async Task<ActionResult<VeiculoDto>> Atualizar(
        Guid id, SalvarVeiculoCommand comando, CancellationToken cancellationToken)
    {
        try
        {
            var veiculo = await service.AtualizarAsync(id, comando, cancellationToken);
            return veiculo is null ? NotFound() : Ok(veiculo);
        }
        catch (VeiculoInvalidoException ex)
        {
            return Problem(detail: ex.Message, statusCode: StatusCodes.Status400BadRequest);
        }
        catch (ConflitoCadastroException ex)
        {
            return Problem(detail: ex.Message, statusCode: StatusCodes.Status409Conflict);
        }
    }
}
