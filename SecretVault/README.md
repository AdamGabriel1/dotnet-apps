# SecretVault — Cofre de Segredos e Configuração Versionada

API REST + CLI em C#/.NET para armazenar, versionar e distribuir segredos de
aplicação com **Envelope Encryption (AES-256-GCM)**, **tokens de acesso de
escopo mínimo**, **rotação de MasterKey sem tocar nos segredos** e **trilha de
auditoria imutável**.

```
┌──────────────┐   X-Vault-Token / Bearer   ┌───────────────┐
│ vault (CLI)  │ ─────────────────────────▶ │ SecretVault   │
│ curl / apps  │ ◀───────────────────────── │ API REST      │
└──────────────┘   valores + ProblemDetails  └──────┬────────┘
                                                  │ EF Core (migrations)
                                                  ▼
                                       ┌──────────────────────┐
                                       │ SQLite (WAL)         │
                                       │  Projects            │
                                       │  Environments        │
                                       │  Secrets             │
                                       │  SecretVersions      │
                                       │  AccessTokens (SHA-256)
                                       │  AuditLogs (append)  │
                                       └──────────────────────┘
```

## Camada de criptografia (Envelope Encryption)

```
MasterKey (env: SECRETVAULT_MASTER_KEY, 32 bytes)
   │  cifra/decifra (AES-256-GCM, AAD = projectId|envId)
   ▼
DataKey/DEK (uma por projeto+ambiente, 32 bytes, aleatória)
   │  cifra/decifra (AES-256-GCM, AAD = projectId|envId|key|version)
   ▼
Valor do segredo (plaintext)  ──▶  blob [nonce(12) | ciphertext | tag(16)]
```

Consequências práticas dessa construção:

| Propriedade | Como é garantido |
|---|---|
| Confidencialidade + integridade | AES-256-GCM (tag de 16 bytes, `System.Security.Cryptography` nativo, zero dependências externas de crypto) |
| Tampering detectável | qualquer bit invertido no banco faz `Decrypt` lançar `CryptographicException` (testado) |
| Anti-relocation | o **AAD** blinda cada ciphertext ao seu registro: colar o blob em outra chave/ambiente/versão falha na tag |
| Rotação O(1) | `POST /api/v1/admin/rotate-master-key` re-cifra **apenas as DEKs** (dezenas de linhas), nunca os segredos — transação atômica |
| Janela de rotação segura | o registry mantém a chave anterior ativa para decifrar leituras concorrentes ao commit |
| Comparação sem oracle de tempo | `CryptographicOperations.FixedTimeEquals` na validação de tokens e na checagem de chave duplicada |

## Requisitos

- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) (LTS atual) — o `global.json` já fixa a banda
- *(opcional)* Docker + Docker Compose
- *(opcional)* `openssl` para gerar chaves

## Geração de material criptográfico

```bash
# MasterKey: 32 bytes (256 bits) em Base64 — OBRIGATÓRIA
export SECRETVAULT_MASTER_KEY="$(openssl rand -base64 32)"

# Root token (bootstrap): prefixo sv_ + entropia — recomendado p/ provisionar tokens
export SECRETVAULT_ROOT_TOKEN="sv_$(openssl rand -base64 24 | tr -d '=+/')"
```

> A API **falha rápido no startup** (`IOptions` + `ValidateOnStart`) se a
> MasterKey estiver ausente, fora de Base64 ou com tamanho diferente de 32 bytes.

## Subindo a API

### Local (dotnet)

```bash
export ASPNETCORE_URLS="http://localhost:8080"
export ASPNETCORE_ENVIRONMENT="Development"   # habilita /swagger

cd src/SecretVault.Api
dotnet run
# → migrations aplicadas; root token provisionado (hash SHA-256 no banco)
```

Banco padrão: `src/SecretVault.Api/secretvault.db` (SQLite com WAL).
Configure via `Database:ConnectionString` / `Database:Provider` (veja PostgreSQL abaixo).

### Docker Compose

