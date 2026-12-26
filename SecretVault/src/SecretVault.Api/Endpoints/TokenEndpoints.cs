using FluentValidation;
using SecretVault.Core.Contracts;
using SecretVault.Core.Services;
using SecretVault.Api.Infrastructure;

namespace SecretVault.Api.Endpoints;

public static class TokenEndpoints
{
    public static IEndpointConventionBuilder MapTokenEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/tokens").WithTags("Tokens");

        group.MapPost(
                "/",
                async (
                    CreateTokenRequest request,
                    IValidator<CreateTokenRequest> validator,
                    ITokenService tokens,
                    HttpContext httpContext,
                    CancellationToken cancellationToken) =>
                {
                    await validator.ValidateAndThrowAsync(request, cancellationToken);
                    var created = await tokens.CreateAsync(request, httpContext.GetActor(), cancellationToken);
                    return Results.Created($"/api/v1/tokens/{created.Id}", created);
                })
            .WithName("CreateToken")
            .WithSummary("Cria um token de acesso escopado")
            .WithDescription("Escopo por projeto/ambiente com permissões de escopo mínimo. Requer admin. O token em texto plano é retornado UMA ÚNICA vez — nunca persistido nem logado.")
            .Produces<TokenCreatedDto>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapGet(
                "/",
                async (ITokenService tokens, HttpContext httpContext, CancellationToken cancellationToken) =>
                    Results.Ok(await tokens.ListAsync(httpContext.GetActor(), cancellationToken)))
            .WithName("ListTokens")
            .WithSummary("Lista os tokens (somente metadados)")
            .WithDescription("Inclui revogados e expirados. O texto plano e o hash nunca são devolvidos. Requer admin.")
            .Produces<IReadOnlyList<TokenListItemDto>>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapGet(
                "/self",
                (HttpContext httpContext) =>
                {
                    var actor = httpContext.GetActor();
                    return Results.Ok(new TokenSelfDto(
                        actor.Label,
                        actor.EnvironmentName,
                        new TokenPermissionsDto(
                            actor.CanReadMetadata, actor.CanReadValue, actor.CanWrite, actor.IsAdmin)));
                })
            .WithName("GetTokenSelf")
            .WithSummary("Identidade e permissões do token atual")
            .Produces<TokenSelfDto>()
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        group.MapDelete(
                "/{id}",
                async (
                    Guid id,
                    ITokenService tokens,
                    HttpContext httpContext,
                    CancellationToken cancellationToken) =>
                {
                    await tokens.RevokeAsync(id, httpContext.GetActor(), cancellationToken);
                    return Results.NoContent();
                })
            .WithName("RevokeToken")
            .WithSummary("Revoga um token imediatamente")
            .WithDescription("A partir do commit da revogação, qualquer requisição com o token recebe 401.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return group;
    }
}
