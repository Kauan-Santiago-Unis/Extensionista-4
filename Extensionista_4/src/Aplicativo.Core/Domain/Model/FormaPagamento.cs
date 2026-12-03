namespace Aplicativo.Core.Domain.Model;

public sealed class FormaPagamento
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Nome { get; set; } = string.Empty;
    public bool Ativo { get; set; } = true;
}
