using System.Text.Json;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Primitives;
using SecretVault.Core.Domain;
using SecretVault.Core.Services;

namespace SecretVault.Api.Infrastructure;

/// <summary>
/// Autenticação da API inteira por token escopado:
///   header X-Vault-Token: <token>   |   Authorization: Bearer <token>
///
/// Endpoints anônimos: apenas /health e, em Development, /swagger e /openapi.
/// Rejeições (401/403) geram evento ACCESS_DENIED na auditoria.
/// </summary>
public sealed class TokenAuthenticationMiddleware(RequestDelegate next)
{
    public const string TokenHeaderName = "X-Vault-Token";

    private static readonly JsonSerializerOptions ProblemJsonOptions = new(JsonSerializerDefaults.Web);

    public async Task InvokeAsync(
        HttpContext context,
        ITokenService tokens,
        IAuditService audit,
        IWebHostEnvironment environment)
    {
        if (IsAnonymousPath(context, environment))
        {
            await next(context);
            return;
        }

        var cancellationToken = context.RequestAborted;
        var remoteIp = context.Connection.RemoteIpAddress?.ToString();
        var plainToken = ExtractToken(context.Request);

        ActorContext? actor = plainToken is null
            ? null
            : await tokens.AuthenticateAsync(plainToken, remoteIp, cancellationToken);

        if (actor is null)
        {
            await audit.LogAsync(
                AuditEvent.AccessDenied,
                actor: null,
                projectName: context.GetRouteValue("project") as string,
                environmentName: context.GetRouteValue("env") as string,
                secretKey: context.GetRouteValue("key") as string,
                detail: plainToken is null
                    ? $"requisição sem token em {context.Request.Method} {context.Request.Path}"
                    : $"token inválido, expirado ou revogado em {context.Request.Method} {context.Request.Path}",
                sourceIp: remoteIp,
                cancellationToken: cancellationToken);

            await WriteUnauthorizedAsync(
                context,
                plainToken is null
                    ? "forneça o token de acesso no header X-Vault-Token ou Authorization: Bearer"
                    : "token de acesso inválido, expirado ou revogado");
            return;
        }

        context.SetActor(actor);

        // Preserva o contexto de rota para auditoria de 403 no exception handler:
        // o ExceptionHandlerMiddleware limpa os route values antes de acionar
        // os handlers, mas HttpContext.Items permanece intacto.
        context.Items[VaultHttpContextExtensions.RouteContextItemsKey] = (
            (string?)context.GetRouteValue("project"),
            (string?)context.GetRouteValue("env"),
            (string?)context.GetRouteValue("key"));

        await next(context);
    }

    private static bool IsAnonymousPath(HttpContext context, IWebHostEnvironment environment)
    {
        var path = context.Request.Path;
        if (path.StartsWithSegments("/health"))
        {
            return true;
        }

        return environment.IsDevelopment()
            && (path.StartsWithSegments("/swagger") || path.StartsWithSegments("/openapi"));
    }

    private static string? ExtractToken(HttpRequest request)
    {
        if (request.Headers.TryGetValue(TokenHeaderName, out var header) &&
            !StringValues.IsNullOrEmpty(header))
        {
            return header.ToString().Trim();
        }

        var authorization = request.Headers.Authorization.ToString();
        if (authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            return authorization["Bearer ".Length..].Trim();
        }

        return null;
    }

    private static async Task WriteUnauthorizedAsync(HttpContext context, string detail)
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        context.Response.ContentType = "application/problem+json";

        var payload = JsonSerializer.Serialize(
            new
            {
                type = "https://tools.ietf.org/html/rfc7807",
                title = "Unauthorized",
                status = StatusCodes.Status401Unauthorized,
                detail,
                errorCode = "unauthorized",
                traceId = context.TraceIdentifier,
            },
            ProblemJsonOptions);

        await context.Response.WriteAsync(payload, context.RequestAborted);
    }
}
