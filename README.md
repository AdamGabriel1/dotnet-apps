# dotnet-apps

Aplicações em C# e .NET 11. Cada pasta é um projeto independente, com o histórico de commits preservado.

## Projetos

| Pasta | O que faz | Como rodar (dentro da pasta) |
|---|---|---|
| [`SecretVault`](./SecretVault) | Cofre de segredos versionado: API REST, CLI, interface web e auditoria. Precisa da variável `SECRETVAULT_MASTER_KEY` | `dotnet test SecretVault.sln`<br>`docker compose up --build` |
| [`DocIndexPipeline`](./DocIndexPipeline) | Ingestão, versionamento e busca de documentos (PDF, DOCX e CSV) | `dotnet run --project src/DocIndexPipeline.Api`<br>`docker compose up --build` |

O README de cada pasta traz os detalhes de instalação, uso e testes.

## Baixar só um projeto

```bash
git clone --filter=blob:none --sparse https://github.com/AdamGabriel1/dotnet-apps
cd dotnet-apps
git sparse-checkout set SecretVault
```

Troque `SecretVault` pela pasta que você quer.

## Licença

MIT. Veja [LICENSE](LICENSE).