```bash
cp .env.example .env      # preencha SECRETVAULT_MASTER_KEY (e o root token)
docker compose up -d --build
curl -s http://localhost:8080/health      # {"status":"ok"}
docker compose logs -f secretvault        # logs JSON estruturados (Serilog)
```

O volume `vault-data` persiste o banco em `/data` dentro do container.

## Bootstrap completo com curl

```bash
API="http://localhost:8080"
ROOT="$SECRETVAULT_ROOT_TOKEN"

# 1) Projeto (admin) — cria ambientes dev/staging/prod, cada um com sua DEK
curl -s -X POST "$API/api/v1/projects" \
  -H "X-Vault-Token: $ROOT" -H "Content-Type: application/json" \
  -d '{"name":"meu-app","description":"Serviço de pedidos"}'

# 2) Token escopado de deploy (write + read em meu-app/dev)
curl -s -X POST "$API/api/v1/tokens" \
  -H "X-Vault-Token: $ROOT" -H "Content-Type: application/json" \
  -d '{"name":"ci-deploy","project":"meu-app","environment":"dev",
       "readMetadata":true,"readValue":true,"write":true,
       "expiresAtUtc":"2027-01-01T00:00:00Z"}'
# ⚠️ o token em texto plano aparece EXATAMENTE UMA vez nesta resposta:
# {"id":"...","token":"sv_...","permissions":{...}}
TOK="sv_..."   # copie agora ou gire novamente

# 3) Segredos versionados (PUT sempre gera N+1)
curl -s -X PUT "$API/api/v1/projects/meu-app/envs/dev/secrets/DATABASE_URL" \
  -H "X-Vault-Token: $TOK" -H "Content-Type: application/json" \
  -d '{"value":"postgresql://app:s3cr3t@db:5432/pedidos"}'
#→ {"key":"DATABASE_URL","version":1,...}

curl -s -X PUT "$API/api/v1/projects/meu-app/envs/dev/secrets/DATABASE_URL" \
  -H "X-Vault-Token: $TOK" -H "Content-Type: application/json" \
  -d '{"value":"postgresql://app:n0v4s3nh4@db:5432/pedidos"}'
#→ {"key":"DATABASE_URL","version":2,...}

# 4) Leitura (última versão ou ?version=N)
curl -s "$API/api/v1/projects/meu-app/envs/dev/secrets/DATABASE_URL" \
  -H "X-Vault-Token: $TOK"
curl -s "$API/api/v1/projects/meu-app/envs/dev/secrets/DATABASE_URL?version=1" \
  -H "X-Vault-Token: $TOK"

# 5) Metadados sem valores (default) / com valores (exige read:value)
curl -s "$API/api/v1/projects/meu-app/envs/dev/secrets" -H "X-Vault-Token: $TOK"
curl -s "$API/api/v1/projects/meu-app/envs/dev/secrets?includeValues=true" \
  -H "X-Vault-Token: $TOK"

# 6) Histórico (quem, quando, ativa/revogada)
curl -s "$API/api/v1/projects/meu-app/envs/dev/secrets/DATABASE_URL/versions" \
  -H "X-Vault-Token: $TOK"

# 7) Soft delete / revogação
curl -s -X DELETE "$API/api/v1/projects/meu-app/envs/dev/secrets/DATABASE_URL" \
  -H "X-Vault-Token: $TOK"        # 204; GET passa a dar 404; PUT reativa como v3

# 8) Exportação segura
curl -s "$API/api/v1/projects/meu-app/envs/dev/export?format=env"  -H "X-Vault-Token: $TOK"
curl -s "$API/api/v1/projects/meu-app/envs/dev/export?format=json" -H "X-Vault-Token: $TOK"

# 9) Rotação da MasterKey (re-cifra SÓ as DEKs; atômica)
NOVA_MASTER_KEY="$(openssl rand -base64 32)"
# persista $NOVA_MASTER_KEY no seu secret manager ANTES do próximo passo!
curl -s -X POST "$API/api/v1/admin/rotate-master-key" \
  -H "X-Vault-Token: $ROOT" -H "Content-Type: application/json" \
  -d "{\"newMasterKeyBase64\":\"$NOVA_MASTER_KEY\"}"
#→ {"dataKeysRotated":3}   (dev+staging+prod de cada projeto)

# 10) Auditoria (admin), com filtros e paginação
curl -s "$API/api/v1/audit?project=meu-app&pageSize=20" -H "X-Vault-Token: $ROOT"
curl -s "$API/api/v1/audit?actor=<token-id>&from=2026-12-01T00:00:00Z" -H "X-Vault-Token: $ROOT"

# 11) Revogação imediata de token
curl -s -X DELETE "$API/api/v1/tokens/<token-id>" -H "X-Vault-Token: $ROOT"  # 204
```

