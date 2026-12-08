# LogTrack — Extensionista 4

Aplicativo multiplataforma para controle financeiro e gerenciamento de frota logística. O projeto é desenvolvido como uma solução composta por aplicativo MAUI, API REST e contratos compartilhados.

## Objetivo

O LogTrack centraliza a operação da frota e o controle financeiro.

- Cadastro de veículos, rotas, viagens, abastecimentos e manutenção.
- Controle de receitas, despesas, dívidas, categorias e formas de pagamento.
- Indicadores de consumo, rentabilidade, custo por quilômetro e custo acumulado por rota.
- Operação offline com sincronização ao recuperar a conexão.
- Comprovantes PDF ou imagem, mantidos offline e enviados a um container privado do Azure Blob Storage após a reconexão.

## Fluxos disponíveis

| Perfil | Fluxo |
|---|---|
| Administrador | Aprova usuários, atribui grupos e configura módulos. |
| Gestor de Frota | Gerencia a frota e consulta indicadores de viagens, rankings e a rota de maior custo. Seu perfil padrão mantém o caixa bloqueado na API. |
| Financeiro | Consulta o caixa, acompanha as despesas de manutenção e vincula fretes ou despesas a viagens. A lista de viagens já sincronizada fica disponível offline. |
| Operador/Motorista | Abre e encerra as próprias viagens, registra o hodômetro, consulta veículos sem poder cadastrá-los ou editá-los e sincroniza as operações na reconexão. |

A API cria **uma saída de caixa por manutenção** e liquida essa mesma saída quando o pagamento é registrado. Reenvios usam o vínculo persistido para evitar duplicatas. Lançamentos manuais exigem categoria e forma de pagamento.

## Stack tecnológica

- **Aplicativo:** C# com .NET MAUI 10.
- **API:** ASP.NET Core Web API 10.
- **Contratos compartilhados:** projeto `Aplicativo.Core`.
- **Banco central:** Microsoft SQL Server, acessado pela API com Entity Framework Core e migrations.
- **Banco local:** SQLite no aplicativo MAUI, usando `sqlite-net-pcl`.
- **Arquivos:** Azure Blob Storage privado para comprovantes financeiros.
- **Autenticação:** Google OAuth 2.0/OpenID Connect e JWT próprio do LogTrack.
- **Documentação da API:** OpenAPI com Scalar.
- **Versionamento:** Git e GitHub.
- **Organização:** Trello.
- **Prototipação:** Figma.

## Estrutura da solução

```text
Extensionista_4/
├── AGENTS.md
├── README.md
└── Extensionista_4/
    ├── Extensionista_4.slnx
    ├── scripts/dados-de-teste.sql
    └── src/
        ├── Aplicativo.Api/
        ├── Aplicativo.Core/
        └── Aplicativo.Mobile/
```

### Aplicativo.Core

Contém os contratos compartilhados entre API e Mobile: entidades de domínio, enums, DTOs, commands, constantes e validações compartilháveis.

O Core não deve referenciar ASP.NET Core, Entity Framework Core, SQL Server, .NET MAUI ou APIs específicas de Android/iOS.

### Aplicativo.Api

Contém controllers, services, validação do Google, JWT, OpenAPI/Scalar, DbContext, mappings e migrations do SQL Server. A API recebe e entrega comprovantes do container privado usando a identidade gerenciada da VM.

### Aplicativo.Mobile

Contém as telas, chamadas HTTP, autenticação, SecureStorage, armazenamento local SQLite e sincronização offline-first.

## Arquitetura de autenticação

```text
Google
   ↓
Aplicativo.Mobile
   ↓ Google ID Token
Aplicativo.Api
   ↓ validação do token Google
JWT próprio do LogTrack
   ↓
SecureStorage do dispositivo
```

O Google confirma a identidade. A API é responsável por autorização, perfis e permissões do LogTrack.

O modelo de autorização persistido é composto por `Usuario`, `GrupoUsuario`, `Modulo` e `GrupoUsuarioModulo`. `StatusUsuario` representa somente a situação cadastral (`AguardandoAprovacao`, `Ativo` ou `Inativo`); ele não representa grupo ou permissão.

