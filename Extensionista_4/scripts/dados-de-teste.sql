/*
LogTrack | Carga de demonstração para SQL Server
No SSMS, selecione o banco DE TESTES já atualizado pelas migrations da API e execute
o arquivo inteiro. Alternativa: sqlcmd -S SERVIDOR -d BANCO_TESTE -E -b -f 65001 -i scripts/dados-de-teste.sql
As datas são relativas à primeira execução (horário de Brasília). A carga é atômica.
Reexecutar preserva as alterações feitas durante os testes. Para repetir do zero,
use outro banco de testes migrado. Nenhuma conta existente recebe permissões.

No app, entre com uma conta Google de testes autorizada e sincronize. As identidades
fictícias abaixo servem para administração e seleção de motoristas. Para testar SSO
e restrições por perfil, use contas Google reais de teste nos grupos correspondentes.
Para testar comprovantes, anexe uma imagem/PDF à movimentação "LT Teste - Coleta"
pelo app e sincronize com a API e o Blob Storage configurados. Para testar offline,
abra o app após sincronizar, desconecte, crie um lançamento e depois reconecte.
Campos nulos correspondem a estados válidos. Uma movimentação Pendente exige
DataLiquidacao NULL. Uma viagem EmAndamento exige FinalizadaEmUtc e
HodometroFinalKm NULL. ChaveComprovante só pode apontar a um arquivo existente
no armazenamento privado, então deve ser preenchida pelo fluxo de upload da API.
FotoUrl usa um endereço fictício e não representa uma foto acessível.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;
-- Opções exigidas pelos índices filtrados, inclusive em conexões via sqlcmd.
SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET ARITHABORT ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET NUMERIC_ROUNDABORT OFF;

IF DB_NAME() IN ('master','model','msdb','tempdb')
    THROW 50000, N'Selecione o banco de testes do LogTrack.', 1;
IF NOT EXISTS (SELECT 1 FROM dbo.__EFMigrationsHistory WHERE MigrationId = '20261207204455_AddVehiclePermissions')
    THROW 50001, N'Aplique as migrations do projeto antes da carga.', 1;

BEGIN TRY
    BEGIN TRANSACTION;
    DECLARE @lock int;
    EXEC @lock = sys.sp_getapplock @Resource = 'LogTrack.dados-de-teste.v1',
        @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 15000;
    IF @lock < 0 THROW 50002, N'Não foi possível reservar a carga de testes.', 1;

    -- A conta fictícia identifica esta carga. Todos os registros são confirmados juntos.
    IF EXISTS (SELECT 1 FROM dbo.Usuario WHERE GoogleSubject = 'logtrack-fixture-v1-motorista-a')
    BEGIN
        COMMIT;
        PRINT N'Carga já aplicada. Os dados e as edições dos testes foram preservados.';
        RETURN;
    END;

    DECLARE @agora datetime2 = SYSUTCDATETIME();
    DECLARE @hoje date = CONVERT(date, @agora AT TIME ZONE 'UTC' AT TIME ZONE 'E. South America Standard Time');
    DECLARE @anterior date = DATEADD(month,-1,@hoje), @ontem date = DATEADD(day,-1,@hoje);
    DECLARE @motoristas int = (SELECT Id FROM dbo.GrupoUsuario WHERE Nome = N'Operador/Motorista' AND Ativo = 1);
    DECLARE @administradores int = (SELECT Id FROM dbo.GrupoUsuario WHERE Nome = N'Administrador' AND Ativo = 1);
    DECLARE @gestores int = (SELECT Id FROM dbo.GrupoUsuario WHERE Nome = N'Gestor de Frota' AND Ativo = 1);
    DECLARE @financeiros int = (SELECT Id FROM dbo.GrupoUsuario WHERE Nome = N'Financeiro' AND Ativo = 1);
    DECLARE @catMan uniqueidentifier = (SELECT Id FROM dbo.Categoria WHERE CodigoSistema = 'MANUTENCAO' AND Tipo = 'Saida' AND Ativo = 1);
    IF @catMan IS NULL OR @administradores IS NULL OR @gestores IS NULL OR @financeiros IS NULL OR NOT EXISTS (
        SELECT 1 FROM dbo.GrupoUsuarioModulo gm JOIN dbo.Modulo m ON m.Id = gm.ModuloId
        WHERE gm.GrupoUsuarioId = @motoristas AND m.Codigo = 'VIAGENS' AND m.Ativo = 1)
        THROW 50003, N'Confira o grupo Operador/Motorista, o módulo VIAGENS e a categoria de manutenção provisionados pelas migrations.', 1;

    DECLARE @ana uniqueidentifier = NEWID(), @rui uniqueidentifier = NEWID();
    INSERT dbo.Usuario (Id, GoogleSubject, Email, Nome, FotoUrl, GrupoUsuarioId, Status, AcessoNegado, CriadoEmUtc, AtualizadoEmUtc, UltimoLoginEmUtc)
    SELECT id, CONCAT('logtrack-fixture-v1-', apelido), CONCAT(apelido,'@example.invalid'), nome,
        CONCAT('https://example.invalid/logtrack/',apelido,'.png'), grupo, situacao, negado, @agora, @agora, @agora
    FROM (VALUES
        (@ana, 'motorista-a', N'LT Teste - Ana', @motoristas, 'Ativo', 0),
        (@rui, 'motorista-b', N'LT Teste - Rui', @motoristas, 'Ativo', 0),
        (NEWID(), 'administrador', N'LT Teste - Administrador', @administradores, 'Ativo', 0),
        (NEWID(), 'gestor', N'LT Teste - Gestor de frota', @gestores, 'Ativo', 0),
        (NEWID(), 'financeiro', N'LT Teste - Financeiro', @financeiros, 'Ativo', 0),
        (NEWID(), 'aguardando', N'LT Teste - Aguardando aprovação', NULL, 'AguardandoAprovacao', 0),
        (NEWID(), 'inativo', N'LT Teste - Inativo', NULL, 'Inativo', 0),
        (NEWID(), 'negado', N'LT Teste - Acesso negado', NULL, 'AguardandoAprovacao', 1)
    ) u(id, apelido, nome, grupo, situacao, negado);

    DECLARE @frete uniqueidentifier = NEWID(), @servico uniqueidentifier = NEWID(), @pedagio uniqueidentifier = NEWID(), @equip uniqueidentifier = NEWID();
    INSERT dbo.Categoria (Id,Titulo,Tipo,Ativo) VALUES
        (@frete,N'LT Teste - Frete','Entrada',1), (@servico,N'LT Teste - Coleta','Entrada',1),
        (@pedagio,N'LT Teste - Pedágio','Saida',1), (@equip,N'LT Teste - Equipamento','Saida',1),
        (NEWID(),N'LT Teste - Receita antiga','Entrada',0), (NEWID(),N'LT Teste - Despesa antiga','Saida',0);
    DECLARE @pix uniqueidentifier = NEWID(), @boleto uniqueidentifier = NEWID();
    INSERT dbo.FormaPagamento (Id,Nome,Ativo) VALUES
        (@pix,N'LT Teste - Pix',1), (@boleto,N'LT Teste - Boleto',1), (NEWID(),N'LT Teste - Cartão antigo',0);

    DECLARE @v1 uniqueidentifier = NEWID(), @v2 uniqueidentifier = NEWID(), @v3 uniqueidentifier = NEWID();
    INSERT dbo.Veiculo (Id,Placa,Marca,Modelo,AnoFabricacao,CapacidadeToneladas,HodometroKm,Status) VALUES
        (@v1,'LTT-1A01','Fiat','Ducato',2022,1.50,12120,'Disponivel'),
        (@v2,'LTT-1A02','Iveco','Daily',2023,3.50,8500,'EmViagem'),
        (@v3,'LTT-1A03','Volvo','VM',2021,12.00,63000,'EmManutencao'),
        (NEWID(),'LTT-1A04','Ford','Cargo',2015,6.00,90000,'Inativo');
    DECLARE @r1 uniqueidentifier = NEWID(), @r2 uniqueidentifier = NEWID();
    INSERT dbo.Rota (Id,Origem,Destino,DistanciaEstimadaKm) VALUES
        (@r1,N'Paraguaçu/MG',N'Varginha/MG',38.00), (@r2,N'Varginha/MG',N'Lavras/MG',114.50);
    DECLARE @t1 uniqueidentifier = NEWID(), @t2 uniqueidentifier = NEWID(), @aberta uniqueidentifier = NEWID();
    INSERT dbo.Viagem (Id,VeiculoId,RotaId,MotoristaId,HodometroInicialKm,HodometroFinalKm,IniciadaEmUtc,FinalizadaEmUtc,Status) VALUES
        (@t1,@v1,@r2,@ana,12000,12120,DATEADD(day,-3,@agora),DATEADD(day,-2,@agora),'Concluida'),
        (@t2,@v2,@r1,@rui,8460,8500,DATEADD(day,-2,@agora),DATEADD(day,-1,@agora),'Concluida'),
        (@aberta,@v2,@r2,@rui,8500,NULL,DATEADD(minute,-10,@agora),NULL,'EmAndamento');
    INSERT dbo.Abastecimento (Id,VeiculoId,ViagemId,Combustivel,Quantidade,Valor,DataAbastecimento) VALUES
        (NEWID(),@v1,@t1,'Diesel',16.50,99.00,DATEADD(day,-2,@hoje)),
        (NEWID(),@v2,@t2,'Diesel',8.00,48.00,@ontem),
        (NEWID(),@v2,@aberta,'Diesel',20.00,120.00,@hoje),
        (NEWID(),@v3,NULL,'Diesel',50.00,300.00,@anterior);

    DECLARE @man1 uniqueidentifier = NEWID(), @man2 uniqueidentifier = NEWID();
    INSERT dbo.Manutencao (Id,VeiculoId,Descricao,DataManutencao,Valor,Status,StatusPagamento,DataVencimento,DataPagamento,FormaPagamentoId) VALUES
        (@man1,@v3,N'LT Teste - Revisão de freios',@hoje,480,'Pendente','Pendente',DATEADD(day,7,@hoje),NULL,@boleto),
        (@man2,@v1,N'LT Teste - Troca de óleo',@anterior,250,'Concluida','Liquidado',@anterior,@anterior,@pix);
    INSERT dbo.Movimentacao (Id,ManutencaoId,Descricao,Tipo,Valor,Status,DataLancamento,DataVencimento,DataLiquidacao,CategoriaId,FormaPagamentoId,CriadoEmUtc,AtualizadoEmUtc)
    SELECT NEWID(),Id,Descricao,'Saida',Valor,StatusPagamento,DataManutencao,DataVencimento,DataPagamento,@catMan,FormaPagamentoId,@agora,@agora
    FROM dbo.Manutencao WHERE Id IN (@man1,@man2);

    INSERT dbo.Movimentacao (Id,Descricao,Tipo,Valor,Status,DataLancamento,DataVencimento,DataLiquidacao,CategoriaId,FormaPagamentoId,ViagemId,CriadoEmUtc,AtualizadoEmUtc) VALUES
        (NEWID(),N'LT Teste - Frete entregue','Entrada',1800,'Liquidado',@hoje,@hoje,@hoje,@frete,@pix,@t1,@agora,@agora),
        (NEWID(),N'LT Teste - Coleta','Entrada',450,'Liquidado',@hoje,@hoje,@hoje,@servico,@pix,@t2,@agora,@agora),
        (NEWID(),N'LT Teste - Pedágio','Saida',85,'Liquidado',@hoje,@hoje,@hoje,@pedagio,@pix,@t1,@agora,@agora),
        (NEWID(),N'LT Teste - Frete a receber','Entrada',2100,'Pendente',@hoje,DATEADD(day,14,@hoje),NULL,@frete,@boleto,@aberta,@agora,@agora),
        (NEWID(),N'LT Teste - Despesa vencida','Saida',160,'Pendente',@ontem,@ontem,NULL,@equip,@boleto,NULL,@agora,@agora),
        (NEWID(),N'LT Teste - Coleta sem vencimento','Entrada',90,'Pendente',@hoje,NULL,NULL,@servico,NULL,NULL,@agora,@agora),
        (NEWID(),N'LT Teste - Frete anterior','Entrada',950,'Liquidado',@anterior,@anterior,@anterior,@frete,@pix,NULL,@agora,@agora);

    DECLARE @divida uniqueidentifier = NEWID();
    INSERT dbo.Divida (Id,Descricao,QuantidadeParcelas,ValorParcela,PrimeiroVencimento,ValorQuitacaoAntecipada,CategoriaId,FormaPagamentoId)
    VALUES (@divida,N'LT Teste - Financiamento',4,500,@hoje,1450,@equip,@boleto);
    INSERT dbo.Movimentacao (Id,Descricao,Tipo,Valor,Status,DataLancamento,DataVencimento,DataLiquidacao,CategoriaId,FormaPagamentoId,DividaId,NumeroParcela,CriadoEmUtc,AtualizadoEmUtc)
    SELECT NEWID(),CONCAT(N'LT Teste - Financiamento (',n,'/4)'),'Saida',500,
        CASE WHEN n=1 THEN 'Liquidado' ELSE 'Pendente' END,@hoje,DATEADD(month,n-1,@hoje),
        CASE WHEN n=1 THEN @hoje END,@equip,@boleto,@divida,n,@agora,@agora
    FROM (VALUES (1),(2),(3),(4)) p(n);

    COMMIT;
    SELECT @hoje AS DataReferencia, @aberta AS ViagemParaFechar, @man1 AS ManutencaoParaConcluir, @divida AS DividaParaTestarParcelas;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK;
    THROW;
END CATCH;