Em Development, o Swagger UI (com exemplos de request/response e os dois
esquemas de autenticação `X-Vault-Token`/`Bearer`) fica em
`http://localhost:8080/swagger`.

## Interface web

Abra `http://localhost:8080/` e entre com um token. Tokens comuns veem só os segredos do seu alcance; administradores também gerenciam tokens, auditoria e a chave mestra. O token fica no `sessionStorage` da aba e some ao sair ou fechá-la. Em produção, sirva por HTTPS.

## Endpoints

| Método | Rota | Permissão | Descrição |
|---|---|---|---|
| POST | `/api/v1/projects` | admin | Cria projeto + ambientes `dev/staging/prod` com DEKs |
| GET | `/api/v1/projects` | qualquer token | Projetos **acessíveis ao token** (escopo filtra) |
| PUT | `/api/v1/projects/{p}/envs/{e}/secrets/{key}` | write | Cria/atualiza ⇒ **nova versão N+1** (nunca sobrescreve) |
| GET | `/api/v1/projects/{p}/envs/{e}/secrets` | read:metadata | Lista chaves/metadados; `?includeValues=true` exige read:value |
| GET | `/api/v1/projects/{p}/envs/{e}/secrets/{key}` | read:value | Valor descriptografado (última ou `?version=N`) |
| GET | `/api/v1/projects/{p}/envs/{e}/secrets/{key}/versions` | read:metadata | Histórico: autor, data, ativa/revogada |
| DELETE | `/api/v1/projects/{p}/envs/{e}/secrets/{key}` | write | Soft delete/revogação (histórico preservado) |
| POST | `/api/v1/tokens` | admin | Token escopado (texto plano exibido 1 única vez) |
| GET | `/api/v1/tokens` | admin | Lista tokens (sem o texto plano) |
| GET | `/api/v1/tokens/self` | qualquer token | Alcance e permissões do próprio token |
| DELETE | `/api/v1/tokens/{id}` | admin | Revogação imediata |
| POST | `/api/v1/admin/rotate-master-key` | admin | Re-cifra todas as DEKs em transação única |
| GET | `/api/v1/audit` | admin | Eventos paginados: project, environment, secretKey, actor, from, to |
| GET | `/api/v1/projects/{p}/envs/{e}/export?format=env\|json` | read:value | Exporta segredos ativos |
| GET | `/health` | anônima | Liveness |

Erros: sempre **ProblemDetails (RFC 7807)** com campos estáveis `errorCode`
(`unauthorized`, `forbidden`, `not_found`, `conflict`, `validation_failed`,
`decryption_failed`, `internal_error`) e `traceId`.

## CLI (`vault`)

```bash
# publica o binário ( AssemblyName=vault )
dotnet publish src/SecretVault.Cli -c Release -o ./out
export PATH="$PWD/out:$PATH"          # ou copie para o seu PATH
```

Configuração: `~/.secretvault/config.json` (dir 0700, arquivo 0600) ou variáveis
`SECRETVAULT_URL` / `SECRETVAULT_TOKEN`. Ordem de precedência: variáveis > arquivo.
O caminho do arquivo pode ser trocado com `SECRETVAULT_CONFIG`.

