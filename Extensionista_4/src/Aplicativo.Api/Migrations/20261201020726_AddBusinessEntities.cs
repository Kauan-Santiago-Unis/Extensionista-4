using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aplicativo.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddBusinessEntities : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Categoria",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Titulo = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    Tipo = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Ativo = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Categoria", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "FormaPagamento",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Nome = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    Ativo = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FormaPagamento", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Rota",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Origem = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Destino = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    DistanciaEstimadaKm = table.Column<decimal>(type: "decimal(12,3)", precision: 12, scale: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Rota", x => x.Id);
                    table.CheckConstraint("CK_Rota_Trajeto", "[Origem] <> [Destino] AND [DistanciaEstimadaKm] > 0");
                });

            migrationBuilder.CreateTable(
                name: "Veiculo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Placa = table.Column<string>(type: "varchar(8)", unicode: false, maxLength: 8, nullable: false),
                    Marca = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    Modelo = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    AnoFabricacao = table.Column<int>(type: "int", nullable: false),
                    CapacidadeToneladas = table.Column<decimal>(type: "decimal(12,3)", precision: 12, scale: 3, nullable: false),
                    HodometroKm = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Veiculo", x => x.Id);
                    table.CheckConstraint("CK_Veiculo_Capacidade", "[CapacidadeToneladas] > 0");
                    table.CheckConstraint("CK_Veiculo_Hodometro", "[HodometroKm] >= 0");
                    table.CheckConstraint("CK_Veiculo_Placa", "[Placa] COLLATE Latin1_General_100_BIN2 LIKE '[A-Z][A-Z][A-Z]-[0-9][0-9A-Z][0-9][0-9]'");
                });

            migrationBuilder.CreateTable(
                name: "Divida",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Descricao = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    QuantidadeParcelas = table.Column<int>(type: "int", nullable: false),
                    ValorParcela = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    PrimeiroVencimento = table.Column<DateOnly>(type: "date", nullable: false),
                    ValorQuitacaoAntecipada = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    CategoriaId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    FormaPagamentoId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Divida", x => x.Id);
                    table.CheckConstraint("CK_Divida_Parcelas", "[QuantidadeParcelas] BETWEEN 1 AND 360 AND [ValorParcela] > 0");
                    table.CheckConstraint("CK_Divida_QuitacaoAntecipada", "[ValorQuitacaoAntecipada] IS NULL OR [ValorQuitacaoAntecipada] > 0");
                    table.ForeignKey(
                        name: "FK_Divida_Categoria_CategoriaId",
                        column: x => x.CategoriaId,
                        principalTable: "Categoria",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Divida_FormaPagamento_FormaPagamentoId",
                        column: x => x.FormaPagamentoId,
                        principalTable: "FormaPagamento",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Manutencao",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    VeiculoId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Descricao = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    DataManutencao = table.Column<DateOnly>(type: "date", nullable: false),
                    Valor = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    StatusPagamento = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    DataVencimento = table.Column<DateOnly>(type: "date", nullable: true),
                    DataPagamento = table.Column<DateOnly>(type: "date", nullable: true),
                    FormaPagamentoId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Manutencao", x => x.Id);
                    table.CheckConstraint("CK_Manutencao_Pagamento", "([StatusPagamento] = 'Pendente' AND [DataPagamento] IS NULL) OR ([StatusPagamento] = 'Liquidado' AND [DataPagamento] IS NOT NULL)");
                    table.CheckConstraint("CK_Manutencao_Valor", "[Valor] > 0");
                    table.ForeignKey(
                        name: "FK_Manutencao_FormaPagamento_FormaPagamentoId",
                        column: x => x.FormaPagamentoId,
                        principalTable: "FormaPagamento",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Manutencao_Veiculo_VeiculoId",
                        column: x => x.VeiculoId,
                        principalTable: "Veiculo",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Viagem",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    VeiculoId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RotaId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    MotoristaId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    HodometroInicialKm = table.Column<int>(type: "int", nullable: false),
                    HodometroFinalKm = table.Column<int>(type: "int", nullable: true),
                    IniciadaEmUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    FinalizadaEmUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Viagem", x => x.Id);
                    table.UniqueConstraint("AK_Viagem_Id_VeiculoId", x => new { x.Id, x.VeiculoId });
                    table.CheckConstraint("CK_Viagem_Encerramento", "([Status] = 'EmAndamento' AND [FinalizadaEmUtc] IS NULL AND [HodometroFinalKm] IS NULL)\nOR ([Status] = 'Concluida' AND [FinalizadaEmUtc] IS NOT NULL AND [FinalizadaEmUtc] >= [IniciadaEmUtc]\n    AND [HodometroFinalKm] IS NOT NULL AND [HodometroFinalKm] > [HodometroInicialKm])");
                    table.CheckConstraint("CK_Viagem_HodometroInicial", "[HodometroInicialKm] >= 0");
                    table.ForeignKey(
                        name: "FK_Viagem_Rota_RotaId",
                        column: x => x.RotaId,
                        principalTable: "Rota",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Viagem_Usuario_MotoristaId",
                        column: x => x.MotoristaId,
                        principalTable: "Usuario",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Viagem_Veiculo_VeiculoId",
                        column: x => x.VeiculoId,
                        principalTable: "Veiculo",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Abastecimento",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    VeiculoId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ViagemId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Combustivel = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Quantidade = table.Column<decimal>(type: "decimal(12,3)", precision: 12, scale: 3, nullable: false),
                    Valor = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    DataAbastecimento = table.Column<DateOnly>(type: "date", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Abastecimento", x => x.Id);
                    table.CheckConstraint("CK_Abastecimento_QuantidadeValor", "[Quantidade] > 0 AND [Valor] > 0");
                    table.ForeignKey(
                        name: "FK_Abastecimento_Veiculo_VeiculoId",
                        column: x => x.VeiculoId,
                        principalTable: "Veiculo",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Abastecimento_Viagem_ViagemId_VeiculoId",
                        columns: x => new { x.ViagemId, x.VeiculoId },
                        principalTable: "Viagem",
                        principalColumns: new[] { "Id", "VeiculoId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Movimentacao",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Descricao = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    Tipo = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Valor = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    DataLancamento = table.Column<DateOnly>(type: "date", nullable: false),
                    DataVencimento = table.Column<DateOnly>(type: "date", nullable: true),
                    DataLiquidacao = table.Column<DateOnly>(type: "date", nullable: true),
                    CriadoEmUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    AtualizadoEmUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ChaveComprovante = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CategoriaId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    FormaPagamentoId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    DividaId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    NumeroParcela = table.Column<int>(type: "int", nullable: true),
                    ViagemId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Movimentacao", x => x.Id);
                    table.CheckConstraint("CK_Movimentacao_Liquidacao", "([Status] = 'Pendente' AND [DataLiquidacao] IS NULL) OR ([Status] = 'Liquidado' AND [DataLiquidacao] IS NOT NULL)");
                    table.CheckConstraint("CK_Movimentacao_NumeroParcela", "[NumeroParcela] IS NULL OR ([DividaId] IS NOT NULL AND [NumeroParcela] BETWEEN 1 AND 360)");
                    table.CheckConstraint("CK_Movimentacao_Valor", "[Valor] > 0");
                    table.ForeignKey(
                        name: "FK_Movimentacao_Categoria_CategoriaId",
                        column: x => x.CategoriaId,
                        principalTable: "Categoria",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Movimentacao_Divida_DividaId",
                        column: x => x.DividaId,
                        principalTable: "Divida",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Movimentacao_FormaPagamento_FormaPagamentoId",
                        column: x => x.FormaPagamentoId,
                        principalTable: "FormaPagamento",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Movimentacao_Viagem_ViagemId",
                        column: x => x.ViagemId,
                        principalTable: "Viagem",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Abastecimento_VeiculoId_DataAbastecimento",
                table: "Abastecimento",
                columns: new[] { "VeiculoId", "DataAbastecimento" });

            migrationBuilder.CreateIndex(
                name: "IX_Abastecimento_ViagemId_VeiculoId",
                table: "Abastecimento",
                columns: new[] { "ViagemId", "VeiculoId" });

            migrationBuilder.CreateIndex(
                name: "IX_Categoria_Titulo",
                table: "Categoria",
                column: "Titulo",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Divida_CategoriaId",
                table: "Divida",
                column: "CategoriaId");

            migrationBuilder.CreateIndex(
                name: "IX_Divida_FormaPagamentoId",
                table: "Divida",
                column: "FormaPagamentoId");

            migrationBuilder.CreateIndex(
                name: "IX_FormaPagamento_Nome",
                table: "FormaPagamento",
                column: "Nome",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Manutencao_FormaPagamentoId",
                table: "Manutencao",
                column: "FormaPagamentoId");

            migrationBuilder.CreateIndex(
                name: "IX_Manutencao_VeiculoId_DataManutencao",
                table: "Manutencao",
                columns: new[] { "VeiculoId", "DataManutencao" });

            migrationBuilder.CreateIndex(
                name: "IX_Movimentacao_CategoriaId",
                table: "Movimentacao",
                column: "CategoriaId");

            migrationBuilder.CreateIndex(
                name: "IX_Movimentacao_DataLancamento",
                table: "Movimentacao",
                column: "DataLancamento");

            migrationBuilder.CreateIndex(
                name: "IX_Movimentacao_DataLiquidacao",
                table: "Movimentacao",
                column: "DataLiquidacao");

            migrationBuilder.CreateIndex(
                name: "IX_Movimentacao_DividaId_NumeroParcela",
                table: "Movimentacao",
                columns: new[] { "DividaId", "NumeroParcela" },
                unique: true,
                filter: "[DividaId] IS NOT NULL AND [NumeroParcela] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Movimentacao_FormaPagamentoId",
                table: "Movimentacao",
                column: "FormaPagamentoId");

            migrationBuilder.CreateIndex(
                name: "IX_Movimentacao_Status_DataVencimento",
                table: "Movimentacao",
                columns: new[] { "Status", "DataVencimento" });

            migrationBuilder.CreateIndex(
                name: "IX_Movimentacao_ViagemId",
                table: "Movimentacao",
                column: "ViagemId");

            migrationBuilder.CreateIndex(
                name: "IX_Veiculo_Placa",
                table: "Veiculo",
                column: "Placa",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Viagem_MotoristaId",
                table: "Viagem",
                column: "MotoristaId");

            migrationBuilder.CreateIndex(
                name: "IX_Viagem_RotaId",
                table: "Viagem",
                column: "RotaId");

            migrationBuilder.CreateIndex(
                name: "IX_Viagem_VeiculoId",
                table: "Viagem",
                column: "VeiculoId",
                unique: true,
                filter: "[Status] = 'EmAndamento'");

            migrationBuilder.CreateIndex(
                name: "IX_Viagem_VeiculoId_IniciadaEmUtc",
                table: "Viagem",
                columns: new[] { "VeiculoId", "IniciadaEmUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Abastecimento");

            migrationBuilder.DropTable(
                name: "Manutencao");

            migrationBuilder.DropTable(
                name: "Movimentacao");

            migrationBuilder.DropTable(
                name: "Divida");

            migrationBuilder.DropTable(
                name: "Viagem");

            migrationBuilder.DropTable(
                name: "Categoria");

            migrationBuilder.DropTable(
                name: "FormaPagamento");

            migrationBuilder.DropTable(
                name: "Rota");

            migrationBuilder.DropTable(
                name: "Veiculo");
        }
    }
}
