using Aplicativo.Core.Domain.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Aplicativo.Api.Data.Mapping;

public sealed class AbastecimentoConfiguration : IEntityTypeConfiguration<Abastecimento>
{
    public void Configure(EntityTypeBuilder<Abastecimento> builder)
    {
        builder.ToTable("Abastecimento", table =>
        {
            table.HasCheckConstraint("CK_Abastecimento_QuantidadeValor", "[Quantidade] > 0 AND [Valor] > 0");
        });
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Combustivel).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.Quantidade).HasPrecision(12, 3);
        builder.Property(x => x.Valor).HasPrecision(18, 2);
        builder.HasIndex(x => new { x.VeiculoId, x.DataAbastecimento });

        builder.HasOne(x => x.Veiculo)
            .WithMany()
            .HasForeignKey(x => x.VeiculoId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(x => x.Viagem)
            .WithMany()
            .HasForeignKey(x => new { x.ViagemId, x.VeiculoId })
            .HasPrincipalKey(x => new { x.Id, x.VeiculoId })
            .OnDelete(DeleteBehavior.Restrict);
    }
}
