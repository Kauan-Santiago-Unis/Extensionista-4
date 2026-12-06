using Aplicativo.Core.Domain.Enum;

namespace Aplicativo.Core.Domain.Model;

public sealed class Categoria
{
    public const string CodigoManutencao = "MANUTENCAO";

    public Guid Id { get; set; } = Guid.NewGuid();
    public string Titulo { get; set; } = string.Empty;
    public TipoMovimentacao Tipo { get; set; }
    public bool Ativo { get; set; } = true;
    public string? CodigoSistema { get; set; }
}
