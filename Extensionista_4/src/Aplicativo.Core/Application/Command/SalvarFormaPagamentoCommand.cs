using System.ComponentModel.DataAnnotations;

namespace Aplicativo.Core.Application.Command;

public sealed record SalvarFormaPagamentoCommand([Required, StringLength(120)] string Nome,
    Guid? Id = null);
