using Aplicativo.Core.Domain.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Aplicativo.Api.Data.Mapping;

public sealed class ManutencaoConfiguration : IEntityTypeConfiguration<Manutencao>
{
    public void Configure(EntityTypeBuilder<Manutencao> builder)
    {
        builder.ToTable("Manutencao", table =>
        {
            table.HasCheckConstraint("CK_Manutencao_Valor", "[Valor] > 0");
            table.HasCheckConstraint("CK_Manutencao_Pagamento", "([StatusPagamento] = 'Pendente' AND [DataPagamento] IS NULL) OR ([StatusPagamento] = 'Liquidado' AND [DataPagamento] IS NOT NULL)");
        });
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Descricao).HasMaxLength(500).IsRequired();
        builder.Property(x => x.Valor).HasPrecision(18, 2);
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.StatusPagamento).HasConversion<string>().HasMaxLength(20);

        builder.HasIndex(x => new { x.VeiculoId, x.DataManutencao });

        builder.HasOne(x => x.Veiculo)
            .WithMany()
            .HasForeignKey(x => x.VeiculoId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(x => x.FormaPagamento)
            .WithMany()
            .HasForeignKey(x => x.FormaPagamentoId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
