# Comprovantes no Azure Blob Storage

O Mobile guarda o arquivo em `FileSystem.AppDataDirectory` e enfileira o envio. A API recebe o arquivo com JWT e módulo `Financeiro`, identifica PDF/JPG/PNG pelo conteúdo, limita a 10 MB e grava no container privado `comprovantes`. O SQL Server guarda somente a chave do blob em `Movimentacao.ChaveComprovante`. Nenhuma credencial Azure entra no APK.

As chaves são criadas como `pdf/{movimentacaoId}/{sha256}.pdf` e `imagens/{movimentacaoId}/{sha256}.jpg|png`. As “pastas” são prefixos do Blob Storage. Repetir o envio do mesmo arquivo para a mesma movimentação produz a mesma chave.

## Configuração da API

- `BlobStorage__AccountName=logtrackimports`
- `BlobStorage__ContainerName=comprovantes`

Esses nomes já constam de `appsettings.json` e não são segredos. Na VM `LogTrack`, mantenha a identidade gerenciada atribuída ao sistema ativada e a função **Colaborador de Dados do Storage Blob** no escopo do container. O SDK usa `DefaultAzureCredential`; em desenvolvimento local, entre no Azure CLI/Visual Studio com uma conta que tenha a mesma função no container. Não configure account key nem connection string do Storage. Publique a API novamente após incorporar este código.

## Fluxo e verificação

1. No Mobile, anexe PDF/JPG/PNG em uma movimentação manual e salve sem conexão. O arquivo permanece no aparelho, com upload pendente.
2. Reconecte o aparelho. A fila confirma primeiro a movimentação e depois envia o arquivo por `PUT /api/movimentacoes/{id}/comprovante` (`multipart/form-data`, campo `arquivo`). Sucesso retorna `200` com a chave confirmada.
3. No Portal do Azure, confira `comprovantes/pdf/...` ou `comprovantes/imagens/...`. O blob não deve abrir anonimamente.
4. Um cliente autenticado com módulo Financeiro pode baixar por `GET /api/movimentacoes/{id}/comprovante`. Em outro aparelho, o botão **Ver comprovante** baixa o arquivo para cache local; daí em diante pode abri-lo offline.
5. Sem JWT ou sem o módulo Financeiro, os endpoints devem responder `401` ou `403`. Arquivo de tipo diferente ou maior que 10 MB deve ser rejeitado.

O campo `ChaveComprovante` já existe no banco; esta funcionalidade não precisa de migration. O container deve continuar privado. A publicação de API e APK é necessária para ativar o fluxo nos dispositivos.

## Estado da validação

Em 07/12/2026, o APK 1.4 no S24+ salvou o comprovante localmente e a movimentação `TESTE COMPROVANTE` chegou ao SQL Server. A primeira tentativa de upload retornou HTTP 500; o log do IIS identificou a ausência de `BlobStorage__AccountName` e `BlobStorage__ContainerName`. Depois de configurar os dois valores e reiniciar o pool, o envio autenticado do PNG retornou HTTP 200 e `Movimentacao.ChaveComprovante` passou a conter o prefixo `imagens/{id}/`. O APK 1.5 foi instalado sobre o anterior, preservando os dados locais. O botão **Tentar sincronizar agora** antecipou a tentativa da outbox e o aviso de pendência desapareceu no S24+. O download autenticado pela API retornou HTTP 200, `image/png` e o mesmo SHA-256 do arquivo original. O arquivo também pode ser aberto no aparelho.
