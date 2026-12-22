using System.Text.Json.Nodes;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace SecretVault.Api.OpenApi;

/// <summary>
/// Configuração do Swagger/OpenAPI:
/// - dois esquemas de autenticação (X-Vault-Token e Authorization: Bearer);
/// - exemplos de request/response aplicados por <see cref="OpenApiExamplesFilter"/>
///   a partir do nome do endpoint (metadado estável, independente de rota).
/// </summary>
public static class SwaggerSetup
{
    public static void Configure(SwaggerGenOptions options)
    {
        options.SwaggerDoc("v1", new OpenApiInfo
        {
            Title = "SecretVault API",
            Version = "v1",
            Description =
                "Cofre de Segredos e Configuração Versionada.\n\n" +
                "Autenticação por token escopado (header `X-Vault-Token` ou `Authorization: Bearer`). " +
                "Todas as respostas de erro seguem o RFC 7807 (ProblemDetails) com os campos " +
                "estáveis `errorCode` e `traceId`.",
        });

        options.AddSecurityDefinition("VaultToken", new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.ApiKey,
            In = ParameterLocation.Header,
            Name = "X-Vault-Token",
            Description = "Token escopado criado via POST /api/v1/tokens (ou o root token do ambiente).",
        });

        options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.Http,
            Scheme = "bearer",
            BearerFormat = "opaque token",
            Description = "Authorization: Bearer <token do SecretVault>",
        });

        options.AddSecurityRequirement(document => new OpenApiSecurityRequirement
        {
            [new OpenApiSecuritySchemeReference("VaultToken", document)] = [],
            [new OpenApiSecuritySchemeReference("Bearer", document)] = [],
        });

        options.OperationFilter<OpenApiExamplesFilter>();
    }
}

/// <summary>
/// Anexa summary/description/exemplo aos endpoints documentados, usando o
/// EndpointName como chave. Roda dentro do SwaggerGen, portanto o resultado
/// sempre aparece no swagger.json — sem depender de biblioteca externa de
/// anotação.
/// </summary>
public sealed class OpenApiExamplesFilter : IOperationFilter
{
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        var endpointName = context.ApiDescription.ActionDescriptor.EndpointMetadata
            ?.OfType<Microsoft.AspNetCore.Routing.EndpointNameMetadata>()
            .FirstOrDefault()
            ?.EndpointName;

        switch (endpointName)
        {
            case "CreateProject":
                operation.Summary = "Cria um projeto e inicializa os ambientes dev, staging e prod";
                operation.Description =
                    "Cada ambiente recebe uma DataKey (DEK) própria, cifrada com a MasterKey. Requer token admin.";
                SetRequestExample(operation, """{"name": "meu-app", "description": "Serviço de pedidos"}""");
                break;

            case "SetSecret":
                operation.Summary = "Cria ou atualiza um segredo (gera a versão N+1)";
                operation.Description =
                    "O valor é cifrado com a DataKey do ambiente via AES-256-GCM. Requer permissão write. " +
                    "Nenhum valor é registrado em logs ou na auditoria.";
                SetRequestExample(operation, """{"value": "postgresql://app:s3cr3t@db-interno:5432/pedidos"}""");
                break;

            case "CreateToken":
                operation.Summary = "Cria um token de acesso escopado";
                operation.Description =
                    "Escopo por projeto/ambiente com permissões de escopo mínimo. Requer admin. " +
                    "O token em texto plano é retornado UMA ÚNICA vez — nunca persistido nem logado.";
                SetRequestExample(
                    operation,
                    """
                    {
                      "name": "ci-deploy",
                      "project": "meu-app",
                      "environment": "prod",
                      "readMetadata": true,
                      "readValue": true,
                      "write": true,
                      "admin": false,
                      "expiresAtUtc": "2027-01-01T00:00:00Z"
                    }
                    """);
                break;

            case "RotateMasterKey":
                operation.Summary = "Rotaciona a MasterKey re-cifrando apenas as DataKeys";
                operation.Description =
                    "Operação atômica (transação única): decifra cada DEK com as chaves ativas e re-cifra com a nova. " +
                    "Os segredos NÃO são re-cifrados — vantagem do Envelope Encryption. " +
                    "Atenção: persista a nova chave no seu secret manager ANTES de chamar este endpoint. Requer admin.";
                SetRequestExample(operation, """{"newMasterKeyBase64": "nOVACHAVE em base64 de 32 bytes"}""");
                break;

            case "GetSecret":
                SetResponseExample(operation, """{"key": "DATABASE_HOST", "version": 3, "value": "db-interno", "updatedAtUtc": "2026-12-22T10:00:00Z"}""");
                break;
        }
    }

    private static void SetRequestExample(OpenApiOperation operation, string exampleJson)
    {
        if (operation.RequestBody?.Content is { } content &&
            content.TryGetValue("application/json", out var mediaType))
        {
            content["application/json"] = new OpenApiMediaType
            {
                Schema = mediaType?.Schema,
                Example = JsonNode.Parse(exampleJson),
            };
        }
    }

    private static void SetResponseExample(OpenApiOperation operation, string exampleJson)
    {
        if (operation.Responses is { } responses &&
            responses.TryGetValue("200", out var response) &&
            response?.Content is { } responseContent &&
            responseContent.TryGetValue("application/json", out var mediaType))
        {
            responseContent["application/json"] = new OpenApiMediaType
            {
                Schema = mediaType?.Schema,
                Example = JsonNode.Parse(exampleJson),
            };
        }
    }
}
