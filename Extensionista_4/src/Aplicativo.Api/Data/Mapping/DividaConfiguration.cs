using Aplicativo.Core.Domain.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Aplicativo.Api.Data.Mapping;

public sealed class DividaConfiguration : IEntityTypeConfiguration<Divida>
{
    public void Configure(EntityTypeBuilder<Divida> builder)
    {
        builder.ToTable("Divida", table =>
        {
            table.HasCheckConstraint("CK_Divida_Parcelas", "[QuantidadeParcelas] BETWEEN 1 AND 360 AND [ValorParcela] > 0");
            table.HasCheckConstraint("CK_Divida_QuitacaoAntecipada", "[ValorQuitacaoAntecipada] IS NULL OR [ValorQuitacaoAntecipada] > 0");
        });
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Descricao).HasMaxLength(500).IsRequired();
        builder.Property(x => x.ValorParcela).HasPrecision(18, 2);
        builder.Property(x => x.ValorQuitacaoAntecipada).HasPrecision(18, 2);

        builder.HasOne(x => x.Categoria)
            .WithMany()
            .HasForeignKey(x => x.CategoriaId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(x => x.FormaPagamento)
            .WithMany()
            .HasForeignKey(x => x.FormaPagamentoId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
