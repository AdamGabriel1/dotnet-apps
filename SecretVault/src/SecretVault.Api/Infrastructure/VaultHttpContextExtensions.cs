using SecretVault.Core.Domain;
using SecretVault.Core.Exceptions;

namespace SecretVault.Api.Infrastructure;

public static class VaultHttpContextExtensions
{
    private const string ActorItemsKey = "SecretVault.Actor";

    /// <summary>
    /// Contexto de rota armazenado em Items pelo middleware de autenticação.
    /// Necessário porque o ExceptionHandlerMiddleware limpa os route values
    /// antes de acionar os IExceptionHandlers — mas Items permanece intacto.
    /// </summary>
    public const string RouteContextItemsKey = "SecretVault.RouteContext";

    public static void SetActor(this HttpContext context, ActorContext actor) =>
        context.Items[ActorItemsKey] = actor;

    /// <summary>Ator autenticado da requisição (defesa em profundidade: ausente ⇒ 401).</summary>
    public static ActorContext GetActor(this HttpContext context) =>
        context.Items.TryGetValue(ActorItemsKey, out var value) && value is ActorContext actor
            ? actor
            : throw new UnauthorizedException("token de acesso ausente ou inválido");

    public static ActorContext? TryGetActor(this HttpContext context) =>
        context.Items.TryGetValue(ActorItemsKey, out var value) && value is ActorContext actor ? actor : null;

    /// <summary>Contexto (projeto, ambiente, chave) tentado na requisição, para auditoria.</summary>
    public static (string? Project, string? Environment, string? SecretKey) GetSecretRouteContext(
        this HttpContext context)
    {
        if (context.Items.TryGetValue(RouteContextItemsKey, out var value)
            && value is ValueTuple<string?, string?, string?> tuple)
        {
            return (tuple.Item1, tuple.Item2, tuple.Item3);
        }

        // fallback (quando o middleware de exceção não zerou os route values)
        return (
            context.GetRouteValue("project") as string,
            context.GetRouteValue("env") as string,
            context.GetRouteValue("key") as string);
    }
}
