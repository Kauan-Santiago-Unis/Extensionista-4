using Aplicativo.Api.Application.Services;
using Aplicativo.Api.Authorization;
using Aplicativo.Api.Services;
using Aplicativo.Core.Application.Command;
using Aplicativo.Core.Application.DTO;
using Microsoft.AspNetCore.Mvc;

namespace Aplicativo.Api.Controllers;

[ApiController]
[Route("api/formas-pagamento")]
[RequireModule(AuthorizationCatalog.FormasPagamento)]
public sealed class FormasPagamentoController(FormaPagamentoService service) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<FormaPagamentoDto>>> Listar(
        CancellationToken cancellationToken, [FromQuery] bool incluirInativos = false)
    {
        return Ok(await service.ListarAsync(incluirInativos, cancellationToken));
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<FormaPagamentoDto>> Obter(Guid id, CancellationToken cancellationToken)
    {
        var cadastro = await service.ObterAsync(id, cancellationToken);
        return cadastro is null ? NotFound() : Ok(cadastro);
    }

    [HttpPost]
    public async Task<ActionResult<FormaPagamentoDto>> Criar(
        SalvarFormaPagamentoCommand comando, CancellationToken cancellationToken)
    {
        if (comando.Id == Guid.Empty)
            return Problem(detail: "Informe um identificador válido.", statusCode: StatusCodes.Status400BadRequest);

        try
        {
            var cadastro = await service.CriarAsync(comando, cancellationToken);
            return CreatedAtAction(nameof(Obter), new { id = cadastro.Id }, cadastro);
        }
        catch (ConflitoCadastroException ex)
        {
            return Problem(detail: ex.Message, statusCode: StatusCodes.Status409Conflict);
        }
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<FormaPagamentoDto>> Atualizar(
        Guid id, SalvarFormaPagamentoCommand comando, CancellationToken cancellationToken)
    {
        try
        {
            var cadastro = await service.AtualizarAsync(id, comando, cancellationToken);
            return cadastro is null ? NotFound() : Ok(cadastro);
        }
        catch (ConflitoCadastroException ex)
        {
            return Problem(detail: ex.Message, statusCode: StatusCodes.Status409Conflict);
        }
    }

    [HttpPut("{id:guid}/status")]
    public async Task<IActionResult> AlterarAtivo(
        Guid id, AlterarAtivoCommand comando, CancellationToken cancellationToken)
    {
        return await service.AlterarAtivoAsync(id, comando.Ativo, cancellationToken) ? NoContent() : NotFound();
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Desativar(Guid id, CancellationToken cancellationToken)
    {
        return await service.AlterarAtivoAsync(id, false, cancellationToken) ? NoContent() : NotFound();
    }
}
