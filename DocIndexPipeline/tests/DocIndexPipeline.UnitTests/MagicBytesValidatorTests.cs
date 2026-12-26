using System.Text;
using DocIndexPipeline.Infrastructure.Security;
using FluentAssertions;
using Xunit;

namespace DocIndexPipeline.UnitTests;

public sealed class MagicBytesValidatorTests
{
    [Fact]
    public void Csv_Com_Acento_Cortado_No_Cabecalho_E_Valido()
    {
        MagicBytesValidator.IsValid("csv", Encoding.UTF8.GetBytes("texto\nnova redação").AsSpan(0, 16)).Should().BeTrue();
        MagicBytesValidator.IsValid("csv", [0x61, 0xE7, 0x61]).Should().BeFalse("não é UTF-8");
        MagicBytesValidator.IsValid("csv", [0x61, 0x00]).Should().BeFalse();
    }
}
