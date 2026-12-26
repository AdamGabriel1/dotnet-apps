using System.Security.Cryptography;
using FluentAssertions;
using SecretVault.Core.Cryptography;
using Xunit;

namespace SecretVault.UnitTests.Crypto;

public class TokenGeneratorTests
{
    [Fact]
    public void Token_gerado_tem_prefixo_e_tamanho_esperados()
    {
        var token = TokenGenerator.Generate();

        token.PlainToken.Should().StartWith(TokenGenerator.Prefix);
        token.PlainToken.Should().HaveLength(TokenGenerator.Prefix.Length + 43,
            "32 bytes em Base64Url produzem 43 caracteres");
        token.PlainToken.Should().NotContainAny(["+", "/", "="], "o formato é Base64Url");
        token.LookupPrefix.Should().Be(token.PlainToken[..TokenGenerator.LookupPrefixLength]);
    }

    [Fact]
    public void Tokens_gerados_nao_se_repetem()
    {
        var tokens = Enumerable.Range(0, 100).Select(_ => TokenGenerator.Generate().PlainToken).ToHashSet();

        tokens.Should().HaveCount(100, "32 bytes aleatórios por token");
    }

    [Fact]
    public void Hash_e_deterministico_e_distinto_por_token()
    {
        var first = TokenGenerator.Generate();
        var second = TokenGenerator.Generate();

        TokenGenerator.Hash(first.PlainToken).Should().Be(TokenGenerator.Hash(first.PlainToken));
        TokenGenerator.Hash(first.PlainToken).Should().NotBe(TokenGenerator.Hash(second.PlainToken));
        TokenGenerator.Hash(first.PlainToken).Should().HaveLength(44, "SHA-256 em Base64 ocupa 44 caracteres");
    }

    [Fact]
    public void VerifyHash_aceita_o_token_correto()
    {
        var token = TokenGenerator.Generate();

        TokenGenerator.VerifyHash(token.PlainToken, token.HashBase64).Should().BeTrue();
    }

    [Theory]
    [InlineData("sv_token_totalmente_diferente_0123456789abcdef")]
    [InlineData("")]
    public void VerifyHash_rejeita_tokens_errados_ou_hashes_invalidos(string wrongToken)
    {
        var token = TokenGenerator.Generate();

        TokenGenerator.VerifyHash(wrongToken, token.HashBase64).Should().BeFalse();
    }

    [Fact]
    public void VerifyHash_rejeita_hash_malformado()
    {
        TokenGenerator.VerifyHash("sv_qualquer", "###não-é-base64###").Should().BeFalse();
    }

    [Fact]
    public void Comparacao_e_restante_nunca_verdadeira_com_sha256_diferente()
    {
        // A comparação usa CryptographicOperations.FixedTimeEquals; o teste garante
        // a semântica correta mesmo para hashes de mesmo tamanho.
        var token = TokenGenerator.Generate();
        var other = TokenGenerator.Generate();

        other.HashBase64.Should().NotBe(token.HashBase64);
        TokenGenerator.VerifyHash(token.PlainToken, other.HashBase64).Should().BeFalse();
    }

    [Fact]
    public void LookupPrefixPara_token_curto_nao_lanca()
    {
        TokenGenerator.LookupPrefixFor("sv").Should().Be("sv");
        TokenGenerator.LookupPrefixFor("sv_0123456789").Should().HaveLength(TokenGenerator.LookupPrefixLength);
    }
}

public class MasterKeyCodecTests
{
    [Fact]
    public void Decode_aceita_32_bytes_validos()
    {
        var key = RandomNumberGenerator.GetBytes(32);

        var decoded = MasterKeyCodec.Decode(Convert.ToBase64String(key));

        decoded.Should().Equal(key);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Decode_rejeita_valor_ausente(string? value)
    {
        var act = () => MasterKeyCodec.Decode(value);

        act.Should().Throw<SecretVault.Core.Exceptions.DomainValidationException>()
            .WithMessage("*openssl rand -base64 32*");
    }

    [Fact]
    public void Decode_rejeita_base64_invalido()
    {
        var act = () => MasterKeyCodec.Decode("@@@não é base64@@@");

        act.Should().Throw<SecretVault.Core.Exceptions.DomainValidationException>();
    }

    [Fact]
    public void Decode_rejeita_chave_curta()
    {
        var act = () => MasterKeyCodec.Decode(Convert.ToBase64String(new byte[16]));

        act.Should().Throw<SecretVault.Core.Exceptions.DomainValidationException>()
            .WithMessage("*256 bits*");
    }
}
