namespace SecretVault.Core.Domain;

/// <summary>
/// Projeto (tenant) do cofre. Cada projeto possui três ambientes criados na
/// inicialização (dev, staging, prod), cada um com sua própria DataKey (DEK).
/// </summary>
public sealed class Project
{
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Slug minúsculo, ex.: "meu-app".</summary>
    public string Name { get; set; } = null!;

    public string Description { get; set; } = string.Empty;

    public DateTime CreatedAtUtc { get; set; }

    public ICollection<VaultEnvironment> Environments { get; private set; } = new List<VaultEnvironment>();
}
