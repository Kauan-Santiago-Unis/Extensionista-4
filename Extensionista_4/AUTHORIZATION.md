# Autorização e RBAC do LogTrack

O Google responde apenas à pergunta “quem é essa pessoa?”. A API do LogTrack controla a situação cadastral, o grupo e os módulos autorizados.

```text
Google
  ↓ GoogleSubject
Usuario
  ↓ StatusUsuario
GrupoUsuario
  ↓ GrupoUsuarioModulo
Modulo (Codigo)
  ↓ GrupoUsuarioPermissao
Permissao (Codigo)
```

## Modelo

```mermaid
erDiagram
    GRUPO_USUARIO |o--o{ USUARIO : possui
    GRUPO_USUARIO ||--o{ GRUPO_USUARIO_MODULO : possui
    MODULO ||--o{ GRUPO_USUARIO_MODULO : compoe
    GRUPO_USUARIO ||--o{ GRUPO_USUARIO_PERMISSAO : concede
    PERMISSAO ||--o{ GRUPO_USUARIO_PERMISSAO : define

    GRUPO_USUARIO {
        int Id PK
        string Nome UK
        string Descricao
        bool Ativo
        datetime CriadoEmUtc
        datetime AtualizadoEmUtc
    }

    MODULO {
        int Id PK
        string Codigo UK
        string Nome
        string Descricao
        bool Ativo
        datetime CriadoEmUtc
        datetime AtualizadoEmUtc
    }

    GRUPO_USUARIO_MODULO {
        int GrupoUsuarioId PK,FK
        int ModuloId PK,FK
    }

    PERMISSAO {
        int Id PK
        string Codigo UK
        string Nome
        bool Ativa
    }

    GRUPO_USUARIO_PERMISSAO {
        int GrupoUsuarioId PK,FK
        int PermissaoId PK,FK
    }

    USUARIO {
        uniqueidentifier Id PK
        string GoogleSubject UK
        string Email
        string Nome
        string FotoUrl
        int GrupoUsuarioId FK
        string Status
        bool AcessoNegado
        datetime CriadoEmUtc
        datetime AtualizadoEmUtc
        datetime UltimoLoginEmUtc
    }
```

Um `Usuario` pode pertencer a no máximo um grupo. `GrupoUsuarioId` é opcional para permitir aprovação posterior. Os grupos e módulos não são enums.

`Permissao` e `GrupoUsuarioPermissao` modelam capacidades por ação, sem depender do nome do grupo. A migration `AddVehiclePermissions` cria `VEICULOS_LER` e `VEICULOS_GERENCIAR`, preserva ambas para grupos que já tinham `FROTA` e concede somente leitura ao grupo inicial `Operador/Motorista`. O módulo `FROTA` continua sendo um agrupamento da navegação; as operações de veículos consultam as permissões no banco.

## Status do usuário

| Status | Comportamento |
|---|---|
| `AguardandoAprovacao` | Identidade Google validada, sem acesso a módulos de negócio; grupo normalmente nulo. |
| `Ativo` | Pode acessar os módulos ativos do seu grupo ativo. |
| `Inativo` | Login recusado com HTTP 403 e sem emissão de novo JWT. |

No fluxo normal, a API cadastra novos usuários como `AguardandoAprovacao` e atualiza os dados de perfil e o último login dos usuários existentes, identificados por `GoogleSubject`. A aprovação automática só ocorre nas condições do bootstrap abaixo.

Uma solicitação já cadastrada pode ser **negada** por um administrador. `AcessoNegado` é uma decisão separada de `StatusUsuario`: ao negar, a API mantém a conta para registro, coloca o status em `AguardandoAprovacao`, retira o grupo e bloqueia imediatamente os módulos, inclusive para JWTs já emitidos. O login Google ainda identifica a pessoa e retorna uma sessão sem permissões, para que o aplicativo mostre “Pedido de acesso negado”. Uma nova tentativa de login não remove a negativa. Somente um administrador pode reabrir a solicitação; ela volta a aguardar aprovação, sem recuperar automaticamente o grupo ou os módulos anteriores.

## Bootstrap do primeiro administrador

