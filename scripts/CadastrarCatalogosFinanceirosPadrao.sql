-- Execute no banco LogTrack após aplicar as migrations.
SET NOCOUNT ON;
SET XACT_ABORT ON;

DECLARE @CategoriasInseridas int;
DECLARE @FormasInseridas int;

BEGIN TRY
    BEGIN TRANSACTION;

    INSERT INTO dbo.Categoria (Id, Titulo, Tipo, Ativo)
    SELECT NEWID(), padrao.Titulo, padrao.Tipo, 1
    FROM (VALUES
        (N'Frete', N'Entrada'),
        (N'Serviço', N'Entrada'),
        (N'Combustível', N'Saida'),
        (N'Pedágio', N'Saida'),
        (N'Salário', N'Saida'),
        (N'Manutenção', N'Saida'),
        (N'Financiamento', N'Saida')
    ) AS padrao (Titulo, Tipo)
    WHERE NOT EXISTS (
        SELECT 1
        FROM dbo.Categoria AS categoria WITH (UPDLOCK, HOLDLOCK)
        WHERE categoria.Titulo = padrao.Titulo
    );

    SET @CategoriasInseridas = @@ROWCOUNT;

    INSERT INTO dbo.FormaPagamento (Id, Nome, Ativo)
    SELECT NEWID(), padrao.Nome, 1
    FROM (VALUES
        (N'Boleto'),
        (N'Pix'),
        (N'Transferência TED'),
        (N'Cartão Corporativo')
    ) AS padrao (Nome)
    WHERE NOT EXISTS (
        SELECT 1
        FROM dbo.FormaPagamento AS forma WITH (UPDLOCK, HOLDLOCK)
        WHERE forma.Nome = padrao.Nome
    );

    SET @FormasInseridas = @@ROWCOUNT;

    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0
        ROLLBACK TRANSACTION;
    THROW;
END CATCH;

SELECT @CategoriasInseridas AS CategoriasInseridas, @FormasInseridas AS FormasPagamentoInseridas;
