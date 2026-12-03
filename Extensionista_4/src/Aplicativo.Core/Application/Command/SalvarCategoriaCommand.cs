using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using Aplicativo.Core.Domain.Enum;

namespace Aplicativo.Core.Application.Command;

public sealed record SalvarCategoriaCommand(
    [Required, StringLength(120)] string Titulo,
    [property: JsonRequired, JsonConverter(typeof(JsonStringEnumConverter<TipoMovimentacao>))]
    [EnumDataType(typeof(TipoMovimentacao))] TipoMovimentacao Tipo,
    Guid? Id = null);
