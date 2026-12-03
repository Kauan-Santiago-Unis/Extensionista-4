# LogTrack — Extensionista 4

Aplicativo multiplataforma para controle financeiro e gerenciamento de frota logística. O projeto é desenvolvido como uma solução composta por aplicativo MAUI, API REST e contratos compartilhados.

## Objetivo

O LogTrack centraliza a operação da frota e o controle financeiro.

- veículos e informações da frota;
- viagens, rotas, hodômetro e manutenção;
- receitas, despesas, categorias e formas de pagamento;
- custos operacionais e indicadores financeiros;
- sincronização dos dados quando o dispositivo voltar a ter conexão.

## Stack tecnológica

- **Aplicativo:** C# com .NET MAUI 10.
- **API:** ASP.NET Core Web API 10.
- **Contratos compartilhados:** projeto `Aplicativo.Core`.
- **Banco central:** Microsoft SQL Server, acessado pela API com Entity Framework Core e migrations.
- **Banco local:** SQLite no aplicativo MAUI, usando `sqlite-net-pcl`.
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
    └── src/
        ├── Aplicativo.Api/
        ├── Aplicativo.Core/
        └── Aplicativo.Mobile/
```

### Aplicativo.Core

Contém os contratos compartilhados entre API e Mobile: entidades de domínio, enums, DTOs, commands, constantes e validações compartilháveis.

O Core não deve referenciar ASP.NET Core, Entity Framework Core, SQL Server, .NET MAUI ou APIs específicas de Android/iOS.

### Aplicativo.Api

Contém controllers, services, handlers, validação do Google, JWT, OpenAPI/Scalar, DbContext, mappings, repositories e migrations do SQL Server.

### Aplicativo.Mobile

Contém as telas, ViewModels, chamadas HTTP, autenticação, SecureStorage, armazenamento local SQLite e sincronização offline-first.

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

A API utiliza Entity Framework Core com SQL Server. A primeira autenticação executa a migration pendente e cria o grupo `Administrador` e o catálogo inicial de módulos. O usuário cujo e-mail estiver em `Bootstrap:AdminEmail` será aprovado somente quando estiver em `AguardandoAprovacao` e ainda não possuir grupo.

Para aplicar a migration manualmente:

```powershell
dotnet ef database update `
  --project ".\src\Aplicativo.Api\Aplicativo.Api.csproj" `
  --startup-project ".\src\Aplicativo.Api\Aplicativo.Api.csproj"
```

Após aplicar as migrations em um banco novo, execute o [script de catálogos financeiros padrão](scripts/CadastrarCatalogosFinanceirosPadrao.sql) no banco LogTrack. O script cadastra as categorias e formas de pagamento iniciais e pode ser repetido sem alterar os registros existentes.

O endpoint `GET /api/auth/me` retorna o status atual, o grupo atual e os módulos ativos. A API também possui a policy reutilizável `[RequireModule("FROTA")]`; a autorização consulta o banco, portanto alterações de grupo/módulo não ficam presas ao conteúdo de um JWT antigo.

## Executando no Visual Studio

1. Abra [Extensionista_4.slnx](Extensionista_4/Extensionista_4.slnx).
2. Selecione `FullStack - Android` para testar no Android ou `FullStack - Windows` para testar no Windows. Os dois perfis iniciam a API com IIS Express.
3. No Android, selecione seu emulador ou dispositivo como destino do Mobile. O perfil vem configurado com `Medium Phone API 36.0 SSD`. Se esse AVD não estiver disponível na sua máquina, escolha um destino Android instalado.
4. No Windows, use o destino `Windows Machine`.

Com o IIS Express, a documentação Scalar fica disponível em:

```text
https://localhost:44380/scalar/v1
```

Quando a API for executada pelo perfil de projeto, a URL HTTPS padrão é:

```text
https://localhost:7240/scalar/v1
```

## Verificação rápida

- API inicia sem erro de configuração de JWT.
- Scalar abre e lista os endpoints.
- Login Google funciona no Android.
- Login Google funciona no Windows.
- O JWT é salvo no `SecureStorage`.
- As migrations de autorização e de negócio estão aplicadas no SQL Server configurado.
- `/api/auth/me` retorna status, grupo e módulos atuais.
- O banco SQLite é criado na primeira utilização do `LocalDatabase`.
- Dados locais continuam acessíveis sem conexão.

## Testes automatizados

Execute na raiz do repositório, onde fica este README. A suíte `Aplicativo.DemoChecks` tem 95 verificações, incluindo persistência no SQLite, fila de sincronização, permissões e indicadores.

```powershell
dotnet run --project ".\Extensionista_4\tests\Aplicativo.DemoChecks\Aplicativo.DemoChecks.csproj"
```

## Estado atual

- **API** — endpoints, serviços e persistência para categorias, formas de pagamento, movimentações, dívidas, veículos, manutenções, rotas, viagens e abastecimentos. O esquema usa mappings do EF Core e migrations no SQL Server.
- **Aplicativo** — integração offline-first com SQLite e sincronização dos nove módulos. A demonstração e as contas autenticadas têm espaços de dados locais separados.
- **Administração** — aprovação de usuários, gestão de grupos e atribuição de módulos no app. A API valida as permissões. O app monta a navegação conforme os módulos disponíveis e abre diretamente em Viagens para o perfil de motorista.
- **Dashboard** — rentabilidade por viagem, custo por quilômetro, rota mais lucrativa e consumo médio calculados a partir dos dados locais, atualizados pela sincronização.
- **Autenticação** — login Google e JWT próprio do LogTrack. A configuração para iOS e Mac Catalyst segue pendente.

## Documentos relacionados

- [Regras de arquitetura para agentes e desenvolvedores](AGENTS.md)
- [Documentação da autenticação](Extensionista_4/AUTHENTICATION.md)
- [Documentação da autorização e RBAC](Extensionista_4/AUTHORIZATION.md)
- [Solução Visual Studio](Extensionista_4/Extensionista_4.slnx)
