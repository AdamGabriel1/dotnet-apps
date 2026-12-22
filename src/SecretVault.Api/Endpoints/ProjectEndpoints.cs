using FluentValidation;
using SecretVault.Core.Contracts;
using SecretVault.Core.Services;
using SecretVault.Api.Infrastructure;
using SecretVault.Core.Domain;

namespace SecretVault.Api.Endpoints;

public static class ProjectEndpoints
{
    public static IEndpointConventionBuilder MapProjectEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/projects");

        group.MapPost(
                "/",
                async (
                    CreateProjectRequest request,
                    IValidator<CreateProjectRequest> validator,
                    IProjectService projects,
                    HttpContext httpContext,
                    CancellationToken cancellationToken) =>
                {
                    await validator.ValidateAndThrowAsync(request, cancellationToken);
                    httpContext.GetActor().RequireAdmin();
                    var created = await projects.CreateAsync(request, httpContext.GetActor(), cancellationToken);
                    return Results.Created($"/api/v1/projects/{created.Name}", created);
                })
            .WithName("CreateProject") // summary/exemplos: OpenApiExamplesFilter
            .Produces<ProjectDto>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapGet(
                "/",
                async (
                    IProjectService projects,
                    HttpContext httpContext,
                    CancellationToken cancellationToken) =>
                {
                    var accessible = await projects.ListForActorAsync(httpContext.GetActor(), cancellationToken);
                    return Results.Ok(accessible);
                })
            .WithName("ListProjects")
            .WithSummary("Lista projetos acessíveis pelo token atual")
            .WithDescription(
                "Tokens admin/root veem todos os projetos; tokens escopados veem apenas o projeto do próprio escopo.")
            .Produces<IReadOnlyList<ProjectDto>>()
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        return group;
    }
}
