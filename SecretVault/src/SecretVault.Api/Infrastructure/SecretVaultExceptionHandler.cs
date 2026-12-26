using System.Text.Json;
using FluentValidation;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using SecretVault.Core.Domain;
using SecretVault.Core.Exceptions;
using SecretVault.Core.Services;

namespace SecretVault.Api.Infrastructure;

/// <summary>
/// Conversão de exceções em ProblemDetails (RFC 7807), sempre com os campos
/// estáveis "errorCode" e "traceId".
///
/// Política de vazamento: mensagens de exceções de domínio são seguras por
/// construção (sem valores); falhas inesperadas retornam mensagem genérica e
/// o stack trace completo fica apenas no log estruturado — nunca na resposta.
///
/// Registrado como singleton (contrato IExceptionHandler); dependências com
/// escopo de requisição (IAuditService) são resolvidas via RequestServices.
/// </summary>
public sealed class SecretVaultExceptionHandler(
    IProblemDetailsService problemDetailsService) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        if (exception is OperationCanceledException)
        {
            return false; // cliente desconectou; nada a responder
        }

        var status = 500;
        var errorCode = "internal_error";
        var detail = "ocorreu uma falha interna; consulte o traceId nos logs da aplicação";
        IDictionary<string, string[]>? errors = null;

        switch (exception)
        {
            case SecretVaultException vaultException:
                status = vaultException.StatusCode;
                errorCode = vaultException.ErrorCode;
                detail = vaultException.Message;
                break;

            case ValidationException validationException:
                status = StatusCodes.Status400BadRequest;
                errorCode = "validation_failed";
                detail = "um ou mais campos são inválidos";
                errors = validationException.Errors
                    .GroupBy(error => error.PropertyName)
                    .ToDictionary(group => group.Key, group => group.Select(error => error.ErrorMessage).ToArray());
                break;

            default:
                // Log completo (com stack trace) apenas para falhas inesperadas.
                Serilog.Log.Error(
                    exception,
                    "falha não tratada {TraceId} em {Method} {Path}",
                    httpContext.TraceIdentifier,
                    httpContext.Request.Method,
                    httpContext.Request.Path);
                break;
        }

        if (status == StatusCodes.Status403Forbidden)
        {
            // Toda negação de escopo vira ACCESS_DENIED com o contexto tentado.
            // Route values já foram limpos pelo ExceptionHandlerMiddleware;
            // usamos a cópia preservada em Items pelo nosso middleware.
            var (project, environment, secretKey) = httpContext.GetSecretRouteContext();
            var audit = httpContext.RequestServices.GetRequiredService<IAuditService>();
            await audit.LogAsync(
                AuditEvent.AccessDenied,
                httpContext.TryGetActor(),
                projectName: project,
                environmentName: environment,
                secretKey: secretKey,
                detail: exception.Message,
                sourceIp: httpContext.Connection.RemoteIpAddress?.ToString(),
                cancellationToken: cancellationToken);
        }

        var problemDetails = new ProblemDetails
        {
            Status = status,
            Title = ReasonPhrase(status),
            Detail = detail,
            Instance = $"{httpContext.Request.Method} {httpContext.Request.Path}",
        };
        problemDetails.Extensions["errorCode"] = errorCode;
        problemDetails.Extensions["traceId"] = httpContext.TraceIdentifier;
        if (errors is { Count: > 0 })
        {
            problemDetails.Extensions["errors"] = errors;
        }

        // Status explícito: o ExceptionHandlerMiddleware pode já ter assinalado 500
        // na resposta antes de acionar os handlers; somos nós quem define o código.
        httpContext.Response.StatusCode = status;

        return await problemDetailsService.TryWriteAsync(
            new ProblemDetailsContext
            {
                HttpContext = httpContext,
                ProblemDetails = problemDetails,
            });
    }

    private static string ReasonPhrase(int status) => status switch
    {
        400 => "Bad Request",
        401 => "Unauthorized",
        403 => "Forbidden",
        404 => "Not Found",
        409 => "Conflict",
        500 => "Internal Server Error",
        _ => "Error",
    };
}
