using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace Aplicativo.Core.Application.Command;

public sealed record CriarManutencaoCommand(
    [property: JsonRequired] Guid VeiculoId,
    [Required, StringLength(500)] string Descricao,
    [property: JsonRequired] DateOnly DataManutencao,
    decimal Valor,
    DateOnly? DataVencimento = null,
    Guid? FormaPagamentoId = null,
    DateOnly? DataPagamento = null,
    Guid? Id = null);

public sealed record RegistrarPagamentoManutencaoCommand([property: JsonRequired] DateOnly DataPagamento);
