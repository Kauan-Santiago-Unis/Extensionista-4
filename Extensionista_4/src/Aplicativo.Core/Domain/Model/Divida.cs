namespace Aplicativo.Core.Domain.Model;

public sealed class Divida
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Descricao { get; set; } = string.Empty;
    public int QuantidadeParcelas { get; set; }
    public decimal ValorParcela { get; set; }
    public DateOnly PrimeiroVencimento { get; set; }
    public decimal? ValorQuitacaoAntecipada { get; set; }
    public Guid CategoriaId { get; set; }
    public Categoria Categoria { get; set; } = null!;
    public Guid? FormaPagamentoId { get; set; }
    public FormaPagamento? FormaPagamento { get; set; }
}
