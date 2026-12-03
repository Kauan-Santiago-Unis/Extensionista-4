using Aplicativo.Core.Domain.Enum;

namespace Aplicativo.Core.Domain.Model;

public sealed class Veiculo
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Placa { get; set; } = string.Empty;
    public string Marca { get; set; } = string.Empty;
    public string Modelo { get; set; } = string.Empty;
    public int AnoFabricacao { get; set; }
    public decimal CapacidadeToneladas { get; set; }
    public int HodometroKm { get; set; }
    public StatusVeiculo Status { get; set; } = StatusVeiculo.Disponivel;
}
