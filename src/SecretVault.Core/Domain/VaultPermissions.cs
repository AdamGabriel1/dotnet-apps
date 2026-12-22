using SecretVault.Core.Exceptions;

namespace SecretVault.Core.Domain;

/// <summary>
/// Regras de escopo mínimo (least privilege). Toda checagem de permissão da
/// API passa por aqui, de modo que a semântica de escopo vive em um único lugar.
/// </summary>
public static class VaultPermissions
{
    public static bool IsAdmin(this ActorContext actor) => actor.IsRoot || actor.IsAdmin;

    public static bool IsWithinProjectScope(this ActorContext actor, Project project) =>
        actor.IsAdmin() || (actor.ProjectId is { } scopeId && scopeId == project.Id);

    public static bool IsWithinEnvironmentScope(this ActorContext actor, string environmentName) =>
        actor.IsAdmin() || string.IsNullOrEmpty(actor.EnvironmentName) || actor.EnvironmentName == environmentName;

    public static bool CanReadMetadata(this ActorContext actor, Project project, string environmentName) =>
        actor.IsAdmin() ||
        (actor.CanReadMetadata && actor.IsWithinProjectScope(project) && actor.IsWithinEnvironmentScope(environmentName));

    public static bool CanReadValue(this ActorContext actor, Project project, string environmentName) =>
        actor.IsAdmin() ||
        (actor.CanReadValue && actor.IsWithinProjectScope(project) && actor.IsWithinEnvironmentScope(environmentName));

    public static bool CanWrite(this ActorContext actor, Project project, string environmentName) =>
        actor.IsAdmin() ||
        (actor.CanWrite && actor.IsWithinProjectScope(project) && actor.IsWithinEnvironmentScope(environmentName));

    public static void RequireAdmin(this ActorContext actor)
    {
        if (!actor.IsAdmin())
        {
            throw new ForbiddenException("a operação exige um token com permissão admin");
        }
    }

    public static void RequireReadMetadata(this ActorContext actor, Project project, string environmentName)
    {
        if (!actor.CanReadMetadata(project, environmentName))
        {
            throw new ForbiddenException(
                $"o token não tem permissão read:metadata para {project.Name}/{environmentName}");
        }
    }

    public static void RequireReadValue(this ActorContext actor, Project project, string environmentName)
    {
        if (!actor.CanReadValue(project, environmentName))
        {
            throw new ForbiddenException(
                $"o token não tem permissão read:value para {project.Name}/{environmentName}");
        }
    }

    public static void RequireWrite(this ActorContext actor, Project project, string environmentName)
    {
        if (!actor.CanWrite(project, environmentName))
        {
            throw new ForbiddenException(
                $"o token não tem permissão write para {project.Name}/{environmentName}");
        }
    }
}
