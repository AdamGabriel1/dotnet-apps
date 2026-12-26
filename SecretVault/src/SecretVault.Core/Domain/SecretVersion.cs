namespace SecretVault.Core.Domain;

/// <summary>
/// Versão imutável de um segredo. O valor é sempre cifrado com a DEK do
/// ambiente via AES-256-GCM (layout nonce(12) + ciphertext(N) + tag(16)) e
/// blingado por AAD a (projeto, ambiente, chave, versão).
/// </summary>
public sealed class SecretVersion
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid SecretId { get; set; }

    public SecretItem Secret { get; set; } = null!;

    public int Version { get; set; }

    public byte[] EncryptedValue { get; set; } = [];

    public DateTime CreatedAtUtc { get; set; }

    /// <summary>Rótulo do ator que gravou a versão (nome do token; nunca o token em si).</summary>
    public string CreatedBy { get; set; } = string.Empty;

    /// <summary>Versão revogada (soft delete ou revogação pontual futura).</summary>
    public DateTime? RevokedAtUtc { get; set; }

    /// <summary>Propriedade calculada, não mapeada no banco.</summary>
    public bool IsActive => RevokedAtUtc is null;
}
