using System.Security.Cryptography;
using System.Text;

namespace SecretVault.Core.Cryptography;

/// <summary>
/// Endereços lógicos usados como AAD (additional authenticated data) no
/// AES-256-GCM, blindando cada ciphertext ao seu registro:
/// - DataKeyAddress: blinda a DEK cifrada a (projeto, ambiente);
/// - SecretValueAddress: blinda o valor cifrado a (projeto, ambiente, chave, versão).
/// O separador "|" é seguro porque nomes de chaves não contêm esse caractere.
/// </summary>
public readonly record struct DataKeyAddress(Guid ProjectId, Guid EnvironmentId)
{
    public byte[] ToAssociatedData() =>
        Encoding.UTF8.GetBytes($"secretvault/dek/v1|{ProjectId:N}|{EnvironmentId:N}");
}

public readonly record struct SecretValueAddress(Guid ProjectId, Guid EnvironmentId, string SecretKey, int Version)
{
    public byte[] ToAssociatedData() =>
        Encoding.UTF8.GetBytes(
            $"secretvault/secret/v1|{ProjectId:N}|{EnvironmentId:N}|{SecretKey}|{Version}");
}
