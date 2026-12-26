namespace SecretVault.Core.Domain;

/// <summary>Ambientes provisionados automaticamente para cada projeto criado.</summary>
public static class WellKnownEnvironments
{
    public static readonly IReadOnlyList<string> All = ["dev", "staging", "prod"];

    public static bool Contains(string? name) =>
        name is not null && All.Contains(name, StringComparer.Ordinal);
}
