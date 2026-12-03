namespace Aplicativo.Core.Domain.Model;

public sealed class Rota
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Origem { get; set; } = string.Empty;
    public string Destino { get; set; } = string.Empty;
    public decimal DistanciaEstimadaKm { get; set; }
}
