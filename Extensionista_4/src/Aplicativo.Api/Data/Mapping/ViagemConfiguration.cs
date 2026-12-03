using Aplicativo.Core.Domain.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Aplicativo.Api.Data.Mapping;

public sealed class ViagemConfiguration : IEntityTypeConfiguration<Viagem>
{
    public void Configure(EntityTypeBuilder<Viagem> builder)
    {
        builder.ToTable("Viagem", table =>
        {
            table.HasCheckConstraint("CK_Viagem_HodometroInicial", "[HodometroInicialKm] >= 0");
            table.HasCheckConstraint("CK_Viagem_Encerramento",
                """
                ([Status] = 'EmAndamento' AND [FinalizadaEmUtc] IS NULL AND [HodometroFinalKm] IS NULL)
                OR ([Status] = 'Concluida' AND [FinalizadaEmUtc] IS NOT NULL AND [FinalizadaEmUtc] >= [IniciadaEmUtc]
                    AND [HodometroFinalKm] IS NOT NULL AND [HodometroFinalKm] > [HodometroInicialKm])
                """);
        });
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.Id, x.VeiculoId });
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        builder.HasIndex(x => x.VeiculoId).IsUnique().HasFilter("[Status] = 'EmAndamento'");
        builder.HasIndex(x => new { x.VeiculoId, x.IniciadaEmUtc });

        builder.HasOne(x => x.Veiculo)
            .WithMany()
            .HasForeignKey(x => x.VeiculoId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(x => x.Rota)
            .WithMany()
            .HasForeignKey(x => x.RotaId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(x => x.Motorista)
            .WithMany()
            .HasForeignKey(x => x.MotoristaId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
