using FluentAssertions;
using SecretVault.Core.Services;
using Xunit;

namespace SecretVault.UnitTests.Export;

public class EnvFileFormatterTests
{
    [Fact]
    public void Formato_tem_cabecalho_e_chaves_ordenadas()
    {
        var content = EnvFileFormatter.Format(new Dictionary<string, string>
        {
            ["ZULU_KEY"] = "z",
            ["ALPHA_KEY"] = "a",
        });

        var lines = content.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        lines[0].Should().Be("# Gerado pelo SecretVault. NÃO versione este arquivo.");
        lines[1].Should().StartWith("ALPHA_KEY=");
        lines[2].Should().StartWith("ZULU_KEY=");
    }

    [Fact]
    public void Valor_seguro_vai_sem_aspas()
    {
        EnvFileFormatter.Format(new Dictionary<string, string> { ["HOST"] = "db-interno.local:5432" })
            .Should().Contain("HOST=db-interno.local:5432\n");
    }

    [Theory]
    [InlineData("texto com espaços", "texto com espaços")]
    [InlineData("aspas \"internas\"", "aspas \\\"internas\\\"")]
    [InlineData("barra \\ invertida", "barra \\\\ invertida")]
    [InlineData("linha1\nlinha2", "linha1\\nlinha2")]
    [InlineData("tab\tsep", "tab\\tsep")]
    [InlineData("preço $100", "preço \\$100")]
    public void Valores_especiais_recebem_aspas_duplas_e_escapes(string value, string expectedQuotedContent)
    {
        var content = EnvFileFormatter.Format(new Dictionary<string, string> { ["KEY"] = value });

        content.Should().Contain($"KEY=\"{expectedQuotedContent}\"");
    }

    [Fact]
    public void Valor_vazio_vira_aspas_duplas_vazias()
    {
        EnvFileFormatter.Format(new Dictionary<string, string> { ["VAZIO"] = "" })
            .Should().Contain("VAZIO=\"\"\n");
    }

    [Fact]
    public void Valor_unicode_e_preservado_como_utf8()
    {
        EnvFileFormatter.Format(new Dictionary<string, string> { ["MSG"] = "ação é necessário" })
            .Should().Contain("MSG=\"ação é necessário\"");
    }
}

public class SecretValueAddressTests
{
    [Fact]
    public void Aad_inclui_identidade_do_registro()
    {
        var address = new SecretVault.Core.Cryptography.SecretValueAddress(
            Guid.Parse("10000000-0000-0000-0000-000000000001"),
            Guid.Parse("20000000-0000-0000-0000-000000000002"),
            "DATABASE_HOST",
            7);

        var aad = System.Text.Encoding.UTF8.GetString(address.ToAssociatedData());

        aad.Should().Be("secretvault/secret/v1|10000000000000000000000000000001|20000000000000000000000000000002|DATABASE_HOST|7");
    }
}
