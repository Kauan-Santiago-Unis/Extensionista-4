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
[Route("api/manutencoes")]
[RequireModule(AuthorizationCatalog.Manutencao)]
public sealed class ManutencoesController(ManutencaoService service) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<ManutencaoDto>>> Listar(
        CancellationToken cancellationToken,
        [FromQuery] Guid? veiculoId = null,
        [FromQuery] StatusManutencao? status = null,
        [FromQuery, Range(1, 10_000_000)] int pagina = 1,
        [FromQuery, Range(1, 100)] int tamanho = 50)
    {
        return Ok(await service.ListarAsync(veiculoId, status, pagina, tamanho, cancellationToken));
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<ManutencaoDto>> Obter(Guid id, CancellationToken cancellationToken)
    {
        var manutencao = await service.ObterAsync(id, cancellationToken);
        return manutencao is null ? NotFound() : Ok(manutencao);
    }

    [HttpPost]
    public async Task<ActionResult<ManutencaoDto>> Criar(
        CriarManutencaoCommand comando, CancellationToken cancellationToken)
    {
        try
        {
            var manutencao = await service.CriarAsync(comando, cancellationToken);
            return CreatedAtAction(nameof(Obter), new { id = manutencao.Id }, manutencao);
        }
        catch (ManutencaoInvalidaException ex)
        {
            return Problem(detail: ex.Message, statusCode: StatusCodes.Status400BadRequest);
        }
        catch (ConflitoCadastroException ex)
        {
            return Problem(detail: ex.Message, statusCode: StatusCodes.Status409Conflict);
        }
    }

    [HttpPut("{id:guid}/conclusao")]
    public async Task<ActionResult<ManutencaoDto>> Concluir(Guid id, CancellationToken cancellationToken)
    {
        var manutencao = await service.ConcluirAsync(id, cancellationToken);
        return manutencao is null ? NotFound() : Ok(manutencao);
    }

    [HttpPut("{id:guid}/pagamento")]
    public async Task<ActionResult<ManutencaoDto>> RegistrarPagamento(
        Guid id, RegistrarPagamentoManutencaoCommand comando, CancellationToken cancellationToken)
    {
        try
        {
            var manutencao = await service.RegistrarPagamentoAsync(id, comando.DataPagamento, cancellationToken);
            return manutencao is null ? NotFound() : Ok(manutencao);
        }
        catch (ManutencaoInvalidaException ex)
        {
            return Problem(detail: ex.Message, statusCode: StatusCodes.Status400BadRequest);
        }
        catch (ConflitoCadastroException ex)
        {
            return Problem(detail: ex.Message, statusCode: StatusCodes.Status409Conflict);
        }
    }
}