```bash
vault login --url http://localhost:8080 --token-stdin   # cola o token no stdin
# equivalente: vault login --url http://localhost:8080 --token sv_...

# gravar (segredo NÃO fica no histórico do shell):
vault set meu-app dev DATABASE_HOST=db-interno.local     # KEY=VALUE
echo -n "linha-um
linha-dois" | vault set meu-app dev CERT_CHAIN --stdin  # valor via stdin
printf '%s' "$SENHA" | vault set meu-app dev API_KEY --stdin

# ler
vault get meu-app dev DATABASE_HOST            # com metadados
vault get meu-app dev DATABASE_HOST --quiet   # só o valor (ideal p/ pipes)
SENHA="$(vault get meu-app dev API_KEY --quiet)"

# listar em tabela
vault list meu-app dev
vault list meu-app dev --values    # exige read:value

# exportar arquivo .env local (permissão 0600; --dry-run apenas imprime)
vault export meu-app prod --format env --out .env
vault export meu-app prod --format env --out .env --dry-run
vault export meu-app prod --format json            # no stdout

# auditoria
vault audit meu-app --limit 20
vault audit meu-app --env dev --limit 50
```

O valor de um segredo **nunca** aparece em logs, mensagens de erro ou na
trilha de auditoria — por construção (DTOs de auditoria carregam só metadados).

## Modelo de dados (SQLite/EF Core, migrations)

| Tabela | Papel |
|---|---|
| `Projects` | Tenant; nome-slug único |
| `Environments` | `dev/staging/prod` por projeto; guarda a **DEK cifrada** (`DataKeyCipherBase64`) |
| `Secrets` | Cabeçalho por (ambiente, chave): `CurrentVersion`, `IsActive` (soft delete); índice único `(EnvironmentId, Key)` |
| `SecretVersions` | Imutável por versão: `EncryptedValue` (nonce+ciphertext+tag), `CreatedBy`, `RevokedAtUtc`; índice único `(SecretId, Version)` — last line of defense da concorrência |
| `AccessTokens` | Escopo (projeto/ambiente), permissões, expiração, revogação; guarda só **SHA-256 do token** + prefixo público p/ lookup |
| `AuditLogs` | Append-only: evento, ator, projeto/ambiente/chave, IP, detalhe (metadados apenas) |

## Segurança — ameaças e mitigações

- **Vazamento em logs**: Serilog JSON compacto registra apenas método/path/status/duração; corpos nunca são logados; `ProblemDetails` e mensagens de exceção nunca contêm valores/tokens/chaves (testado: `Detalhes_nunca_contem_valores_de_segredos`).
- **Token roubado**: revogação imediata via API (commit ⇒ próximo request 401); expiração por data; escopo mínimo (project+env+permissões) limita o raio de ação.
- **Acesso ao banco (SQLite file)**: valores são AES-256-GCM com AAD — sem a MasterKey o arquivo é inútil; trocar ciphertexts entre registros não decifra (AAD liga o blob ao registro).
- **Comprometimento da MasterKey**: rotação atômica re-cifrando só as DEKs; a chave antiga sai de cena sem re-cifrar milhões de segredos.
- **Timing attacks**: `FixedTimeEquals` em toda comparação de segredo criptográfico (hash de token, igualdade de MasterKey na rotação).
- **Corrida de versionamento**: versão calculada em transação + índice único + retry — dois PUTs concorrentes nunca geram a mesma versão nem pulam números (testado com 6 escritas paralelas).
- **Existência de projetos**: tokens escopados recebem 403 (não 404) para outros projetos — sem enumeração; auditoria registra ACCESS_DENIED com o contexto tentado.
- **Fail fast**: startup inválido (MasterKey ausente/curta) aborta o processo com mensagem acionável.
- **Arquivo .env exportado**: o CLI grava com permissão 0600; o conteúdo é escapado corretamente (`"`, `\n`, `\t`, `\$`, `\\`).
- `CancellationToken` propagado em toda a cadeia assíncrona (endpoints → serviços → EF/crypto).

## Testes (102 testes: 49 unit + 53 integração)

```bash
dotnet test SecretVault.sln
```

