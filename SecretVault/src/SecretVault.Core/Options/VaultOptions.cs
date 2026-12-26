using SecretVault.Core.Cryptography;

namespace SecretVault.Core.Options;

/// <summary>
/// Configurações críticas do cofre, obrigatoriamente validadas no startup
/// (fail-fast): a MasterKey é requisito para qualquer operação de cifragem.
/// </summary>
public sealed class VaultOptions
{
    public const string SectionName = "Vault";

    /// <summary>
    /// MasterKey (32 bytes em Base64). Fallback: variável de ambiente
    /// SECRETVAULT_MASTER_KEY. Gere com: openssl rand -base64 32.
    /// </summary>
    public string? MasterKeyBase64 { get; set; }

    /// <summary>
    /// Token raiz de bootstrap (opcional). Fallback: SECRETVAULT_ROOT_TOKEN.
    /// Recomendação: sv_ + openssl rand -base64 24. Mínimo 16 caracteres.
    /// </summary>
    public string? RootToken { get; set; }

    /// <summary>Decodifica e valida a MasterKey (32 bytes). Lança <see cref="SecretVault.Core.Exceptions.DomainValidationException"/> se inválida.</summary>
    public byte[] GetMasterKeyBytes() => MasterKeyCodec.Decode(MasterKeyBase64);
}