As ações de veículos usam permissões específicas (`VEICULOS_LER` e `VEICULOS_GERENCIAR`) vinculadas ao grupo, separadas dos módulos de navegação. A API exige a permissão adequada em cada endpoint; a Administração permite editar os vínculos por grupo.

### Android

O Android utiliza o Credential Manager com o Client ID Web como `serverClientId`. O Client ID Android deve estar associado ao pacote e ao SHA-1 do certificado de assinatura utilizado.

### Windows

O Windows utiliza o navegador padrão e o fluxo OAuth2 com PKCE e retorno loopback em `127.0.0.1`. É necessário um Client ID OAuth do tipo **Desktop app**.

O Client ID Desktop é público e fica no Mobile. O Client Secret não deve ser versionado; a solução definitiva deve fazer a troca do authorization code dentro da API, usando User Secrets ou variáveis de ambiente.

Enquanto o fluxo de desktop ainda realiza a troca do authorization code no aplicativo Windows, configure o segredo apenas na máquina de desenvolvimento. No PowerShell, execute:

```powershell
[Environment]::SetEnvironmentVariable(
  "LOGTRACK_GOOGLE_DESKTOP_CLIENT_SECRET",
  "SEU_CLIENT_SECRET_DESKTOP",
  "User"
)
```

Feche e reabra o Visual Studio depois disso. O `GoogleAuthService` lê essa variável somente no Windows; ela não deve ser adicionada ao Git, ao `.csproj` ou ao `appsettings.json`.

Para testar essa configuração, use o perfil `FullStack - Windows` com `Aplicativo.Api` em `IIS Express` e `Aplicativo.Mobile` em `Windows Machine`. Depois de selecionar **Continuar com Google**, o navegador deve concluir o OAuth2 e retornar ao LogTrack. Se aparecer `client_secret is missing`, reinicie o Visual Studio para que ele carregue a variável de ambiente.

### iOS e MacCatalyst

Esses alvos ainda precisam de configuração específica de Client ID, Bundle ID e retorno OAuth antes de serem considerados prontos para teste.

Mais detalhes estão em [AUTHENTICATION.md](Extensionista_4/AUTHENTICATION.md).

## Estratégia offline-first

O Mobile lê e grava os dados de negócio no SQLite. As operações feitas offline entram na fila local (outbox). Para contas autenticadas, o aplicativo processa a fila em segundo plano enquanto está aberto e há conexão. A API REST recebe as operações e acessa o SQL Server.

- O app sincroniza categorias, formas de pagamento, movimentações, dívidas, veículos, manutenções, rotas, viagens e abastecimentos.
- Falhas de rede mantêm as operações pendentes. O app retoma o envio e usa identificadores das operações para evitar duplicatas.
- Cada conta tem seus próprios dados locais. Os dados de demonstração ficam no dispositivo e são excluídos da sincronização.
- O Financeiro sincroniza o seletor de viagens por `GET /api/movimentacoes/viagens`. O app envia o ID da viagem junto com o lançamento quando a conexão retorna.
- O Gestor de Frota recebe os indicadores por `GET /api/dashboard/logistica`. O app guarda os relatórios por conta e período para consulta offline. A API calcula a rota de maior custo somando despesas e abastecimentos vinculados às viagens concluídas no período.
- Comprovantes de movimentações manuais ficam primeiro no diretório local da conta; a outbox envia PDFs e imagens após a movimentação ser confirmada. A API grava blobs em `pdf/{id}/` ou `imagens/{id}/` e permite baixar o arquivo autenticado em outro aparelho. Consulte [Comprovantes no Azure](Extensionista_4/COMPROVANTES.md).
- O JWT e a sessão ficam no `SecureStorage`.

### SQLite local

O banco local é criado como `logtrack.db3` em `FileSystem.AppDataDirectory`. A infraestrutura está em:

```text
Aplicativo.Mobile/Data/Local/
├── LocalDatabase.cs
├── LocalDatabaseMetadata.cs
└── PendingSyncOperation.cs
```

Para criar uma tabela local, use a conexão por meio do serviço `LocalDatabase`:

```csharp
var connection = await localDatabase.GetConnectionAsync();
await connection.CreateTableAsync<SeuModeloLocal>();
await connection.InsertAsync(entidade);
```

Modelos exclusivos do SQLite devem permanecer no Mobile, e não no `Aplicativo.Core`.

