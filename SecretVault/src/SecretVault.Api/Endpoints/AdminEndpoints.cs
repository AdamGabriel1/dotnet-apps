using FluentValidation;
using SecretVault.Api.Infrastructure;
using SecretVault.Core.Domain;

namespace SecretVault.Api.Endpoints;

public sealed record RotateMasterKeyRequest(string NewMasterKeyBase64);

public sealed class RotateMasterKeyRequestValidator : AbstractValidator<RotateMasterKeyRequest>
{
    public RotateMasterKeyRequestValidator()
    {
        RuleFor(request => request.NewMasterKeyBase64)
            .NotEmpty()
            .WithMessage("informe a nova MasterKey (32 bytes em Base64, ex.: openssl rand -base64 32)");
    }
}

public static class AdminEndpoints
{
    public static IEndpointConventionBuilder MapAdminEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/admin").WithTags("Admin");

        group.MapPost(
                "/rotate-master-key",
                async (
                    RotateMasterKeyRequest request,
                    IValidator<RotateMasterKeyRequest> validator,
                    Core.Services.IMasterKeyRotationService rotation,
                    HttpContext httpContext,
                    CancellationToken cancellationToken) =>
                {
                    await validator.ValidateAndThrowAsync(request, cancellationToken);
                    httpContext.GetActor().RequireAdmin();
                    var rotated = await rotation.RotateAsync(
                        request.NewMasterKeyBase64, httpContext.GetActor(), cancellationToken);
                    return Results.Ok(new RotateMasterKeyResult(rotated));
                })
            .WithName("RotateMasterKey")
            .WithSummary("Rotaciona a MasterKey re-cifrando apenas as DataKeys")
            .WithDescription("Operação atômica: as DataKeys são re-cifradas em transação única; os segredos não são tocados. Atenção: persista a nova chave no seu secret manager ANTES de chamar este endpoint. Requer admin.")
            .Produces<RotateMasterKeyResult>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        return group;
    }
}

public sealed record RotateMasterKeyResult(int DataKeysRotated);
