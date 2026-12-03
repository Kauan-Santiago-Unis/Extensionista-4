using System.ComponentModel.DataAnnotations;
using Aplicativo.Api.Application.Services;
using Aplicativo.Api.Authorization;
using Aplicativo.Api.Services;
using Aplicativo.Core.Application.Command;
using Aplicativo.Core.Application.DTO;
using Aplicativo.Core.Domain.Enum;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Aplicativo.Api.Controllers;

[ApiController]
[Route("api/viagens")]
[RequireModule(AuthorizationCatalog.Viagens)]
public sealed class ViagensController(ViagemService service, IAuthorizationService authorization) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<ViagemDto>>> Listar(
        CancellationToken cancellationToken,
        [FromQuery] StatusViagem? status = null,
        [FromQuery, Range(1, 10_000_000)] int pagina = 1,
        [FromQuery, Range(1, 100)] int tamanho = 50)
    {
        var (usuarioId, gerenciaFrota) = await ObterAcessoAsync();
        return Ok(await service.ListarAsync(usuarioId, gerenciaFrota, status, pagina, tamanho, cancellationToken));
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<ViagemDto>> Obter(Guid id, CancellationToken cancellationToken)
    {
        var (usuarioId, gerenciaFrota) = await ObterAcessoAsync();
        var viagem = await service.ObterAsync(id, usuarioId, gerenciaFrota, cancellationToken);
        return viagem is null ? NotFound() : Ok(viagem);
    }

    [HttpGet("opcoes")]
    public async Task<ActionResult<OpcoesViagemDto>> ListarOpcoes(CancellationToken cancellationToken)
    {
        var (usuarioId, gerenciaFrota) = await ObterAcessoAsync();
        return Ok(await service.ListarOpcoesAsync(usuarioId, gerenciaFrota, cancellationToken));
    }

    [HttpPost]
    public async Task<ActionResult<ViagemDto>> Abrir(AbrirViagemCommand comando, CancellationToken cancellationToken)
    {
        var (usuarioId, gerenciaFrota) = await ObterAcessoAsync();
        if (!gerenciaFrota && comando.MotoristaId != usuarioId)
            return Forbid();

        try
        {
            var viagem = await service.AbrirAsync(comando, cancellationToken);
            return CreatedAtAction(nameof(Obter), new { id = viagem.Id }, viagem);
        }
        catch (ViagemInvalidaException ex)
        {
            return Problem(detail: ex.Message, statusCode: StatusCodes.Status400BadRequest);
        }
        catch (ConflitoCadastroException ex)
        {
            return Problem(detail: ex.Message, statusCode: StatusCodes.Status409Conflict);
        }
    }

    [HttpPut("{id:guid}/fechamento")]
    public async Task<ActionResult<ViagemDto>> Fechar(
        Guid id, FecharViagemCommand comando, CancellationToken cancellationToken)
    {
        var (usuarioId, gerenciaFrota) = await ObterAcessoAsync();

        try
        {
            var viagem = await service.FecharAsync(id, usuarioId, gerenciaFrota, comando.HodometroFinalKm,
                cancellationToken, comando.FinalizadaEmUtc);
            return viagem is null ? NotFound() : Ok(viagem);
        }
        catch (ViagemInvalidaException ex)
        {
            return Problem(detail: ex.Message, statusCode: StatusCodes.Status400BadRequest);
        }
        catch (ConflitoCadastroException ex)
        {
            return Problem(detail: ex.Message, statusCode: StatusCodes.Status409Conflict);
        }
    }

    private async Task<(Guid UsuarioId, bool GerenciaFrota)> ObterAcessoAsync()
    {
        var usuarioId = ModuleAuthorization.ObterUsuarioId(User)
            ?? throw new InvalidOperationException("A sessão autenticada não possui um identificador de usuário válido.");
        var gestao = await authorization.AuthorizeAsync(User, ModuleAuthorization.PolicyPrefix + AuthorizationCatalog.Frota);
        return (usuarioId, gestao.Succeeded);
    }
}
