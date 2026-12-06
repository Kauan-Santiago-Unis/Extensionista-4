using Aplicativo.Core.Domain.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Aplicativo.Api.Data.Mapping;

public sealed class MovimentacaoConfiguration : IEntityTypeConfiguration<Movimentacao>
{
    public void Configure(EntityTypeBuilder<Movimentacao> builder)
    {
        builder.ToTable("Movimentacao", table =>
        {
            table.HasCheckConstraint("CK_Movimentacao_Valor", "[Valor] > 0");
            table.HasCheckConstraint("CK_Movimentacao_Liquidacao", "([Status] = 'Pendente' AND [DataLiquidacao] IS NULL) OR ([Status] = 'Liquidado' AND [DataLiquidacao] IS NOT NULL)");
            table.HasCheckConstraint("CK_Movimentacao_NumeroParcela", "[NumeroParcela] IS NULL OR ([DividaId] IS NOT NULL AND [NumeroParcela] BETWEEN 1 AND 360)");
        });
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Descricao).HasMaxLength(500).IsRequired();
        builder.Property(x => x.Tipo).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.Valor).HasPrecision(18, 2);
        builder.Property(x => x.ChaveComprovante).HasMaxLength(500);

        builder.HasIndex(x => x.DataLancamento);
        builder.HasIndex(x => new { x.Status, x.DataVencimento });
        builder.HasIndex(x => x.DataLiquidacao);
        builder.HasIndex(x => new { x.DividaId, x.NumeroParcela })
            .IsUnique()
            .HasFilter("[DividaId] IS NOT NULL AND [NumeroParcela] IS NOT NULL");

        builder.HasOne(x => x.Categoria)
            .WithMany()
            .HasForeignKey(x => x.CategoriaId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(x => x.FormaPagamento)
            .WithMany()
            .HasForeignKey(x => x.FormaPagamentoId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(x => x.Divida)
            .WithMany()
            .HasForeignKey(x => x.DividaId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(x => x.Viagem)
            .WithMany()
            .HasForeignKey(x => x.ViagemId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(x => x.Manutencao)
            .WithOne()
            .HasForeignKey<Movimentacao>(x => x.ManutencaoId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
