using FluentValidation;
using SecretVault.Core.Contracts;
using SecretVault.Core.Exceptions;
using SecretVault.Core.Services;
using SecretVault.Api.Infrastructure;
using SecretVault.Core.Domain;

namespace SecretVault.Api.Endpoints;

public static class SecretEndpoints
{
    public static IEndpointConventionBuilder MapSecretEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/projects/{project}/envs/{env}")
            .WithTags("Secrets");

        // PUT /secrets/{key} — sempre cria a versão N+1, nunca sobrescreve.
        group.MapPut(
                "/secrets/{key}",
                async (
                    string project,
                    string env,
                    string key,
                    SetSecretRequest request,
                    IValidator<SetSecretRequest> validator,
                    ISecretService secrets,
                    HttpContext httpContext,
                    CancellationToken cancellationToken) =>
                {
                    await validator.ValidateAndThrowAsync(request, cancellationToken);
                    var result = await secrets.SetAsync(
                        project, env, key, request.Value, httpContext.GetActor(), cancellationToken);
                    return Results.Ok(result);
                })
            .WithName("SetSecret")
            .WithSummary("Cria ou atualiza um segredo (gera a versão N+1)")
            .WithDescription("O valor é cifrado com a DataKey do ambiente via AES-256-GCM. Requer permissão write. Nenhum valor é registrado em logs ou na auditoria.")
            .Produces<SetSecretResultDto>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        // GET /secrets — metadados por padrão; valores exigem ?includeValues=true + read:value.
        group.MapGet(
                "/secrets",
                async (
                    string project,
                    string env,
                    ISecretService secrets,
                    HttpContext httpContext,
                    CancellationToken cancellationToken,
                    bool includeValues = false) =>
                {
                    var items = await secrets.ListAsync(
                        project, env, includeValues, httpContext.GetActor(), cancellationToken);
                    return Results.Ok(items);
                })
            .WithName("ListSecrets")
            .WithSummary("Lista chaves e metadados dos segredos ativos")
            .WithDescription(
                "Valores só vêm no payload quando `includeValues=true` e o token tem read:value; " +
                "caso contrário a resposta contém apenas metadados (ou 403 se os valores forem pedidos sem permissão).")
            .Produces<IReadOnlyList<SecretListItemDto>>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        // GET /secrets/{key} — valor descriptografado (última versão ou ?version=N).
        group.MapGet(
                "/secrets/{key}",
                async (
                    string project,
                    string env,
                    string key,
                    int? version,
                    ISecretService secrets,
                    HttpContext httpContext,
                    CancellationToken cancellationToken) =>
                {
                    var value = await secrets.GetAsync(
                        project, env, key, version, httpContext.GetActor(), cancellationToken);
                    return Results.Ok(value);
                })
            .WithName("GetSecret")
            .WithSummary("Retorna o valor descriptografado de um segredo")
            .WithDescription("Sem `?version`, devolve a última versão ativa. Requer permissão read:value.")
            .Produces<SecretValueDto>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        // GET /secrets/{key}/versions — histórico.
        group.MapGet(
                "/secrets/{key}/versions",
                async (
                    string project,
                    string env,
                    string key,
                    ISecretService secrets,
                    HttpContext httpContext,
                    CancellationToken cancellationToken) =>
                {
                    var versions = await secrets.ListVersionsAsync(
                        project, env, key, httpContext.GetActor(), cancellationToken);
                    return Results.Ok(versions);
                })
            .WithName("ListSecretVersions")
            .WithSummary("Histórico de versões (quem alterou, quando, ativa/revogada)")
            .Produces<IReadOnlyList<SecretVersionDto>>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        // DELETE /secrets/{key} — soft delete / revogação.
        group.MapDelete(
                "/secrets/{key}",
                async (
                    string project,
                    string env,
                    string key,
                    ISecretService secrets,
                    HttpContext httpContext,
                    CancellationToken cancellationToken) =>
                {
                    await secrets.RevokeAsync(project, env, key, httpContext.GetActor(), cancellationToken);
                    return Results.NoContent();
                })
            .WithName("RevokeSecret")
            .WithSummary("Revoga um segredo (soft delete)")
            .WithDescription("A versão corrente é marcada como revogada; o histórico permanece. Requer write.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        // GET /export — .env ou JSON.
        group.MapGet(
                "/export",
                async (
                    string project,
                    string env,
                    ISecretService secrets,
                    HttpContext httpContext,
                    CancellationToken cancellationToken,
                    string? format = "env") =>
                {
                    if (!Enum.TryParse<ExportFormat>(format, ignoreCase: true, out var exportFormat))
                    {
                        throw new DomainValidationException("formato de exportação inválido: use 'env' ou 'json'");
                    }

                    var export = await secrets.ExportAsync(
                        project, env, exportFormat, httpContext.GetActor(), cancellationToken);
                    return Results.Text(export.Content, export.ContentType, System.Text.Encoding.UTF8);
                })
            .WithName("ExportSecrets")
            .WithSummary("Exporta todos os segredos ativos (.env ou JSON)")
            .WithDescription(
                "?format=env serializa com escape correto de aspas/quebras de linha; ?format=json devolve um objeto plano. Requer read:value.")
            .Produces<string>(contentType: "text/plain")
            .Produces<string>(contentType: "application/json")
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return group;
    }
}