## Pré-requisitos

- Visual Studio com workload **.NET Multi-platform App UI development**.
- .NET SDK 10.
- Android SDK e um emulador ou dispositivo Android.
- Windows 10/11 para executar o alvo Windows.
- SQL Server para a persistência central da API.
- Conta/projeto configurado no Google Cloud para os Client IDs OAuth.

## Configuração local da API

Configure a conexão com o SQL Server e os demais valores sensíveis em User Secrets para desenvolvimento. Na hospedagem, configure `ConnectionStrings__DefaultConnection` e `Jwt__Key` no ambiente da API. A aplicação exige uma conexão explícita e o Mobile usa apenas a URL da API.

Para comprovantes, `BlobStorage:AccountName` e `BlobStorage:ContainerName` identificam a conta e o container privados. São valores públicos de configuração; o acesso usa a identidade gerenciada da VM, sem chave de Storage no servidor ou no APK. Veja [COMPROVANTES.md](Extensionista_4/COMPROVANTES.md) antes de publicar a API.

Execute os comandos na pasta `Extensionista_4` que contém o arquivo `Extensionista_4.slnx`.

```powershell
dotnet user-secrets set `
  "Google:AllowedClientIds:0" `
  "SEU_CLIENT_ID_WEB.apps.googleusercontent.com" `
  --project ".\src\Aplicativo.Api\Aplicativo.Api.csproj"

dotnet user-secrets set `
  "Google:AllowedClientIds:1" `
  "SEU_CLIENT_ID_DESKTOP.apps.googleusercontent.com" `
  --project ".\src\Aplicativo.Api\Aplicativo.Api.csproj"

dotnet user-secrets set `
  "Jwt:Key" `
  "SUA_CHAVE_LOCAL_COM_PELO_MENOS_32_BYTES" `
  --project ".\src\Aplicativo.Api\Aplicativo.Api.csproj"

dotnet user-secrets set `
  "Bootstrap:AdminEmail" `
  "seu-email-google-de-administrador" `
  --project ".\src\Aplicativo.Api\Aplicativo.Api.csproj"

dotnet user-secrets set `
  "ConnectionStrings:DefaultConnection" `
  "SUA_CONNECTION_STRING_DO_SQL_SERVER" `
  --project ".\src\Aplicativo.Api\Aplicativo.Api.csproj"
```

Use uma chave JWT aleatória com pelo menos 32 bytes em UTF-8. Informe o servidor e o banco na string de conexão. Use diretamente o formato `Server=...;Database=...;...`, com a autenticação e a criptografia do ambiente. Não versionar Client Secrets, chaves JWT, senhas ou connection strings reais.

### Banco e autorização

Aplique as migrations antes de iniciar a API. Em um banco novo, o comando cria o esquema, os quatro grupos padrão com seus módulos e os catálogos financeiros. Em um banco existente, a migration preserva os cadastros e os vínculos de permissões já configurados.

```powershell
dotnet tool restore
$env:ASPNETCORE_ENVIRONMENT = 'Development'
dotnet ef database update `
  --project ".\src\Aplicativo.Api\Aplicativo.Api.csproj" `
  --startup-project ".\src\Aplicativo.Api\Aplicativo.Api.csproj"
