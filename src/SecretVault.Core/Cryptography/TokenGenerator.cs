using System.Security.Cryptography;
using System.Text;

namespace SecretVault.Core.Cryptography;

/// <summary>
/// Geração e verificação de tokens de acesso.
///
/// Formato: <c>sv_</c> + 32 bytes aleatórios em Base64Url (43 caracteres).
/// O banco armazena apenas SHA-256(token) em Base64; a comparação usa
/// <see cref="CryptographicOperations.FixedTimeEquals"/> para evitar
/// oracles de tempo. O prefixo de 10 caracteres é público e serve para
/// lookup indexado.
/// </summary>
public static class TokenGenerator
{
    public const string Prefix = "sv_";
    public const int LookupPrefixLength = 10;
    public const int SecretSizeBytes = 32;

    /// <summary>Par (token em texto plano, material persistível) — o texto plano jamais é persistido.</summary>
    public readonly record struct GeneratedToken(string PlainToken, string HashBase64, string LookupPrefix);

    public static GeneratedToken Generate()
    {
        var random = RandomNumberGenerator.GetBytes(SecretSizeBytes);
        var plainToken = Prefix + ToBase64Url(random);
        return new GeneratedToken(plainToken, Hash(plainToken), plainToken[..LookupPrefixLength]);
    }

    /// <summary>SHA-256 do token, Base64. Persistir apenas este valor.</summary>
    public static string Hash(string plainToken) =>
        Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(plainToken)));

    /// <summary>Comparação em tempo constante do token informado contra o hash armazenado.</summary>
    public static bool VerifyHash(string plainToken, string storedHashBase64)
    {
        if (string.IsNullOrEmpty(plainToken) || string.IsNullOrEmpty(storedHashBase64))
        {
            return false;
        }

        byte[] expected;
        byte[] actual;
        try
        {
            actual = Convert.FromBase64String(storedHashBase64);
        }
        catch (FormatException)
        {
            return false;
        }

        expected = SHA256.HashData(Encoding.UTF8.GetBytes(plainToken));
        return CryptographicOperations.FixedTimeEquals(expected, actual);
    }

    public static string LookupPrefixFor(string plainToken) =>
        plainToken[..Math.Min(LookupPrefixLength, plainToken.Length)];

    private static string ToBase64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
