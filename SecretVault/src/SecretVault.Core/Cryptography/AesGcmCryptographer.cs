using System.Security.Cryptography;

namespace SecretVault.Core.Cryptography;

/// <summary>
/// Criptografia autenticada com AES-256-GCM (System.Security.Cryptography nativo,
/// sem dependências externas).
///
/// Layout do blob: [nonce(12)][ciphertext(N)][tag(16)].
///
/// Além da tag de autenticação (integridade + confidencialidade), o
/// <paramref name="associatedData"/> de cada operação blinda o ciphertext ao
/// seu contexto lógico (projeto, ambiente, chave, versão), impedindo que um
/// atacante com acesso de escrita ao banco troque ciphertexts entre registros
/// (ciphertext relocation).
/// </summary>
public static class AesGcmCryptographer
{
    public const int NonceSizeBytes = 12;
    public const int TagSizeBytes = 16;
    public const int KeySizeBytes = 32; // AES-256
    public const int BlobOverheadBytes = NonceSizeBytes + TagSizeBytes;

    /// <summary>Cifra <paramref name="plaintext"/> com nonce aleatório e devolve o blob [nonce|ciphertext|tag].</summary>
    public static byte[] Encrypt(
        ReadOnlySpan<byte> key,
        ReadOnlySpan<byte> plaintext,
        ReadOnlySpan<byte> associatedData)
    {
        ValidateKeySize(key);

        var nonce = RandomNumberGenerator.GetBytes(NonceSizeBytes);
        var ciphertext = new byte[plaintext.Length];
        var tag = new byte[TagSizeBytes];

        using var aes = new AesGcm(key, TagSizeBytes);
        aes.Encrypt(nonce, plaintext, ciphertext, tag, associatedData);

        var blob = new byte[BlobOverheadBytes + plaintext.Length];
        var destination = blob.AsSpan();
        nonce.CopyTo(destination);
        ciphertext.AsSpan().CopyTo(destination[NonceSizeBytes..]);
        tag.CopyTo(destination[(NonceSizeBytes + plaintext.Length)..]);
        return blob;
    }

    /// <summary>
    /// Decifra um blob produzido por <see cref="Encrypt"/>. Lança
    /// <see cref="CryptographicException"/> em caso de tag inválida
    /// (tampering) ou AAD divergente — a comparação da tag é feita em tempo
    /// constante pela implementação do .NET.
    /// </summary>
    public static byte[] Decrypt(
        ReadOnlySpan<byte> key,
        ReadOnlySpan<byte> blob,
        ReadOnlySpan<byte> associatedData)
    {
        ValidateKeySize(key);
        if (blob.Length < BlobOverheadBytes)
        {
            throw new ArgumentException("blob criptográfico truncado.", nameof(blob));
        }

        var nonce = blob[..NonceSizeBytes];
        var ciphertext = blob[NonceSizeBytes..^TagSizeBytes];
        var tag = blob[^TagSizeBytes..];

        var plaintext = new byte[ciphertext.Length];
        using var aes = new AesGcm(key, TagSizeBytes);
        aes.Decrypt(nonce, ciphertext, tag, plaintext, associatedData);
        return plaintext;
    }

    private static void ValidateKeySize(ReadOnlySpan<byte> key)
    {
        if (key.Length != KeySizeBytes)
        {
            throw new ArgumentException($"a chave deve ter exatamente {KeySizeBytes} bytes (256 bits).", nameof(key));
        }
    }
}
