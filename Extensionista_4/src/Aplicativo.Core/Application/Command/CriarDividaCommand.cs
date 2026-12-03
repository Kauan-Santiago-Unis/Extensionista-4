using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace Aplicativo.Core.Application.Command;

public sealed record CriarDividaCommand(
    [Required, StringLength(500)] string Descricao,
    [Range(1, 360)] int QuantidadeParcelas,
    decimal ValorParcela,
    [property: JsonRequired] DateOnly PrimeiroVencimento,
    [property: JsonRequired] Guid CategoriaId,
    Guid? FormaPagamentoId = null,
    decimal? ValorQuitacaoAntecipada = null,
    Guid? Id = null);