```

Para executar em outro ambiente, use a conexão e a configuração desse ambiente. Repetir o comando na mesma versão mantém os dados e as permissões.

### Dados para testar o aplicativo

Após aplicar as migrations, selecione um banco de testes no SSMS e execute [dados-de-teste.sql](Extensionista_4/scripts/dados-de-teste.sql). O script cria usuários fictícios, veículos, rotas, viagens, abastecimentos, manutenções, categorias, formas de pagamento, movimentações e parcelas. Uma segunda execução preserva os dados existentes.

Entre com uma conta Google real autorizada para testar o login. Para testar comprovantes, anexe um arquivo pelo aplicativo e sincronize, pois a chave no banco precisa corresponder ao arquivo enviado à API. O script informa os vínculos e as datas utilizados na carga.

Em banco novo, entre com o e-mail Google configurado em `Bootstrap:AdminEmail` para ativar o primeiro administrador. As demais contas devem entrar uma vez e aguardar aprovação e atribuição de grupo no app ou pela API administrativa. Consulte a [matriz de permissões e o roteiro de validação](Extensionista_4/AUTHORIZATION.md#matriz-de-permissões).

O endpoint `GET /api/auth/me` retorna o status atual, o grupo atual e os módulos ativos. A API também possui a policy reutilizável `[RequireModule("FROTA")]`; a autorização consulta o banco, portanto alterações de grupo/módulo não ficam presas ao conteúdo de um JWT antigo.

## Executando no Visual Studio

1. Abra [Extensionista_4.slnx](Extensionista_4/Extensionista_4.slnx).
2. Selecione `FullStack - Android` para testar no emulador Android ou `FullStack - Windows` para testar no Windows. Os perfis podem iniciar a API local com IIS Express, mas o Android está configurado para acessar `https://logtrackapi.duckdns.org`.
3. No Android, use o AVD `Medium Phone API 36.0 SSD` ou outro emulador instalado. Para testar código novo da API, publique-o no servidor ou altere conscientemente a URL do Mobile para um ambiente de testes acessível pelo dispositivo.
4. No Windows, use o destino `Windows Machine`.

Com o IIS Express, a documentação Scalar fica disponível em:

```text
https://localhost:44380/scalar/v1
```

Quando a API for executada pelo perfil de projeto, a URL HTTPS padrão é:

```text
https://localhost:7240/scalar/v1
```

## Roteiro de homologação

1. Aplique as migrations, abra o Scalar e confira o grupo e os módulos retornados por `GET /api/auth/me` com um usuário autenticado.
2. No perfil Financeiro, sincronize o catálogo de viagens. Desligue a rede, registre um frete com viagem, categoria e forma de pagamento e confira o status de sincronização. Religue a rede e confirme que a API recebeu um único lançamento com o vínculo correto.
3. No perfil Gestor de Frota, consulte um período com viagens concluídas. Confira o valor da rota de maior custo no dashboard e confirme que a API retorna `403` em `GET /api/movimentacoes` para esse perfil.
4. Registre e pague uma manutenção. Confira no Financeiro que a mesma saída passou de pendente para liquidada. Repita a sincronização e confirme que a saída continua única.
5. Anexe um PDF e uma imagem a movimentações manuais distintas, primeiro offline. Após a reconexão, confirme que cada arquivo está no prefixo correspondente do container, que a API permite o download ao Financeiro e o nega ao Gestor de Frota. Repita o envio para verificar a chave estável.

## Testes automatizados

Execute na raiz do repositório. A suíte `Aplicativo.DemoChecks` verifica SQLite, fila de comprovantes, formatação de placas, seletor offline, permissões e indicadores por período.

```powershell
dotnet run --project ".\Extensionista_4\tests\Aplicativo.DemoChecks\Aplicativo.DemoChecks.csproj"
```

## Estado da validação

- **API:** migrations verificadas em bancos de teste e permissões dos quatro perfis conferidas via HTTPS. A validação do login Google na API usou uma conta real com os perfis atribuídos temporariamente.
- **Android:** frete offline com viagem vinculada, sincronização sem duplicata e dashboard do Gestor com caixa bloqueado verificados no emulador, com sessões de teste e SQL Server isolado.
- **Android físico:** o APK assinado foi instalado no S24+ e o login Google real funcionou. O uso geral foi conferido no aparelho. O fluxo de comprovantes foi validado em seguida com a API e o APK atualizados, conforme [COMPROVANTES.md](Extensionista_4/COMPROVANTES.md).
- **iOS e Mac Catalyst:** ainda precisam de configuração OAuth e teste nessas plataformas.

## Documentos relacionados

- [Regras de arquitetura para agentes e desenvolvedores](AGENTS.md)
- [Documentação da autenticação](Extensionista_4/AUTHENTICATION.md)
- [Documentação da autorização e RBAC](Extensionista_4/AUTHORIZATION.md)
- [Comprovantes e configuração do Azure Blob](Extensionista_4/COMPROVANTES.md)
- [Dados de teste SQL](Extensionista_4/scripts/dados-de-teste.sql)
- [Arquivos da marca](Extensionista_4/branding/README.md)
- [Solução Visual Studio](Extensionista_4/Extensionista_4.slnx)
