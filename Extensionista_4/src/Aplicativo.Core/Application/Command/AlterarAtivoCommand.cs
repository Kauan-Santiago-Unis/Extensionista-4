using System.Text.Json.Serialization;

namespace Aplicativo.Core.Application.Command;

public sealed record AlterarAtivoCommand([property: JsonRequired] bool Ativo);
