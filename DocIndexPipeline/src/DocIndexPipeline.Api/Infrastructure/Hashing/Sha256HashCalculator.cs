using System.Security.Cryptography;

namespace DocIndexPipeline.Infrastructure.Hashing;

public sealed class Sha256HashCalculator
{
    /// <summary>Calcula SHA-256 em streaming (chunk de 64 KiB), sem carregar o arquivo em memória.</summary>
    public async Task<string> ComputeAsync(Stream stream, CancellationToken ct)
    {
        using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[64 * 1024];
        int read;
        while ((read = await stream.ReadAsync(buffer.AsMemory(0, buffer.Length), ct)) > 0)
            hasher.AppendData(buffer.AsSpan(0, read));
        return Convert.ToHexString(hasher.GetHashAndReset()).ToLowerInvariant();
    }
}
