using Aplicativo.Core.Domain.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Aplicativo.Api.Data.Mapping;

public sealed class CategoriaConfiguration : IEntityTypeConfiguration<Categoria>
{
    public void Configure(EntityTypeBuilder<Categoria> builder)
    {
        builder.ToTable("Categoria");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Titulo).HasMaxLength(120).IsRequired();
        builder.Property(x => x.Tipo).HasConversion<string>().HasMaxLength(20);
        builder.HasIndex(x => x.Titulo).IsUnique();
        builder.Property(x => x.CodigoSistema).HasMaxLength(40);
        builder.HasIndex(x => x.CodigoSistema).IsUnique();
    }
}
