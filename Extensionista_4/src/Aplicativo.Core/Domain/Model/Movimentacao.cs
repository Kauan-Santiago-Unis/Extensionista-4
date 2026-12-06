using Aplicativo.Core.Domain.Enum;

namespace Aplicativo.Core.Domain.Model;

public sealed class Movimentacao
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Descricao { get; set; } = string.Empty;
    public TipoMovimentacao Tipo { get; set; }
    public decimal Valor { get; set; }
    public StatusLiquidacao Status { get; set; } = StatusLiquidacao.Pendente;
    public DateOnly DataLancamento { get; set; }
    public DateOnly? DataVencimento { get; set; }
    public DateOnly? DataLiquidacao { get; set; }
    public DateTime CriadoEmUtc { get; set; } = DateTime.UtcNow;
    public DateTime? AtualizadoEmUtc { get; set; }
    public string? ChaveComprovante { get; set; }
    public Guid? CategoriaId { get; set; }
    public Categoria? Categoria { get; set; }
    public Guid? FormaPagamentoId { get; set; }
    public FormaPagamento? FormaPagamento { get; set; }
    public Guid? DividaId { get; set; }
    public Divida? Divida { get; set; }
    public int? NumeroParcela { get; set; }
    public Guid? ViagemId { get; set; }
    public Viagem? Viagem { get; set; }
    public Guid? ManutencaoId { get; set; }
    public Manutencao? Manutencao { get; set; }
}
