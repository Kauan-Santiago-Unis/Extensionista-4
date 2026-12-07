using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aplicativo.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddVehiclePermissions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Permissao",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Codigo = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Nome = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    Ativa = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Permissao", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "GrupoUsuarioPermissao",
                columns: table => new
                {
                    GrupoUsuarioId = table.Column<int>(type: "int", nullable: false),
                    PermissaoId = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GrupoUsuarioPermissao", x => new { x.GrupoUsuarioId, x.PermissaoId });
                    table.ForeignKey(
                        name: "FK_GrupoUsuarioPermissao_GrupoUsuario_GrupoUsuarioId",
                        column: x => x.GrupoUsuarioId,
                        principalTable: "GrupoUsuario",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_GrupoUsuarioPermissao_Permissao_PermissaoId",
                        column: x => x.PermissaoId,
                        principalTable: "Permissao",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_GrupoUsuarioPermissao_PermissaoId",
                table: "GrupoUsuarioPermissao",
                column: "PermissaoId");

            migrationBuilder.CreateIndex(
                name: "IX_Permissao_Codigo",
                table: "Permissao",
                column: "Codigo",
                unique: true);

            migrationBuilder.Sql("""
                INSERT INTO dbo.Permissao (Codigo, Nome, Ativa)
                SELECT seed.Codigo, seed.Nome, 1
                FROM (VALUES
                    (N'VEICULOS_LER', N'Consultar veículos'),
                    (N'VEICULOS_GERENCIAR', N'Criar e editar veículos')
                ) AS seed (Codigo, Nome)
                WHERE NOT EXISTS (SELECT 1 FROM dbo.Permissao p WHERE p.Codigo = seed.Codigo);

                -- Preserva leitura e escrita dos grupos que já receberam FROTA.
                INSERT INTO dbo.GrupoUsuarioPermissao (GrupoUsuarioId, PermissaoId)
                SELECT gm.GrupoUsuarioId, p.Id
                FROM dbo.GrupoUsuarioModulo gm
                JOIN dbo.GrupoUsuario g ON g.Id = gm.GrupoUsuarioId
                JOIN dbo.Modulo m ON m.Id = gm.ModuloId AND m.Codigo = N'FROTA'
                JOIN dbo.Permissao p ON p.Codigo IN (N'VEICULOS_LER', N'VEICULOS_GERENCIAR')
                WHERE (g.Nome <> N'Operador/Motorista' OR p.Codigo = N'VEICULOS_LER')
                  AND NOT EXISTS (SELECT 1 FROM dbo.GrupoUsuarioPermissao gp
                    WHERE gp.GrupoUsuarioId = gm.GrupoUsuarioId AND gp.PermissaoId = p.Id);

                -- O perfil inicial de Motorista ganha somente consulta.
                INSERT INTO dbo.GrupoUsuarioPermissao (GrupoUsuarioId, PermissaoId)
                SELECT g.Id, p.Id FROM dbo.GrupoUsuario g
                JOIN dbo.Permissao p ON p.Codigo = N'VEICULOS_LER'
                WHERE g.Nome = N'Operador/Motorista'
                  AND NOT EXISTS (SELECT 1 FROM dbo.GrupoUsuarioPermissao gp
                    WHERE gp.GrupoUsuarioId = g.Id AND gp.PermissaoId = p.Id);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "GrupoUsuarioPermissao");

            migrationBuilder.DropTable(
                name: "Permissao");
        }
    }
}
