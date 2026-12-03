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
```

## Modelo

```mermaid
erDiagram
    GRUPO_USUARIO |o--o{ USUARIO : possui
    GRUPO_USUARIO ||--o{ GRUPO_USUARIO_MODULO : possui
    MODULO ||--o{ GRUPO_USUARIO_MODULO : compoe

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

    USUARIO {
        uniqueidentifier Id PK
        string GoogleSubject UK
        string Email
        string Nome
        string FotoUrl
        int GrupoUsuarioId FK
        string Status
        datetime CriadoEmUtc
        datetime AtualizadoEmUtc
        datetime UltimoLoginEmUtc
    }
```

Um `Usuario` pode pertencer a no máximo um grupo. `GrupoUsuarioId` é opcional para permitir aprovação posterior. Os grupos e módulos não são enums.

## Status do usuário

| Status | Comportamento |
|---|---|
| `AguardandoAprovacao` | Identidade Google validada, sem acesso a módulos de negócio; grupo normalmente nulo. |
| `Ativo` | Pode acessar os módulos ativos do seu grupo ativo. |
| `Inativo` | Login recusado com HTTP 403 e sem emissão de novo JWT. |

No fluxo normal, a API cadastra novos usuários como `AguardandoAprovacao` e atualiza os dados de perfil e o último login dos usuários existentes, identificados por `GoogleSubject`. A aprovação automática só ocorre nas condições do bootstrap abaixo.

## Bootstrap do primeiro administrador

Na pasta `Extensionista_4` que contém `Extensionista_4.slnx`, configure o e-mail por User Secrets.

```powershell
dotnet user-secrets set `
  "Bootstrap:AdminEmail" `
  "seu-email-google-de-administrador" `
  --project ".\src\Aplicativo.Api\Aplicativo.Api.csproj"
```

Durante o login, a API verifica as migrations pendentes e garante que o grupo `Administrador` tenha os módulos iniciais. Se o e-mail corresponder a `Bootstrap:AdminEmail`, o status estiver em `AguardandoAprovacao` e o usuário ainda estiver sem grupo, a API muda o status para `Ativo` e atribui o grupo `Administrador`.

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

## Administração no aplicativo

Com uma conta ativa e acesso ao módulo `ADMINISTRACAO`, abra **Perfil → Administração**.

- Em **Usuários → Editar acesso**, escolha o usuário, defina o status como **Ativo**, selecione um grupo e salve. A mesma tela permite alterar o grupo ou inativar a conta.
- Em **Grupos**, cadastre ou edite o grupo. Use **Módulos do grupo** para atribuir permissões e salve.
- Em **Módulos**, cadastre ou edite os módulos do catálogo, incluindo seu estado ativo ou inativo.

O aplicativo consulta `GET /api/auth/me` para atualizar o status, o grupo e os módulos disponíveis. Uma conta ativa com `VIAGENS` e sem acesso inicial ao dashboard ou à frota abre diretamente em **Viagens**, independentemente do nome do grupo. A API valida o acesso em cada endpoint protegido.

## Endpoints administrativos

Os endpoints abaixo exigem o módulo `ADMINISTRACAO`:

- `GET/POST /api/authorization/groups`
- `PUT /api/authorization/groups/{id}`
- `PUT /api/authorization/groups/{id}/modules`
- `GET/POST /api/authorization/modules`
- `PUT /api/authorization/modules/{id}`
- `GET /api/authorization/users`
- `PUT /api/authorization/users/{id}/access`

Desativação é feita pelo campo `Ativo`; não há exclusão física para não perder histórico e os relacionamentos usam `DeleteBehavior.Restrict`.

## Banco e migration

O modelo fica em `Aplicativo.Core/Models/AuthorizationModels.cs`. O `DbContext` e os mapeamentos Fluent ficam na API. A migration inicial está em `Aplicativo.Api/Migrations` e cria:

- `Usuario`;
- `GrupoUsuario`;
- `Modulo`;
- `GrupoUsuarioModulo`;
- chaves, índices únicos, FKs e chave composta da associação.

Para aplicar as migrations manualmente, execute o comando na pasta que contém `Extensionista_4.slnx`.

```powershell
dotnet ef database update `
  --project ".\src\Aplicativo.Api\Aplicativo.Api.csproj" `
  --startup-project ".\src\Aplicativo.Api\Aplicativo.Api.csproj"
```
