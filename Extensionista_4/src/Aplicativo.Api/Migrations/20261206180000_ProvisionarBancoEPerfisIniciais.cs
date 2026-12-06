using Aplicativo.Api.Data.Context;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Aplicativo.Api.Migrations;

[DbContext(typeof(LogTrackDbContext))]
[Migration("20261206180000_ProvisionarBancoEPerfisIniciais")]
public sealed class ProvisionarBancoEPerfisIniciais : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DECLARE @Agora datetime2 = SYSUTCDATETIME();
            DECLARE @Modulos TABLE (
                Codigo nvarchar(80) COLLATE DATABASE_DEFAULT PRIMARY KEY,
                Nome nvarchar(120) NOT NULL,
                Descricao nvarchar(500) NOT NULL
            );
            INSERT INTO @Modulos (Codigo, Nome, Descricao)
            VALUES
                (N'DASHBOARD', N'Dashboard', N'Indicadores e visão geral'),
                (N'FROTA', N'Frota', N'Veículos e dados operacionais'),
                (N'MANUTENCAO', N'Manutenção', N'Manutenções da frota'),
                (N'VIAGENS', N'Viagens', N'Abertura e acompanhamento de viagens'),
                (N'ROTAS', N'Rotas', N'Rotas planejadas'),
                (N'FINANCEIRO', N'Financeiro', N'Receitas, despesas e indicadores financeiros'),
                (N'CATEGORIAS_FINANCEIRAS', N'Categorias financeiras', N'Categorias de lançamentos'),
                (N'FORMAS_PAGAMENTO', N'Formas de pagamento', N'Formas de pagamento cadastradas'),
                (N'USUARIOS', N'Usuários', N'Contas e aprovações de usuários'),
                (N'ADMINISTRACAO', N'Administração', N'Configurações administrativas');

            INSERT INTO dbo.Modulo (Codigo, Nome, Descricao, Ativo, CriadoEmUtc, AtualizadoEmUtc)
            SELECT padrao.Codigo, padrao.Nome, padrao.Descricao, 1, @Agora, @Agora
            FROM @Modulos AS padrao
            WHERE NOT EXISTS (
                SELECT 1 FROM dbo.Modulo AS atual WHERE atual.Codigo = padrao.Codigo
            );

            DECLARE @NovosGrupos TABLE (
                Id int PRIMARY KEY,
                Nome nvarchar(120) COLLATE DATABASE_DEFAULT NOT NULL
            );
            INSERT INTO dbo.GrupoUsuario (Nome, Descricao, Ativo, CriadoEmUtc, AtualizadoEmUtc)
            OUTPUT inserted.Id, inserted.Nome INTO @NovosGrupos (Id, Nome)
            SELECT padrao.Nome, padrao.Descricao, 1, @Agora, @Agora
            FROM (VALUES
                (N'Administrador', N'Grupo administrativo inicial do LogTrack'),
                (N'Gestor de Frota', N'Gestão de veículos, manutenção, rotas e viagens'),
                (N'Financeiro', N'Gestão financeira, categorias e formas de pagamento'),
                (N'Operador/Motorista', N'Abertura e acompanhamento de viagens')
            ) AS padrao (Nome, Descricao)
            WHERE NOT EXISTS (
                SELECT 1 FROM dbo.GrupoUsuario AS atual WHERE atual.Nome = padrao.Nome
            );

            -- Grupos existentes conservam as permissões editadas no aplicativo.
            INSERT INTO dbo.GrupoUsuarioModulo (GrupoUsuarioId, ModuloId)
            SELECT grupo.Id, modulo.Id
            FROM @NovosGrupos AS grupo
            JOIN (
                SELECT N'Administrador' AS Grupo, Codigo FROM @Modulos
                UNION ALL
                SELECT Grupo, Codigo FROM (VALUES
                    (N'Gestor de Frota', N'DASHBOARD'),
                    (N'Gestor de Frota', N'FROTA'),
                    (N'Gestor de Frota', N'MANUTENCAO'),
                    (N'Gestor de Frota', N'ROTAS'),
                    (N'Gestor de Frota', N'VIAGENS'),
                    (N'Financeiro', N'DASHBOARD'),
                    (N'Financeiro', N'FINANCEIRO'),
                    (N'Financeiro', N'CATEGORIAS_FINANCEIRAS'),
                    (N'Financeiro', N'FORMAS_PAGAMENTO'),
                    (N'Operador/Motorista', N'VIAGENS')
                ) AS padrao (Grupo, Codigo)
            ) AS acesso ON acesso.Grupo = grupo.Nome
            JOIN dbo.Modulo AS modulo ON modulo.Codigo = acesso.Codigo;

            -- A categoria Manutenção é provisionada pela migration de saídas de manutenção.
            INSERT INTO dbo.Categoria (Id, Titulo, Tipo, Ativo)
            SELECT NEWID(), padrao.Titulo, padrao.Tipo, 1
            FROM (VALUES
                (N'Frete', N'Entrada'),
                (N'Serviço', N'Entrada'),
                (N'Combustível', N'Saida'),
                (N'Pedágio', N'Saida'),
                (N'Salário', N'Saida'),
                (N'Financiamento', N'Saida')
            ) AS padrao (Titulo, Tipo)
            WHERE NOT EXISTS (
                SELECT 1 FROM dbo.Categoria AS atual WHERE atual.Titulo = padrao.Titulo
            );

            INSERT INTO dbo.FormaPagamento (Id, Nome, Ativo)
            SELECT NEWID(), padrao.Nome, 1
            FROM (VALUES
                (N'Boleto'), (N'Pix'), (N'Transferência TED'), (N'Cartão Corporativo')
            ) AS padrao (Nome)
            WHERE NOT EXISTS (
                SELECT 1 FROM dbo.FormaPagamento AS atual WHERE atual.Nome = padrao.Nome
            );
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Cadastros provisionados podem ter sido editados ou vinculados a usuários e lançamentos.
    }
}
