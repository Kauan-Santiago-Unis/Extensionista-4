-- Execute com o banco LogTrack selecionado no SSMS.
SET NOCOUNT ON;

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

DECLARE @Agora datetime2 = SYSUTCDATETIME();

INSERT INTO dbo.Modulo (Codigo, Nome, Descricao, Ativo, CriadoEmUtc, AtualizadoEmUtc)
SELECT c.Codigo, c.Nome, c.Descricao, 1, @Agora, @Agora
FROM @Catalogo AS c
WHERE NOT EXISTS (
    SELECT 1
    FROM dbo.Modulo AS m WITH (UPDLOCK, HOLDLOCK)
    WHERE m.Codigo = c.Codigo
);

SELECT @@ROWCOUNT AS ModulosInseridos;

SELECT m.Id, m.Codigo, m.Nome, m.Ativo
FROM dbo.Modulo AS m
JOIN @Catalogo AS c ON c.Codigo = m.Codigo
ORDER BY m.Codigo;
