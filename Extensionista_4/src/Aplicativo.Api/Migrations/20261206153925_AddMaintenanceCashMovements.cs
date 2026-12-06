using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aplicativo.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddMaintenanceCashMovements : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "ManutencaoId",
                table: "Movimentacao",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CodigoSistema",
                table: "Categoria",
                type: "nvarchar(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Movimentacao_ManutencaoId",
                table: "Movimentacao",
                column: "ManutencaoId",
                unique: true,
                filter: "[ManutencaoId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Categoria_CodigoSistema",
                table: "Categoria",
                column: "CodigoSistema",
                unique: true,
                filter: "[CodigoSistema] IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_Movimentacao_Manutencao_ManutencaoId",
                table: "Movimentacao",
                column: "ManutencaoId",
                principalTable: "Manutencao",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.Sql("""
                DECLARE @CategoriaId uniqueidentifier;
                DECLARE @Titulo nvarchar(120) = N'Manutenção';

                SELECT @CategoriaId = [Id]
                FROM [dbo].[Categoria]
                WHERE [Titulo] = @Titulo AND [Tipo] = N'Saida';

                IF @CategoriaId IS NULL AND EXISTS (
                    SELECT 1 FROM [dbo].[Categoria] WHERE [Titulo] = @Titulo
                )
                BEGIN
                    SET @Titulo = N'Manutenção da frota';
                    SELECT @CategoriaId = [Id]
                    FROM [dbo].[Categoria]
                    WHERE [Titulo] = @Titulo AND [Tipo] = N'Saida';
                END;

                IF @CategoriaId IS NULL
                BEGIN
                    SET @CategoriaId = NEWID();
                    INSERT INTO [dbo].[Categoria] ([Id], [Titulo], [Tipo], [Ativo])
                    VALUES (@CategoriaId, @Titulo, N'Saida', 1);
                END;

                UPDATE [dbo].[Categoria]
                SET [CodigoSistema] = N'MANUTENCAO'
                WHERE [Id] = @CategoriaId;

                INSERT INTO [dbo].[Movimentacao] (
                    [Id], [ManutencaoId], [Descricao], [Tipo], [Valor], [Status], [DataLancamento],
                    [DataVencimento], [DataLiquidacao], [CategoriaId], [FormaPagamentoId], [CriadoEmUtc]
                )
                SELECT NEWID(), m.[Id], m.[Descricao], N'Saida', m.[Valor], m.[StatusPagamento],
                    m.[DataManutencao], m.[DataVencimento], m.[DataPagamento],
                    @CategoriaId, m.[FormaPagamentoId], SYSUTCDATETIME()
                FROM [dbo].[Manutencao] AS m;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM [dbo].[Movimentacao] WHERE [ManutencaoId] IS NOT NULL;");

            migrationBuilder.DropForeignKey(
                name: "FK_Movimentacao_Manutencao_ManutencaoId",
                table: "Movimentacao");

            migrationBuilder.DropIndex(
                name: "IX_Movimentacao_ManutencaoId",
                table: "Movimentacao");

            migrationBuilder.DropIndex(
                name: "IX_Categoria_CodigoSistema",
                table: "Categoria");

            migrationBuilder.DropColumn(
                name: "ManutencaoId",
                table: "Movimentacao");

            migrationBuilder.DropColumn(
                name: "CodigoSistema",
                table: "Categoria");
        }
    }
}
