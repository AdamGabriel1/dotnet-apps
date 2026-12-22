namespace SecretVault.Core.Domain;

/// <summary>
/// Ambiente de um projeto (entidade "Environment" do modelo de dados — o nome
/// <c>VaultEnvironment</c> evita colisão com <see cref="System.Environment"/>).
/// Armazena a DataKey (DEK) de 32 bytes cifrada com a MasterKey, no layout
/// nonce(12) + ciphertext(32) + tag(16), serializada em Base64.
/// </summary>
public sealed class VaultEnvironment
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid ProjectId { get; set; }

    public Project Project { get; set; } = null!;

    /// <summary>"dev" | "staging" | "prod".</summary>
    public string Name { get; set; } = null!;

    /// <summary>DEK cifrada com a MasterKey (Envelope Encryption), em Base64.</summary>
    public string DataKeyCipherBase64 { get; set; } = null!;

    public DateTime CreatedAtUtc { get; set; }
}
