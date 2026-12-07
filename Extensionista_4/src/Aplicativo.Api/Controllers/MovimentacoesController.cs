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
[Route("api/movimentacoes")]
[RequireModule(AuthorizationCatalog.Financeiro)]
public sealed class MovimentacoesController(MovimentacaoService service, ViagemService viagens, ComprovanteService comprovantes) : ControllerBase
{
    [HttpGet("viagens")]
    public async Task<ActionResult<IReadOnlyList<ViagemFinanceiraDto>>> ListarViagens(
        CancellationToken cancellationToken,
        [FromQuery, Range(1, 10_000_000)] int pagina = 1,
        [FromQuery, Range(1, 100)] int tamanho = 50) =>
        Ok(await viagens.ListarParaFinanceiroAsync(pagina, tamanho, cancellationToken));

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<MovimentacaoDto>>> Listar(
        CancellationToken cancellationToken,
        [FromQuery] DateOnly? inicio = null,
        [FromQuery] DateOnly? fim = null,
        [FromQuery] StatusLiquidacao? status = null,
        [FromQuery, Range(1, 10_000_000)] int pagina = 1,
        [FromQuery, Range(1, 100)] int tamanho = 50,
        [FromQuery] bool incluirParcelas = true)
    {
        if (inicio > fim)
            return Problem(detail: "A data inicial deve ser anterior ou igual à data final.", statusCode: 400);

        return Ok(await service.ListarAsync(inicio, fim, status, pagina, tamanho, cancellationToken, incluirParcelas));
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<MovimentacaoDto>> Obter(Guid id, CancellationToken cancellationToken)
    {
        var movimentacao = await service.ObterAsync(id, cancellationToken);
        return movimentacao is null ? NotFound() : Ok(movimentacao);
    }

    [HttpPut("{id:guid}/comprovante")]
    [RequestSizeLimit(ComprovanteService.MaxBytes + 1024 * 1024)]
    public async Task<IActionResult> EnviarComprovante(Guid id, IFormFile arquivo, CancellationToken cancellationToken)
    {
        if (arquivo is null) return Problem(detail: "Selecione um comprovante.", statusCode: 400);
        try
        {
            var key = await comprovantes.SalvarAsync(id, arquivo, cancellationToken);
            return key is null ? NotFound() : Ok(new { receiptKey = key });
        }
        catch (ArgumentException ex) { return Problem(detail: ex.Message, statusCode: 400); }
    }

    [HttpGet("{id:guid}/comprovante")]
    public async Task<IActionResult> BaixarComprovante(Guid id, CancellationToken cancellationToken)
    {
        var document = await comprovantes.AbrirAsync(id, cancellationToken);
        return document is null ? NotFound() : File(document.Value.Content, document.Value.ContentType);
    }

    [HttpPost]
    public async Task<ActionResult<MovimentacaoDto>> Criar(
        CriarMovimentacaoCommand comando, CancellationToken cancellationToken)
    {
        try
        {
            var movimentacao = await service.CriarAsync(comando, cancellationToken);
            return CreatedAtAction(nameof(Obter), new { id = movimentacao.Id }, movimentacao);
        }
        catch (MovimentacaoInvalidaException ex)
        {
            return Problem(detail: ex.Message, statusCode: 400);
        }
        catch (ConflitoCadastroException ex)
        {
            return Problem(detail: ex.Message, statusCode: 409);
        }
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<MovimentacaoDto>> Atualizar(
        Guid id, SalvarMovimentacaoCommand comando, CancellationToken cancellationToken)
    {
        try
        {
            var movimentacao = await service.AtualizarAsync(id, comando, cancellationToken);
            return movimentacao is null ? NotFound() : Ok(movimentacao);
        }
        catch (MovimentacaoInvalidaException ex)
        {
            return Problem(detail: ex.Message, statusCode: 400);
        }
        catch (ConflitoCadastroException ex)
        {
            return Problem(detail: ex.Message, statusCode: 409);
        }
    }

    [HttpPut("{id:guid}/liquidacao")]
    public async Task<ActionResult<MovimentacaoDto>> Liquidar(
        Guid id, LiquidarMovimentacaoCommand comando, CancellationToken cancellationToken)
    {
        try
        {
            var movimentacao = await service.LiquidarAsync(id, comando.DataLiquidacao, cancellationToken);
            return movimentacao is null ? NotFound() : Ok(movimentacao);
        }
        catch (MovimentacaoInvalidaException ex)
        {
            return Problem(detail: ex.Message, statusCode: 400);
        }
        catch (ConflitoCadastroException ex)
        {
            return Problem(detail: ex.Message, statusCode: 409);
        }
    }
}
