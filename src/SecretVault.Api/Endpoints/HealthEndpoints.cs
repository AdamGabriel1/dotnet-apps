namespace SecretVault.Api.Endpoints;

public static class HealthEndpoints
{
    public static void MapHealthEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/health", () => Results.Ok(new { status = "ok" }))
            .WithName("Health")
            .WithSummary("Liveness probe (sem autenticação)")
            .AllowAnonymous();
    }
}
