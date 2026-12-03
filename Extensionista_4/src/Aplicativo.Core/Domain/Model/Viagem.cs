using Aplicativo.Core.Domain.Enum;
using Aplicativo.Core.Models;

namespace Aplicativo.Core.Domain.Model;

public sealed class Viagem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid VeiculoId { get; set; }
    public Veiculo Veiculo { get; set; } = null!;
    public Guid RotaId { get; set; }
    public Rota Rota { get; set; } = null!;
    public Guid MotoristaId { get; set; }
    public Usuario Motorista { get; set; } = null!;
    public int HodometroInicialKm { get; set; }
    public int? HodometroFinalKm { get; set; }
    public DateTime IniciadaEmUtc { get; set; }
    public DateTime? FinalizadaEmUtc { get; set; }
    public StatusViagem Status { get; set; } = StatusViagem.EmAndamento;
}
