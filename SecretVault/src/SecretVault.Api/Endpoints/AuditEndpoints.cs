using SecretVault.Core.Contracts;
using SecretVault.Core.Services;
using SecretVault.Api.Infrastructure;
using SecretVault.Core.Domain;

namespace SecretVault.Api.Endpoints;

public static class AuditEndpoints
{
    public static IEndpointConventionBuilder MapAuditEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/audit").WithTags("Audit");

        group.MapGet(
                "/",
                async (
                    string? project,
                    string? environment,
                    string? secretKey,
                    Guid? actor,
                    DateTime? from,
                    DateTime? to,
                    int? page,
                    int? pageSize,
                    IAuditService audit,
                    HttpContext httpContext,
                    CancellationToken cancellationToken) =>
                {
                    httpContext.GetActor().RequireAdmin();
                    var result = await audit.QueryAsync(
                        new AuditQuery(
                            project,
                            environment,
                            secretKey,
                            actor,
                            from,
                            to,
                            page ?? 1,
                            pageSize ?? 50),
                        cancellationToken);
                    return Results.Ok(result);
                })
            .WithName("QueryAudit")
            .WithSummary("Consulta paginada da trilha de auditoria")
            .WithDescription(
                "Filtros: project, environment, secretKey, actor (id do token), from, to (UTC, RFC 3339). Requer admin.")
            .Produces<PagedResult<AuditEntryDto>>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        return group;
    }
}
