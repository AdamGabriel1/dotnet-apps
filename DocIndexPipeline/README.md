# DocIndexPipeline

Pipeline de ingestão, extração, versionamento e indexação de documentos (PDF/DOCX/CSV)
com .NET 11, Minimal APIs, SQLite FTS5, Dapper + EF Core e processamento assíncrono via Channel.

## Rodar localmente
    dotnet restore
    dotnet test
    dotnet run --project src/DocIndexPipeline.Api

## Rodar com Docker
    docker compose up --build
    # Docs interativa: http://localhost:8080/scalar

## Interface web

Abra a raiz do servidor (`http://localhost:8080/` no Docker) para enviar documentos, acompanhar o processamento, buscar, comparar versões e exportar. A lista usa `GET /api/v1/documents?status=&page=&pageSize=`.

Não há autenticação, nem na API nem na interface: não exponha a porta fora de uma rede confiável.

A primeira aba é o **Portal de Atas, Leis e Memorandos** (classificação, busca com filtros, notas no vault do mdforge):
veja [docs/PORTAL.md](../docs/PORTAL.md).

## Exemplos (curl)

### 1. Ingestão (202 Accepted + batchId)
    curl -X POST http://localhost:8080/api/v1/documents/ingest \
      -F "files=@contrato.pdf" -F "files=@ata.docx" \
      -F "externalKey=contrato-2026-001" -F "tags=contratos,juridico"

### 2. Ingestão por diretório autorizado (JSON)
    curl -X POST http://localhost:8080/api/v1/documents/ingest \
      -H "Content-Type: application/json" \
      -d '{"directoryPath": "/app/data/incoming", "pattern": "*.csv", "tags": "lote-mensal"}'

### 3. Status do lote / documento
    curl http://localhost:8080/api/v1/batches/{batchId}
    curl http://localhost:8080/api/v1/documents/{documentId}

### 4. Retentativa de falha pontual
    curl -X POST http://localhost:8080/api/v1/documents/{documentId}/retry

### 5. Busca FTS5 (snippets + score)
    curl "http://localhost:8080/api/v1/search?q=plataforma+contrato&fileType=pdf&page=1&pageSize=20"

### 6. Diff de versões
    curl "http://localhost:8080/api/v1/documents/diff?fromVersionId={v1}&toVersionId={v2}"

### 7. Exportação em streaming
    curl -OJ "http://localhost:8080/api/v1/documents/export?format=csv&q=contrato"
    curl "http://localhost:8080/api/v1/documents/export?format=ndjson"

## Processamento pelo gopulse-jobs (opcional)

Com `Gopulse__Url`, `Gopulse__CallbackUrl` (esta API vista pelo gopulse) e `Gopulse__Secret` (16+ caracteres),
cada versão vira um job com retry e DLQ. Se o gopulse não aceitar o job, a fila local assume. No gopulse, ajuste
`WEBHOOK_TIMEOUT` para cobrir o maior documento. Sem essas opções, nada muda.

## Observabilidade
- Logs estruturados JSON (Serilog) com CorrelationId (`X-Correlation-ID`).
- `GET /healthz` (liveness) e `GET /readyz` (readiness, verifica SQLite).

## Decisões de arquitetura
- `IJobQueue` desacopla o canal: trocar `ChannelJobQueue` por RabbitMQ não altera endpoints/serviços.
- FTS5 sincronizado por triggers (INSERT/UPDATE/DELETE) — nenhum INSERT direto no índice.
- Duplicatas exatas detectadas por SHA-256 antes de gravar; versionamento por `externalKey`.
- Path traversal bloqueado em storage e no ingest por diretório.
