using Aplicativo.Core.Domain.Enum;

namespace Aplicativo.Core.Domain.Model;

public sealed class Abastecimento
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid VeiculoId { get; set; }
    public Veiculo Veiculo { get; set; } = null!;
    public Guid? ViagemId { get; set; }
    public Viagem? Viagem { get; set; }
    public TipoCombustivel Combustivel { get; set; }
    // Litros para combustível líquido e metros cúbicos para GNV.
    public decimal Quantidade { get; set; }
    public decimal Valor { get; set; }
    public DateOnly DataAbastecimento { get; set; }
}
