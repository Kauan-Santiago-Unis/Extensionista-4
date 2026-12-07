using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aplicativo.Api.Migrations
{
    /// <inheritdoc />
    public partial class NegarSolicitacaoAcesso : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "AcessoNegado",
                table: "Usuario",
                type: "bit",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AcessoNegado",
                table: "Usuario");
        }
    }
}
