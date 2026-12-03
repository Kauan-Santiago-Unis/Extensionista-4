-- Execute no banco LogTrack depois de aplicar as migrations.
-- Para outro grupo, altere o nome e informe os códigos desejados abaixo.
SET NOCOUNT ON;
SET XACT_ABORT ON;

DECLARE @NomeGrupo nvarchar(120) = N'Administrador';
DECLARE @DescricaoGrupo nvarchar(500) = N'Grupo administrativo inicial do LogTrack';
DECLARE @Agora datetime2 = SYSUTCDATETIME();

DECLARE @Catalogo TABLE (
    Codigo nvarchar(80) COLLATE DATABASE_DEFAULT PRIMARY KEY,
    Nome nvarchar(120) NOT NULL,
    Descricao nvarchar(500) NOT NULL
);

INSERT INTO @Catalogo (Codigo, Nome, Descricao)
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

DECLARE @ModulosDoGrupo TABLE (Codigo nvarchar(80) COLLATE DATABASE_DEFAULT PRIMARY KEY);
-- Exemplo para um grupo Financeiro:
-- INSERT INTO @ModulosDoGrupo (Codigo)
-- VALUES (N'DASHBOARD'), (N'FINANCEIRO'), (N'CATEGORIAS_FINANCEIRAS'), (N'FORMAS_PAGAMENTO');

SET @NomeGrupo = TRIM(@NomeGrupo);

IF NULLIF(@NomeGrupo, N'') IS NULL
    THROW 50001, N'Informe o nome do grupo.', 1;

IF NOT EXISTS (SELECT 1 FROM @ModulosDoGrupo)
BEGIN
    IF @NomeGrupo <> N'Administrador'
        THROW 50002, N'Informe explicitamente os módulos do grupo em @ModulosDoGrupo.', 1;

    INSERT INTO @ModulosDoGrupo (Codigo)
    SELECT Codigo FROM @Catalogo;
END;

IF OBJECT_ID(N'dbo.GrupoUsuario', N'U') IS NULL
    OR OBJECT_ID(N'dbo.Modulo', N'U') IS NULL
    OR OBJECT_ID(N'dbo.GrupoUsuarioModulo', N'U') IS NULL
    THROW 50003, N'As tabelas de autorização do LogTrack precisam existir neste banco.', 1;

DECLARE @GrupoId int;

BEGIN TRY
    BEGIN TRANSACTION;

    SELECT @GrupoId = Id
    FROM dbo.GrupoUsuario WITH (UPDLOCK, HOLDLOCK)
    WHERE Nome = @NomeGrupo;

    IF @GrupoId IS NULL
    BEGIN
        INSERT INTO dbo.GrupoUsuario (Nome, Descricao, Ativo, CriadoEmUtc, AtualizadoEmUtc)
        VALUES (@NomeGrupo, @DescricaoGrupo, 1, @Agora, @Agora);

        SET @GrupoId = CONVERT(int, SCOPE_IDENTITY());
    END;

    INSERT INTO dbo.Modulo (Codigo, Nome, Descricao, Ativo, CriadoEmUtc, AtualizadoEmUtc)
    SELECT c.Codigo, c.Nome, c.Descricao, 1, @Agora, @Agora
    FROM @Catalogo AS c
    WHERE NOT EXISTS (
        SELECT 1 FROM dbo.Modulo AS m WITH (UPDLOCK, HOLDLOCK) WHERE m.Codigo = c.Codigo
    );

    IF EXISTS (
        SELECT 1
        FROM @ModulosDoGrupo AS g
        WHERE NOT EXISTS (SELECT 1 FROM dbo.Modulo AS m WHERE m.Codigo = g.Codigo)
    )
        THROW 50004, N'Há um código de módulo desconhecido em @ModulosDoGrupo.', 1;

    INSERT INTO dbo.GrupoUsuarioModulo (GrupoUsuarioId, ModuloId)
    SELECT @GrupoId, m.Id
    FROM @ModulosDoGrupo AS g
    JOIN dbo.Modulo AS m ON m.Codigo = g.Codigo
    WHERE NOT EXISTS (
        SELECT 1
        FROM dbo.GrupoUsuarioModulo AS gm WITH (UPDLOCK, HOLDLOCK)
        WHERE gm.GrupoUsuarioId = @GrupoId AND gm.ModuloId = m.Id
    );

    IF @@ROWCOUNT > 0
        UPDATE dbo.GrupoUsuario SET AtualizadoEmUtc = @Agora WHERE Id = @GrupoId;

    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0
        ROLLBACK TRANSACTION;
    THROW;
END CATCH;

SELECT Id, Nome, Descricao, Ativo
FROM dbo.GrupoUsuario
WHERE Id = @GrupoId;

SELECT m.Codigo, m.Nome, m.Ativo
FROM dbo.GrupoUsuarioModulo AS gm
JOIN dbo.Modulo AS m ON m.Id = gm.ModuloId
WHERE gm.GrupoUsuarioId = @GrupoId
ORDER BY m.Codigo;
