-- Execute com o banco LogTrack selecionado no SSMS.
-- Os módulos do catálogo devem estar cadastrados e ativos.
SET NOCOUNT ON;
SET XACT_ABORT ON;

DECLARE @Agora datetime2 = SYSUTCDATETIME();

DECLARE @Grupos TABLE (
    Nome nvarchar(120) COLLATE DATABASE_DEFAULT PRIMARY KEY,
    Descricao nvarchar(500) NOT NULL
);

INSERT INTO @Grupos (Nome, Descricao)
VALUES
    (N'Gestor de Frota', N'Gestão de veículos, manutenção, rotas e viagens'),
    (N'Financeiro', N'Gestão financeira, categorias e formas de pagamento'),
    (N'Operador/Motorista', N'Abertura e acompanhamento de viagens');

DECLARE @Acessos TABLE (
    Grupo nvarchar(120) COLLATE DATABASE_DEFAULT,
    Codigo nvarchar(80) COLLATE DATABASE_DEFAULT,
    PRIMARY KEY (Grupo, Codigo)
);

INSERT INTO @Acessos (Grupo, Codigo)
VALUES
    (N'Gestor de Frota', N'DASHBOARD'),
    (N'Gestor de Frota', N'FROTA'),
    (N'Gestor de Frota', N'MANUTENCAO'),
    (N'Gestor de Frota', N'ROTAS'),
    (N'Gestor de Frota', N'VIAGENS'),
    (N'Financeiro', N'DASHBOARD'),
    (N'Financeiro', N'FINANCEIRO'),
    (N'Financeiro', N'CATEGORIAS_FINANCEIRAS'),
    (N'Financeiro', N'FORMAS_PAGAMENTO'),
    (N'Operador/Motorista', N'VIAGENS');

DECLARE @GruposComNovosVinculos TABLE (Id int NOT NULL);

BEGIN TRY
    BEGIN TRANSACTION;

    IF EXISTS (
        SELECT 1
        FROM @Acessos AS a
        LEFT JOIN dbo.Modulo AS m WITH (HOLDLOCK) ON m.Codigo = a.Codigo
        WHERE m.Id IS NULL OR m.Ativo = 0
    )
        THROW 50001, N'Os módulos necessários devem existir e estar ativos. Confira o catálogo antes de cadastrar os grupos.', 1;

    INSERT INTO dbo.GrupoUsuario (Nome, Descricao, Ativo, CriadoEmUtc, AtualizadoEmUtc)
    SELECT g.Nome, g.Descricao, 1, @Agora, @Agora
    FROM @Grupos AS g
    WHERE NOT EXISTS (
        SELECT 1 FROM dbo.GrupoUsuario AS existente WITH (UPDLOCK, HOLDLOCK)
        WHERE existente.Nome = g.Nome
    );

    INSERT INTO dbo.GrupoUsuarioModulo (GrupoUsuarioId, ModuloId)
    OUTPUT inserted.GrupoUsuarioId INTO @GruposComNovosVinculos (Id)
    SELECT g.Id, m.Id
    FROM @Acessos AS a
    JOIN dbo.GrupoUsuario AS g ON g.Nome = a.Grupo
    JOIN dbo.Modulo AS m ON m.Codigo = a.Codigo
    WHERE NOT EXISTS (
        SELECT 1 FROM dbo.GrupoUsuarioModulo AS gm WITH (UPDLOCK, HOLDLOCK)
        WHERE gm.GrupoUsuarioId = g.Id AND gm.ModuloId = m.Id
    );

    UPDATE g SET AtualizadoEmUtc = @Agora
    FROM dbo.GrupoUsuario AS g
    WHERE EXISTS (SELECT 1 FROM @GruposComNovosVinculos AS atualizado WHERE atualizado.Id = g.Id);

    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0
        ROLLBACK TRANSACTION;
    THROW;
END CATCH;

SELECT g.Id AS GrupoId, g.Nome AS Grupo, g.Ativo AS GrupoAtivo,
       m.Codigo AS Modulo, m.Ativo AS ModuloAtivo
FROM dbo.GrupoUsuario AS g
JOIN @Grupos AS selecionado ON selecionado.Nome = g.Nome
JOIN dbo.GrupoUsuarioModulo AS gm ON gm.GrupoUsuarioId = g.Id
JOIN dbo.Modulo AS m ON m.Id = gm.ModuloId
ORDER BY g.Nome, m.Codigo;
