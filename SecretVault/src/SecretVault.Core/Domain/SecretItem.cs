namespace SecretVault.Core.Domain;

/// <summary>
/// Cabeçalho de um segredo versionado (entidade "Secret" do modelo de dados).
/// Soft delete: <see cref="IsActive"/> = false mantém o histórico intacto e um
/// novo PUT pode reativar a chave com a próxima versão.
/// </summary>
public sealed class SecretItem
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid ProjectId { get; set; }

    public Guid EnvironmentId { get; set; }

    public VaultEnvironment Environment { get; set; } = null!;

    /// <summary>Nome da chave, ex.: "DATABASE_HOST" (regex ^[A-Za-z_][A-Za-z0-9_.-]{0,255}$).</summary>
    public string Key { get; set; } = null!;

    /// <summary>Versão corrente (N). Todo PUT gera N + 1, nunca sobrescreve.</summary>
    public int CurrentVersion { get; set; }

    /// <summary>Soft delete / revogação do segredo inteiro.</summary>
    public bool IsActive { get; set; } = true;

    public DateTime CreatedAtUtc { get; set; }

    public DateTime UpdatedAtUtc { get; set; }

    public ICollection<SecretVersion> Versions { get; private set; } = new List<SecretVersion>();
}