Aplique as migrations conforme a seção [Banco e migration](#banco-e-migration). Na pasta `Extensionista_4` que contém `Extensionista_4.slnx`, configure o e-mail por User Secrets.

```powershell
dotnet user-secrets set `
  "Bootstrap:AdminEmail" `
  "seu-email-google-de-administrador" `
  --project ".\src\Aplicativo.Api\Aplicativo.Api.csproj"
```

Se o e-mail verificado corresponder a `Bootstrap:AdminEmail`, a conta estiver em `AguardandoAprovacao` e ainda estiver sem grupo, a API ativa a conta e atribui o grupo `Administrador`. O grupo e seu acesso ao módulo `ADMINISTRACAO` devem estar ativos. Os demais usuários aguardam aprovação e atribuição de grupo.

## Autorização por módulo

A API possui uma policy reutilizável:

```csharp
[Authorize]
[RequireModule("FROTA")]
public IActionResult GetFleet() => Ok();
```

O `ModuleAuthorizationHandler` consulta o banco a cada autorização e exige:

1. usuário autenticado;
2. status `Ativo`;
3. grupo existente e ativo;
4. módulo existente, ativo e associado ao grupo.

As permissões não são gravadas como fonte definitiva no JWT. O JWT contém identidade e informações básicas para a sessão, mas mudanças de grupo ou módulo passam a valer nas próximas autorizações sem depender da expiração do token.

Para veículos, `GET /api/veiculos` e `GET /api/veiculos/{id}` exigem `VEICULOS_LER`; `POST` e `PUT` exigem `VEICULOS_GERENCIAR`. O Motorista pode consultar veículos, mas a API retorna `403` para cadastro ou edição. `GET /api/auth/me` devolve os códigos de permissões ativas junto dos módulos, para o Mobile atualizar a navegação e os controles.

O envio (`PUT /api/movimentacoes/{id}/comprovante`) e a leitura (`GET /api/movimentacoes/{id}/comprovante`) exigem o módulo `FINANCEIRO`, como os demais endpoints de movimentações. A identidade gerenciada da VM autoriza a API no Azure Blob; ela não substitui a autorização do usuário no LogTrack. Consulte [Comprovantes no Azure](COMPROVANTES.md).

## Administração no aplicativo

Com uma conta ativa e acesso ao módulo `ADMINISTRACAO`, abra **Perfil → Administração**.

- Em **Usuários → Editar acesso**, escolha o usuário, defina o status como **Ativo**, selecione um grupo e salve. A mesma tela permite alterar o grupo ou inativar a conta.
- Em **Grupos**, cadastre ou edite o grupo. Use **Módulos do grupo** para navegação e **Permissões do grupo** para autorizar ações como consulta ou gerenciamento de veículos.
- Em **Módulos**, cadastre ou edite os módulos do catálogo, incluindo seu estado ativo ou inativo.

O aplicativo consulta `GET /api/auth/me` para atualizar o status, o grupo, os módulos e as permissões disponíveis. Uma conta ativa com `VIAGENS` e `VEICULOS_LER`, mas sem acesso ao dashboard, abre diretamente em **Viagens** e também pode consultar **Frota**, independentemente do nome do grupo. A API valida o acesso em cada endpoint protegido.

## Endpoints administrativos

Os endpoints abaixo exigem o módulo `ADMINISTRACAO`:

- `GET/POST /api/authorization/groups`
- `PUT /api/authorization/groups/{id}`
- `PUT /api/authorization/groups/{id}/modules`
- `PUT /api/authorization/groups/{id}/permissions`
- `GET /api/authorization/permissions`
- `GET/POST /api/authorization/modules`
- `PUT /api/authorization/modules/{id}`
- `GET /api/authorization/users`
- `PUT /api/authorization/users/{id}/access`

Desativação é feita pelo campo `Ativo`; não há exclusão física para não perder histórico e os relacionamentos usam `DeleteBehavior.Restrict`.

## Matriz de permissões

| Consulta na API | Administrador | Gestor de Frota | Financeiro | Operador/Motorista |
|---|---|---|---|---|
| `GET /api/authorization/users` | 200 | 403 | 403 | 403 |
| `GET /api/dashboard/logistica` | 200 | 200 | 403 | 403 |
| `GET /api/veiculos` | 200 | 200 | 403 | 200 |
| `POST/PUT /api/veiculos` | Permitido | Permitido | 403 | 403 |
| `GET /api/rotas`, `/api/manutencoes`, `/api/abastecimentos` | 200 | 200 | 403 | 403 |
| `GET /api/viagens` | 200, todas | 200, todas | 403 | 200, próprias |
| `GET /api/movimentacoes/viagens` | 200 | 403 | 200 | 403 |
| `GET /api/movimentacoes`, `/api/dividas`, `/api/categorias`, `/api/formas-pagamento` | 200 | 403 | 200 | 403 |

No ambiente de entrega, entre com uma conta Google de cada perfil. Use o JWT retornado pela API em `Authorization: Bearer`, confirme os módulos em `GET /api/auth/me` e rode as consultas da tabela no Scalar de um ambiente de teste ou por um cliente HTTP via HTTPS. Sem JWT, todas retornam `401`. Com JWT de uma conta pendente, retornam `403`. Use dois motoristas com viagens distintas para confirmar que cada um só obtém as próprias.

## Banco e migration

O modelo fica em `Aplicativo.Core/Models/AuthorizationModels.cs`. O `DbContext` e os mapeamentos Fluent ficam na API. A migration inicial está em `Aplicativo.Api/Migrations` e cria:

- `Usuario`;
- `GrupoUsuario`;
- `Modulo`;
- `GrupoUsuarioModulo`;
- chaves, índices únicos, FKs e chave composta da associação.

Para provisionar o esquema e os dados padrão, execute o comando na pasta que contém `Extensionista_4.slnx`, com a configuração do banco de destino. Para User Secrets de um ambiente local, selecione `Development`.

```powershell
dotnet tool restore
$env:ASPNETCORE_ENVIRONMENT = 'Development'
dotnet ef database update `
  --project ".\src\Aplicativo.Api\Aplicativo.Api.csproj" `
  --startup-project ".\src\Aplicativo.Api\Aplicativo.Api.csproj"
```

Em banco vazio, o resultado inclui quatro grupos, dez módulos, vinte vínculos de módulos, duas permissões de veículos, cinco vínculos de permissões, sete categorias e quatro formas de pagamento. A migration inicial insere os cadastros padrão ausentes e aplica a matriz a grupos criados durante o provisionamento. A migration `AddVehiclePermissions` atribui as novas permissões conforme os vínculos `FROTA` existentes e dá somente leitura ao grupo inicial de Motorista. Alterações posteriores nas permissões são editadas pela Administração.
