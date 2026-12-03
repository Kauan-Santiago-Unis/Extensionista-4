using Aplicativo.Core.Domain.Enum;

namespace Aplicativo.Core.Domain.Model;

public sealed class Manutencao
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid VeiculoId { get; set; }
    public Veiculo Veiculo { get; set; } = null!;
    public string Descricao { get; set; } = string.Empty;
    public DateOnly DataManutencao { get; set; }
    public decimal Valor { get; set; }
    public StatusManutencao Status { get; set; } = StatusManutencao.Pendente;
    public StatusLiquidacao StatusPagamento { get; set; } = StatusLiquidacao.Pendente;
    public DateOnly? DataVencimento { get; set; }
    public DateOnly? DataPagamento { get; set; }
    public Guid? FormaPagamentoId { get; set; }
    public FormaPagamento? FormaPagamento { get; set; }
}
