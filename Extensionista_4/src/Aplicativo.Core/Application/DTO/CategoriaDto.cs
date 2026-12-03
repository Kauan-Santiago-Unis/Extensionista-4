using System.Text.Json.Serialization;
using Aplicativo.Core.Domain.Enum;

namespace Aplicativo.Core.Application.DTO;

public sealed record CategoriaDto(
    Guid Id,
    string Titulo,
    [property: JsonConverter(typeof(JsonStringEnumConverter<TipoMovimentacao>))] TipoMovimentacao Tipo,
    bool Ativo);
