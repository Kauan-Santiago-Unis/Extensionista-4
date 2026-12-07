using Aplicativo.Core.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Aplicativo.Api.Data.Mapping;

public sealed class PermissaoConfiguration : IEntityTypeConfiguration<Permissao>
{
    public void Configure(EntityTypeBuilder<Permissao> builder)
    {
        builder.ToTable("Permissao");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Codigo).HasMaxLength(100).IsRequired();
        builder.Property(x => x.Nome).HasMaxLength(150).IsRequired();
        builder.HasIndex(x => x.Codigo).IsUnique();
    }
}

public sealed class GrupoUsuarioPermissaoConfiguration : IEntityTypeConfiguration<GrupoUsuarioPermissao>
{
    public void Configure(EntityTypeBuilder<GrupoUsuarioPermissao> builder)
    {
        builder.ToTable("GrupoUsuarioPermissao");
        builder.HasKey(x => new { x.GrupoUsuarioId, x.PermissaoId });
        builder.HasOne(x => x.GrupoUsuario).WithMany(x => x.GrupoUsuarioPermissoes)
            .HasForeignKey(x => x.GrupoUsuarioId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(x => x.Permissao).WithMany(x => x.Grupos)
            .HasForeignKey(x => x.PermissaoId).OnDelete(DeleteBehavior.Restrict);
    }
}
