using Aplicativo.Core.Domain.Model;
using Aplicativo.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace Aplicativo.Api.Data.Context;

public sealed class LogTrackDbContext(DbContextOptions<LogTrackDbContext> options) : DbContext(options)
{
    public DbSet<Usuario> Usuarios => Set<Usuario>();
    public DbSet<GrupoUsuario> GruposUsuario => Set<GrupoUsuario>();
    public DbSet<Modulo> Modulos => Set<Modulo>();
    public DbSet<GrupoUsuarioModulo> GruposUsuarioModulos => Set<GrupoUsuarioModulo>();
    public DbSet<Permissao> Permissoes => Set<Permissao>();
    public DbSet<GrupoUsuarioPermissao> GruposUsuarioPermissoes => Set<GrupoUsuarioPermissao>();
    public DbSet<Categoria> Categorias => Set<Categoria>();
    public DbSet<FormaPagamento> FormasPagamento => Set<FormaPagamento>();
    public DbSet<Movimentacao> Movimentacoes => Set<Movimentacao>();
    public DbSet<Divida> Dividas => Set<Divida>();
    public DbSet<Veiculo> Veiculos => Set<Veiculo>();
    public DbSet<Manutencao> Manutencoes => Set<Manutencao>();
    public DbSet<Rota> Rotas => Set<Rota>();
    public DbSet<Viagem> Viagens => Set<Viagem>();
    public DbSet<Abastecimento> Abastecimentos => Set<Abastecimento>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(LogTrackDbContext).Assembly);
    }
}
