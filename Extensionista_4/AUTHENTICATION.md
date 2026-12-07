# Google SSO — OAuth2/OIDC

O Android usa Credential Manager + Sign in with Google. O Windows usa o navegador com OAuth2/PKCE e retorno loopback em `127.0.0.1`. iOS e MacCatalyst mantêm o fluxo OAuth2 com PKCE via `WebAuthenticator`. Em todos os casos, a API valida o `id_token` e o `nonce` antes de emitir o JWT do aplicativo.

```text
Android -> Credential Manager / Google Play Services
        <- id_token + nonce
Windows -> Google (navegador + PKCE + loopback)
        <- id_token + nonce
iOS/MacCatalyst -> Google (WebAuthenticator + PKCE)
        <- id_token + nonce
MAUI -> POST /api/auth/google
API  -> valida assinatura, issuer, audience, email_verified e nonce
     <- JWT próprio da aplicação
MAUI -> SecureStorage (sessão)
```

## 1. Criar as credenciais no Google Cloud

1. Crie ou selecione um projeto no [Google Cloud Console](https://console.cloud.google.com/).
2. Configure a tela de consentimento OAuth.
3. Crie um OAuth Client ID do tipo **Web application** para a API. Esse será o `serverClientId` do Credential Manager e a audiência do ID token.
4. Crie um OAuth Client ID do tipo Android, associado ao `ApplicationId` e ao SHA-1 da assinatura debug.
5. Para iOS/MacCatalyst, crie também um Client ID da plataforma, se for testar essas plataformas.
6. Copie o Client ID Web para `GoogleServerClientId` em `src/Aplicativo.Mobile/GoogleAuthService.cs`.
7. Coloque o Client ID Web e o Client ID Desktop em `Google:AllowedClientIds` na API. Adicione o Client ID iOS apenas se a plataforma correspondente também for usada.

O aplicativo mobile não deve versionar `client_secret`. No Android, o Credential Manager não usa callback customizado nem `WebAuthenticator`.

No Windows, durante o fluxo provisório de desktop, crie um OAuth Client ID do tipo **Desktop app**. O Client ID pode permanecer no código, mas o segredo é lido somente da variável de ambiente local `LOGTRACK_GOOGLE_DESKTOP_CLIENT_SECRET`. Configure-a no PowerShell com:

```powershell
[Environment]::SetEnvironmentVariable(
  "LOGTRACK_GOOGLE_DESKTOP_CLIENT_SECRET",
  "SEU_CLIENT_SECRET_DESKTOP",
  "User"
)
```

Depois, reinicie o Visual Studio. Não coloque esse valor no `GoogleAuthService.cs` nem no repositório.

Essa variável é necessária apenas para o login Windows. O Android continua usando o Credential Manager e não utiliza esse segredo.

## 2. Configurar a API sem commitar segredo

Na pasta que contém `Extensionista_4.slnx`, use os comandos abaixo. O projeto da API já tem um `UserSecretsId`.

```powershell
dotnet user-secrets set "Google:AllowedClientIds:0" "SEU_CLIENT_ID_WEB.apps.googleusercontent.com" --project ".\src\Aplicativo.Api\Aplicativo.Api.csproj"
dotnet user-secrets set "Google:AllowedClientIds:1" "SEU_CLIENT_ID_DESKTOP.apps.googleusercontent.com" --project ".\src\Aplicativo.Api\Aplicativo.Api.csproj"
dotnet user-secrets set "Jwt:Key" "SUA_CHAVE_LOCAL_COM_PELO_MENOS_32_BYTES" --project ".\src\Aplicativo.Api\Aplicativo.Api.csproj"
dotnet user-secrets set "Bootstrap:AdminEmail" "seu-email-google-de-administrador" --project ".\src\Aplicativo.Api\Aplicativo.Api.csproj"
dotnet user-secrets set "ConnectionStrings:DefaultConnection" "SUA_CONNECTION_STRING_DO_SQL_SERVER" --project ".\src\Aplicativo.Api\Aplicativo.Api.csproj"
```

Use uma chave JWT aleatória com pelo menos 32 bytes em UTF-8. Na hospedagem, injete a chave e a conexão com o SQL Server pelo gerenciador de segredos ou pelas variáveis `Jwt__Key` e `ConnectionStrings__DefaultConnection`. Configure audiências adicionais apenas para as plataformas em uso.

## 3. Executar localmente no Visual Studio

Abra `Extensionista_4.slnx` e selecione `FullStack - Android` ou `FullStack - Windows`. Ambos iniciam a API com IIS Express. Use `Windows Machine` para Windows e escolha um emulador ou dispositivo disponível para Android. Confirme a configuração da API pela inicialização e pela abertura do Scalar.

Para compilar somente o projeto Android pelo terminal, execute na pasta da solução.

```powershell
dotnet build ".\src\Aplicativo.Mobile\Aplicativo.Mobile.csproj" -f net10.0-android
```

Antes do teste Windows, confirme que a variável existe sem exibir o segredo:

```powershell
$secret = [Environment]::GetEnvironmentVariable(
  "LOGTRACK_GOOGLE_DESKTOP_CLIENT_SECRET",
  "User"
)

if ([string]::IsNullOrWhiteSpace($secret)) {
  "Segredo não configurado"
} else {
  "Segredo configurado"
}
```

Depois de alterar ou criar a variável, feche e reabra o Visual Studio. Clique em **Continuar com Google**, selecione a conta e confirme o retorno ao LogTrack. O erro `client_secret is missing` indica que o Visual Studio ainda não carregou a variável ou que ela está vazia.

O Scalar da API iniciada pelo IIS Express fica disponível em `https://localhost:44380/scalar/v1`. O Android, inclusive no emulador, está configurado em `GoogleAuthService` para usar `https://logtrackapi.duckdns.org`, com HTTPS válido. Assim, iniciar a API local não altera o servidor consultado pelo app Android. Para testar mudanças da API, publique-as no servidor ou configure explicitamente outro ambiente acessível ao dispositivo.

O login Google real já foi validado em um S24+ com APK assinado. Uma nova assinatura exige conferir o SHA-1 do certificado associado ao Client ID Android no Google Cloud.

## 4. Endpoints

### Login

`POST /api/auth/google`

```json
{
  "idToken": "ID_TOKEN_RETORNADO_PELO_GOOGLE",
  "nonce": "NONCE_GERADO_PELO_CREDENTIAL_MANAGER"
}
```

Resposta:

```json
{
  "accessToken": "JWT_DA_APLICACAO",
  "expiresAt": "2026-08-24T12:00:00Z",
  "user": {
    "id": "USUARIO_GUID",
    "email": "usuario@example.com",
    "name": "Nome do usuário",
    "picture": "https://...",
    "status": "AguardandoAprovacao",
    "group": null,
    "modules": [],
    "permissions": []
  }
}
```

### Sessão atual

`GET /api/auth/me` com:

```text
Authorization: Bearer JWT_DA_APLICACAO
```

O endpoint consulta o usuário real no SQL Server e retorna `status`, `group` e `modules`. O usuário recém-criado fica como `AguardandoAprovacao`, exceto o e-mail configurado em `Bootstrap:AdminEmail`, que pode receber o grupo administrativo no primeiro login.

Usuários `Inativo` recebem HTTP 403 e não recebem um novo JWT. Uma solicitação com `AcessoNegado` recebe uma sessão sem módulos para que o app mostre **Pedido de acesso negado**; a API continua bloqueando os módulos mesmo que exista um JWT anterior. Uma conta com o módulo `ADMINISTRACAO` pode aprovar, negar ou reabrir solicitações e atribuir grupos pelo app. Consulte [Autorização e RBAC](AUTHORIZATION.md#administração-no-aplicativo).

## 5. Checklist de evidência para a apresentação

- Tela de login do MAUI.
- Tela de consentimento/seleção da conta Google.
- Tela do app com o nome/e-mail retornado.
- No Windows, variável `LOGTRACK_GOOGLE_DESKTOP_CLIENT_SECRET` configurada somente localmente.
- Fechar e abrir o app mostrando a sessão restaurada pelo `SecureStorage`.
- Requisição autenticada para `/api/auth/me`.