- **Unitários** (`tests/SecretVault.UnitTests`): roundtrip AES-256-GCM, tampering em ciphertext/tag, AAD divergente, chave com tamanho errado; envelope + rotação (re-cifra DEK preservando conteúdo; chave antiga deixa de decifrar); `MasterKeyRegistry` (promote + gracetime); geração/verificação de tokens (formato, hash determinístico, `FixedTimeEquals`); escape `.env`; validador de opções; comportamento `ValidateOnStart`.
- **Integração** (`tests/SecretVault.IntegrationTests`, `WebApplicationFactory<Program>` + SQLite temporário por classe): fluxo completo (projeto → token → PUT v1/v2 → GET última/específica → histórico → soft delete → reativação v3), `includeValues` exigindo `read:value`, isolamento de escopo projeto/ambiente com auditoria de `ACCESS_DENIED`, tokens expirados/revogados/admin, fail-fast sem MasterKey, **rotação preservando leitura e auditando `KEY_ROTATED`**, exportação `env`/`json` com escapes, paginação e filtros da auditoria, concorrência de 6 PUTs paralelos sem duplicar/pular versões.

## Troca para PostgreSQL

O modelo não conhece o provedor — a troca é só configuração + nova migration:

```bash
# 1) gere a migration específica do provedor (design-time factory embutido)
dotnet ef migrations add PgInitial \
  --project src/SecretVault.Core --startup-project src/SecretVault.Core \
  --output-dir Data/Migrations -- --provider PostgreSql --connection "Host=...;Database=secretvault;Username=...;Password=..."

# 2) aponte a API para o provedor (appsettings ou variáveis de ambiente)
export Database__Provider=PostgreSql
export Database__ConnectionString="Host=...;Database=secretvault;Username=...;Password=..."
```

O `Npgsql.EntityFrameworkCore.PostgreSQL` já é referenciado; serviços, regras e
testes permanecem intocados. (O provider detecta violações de UNIQUE nos dois
bancos — código 19 no SQLite, SQLState 23505 no PostgreSQL.)

## Estrutura

```
SecretVault/
├── SecretVault.sln                 # solução clássica (.sln)
├── Directory.Build.props           # TFM net10.0, nullable, warnings como erros
├── global.json                     # banda do SDK .NET 10
├── nuget.config                    # fonte nuget.org explícita
├── Dockerfile                      # multi-stage (sdk:10.0 → aspnet:10.0, não-root)
├── docker-compose.yml              # healthcheck + volume persistente
├── .env.example                    # MasterKey/RootToken (não versionar)
├── src/
│   ├── SecretVault.Core/           # domínio, crypto, contratos, dados, serviços
│   │   ├── Domain/                 # Project, VaultEnvironment, SecretItem, SecretVersion, AccessToken, AuditLog, ActorContext, permissões
│   │   ├── Cryptography/           # AES-256-GCM, endereços AAD, registry de MasterKey, gerador/hash de tokens
│   │   ├── Data/                   # VaultDbContext, provider switch, migrations, design-time factory
│   │   ├── Options/                # VaultOptions + validador (fail-fast)
│   │   ├── Exceptions/             # hierarquia → ProblemDetails
│   │   ├── Contracts/              # DTOs de request/response
│   │   ├── Validation/             # FluentValidation
│   │   └── Services/               # Project/Secret/Token/Audit/Rotation/DataKey + formatadores de export
│   ├── SecretVault.Api/            # Minimal APIs
│   │   ├── Infrastructure/         # middleware de token, exception handler (RFC 7807), bootstrap
│   │   ├── Endpoints/              # projects, secrets, tokens, admin, audit, health
│   │   └── OpenApi/                # Swagger (esquemas de auth + exemplos)
│   └── SecretVault.Cli/            # System.CommandLine: login/set/get/list/export/audit
└── tests/
    ├── SecretVault.UnitTests/
    └── SecretVault.IntegrationTests/
```

### Nomenclatura

- `VaultEnvironment` = entidade **Environment** do modelo (o nome C# evita
  colisão com `System.Environment`).
- `SecretItem` = entidade **Secret** (cabeçalho); `SecretVersion` = versões.
