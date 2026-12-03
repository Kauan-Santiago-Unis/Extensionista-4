using Aplicativo.Core.Domain.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Aplicativo.Api.Data.Mapping;

public sealed class VeiculoConfiguration : IEntityTypeConfiguration<Veiculo>
{
    public void Configure(EntityTypeBuilder<Veiculo> builder)
    {
        builder.ToTable("Veiculo", table =>
        {
            table.HasCheckConstraint("CK_Veiculo_Placa", "[Placa] COLLATE Latin1_General_100_BIN2 LIKE '[A-Z][A-Z][A-Z]-[0-9][0-9A-Z][0-9][0-9]'");
            table.HasCheckConstraint("CK_Veiculo_Hodometro", "[HodometroKm] >= 0");
            table.HasCheckConstraint("CK_Veiculo_Capacidade", "[CapacidadeToneladas] > 0");
        });
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Placa).HasMaxLength(8).IsUnicode(false).IsRequired();
        builder.Property(x => x.Marca).HasMaxLength(120).IsRequired();
        builder.Property(x => x.Modelo).HasMaxLength(120).IsRequired();
        builder.Property(x => x.CapacidadeToneladas).HasPrecision(12, 3);
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);

        builder.HasIndex(x => x.Placa).IsUnique();
    }
}
