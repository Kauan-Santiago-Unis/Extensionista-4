using Aplicativo.Core.Domain.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Aplicativo.Api.Data.Mapping;

public sealed class RotaConfiguration : IEntityTypeConfiguration<Rota>
{
    public void Configure(EntityTypeBuilder<Rota> builder)
    {
        builder.ToTable("Rota", table =>
        {
            table.HasCheckConstraint("CK_Rota_Trajeto", "[Origem] <> [Destino] AND [DistanciaEstimadaKm] > 0");
        });
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Origem).HasMaxLength(200).IsRequired();
        builder.Property(x => x.Destino).HasMaxLength(200).IsRequired();
        builder.Property(x => x.DistanciaEstimadaKm).HasPrecision(12, 3);
    }
}
