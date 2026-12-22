using Xunit;
using System.Text;
using DocIndexPipeline.Infrastructure.Hashing;
using FluentAssertions;

namespace DocIndexPipeline.UnitTests;

public sealed class Sha256HashCalculatorTests
{
    [Fact]
    public async Task ComputeAsync_Deve_Calcular_Hash_Conhecido()
    {
        // Vetor conhecido NIST para "abc"
        await using var stream = new MemoryStream(Encoding.UTF8.GetBytes("abc"));
        var hash = await new Sha256HashCalculator().ComputeAsync(stream, CancellationToken.None);
        hash.Should().Be("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad");
    }

    [Fact]
    public async Task ComputeAsync_Deve_Ser_Streaming_Para_Arquivos_Grandes()
    {
        var data = new byte[5 * 1024 * 1024];
        Random.Shared.NextBytes(data);
        await using var stream = new MemoryStream(data);

        var hash = await new Sha256HashCalculator().ComputeAsync(stream, CancellationToken.None);

        hash.Should().HaveLength(64);
        hash.All(char.IsAsciiHexDigitLower).Should().BeTrue();
    }
}
